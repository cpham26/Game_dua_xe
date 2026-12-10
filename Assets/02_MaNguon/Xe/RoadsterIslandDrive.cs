using System;
using System.Collections.Generic;
using TeslaRoadster.UI;
using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.Vehicle
{
    [RequireComponent(typeof(Rigidbody), typeof(RoadsterColorCustomizer))]
    public sealed class RoadsterIslandDrive : MonoBehaviour
    {
        public enum SpawnZone { Town, Pass, Circuit }
        public enum TurnSignalMode { Off, Left, Right, Hazard }

        public static readonly Vector2 TownRoadsideSpawn = new Vector2(2595f, -223.175f);
        private static readonly float[] RecoveryLaneOffsets = { 13.175f, 10f, 7f, 3.7f, 2.5f };
        private static readonly float[] RecoveryStationOffsets = { 0f, 11f, -11f, 22f, -22f, 33f, -33f };
        private static readonly float[] SpawnFallbackStationOffsets =
            { 44f, -44f, 55f, -55f, 66f, -66f, 77f, -77f, 88f, -88f, 99f, -99f, 110f, -110f };
        private static readonly float[] RecoveryProbeOffsets = { 0f, -1.35f, 1.35f };
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");

        private const float TurnSignalFlashHz = 1.8f;
        private const float TurnCancelArmSteer = 0.42f;
        private const float TurnCancelArmSpeedMs = 4.0f;
        private const float TurnCancelStraightSteer = 0.10f;
        private const float TurnCancelStraightHoldSec = 0.25f;

        private const float ReverseTopSpeedMs = 12f;       // ~43 km/h reverse
        private const float SpeedTorqueFalloff = 0.0135f;  // Smooth electric pull to top speed
        private const float RecoveryRetryInterval = 1f;

        // Braking & 4-channel ABS tuning
        private const float FootBrakeTorqueNm = 3100f;
        private const float FullBrakeTorqueNm = 3500f;
        private const float AbsMinSpeedMs = 1.5f;
        private const float AbsHudHoldSeconds = .20f;

        // Nitro boost tuning
        private const float NitroTopSpeedMultiplier = 1.28f; // ~102.4 m/s Apex / ~108.8 m/s Thrust
        private const float NitroDrainPerSecond = 0.23f;     // ~4.35s full burn
        private const float NitroMinIgniteLevel = 0.08f;
        private const float NitroRechargeCooldown = 1.10f;
        private const float NitroBaseRechargeRate = 0.15f;
        private const float NitroMaxRechargeRate = 0.24f;

        private readonly WheelCollider[] wheels = new WheelCollider[4];
        private readonly Transform[] hubs = new Transform[4];
        private readonly Transform[] rims = new Transform[4];
        private readonly Transform[] suspensionVisuals = new Transform[4];
        private readonly Vector3[] defaultHubLocalPositions = new Vector3[4];
        private readonly float[] spin = new float[4];
        private readonly float[] appliedForwardStiffness = new float[4];
        private readonly float[] appliedSidewaysStiffness = new float[4];
        private readonly float[] absPressure = { 1f, 1f, 1f, 1f };
        private readonly float[] tractionTorqueScale = { 1f, 1f, 1f, 1f };
        private readonly WheelHit[] wheelHits = new WheelHit[4];
        private readonly bool[] wheelGrounded = new bool[4];
        private readonly bool[] wheelOnDirt = new bool[4];
        private readonly float[] wheelCompression = new float[4];

        private GameObject wheelGuardRoot;
        private PhysicsMaterial wheelGuardMaterial;

        private Rigidbody body;
        private RoadsterColorCustomizer finish;
        private RoadsterActiveAero aero;
        private RoadsterCabinDetail cabinDetail;
        private RoadsterDriverAvatar driverAvatar;
        private Collider dirt;
        private AuroraNavigationMap recoveryMap;
        private float nextDirtLookupTime;
        private float nextRecoveryAttemptTime;
        private bool pendingSpawnRetry;
        private SpawnZone pendingSpawnZone;
        private bool pendingSpawnParkForShowcase;

        public enum HeadlightMode
        {
            Off = 0,
            LowBeam = 1,
            HighBeam = 2
        }

        private HeadlightMode headlightMode = HeadlightMode.Off;
        private bool garagePreferredLights;
        private bool manualLightOverride;
        private bool lastAutoHeadlights;
        private bool lastAutoHeadlightsSetting = true;
        private float turnSignalBlinkTimer;
        private bool turnCancelArmed;
        private float turnStraightenTimer;
        private bool firstPersonInteriorView;

        private float pedal;
        private float steering;
        private float rack;
        private bool brake;
        private bool nitroRequested;
        internal float ExternalSlipstreamBonus { get; set; }

        // ABS & brake-governor runtime state
        private float absHoldTimer;
        private float prevHorizontalSpeed;
        private float brakeAssistDecel;
        private bool wasBrakingLastStep;
        private float tractionHoldTimer;

        // Nitro runtime state
        private float nitroCooldownTimer;
        private float nitroVfxIntensity;

        // Runtime VFX objects (all marked HideFlags.DontSave and destroyed in OnDestroy)
        private GameObject vfxRoot;
        private Transform[] nitroOuterCones;
        private Transform[] nitroInnerCones;
        private Light nitroRearLight;
        private Mesh nitroConeMesh;
        private Texture2D softGlowTexture;
        private Material nitroOuterMat;
        private Material nitroInnerMat;
        private Material nitroParticleMat;
        private Material dirtDustMat;
        private Material wetSprayMat;
        private Material tireSmokeMat;
        private Material skidMarkMat;
        private DirectParticleEmitter nitroTrailEmitter;
        private DirectParticleEmitter[] dirtDustEmitters;
        private DirectParticleEmitter[] wetSprayEmitters;
        private DirectParticleEmitter[] tireSmokeEmitters;
        private TrailRenderer[] skidTrails;
        private int lastDirtDustWetState = -1;
        private AuroraVehicleAudio vehicleAudio;

        /// <summary>
        /// Mode-aware recovery hook. The argument is true for an automatic fall recovery.
        /// </summary>
        public Func<bool, bool> OnResetRequested;

        public SpawnZone CurrentZone { get; private set; }
        internal AuroraPlayerCar VehicleModel => AuroraPlayerCars.Get(finish != null ? finish.CurrentCarModelIndex : 0);
        public string ModelName => VehicleModel.Name;
        public float SpeedKmh => body != null ? body.linearVelocity.magnitude * 3.6f : 0f;
        public float ModelTopSpeedKmh => VehicleModel.TopSpeed * 3.6f;
        public int VehicleModelIndex => finish != null ? finish.CurrentCarModelIndex : 0;
        public bool Reversing { get; private set; }
        public bool Braking { get; private set; }
        public bool OnDirtSurface { get; private set; }
        /// <summary>True while the last spawn/recovery could not find an unoccupied supported road slot.</summary>
        public bool RecoveryBlocked { get; private set; }
        public int GroundedWheelCount { get; private set; }
        public HeadlightMode CurrentHeadlightMode => headlightMode;
        public bool HeadlightsOn => headlightMode != HeadlightMode.Off;
        public bool LowBeamOn => headlightMode == HeadlightMode.LowBeam;
        public bool HighBeamOn => headlightMode == HeadlightMode.HighBeam;
        public bool IsWetSurface { get; private set; }
        public bool TractionIntervention { get; private set; }
        public float TractionTorqueReduction { get; private set; }
        public float PeakForwardSlip { get; private set; }
        public float PeakSideSlip { get; private set; }
        public bool IsThrustModel => finish != null && finish.CurrentCarModelIndex == 1;
        public bool ActiveAeroDeployed => IsThrustModel && aero != null &&
            (aero.IsDeployed || aero.Mode == RoadsterActiveAero.WingMode.Deployed);
        public float ThrottleInput => pedal;
        internal float NaturalTopSpeed => VehicleModel.TopSpeed;
        private bool raceStartHold;

        internal void SetRaceStartHold(bool hold)
        {
            if (raceStartHold == hold) return;
            raceStartHold = hold;
            pedal = steering = 0f;
            brake = hold;
            nitroRequested = false;
        }
        public float SteeringNormalized => rack;

        // Turn signal & hazard telemetry
        public TurnSignalMode TurnSignal { get; private set; }
        public bool TurnSignalBlinkOn { get; private set; }
        public bool LeftSignalLit => TurnSignalBlinkOn && (TurnSignal == TurnSignalMode.Left || TurnSignal == TurnSignalMode.Hazard);
        public bool RightSignalLit => TurnSignalBlinkOn && (TurnSignal == TurnSignalMode.Right || TurnSignal == TurnSignalMode.Hazard);

        // ABS telemetry
        public bool AbsActive { get; private set; }
        public float AbsPulse { get; private set; }

        // Nitro telemetry
        public float NitroLevel { get; private set; } = 1f;
        public bool NitroActive { get; private set; }
        public bool NitroRecharging { get; private set; }

        // Live Lobby showcase state
        public bool IsShowcaseParked { get; private set; }

        public void RefillNitro()
        {
            NitroLevel = 1f;
            nitroCooldownTimer = 0f;
            NitroRecharging = false;
        }

        public void SetHeadlights(bool on)
        {
            HeadlightMode next = on
                ? (headlightMode == HeadlightMode.HighBeam ? HeadlightMode.HighBeam : HeadlightMode.LowBeam)
                : HeadlightMode.Off;
            SetHeadlightMode(next, isManual: true);
        }

        public void SetHeadlightMode(HeadlightMode mode, bool isManual = true)
        {
            bool changed = headlightMode != mode;
            headlightMode = mode;
            if (isManual) manualLightOverride = true;
            if (changed) AuroraAudioSystem.Current?.PlayLightSwitch(transform.position);
            if (finish != null)
            {
                finish.UpdateDynamicLightStates(HeadlightsOn, Braking, Reversing, 1f, HighBeamOn);
            }
        }

        public void CycleHeadlights()
        {
            HeadlightMode next = (HeadlightMode)(((int)headlightMode + 1) % 3);
            SetHeadlightMode(next, isManual: true);
        }

        public void SetTurnSignal(TurnSignalMode mode)
        {
            TurnSignal = mode;
            turnSignalBlinkTimer = 0f;
            TurnSignalBlinkOn = mode != TurnSignalMode.Off;
            turnCancelArmed = false;
            turnStraightenTimer = 0f;
            if (finish != null)
            {
                finish.UpdateTurnSignals(LeftSignalLit, RightSignalLit);
            }
        }

        public void SetFirstPersonInteriorView(bool firstPerson)
        {
            firstPersonInteriorView = firstPerson;
            EnsureCabinAndDriver();
            if (finish != null) finish.SetCockpitInteriorView(firstPerson);
            if (driverAvatar != null) driverAvatar.SetFirstPersonMode(firstPerson);
        }

        internal bool TrySelectDriver(int index)
        {
            EnsureCabinAndDriver();
            return driverAvatar != null && driverAvatar.TrySelectDriver(index);
        }

        internal int ActiveDriverIndex => driverAvatar != null ? driverAvatar.ActiveDriverIndex : AuroraDriverRoster.Selected;

        internal void SetOccupiedSeat(AuroraAccessPoint seat)
        {
            EnsureCabinAndDriver();
            driverAvatar?.SetSeat(seat, VehicleModel.SeatOffset(seat));
        }

        internal void SetDriverSeated(bool seated)
        {
            if (driverAvatar != null) driverAvatar.gameObject.SetActive(seated);
        }

        private void EnsureCabinAndDriver()
        {
            if (cabinDetail == null) cabinDetail = RoadsterCabinDetail.EnsureDetails(transform);
            if (driverAvatar == null) driverAvatar = RoadsterDriverAvatar.Ensure(transform);
        }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            finish = GetComponent<RoadsterColorCustomizer>();
            aero = GetComponent<RoadsterActiveAero>();
            dirt = GameObject.Find("Mặt đèo đất nện")?.GetComponent<Collider>();

            for (int i = 0; i < wheels.Length; i++)
            {
                var axle = new GameObject("Tiếp xúc bánh " + (i + 1)).transform;
                axle.SetParent(transform, false);
                var wheel = axle.gameObject.AddComponent<WheelCollider>();
                wheels[i] = wheel;

                // Hypercar Pilot Sport Cup 2 R tire curves: strong dry peak grip with progressive slip breakaway
                WheelFrictionCurve fwd = wheel.forwardFriction;
                fwd.extremumSlip = 0.35f;
                fwd.extremumValue = 1.42f;
                fwd.asymptoteSlip = 0.80f;
                fwd.asymptoteValue = 0.78f;
                fwd.stiffness = 1.0f;
                wheel.forwardFriction = fwd;

                WheelFrictionCurve side = wheel.sidewaysFriction;
                side.extremumSlip = 0.24f;
                side.extremumValue = 1.20f;
                side.asymptoteSlip = 0.58f;
                side.asymptoteValue = 0.84f;
                side.stiffness = 1.0f;
                wheel.sidewaysFriction = side;

                appliedForwardStiffness[i] = fwd.stiffness;
                appliedSidewaysStiffness[i] = side.stiffness;
            }

            RefreshVehicleModel();
            wheels[0].ConfigureVehicleSubsteps(10f, 10, 6);
            body.angularDamping = 0.75f;
            body.interpolation = RigidbodyInterpolation.Interpolate;

            BuildRuntimeVfx();
            EnsureCabinAndDriver();
            vehicleAudio = GetComponent<AuroraVehicleAudio>();
            if (vehicleAudio == null) vehicleAudio = gameObject.AddComponent<AuroraVehicleAudio>();
            if (driverAvatar != null) driverAvatar.SetFirstPersonMode(firstPersonInteriorView);
        }

        internal void RefreshVehicleModel()
        {
            if (body == null) return;

            AuroraPlayerCar model = VehicleModel;
            body.mass = model.Mass;
            body.centerOfMass = new Vector3(0f, .32f + model.RideLift * .61f, -.07f);
            if (TryGetComponent(out BoxCollider chassis))
            {
                chassis.center = model.ChassisCenter;
                chassis.size = model.ChassisSize;
            }

            float damperScale = Mathf.Sqrt(.20f / model.Suspension);
            for (int i = 0; i < wheels.Length; i++)
            {
                hubs[i] = RoadsterWheelVisuals.FindWheel(transform, i);
                rims[i] = hubs[i] != null ? hubs[i].Find("Wheel_SpinRoot") : null;
                suspensionVisuals[i] = hubs[i] != null ? hubs[i].Find("Suspension_Coilover_Assembly") : null;
                defaultHubLocalPositions[i] = model.WheelPosition(i);
                WheelCollider wheel = wheels[i];
                if (wheel == null) continue;
                wheel.transform.localPosition = defaultHubLocalPositions[i] + Vector3.up * model.Suspension * .5f;
                wheel.radius = i < 2 ? model.FrontRadius : model.RearRadius;
                // WheelCollider uses this for rotational inertia, including the reflected
                // AWD driveline. Scale with supported mass to avoid unstable wheel-speed
                // oscillation from a 22 kg wheel braking a 1.7 tonne electric sports car.
                wheel.mass = Mathf.Max(model.OffRoad ? wheel.radius * 75f : 22f, model.Mass * .04f);
                wheel.suspensionDistance = model.Suspension;
                float springScale = model.Mass / 1680f;
                wheel.suspensionSpring = new JointSpring
                {
                    spring = 70000f * springScale * (.20f / model.Suspension),
                    damper = 6300f * springScale * damperScale,
                    targetPosition = .30f
                };
                wheel.forceAppPointDistance = .15f + model.RideLift * .25f;

                WheelFrictionCurve fwd = wheel.forwardFriction;
                fwd.extremumSlip = model.OffRoad ? 0.42f : 0.35f;
                fwd.extremumValue = model.TireForwardPeak;
                fwd.asymptoteSlip = model.OffRoad ? 0.90f : 0.80f;
                fwd.asymptoteValue = model.TireForwardAsymptote;
                fwd.stiffness = appliedForwardStiffness[i];
                wheel.forwardFriction = fwd;

                WheelFrictionCurve side = wheel.sidewaysFriction;
                side.extremumSlip = model.OffRoad ? 0.30f : 0.24f;
                side.extremumValue = model.TireSidewaysPeak;
                side.asymptoteSlip = model.OffRoad ? 0.66f : 0.58f;
                side.asymptoteValue = model.TireSidewaysAsymptote;
                side.stiffness = appliedSidewaysStiffness[i];
                wheel.sidewaysFriction = side;
            }
            SnapHubsToRestPose();
            ResetGroundContactState();
            RebuildWheelGuardColliders(model);
            AlignRuntimeVfxForModel(model);
        }

        private void RebuildWheelGuardColliders(AuroraPlayerCar model)
        {
            if (wheelGuardRoot != null)
            {
                SafeDestroy(wheelGuardRoot);
                wheelGuardRoot = null;
            }
            Transform stale = transform.Find("Vehicle_WheelGuards_Underbody");
            if (stale != null) SafeDestroy(stale.gameObject);

            if (wheelGuardMaterial == null)
            {
                wheelGuardMaterial = new PhysicsMaterial("Mat_Vehicle_WheelGuard_Underbody")
                {
                    hideFlags = HideFlags.DontSave,
                    dynamicFriction = 0f,
                    staticFriction = 0f,
                    bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine.Minimum,
                    bounceCombine = PhysicsMaterialCombine.Minimum
                };
            }

            wheelGuardRoot = new GameObject("Vehicle_WheelGuards_Underbody")
            {
                hideFlags = HideFlags.DontSave
            };
            wheelGuardRoot.transform.SetParent(transform, false);
            wheelGuardRoot.transform.localPosition = Vector3.zero;
            wheelGuardRoot.transform.localRotation = Quaternion.identity;
            wheelGuardRoot.transform.localScale = Vector3.one;

            for (int i = 0; i < 4; i++)
            {
                Vector3 pos = defaultHubLocalPositions[i];
                float r = i < 2 ? model.FrontRadius : model.RearRadius;
                float tireW = 0.285f * model.WheelWidth;
                float bottomY = pos.y - r * 0.18f;
                float topY = pos.y + r * 0.94f;
                float guardH = Mathf.Max(0.18f, topY - bottomY);

                var guardGo = new GameObject("WheelGuard_Underbody_" + i) { hideFlags = HideFlags.DontSave };
                guardGo.transform.SetParent(wheelGuardRoot.transform, false);
                var box = guardGo.AddComponent<BoxCollider>();
                box.center = new Vector3(pos.x, (bottomY + topY) * 0.5f, pos.z);
                box.size = new Vector3(tireW + 0.04f, guardH, r * 1.42f);
                box.sharedMaterial = wheelGuardMaterial;
            }

            if (!model.OffRoad)
            {
                var canopyGo = new GameObject("CabinCanopy_Underbody_Collider") { hideFlags = HideFlags.DontSave };
                canopyGo.transform.SetParent(wheelGuardRoot.transform, false);
                var canopyBox = canopyGo.AddComponent<BoxCollider>();
                canopyBox.center = new Vector3(0f, 1.06f, -0.18f);
                canopyBox.size = new Vector3(1.52f, 0.54f, 1.85f);
                canopyBox.sharedMaterial = wheelGuardMaterial;
            }
        }

        private void OnDisable()
        {
            ResetControlAndTelemetryState();
            ClearWheelActuation();
            SetAllVfxOffImmediate(clearTrails: true);
            AuroraAudioSystem.Current?.UpdateRoadAndTireAudio(0f, 0f, false, false, false, false, false);
        }

        private void OnDestroy()
        {
            if (firstPersonInteriorView)
            {
                // Teardown must not call EnsureCabinAndDriver and recreate already-destroyed children.
                if (finish != null) finish.SetCockpitInteriorView(false);
                if (driverAvatar != null) driverAvatar.SetFirstPersonMode(false);
            }
            CleanupRuntimeVfx();
            if (wheelGuardRoot != null)
            {
                SafeDestroy(wheelGuardRoot);
                wheelGuardRoot = null;
            }
            if (wheelGuardMaterial != null)
            {
                SafeDestroy(wheelGuardMaterial);
                wheelGuardMaterial = null;
            }
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                wheels[i].enabled = false;
                SafeDestroy(wheels[i].gameObject);
                wheels[i] = null;
            }
        }

        public void StartDriving(bool headlights)
        {
            garagePreferredLights = headlights;
            manualLightOverride = false;
            bool autoDark = AuroraEnvironmentController.Current != null &&
                AuroraEnvironmentController.Current.ShouldAutoHeadlights;
            lastAutoHeadlights = autoDark;
            headlightMode = (headlights || autoDark) ? HeadlightMode.LowBeam : HeadlightMode.Off;

            SetDriving(true);
            SpawnAt(SpawnZone.Town, parkForShowcase: false);
        }

        public void SetDriving(bool active)
        {
            IsShowcaseParked = false;
            ResetControlAndTelemetryState();

            if (body != null)
            {
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
                if (!active) body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                body.isKinematic = !active;
                body.useGravity = active;
                if (active)
                {
                    body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    body.WakeUp();
                }
            }

            for (int i = 0; i < wheels.Length; i++)
            {
                var wheel = wheels[i];
                if (wheel == null) continue;
                wheel.motorTorque = 0f;
                wheel.brakeTorque = 0f;
                wheel.steerAngle = 0f;
                wheel.rotationSpeed = 0f;
                wheel.enabled = active;
            }

            if (finish != null) finish.UpdateDynamicLightStates(HeadlightsOn, false, false, 1f, HighBeamOn);
            if (aero != null)
            {
                aero.enabled = !active;
                if (active) aero.SetMode(RoadsterActiveAero.WingMode.Automatic);
            }

            if (!active)
            {
                SetAllVfxOffImmediate(clearTrails: true);
                AuroraAudioSystem.Current?.UpdateRoadAndTireAudio(0f, 0f, false, false, false, false, false);
            }
            enabled = active;
        }

        public void SetShowcaseParked(bool parked)
        {
            IsShowcaseParked = parked;
            ResetControlAndTelemetryState();
            enabled = true;

            if (parked)
            {
                if (body != null)
                {
                    if (!body.isKinematic)
                    {
                        body.linearVelocity = Vector3.zero;
                        body.angularVelocity = Vector3.zero;
                    }
                    body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                    body.isKinematic = true;
                    body.useGravity = false;
                }

                for (int i = 0; i < wheels.Length; i++)
                {
                    var wheel = wheels[i];
                    if (wheel == null) continue;
                    wheel.motorTorque = 0f;
                    wheel.brakeTorque = 0f;
                    wheel.steerAngle = 0f;
                    wheel.rotationSpeed = 0f;
                    wheel.enabled = false;
                }

                SnapHubsToRestPose();
                SetAllVfxOffImmediate(clearTrails: true);
                AuroraAudioSystem.Current?.UpdateRoadAndTireAudio(0f, 0f, false, false, false, false, false);

                if (aero != null) aero.enabled = false;
                if (finish != null) finish.UpdateDynamicLightStates(HeadlightsOn, false, false, 1f, HighBeamOn);
            }
            else
            {
                // Ensure showroom doors are closed before engaging active driving physics
                if (TryGetComponent(out RoadsterDoor door))
                {
                    door.ClearShowroomPreview();
                    door.SnapClosed();
                }

                if (body != null)
                {
                    body.isKinematic = false;
                    body.useGravity = true;
                    body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                    body.WakeUp();
                }

                for (int i = 0; i < wheels.Length; i++)
                {
                    var wheel = wheels[i];
                    if (wheel == null) continue;
                    wheel.enabled = true;
                    wheel.motorTorque = 0f;
                    wheel.brakeTorque = 0f;
                    wheel.steerAngle = 0f;
                    wheel.rotationSpeed = 0f;
                }

                if (aero != null)
                {
                    aero.enabled = false;
                    aero.SetMode(RoadsterActiveAero.WingMode.Automatic);
                }

                if (finish != null) finish.UpdateDynamicLightStates(HeadlightsOn, false, false, 1f, HighBeamOn);
            }

            Physics.SyncTransforms();
        }

        public void SpawnAt(SpawnZone zone, bool parkForShowcase)
        {
            if (RecoveryBlocked && Time.unscaledTime < nextRecoveryAttemptTime)
            {
                pendingSpawnZone = zone;
                pendingSpawnParkForShowcase = parkForShowcase;
                return;
            }

            GetSpawnOrigin(zone, out Vector3 origin, out Vector3 heading);

            RaycastHit ground = default;
            foreach (float offset in RecoveryStationOffsets)
            {
                RaycastHit candidate = FindGroundHit(origin + heading * offset);
                if (!IsSupportedSpawnSurface(candidate.collider, zone) || candidate.normal.y < .76f ||
                    IsSpawnOccupied(candidate.point, heading)) continue;
                ground = candidate;
                break;
            }
            if (ground.collider == null)
            {
                foreach (float offset in SpawnFallbackStationOffsets)
                {
                    RaycastHit candidate = FindGroundHit(origin + heading * offset);
                    if (!IsSupportedSpawnSurface(candidate.collider, zone) || candidate.normal.y < .76f ||
                        IsSpawnOccupied(candidate.point, heading)) continue;
                    ground = candidate;
                    break;
                }
            }
            if (ground.collider == null)
            {
                MarkRecoveryBlocked(zone, parkForShowcase);
                return;
            }

            CurrentZone = zone;
            ApplyGroundedPose(ground, heading, keepSpeed: false, showcaseHeight: parkForShowcase);
            RefillNitro();
            SetShowcaseParked(parkForShowcase);
            ClearRecoveryBlocked();
        }

        public void TeleportToPose(Vector3 position, Vector3 heading, bool keepSpeed = false) =>
            TeleportToPose(position, heading, keepSpeed, preferRoadHeight: false);

        internal void TeleportToRaceRoad(Vector3 position, Vector3 heading) =>
            TeleportToPose(position, heading, keepSpeed: false, preferRoadHeight: true);

        private void TeleportToPose(Vector3 position, Vector3 heading, bool keepSpeed, bool preferRoadHeight)
        {
            Vector3 cleanHeading = heading.sqrMagnitude > 0.001f ? heading.normalized : transform.forward;
            if (cleanHeading.sqrMagnitude < 0.001f) cleanHeading = Vector3.forward;

            RaycastHit ground = FindGroundHitNear(position, preferRoadHeight);
            if (ground.collider == null)
            {
                // Fallback direct placement if raycast misses
                Quaternion fallbackRot = Quaternion.LookRotation(new Vector3(cleanHeading.x, 0f, cleanHeading.z).sqrMagnitude > 0.001f
                    ? new Vector3(cleanHeading.x, 0f, cleanHeading.z).normalized
                    : Vector3.forward, Vector3.up);
                Vector3 fallbackVel = Vector3.zero;
                if (keepSpeed && body != null && !body.isKinematic)
                {
                    float preserved = Mathf.Min(body.linearVelocity.magnitude, 28f);
                    fallbackVel = (fallbackRot * Vector3.forward) * preserved;
                }
                transform.SetPositionAndRotation(position, fallbackRot);
                if (body != null)
                {
                    body.position = position;
                    body.rotation = fallbackRot;
                    if (!body.isKinematic)
                    {
                        body.linearVelocity = keepSpeed ? fallbackVel : Vector3.zero;
                        body.angularVelocity = Vector3.zero;
                        body.WakeUp();
                    }
                }
                Physics.SyncTransforms();
                ResetDynamicTransientState(keepSpeed);
                ClearRecoveryBlocked();
                return;
            }

            ApplyGroundedPose(ground, cleanHeading, keepSpeed, showcaseHeight: IsShowcaseParked);
        }

        public void Restart()
        {
            SpawnAt(CurrentZone, parkForShowcase: false);
        }

        private void RequestRecovery(bool automatic)
        {
            if (RecoveryBlocked && Time.unscaledTime < nextRecoveryAttemptTime) return;
            if (OnResetRequested != null && OnResetRequested(automatic))
            {
                ClearRecoveryBlocked();
                return;
            }
            if (CurrentZone == SpawnZone.Town && !automatic)
            {
                if (TryRecoverOnRoad())
                {
                    ClearRecoveryBlocked();
                    return;
                }
                Restart();
            }
            else if (automatic) Restart();
            else
            {
                TeleportToPose(transform.position, transform.forward, keepSpeed: false, preferRoadHeight: true);
                ClearRecoveryBlocked();
            }
        }

        private void MarkRecoveryBlocked(SpawnZone zone, bool parkForShowcase)
        {
            RecoveryBlocked = true;
            pendingSpawnRetry = true;
            pendingSpawnZone = zone;
            pendingSpawnParkForShowcase = parkForShowcase;
            nextRecoveryAttemptTime = Time.unscaledTime + RecoveryRetryInterval;
        }

        private void ClearRecoveryBlocked()
        {
            RecoveryBlocked = false;
            pendingSpawnRetry = false;
            nextRecoveryAttemptTime = 0f;
        }

        private static bool IsSupportedSpawnSurface(Collider surface, SpawnZone zone)
        {
            if (surface == null) return false;
            switch (zone)
            {
                case SpawnZone.Town:
                    return IsRecoveryRoad(surface);
                case SpawnZone.Pass:
                    return surface.name == "Mặt đèo đất nện";
                case SpawnZone.Circuit:
                    return surface.name == "Mặt nhựa và nút giao";
                default:
                    return false;
            }
        }

        private bool TryRecoverOnRoad()
        {
            Vector3 position = transform.position;
            Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            if (TryRecoveryGround(position, heading, out RaycastHit ground))
            {
                ApplyGroundedPose(ground, heading, keepSpeed: false, showcaseHeight: false);
                return true;
            }

            if (recoveryMap == null)
            {
                var graph = Resources.Load<TextAsset>("AuroraMap/Roads");
                if (graph == null) return false;
                recoveryMap = new AuroraNavigationMap(graph);
            }
            Vector2 flat = new Vector2(position.x, position.z);
            if (!recoveryMap.TryRoadDirection(flat, 220f, out Vector2 point, out Vector2 direction)) return false;
            Vector2 right = new Vector2(direction.y, -direction.x);
            float side = Vector2.Dot(flat - point, right);
            if (side < 0f) { right = -right; direction = -direction; }
            heading = new Vector3(direction.x, 0f, direction.y);

            foreach (float station in RecoveryStationOffsets)
            foreach (float offset in RecoveryLaneOffsets)
            {
                Vector2 roadside = point + direction * station + right * offset;
                if (!TryRecoveryGround(new Vector3(roadside.x, position.y, roadside.y), heading, out ground)) continue;
                ApplyGroundedPose(ground, heading, keepSpeed: false, showcaseHeight: false);
                return true;
            }
            return false;
        }

        private bool TryRecoveryGround(Vector3 position, Vector3 heading, out RaycastHit ground)
        {
            ground = default;
            if (heading.sqrMagnitude < .1f) return false;
            Vector3 right = Vector3.Cross(Vector3.up, heading);
            for (int i = 0; i < RecoveryProbeOffsets.Length; i++)
            {
                float offset = RecoveryProbeOffsets[i];
                RaycastHit hit = FindGroundHitNear(position + right * offset, preferRoadHeight: true);
                if (!IsRecoveryRoad(hit.collider) || hit.normal.y < .76f) return false;
                if (offset == 0f) ground = hit;
                else if (Mathf.Abs(ground.point.y - hit.point.y) > .65f) return false;
            }
            return !IsSpawnOccupied(ground.point, heading);
        }

        private static bool IsRecoveryRoad(Collider surface) => surface != null &&
            (surface.name == "Mặt nhựa và nút giao" || surface.name == "Đường vào sân bay Aurora" || surface.name == "Mặt đèo đất nện");

        private static void GetSpawnOrigin(SpawnZone zone, out Vector3 origin, out Vector3 heading)
        {
            if (zone == SpawnZone.Pass)
            {
                origin = new Vector3(-758f, 900f, 3820f);
                heading = new Vector3(694f, 0f, 280f).normalized;
                return;
            }
            if (zone == SpawnZone.Circuit)
            {
                origin = new Vector3(651f, 900f, -4372f);
                heading = Vector3.right;
                return;
            }

            // The outside eastbound lane beside the south curb of Central Avenue.
            origin = new Vector3(TownRoadsideSpawn.x, 900f, TownRoadsideSpawn.y);
            heading = Vector3.right;
        }

        private void ApplyGroundedPose(RaycastHit ground, Vector3 heading, bool keepSpeed, bool showcaseHeight)
        {
            Vector3 normal = ground.normal.sqrMagnitude > 0.01f ? ground.normal.normalized : Vector3.up;
            Vector3 projected = Vector3.ProjectOnPlane(heading, normal);
            if (projected.sqrMagnitude < 0.001f) projected = Vector3.ProjectOnPlane(Vector3.forward, normal);
            if (projected.sqrMagnitude < 0.001f) projected = Vector3.right;
            projected.Normalize();

            Quaternion targetRot = Quaternion.LookRotation(projected, normal);
            // Tires sit flush at local Y = +0.001f; showcase uses ~1cm clearance, dynamic driving scales drop by suspension travel
            AuroraPlayerCar model = VehicleModel;
            float dynamicDrop = model.OffRoad
                ? Mathf.Lerp(0.14f, 0.22f, Mathf.InverseLerp(0.20f, 0.43f, model.Suspension))
                : 0.14f;
            float verticalOffset = showcaseHeight ? 0.01f : dynamicDrop;
            Vector3 targetPos = ground.point + normal * verticalOffset;

            Vector3 preservedVel = Vector3.zero;
            if (keepSpeed && body != null && !body.isKinematic)
            {
                float speedCap = Mathf.Min(body.linearVelocity.magnitude, 28f);
                preservedVel = projected * speedCap;
            }

            transform.SetPositionAndRotation(targetPos, targetRot);
            if (body != null)
            {
                body.position = targetPos;
                body.rotation = targetRot;
                if (!body.isKinematic)
                {
                    body.linearVelocity = keepSpeed ? preservedVel : Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                    body.WakeUp();
                }
            }

            Physics.SyncTransforms();

            ResetDynamicTransientState(keepSpeed);
            EnsureDirtCollider(force: true);
            OnDirtSurface = IsLooseSurface(ground.collider);
            if (showcaseHeight) SnapHubsToRestPose();
            ClearRecoveryBlocked();
        }

        private void EnsureDirtCollider(bool force)
        {
            if (dirt != null) return;
            if (!force && Time.unscaledTime < nextDirtLookupTime) return;
            nextDirtLookupTime = Time.unscaledTime + 1.0f;
            dirt = GameObject.Find("Mặt đèo đất nện")?.GetComponent<Collider>();
        }

        private void ResetDynamicTransientState(bool keepSpeed)
        {
            ResetGroundContactState();
            ClearWheelActuation(resetRotation: !keepSpeed);
            rack = 0f;
            NitroActive = false;
            NitroRecharging = false;
            ExternalSlipstreamBonus = 0f;
            SetAllVfxOffImmediate(clearTrails: true);
            AbsActive = false;
            AbsPulse = 0f;
            absHoldTimer = 0f;
            wasBrakingLastStep = false;
            brakeAssistDecel = 0f;
            prevHorizontalSpeed = (keepSpeed && body != null && !body.isKinematic)
                ? Vector3.ProjectOnPlane(body.linearVelocity, transform.up).magnitude
                : 0f;

            for (int i = 0; i < 4; i++)
            {
                absPressure[i] = 1f;
            }

            if (!keepSpeed)
            {
                pedal = 0f;
                steering = 0f;
                brake = false;
                nitroRequested = false;
                Braking = false;
                Reversing = false;
                TractionIntervention = false;
            }
        }

        private void ResetControlAndTelemetryState()
        {
            ResetGroundContactState();
            pedal = 0f;
            steering = 0f;
            rack = 0f;
            brake = false;
            nitroRequested = false;
            Braking = false;
            Reversing = false;
            TractionIntervention = false;
            AbsActive = false;
            AbsPulse = 0f;
            absHoldTimer = 0f;
            NitroActive = false;
            NitroRecharging = false;
            wasBrakingLastStep = false;
            brakeAssistDecel = 0f;
            prevHorizontalSpeed = 0f;
            for (int i = 0; i < 4; i++)
            {
                absPressure[i] = 1f;
            }
            SetTurnSignal(TurnSignalMode.Off);
        }

        private void ResetGroundContactState()
        {
            GroundedWheelCount = 0;
            OnDirtSurface = false;
            PeakForwardSlip = 0f;
            PeakSideSlip = 0f;
            ResetTractionControl();
            Array.Clear(wheelGrounded, 0, wheelGrounded.Length);
            Array.Clear(wheelHits, 0, wheelHits.Length);
            vehicleAudio?.ResetContactAudio();
        }

        private void ResetTractionControl()
        {
            TractionIntervention = false;
            TractionTorqueReduction = 0f;
            tractionHoldTimer = 0f;
            for (int i = 0; i < tractionTorqueScale.Length; i++) tractionTorqueScale[i] = 1f;
        }

        private void ClearWheelActuation(bool resetRotation = false)
        {
            foreach (WheelCollider wheel in wheels)
            {
                if (wheel == null) continue;
                wheel.motorTorque = 0f;
                wheel.brakeTorque = 0f;
                wheel.steerAngle = 0f;
                if (resetRotation) wheel.rotationSpeed = 0f;
            }
        }

        private bool IsLooseSurface(Collider surface) => surface != null &&
            (surface == dirt || surface is TerrainCollider || surface.name == "Mặt đèo đất nện" ||
             surface.name == "Lề sỏi và đất" || surface.name == "Lề đất đèo Rừng Thông");

        private void SnapHubsToRestPose()
        {
            for (int i = 0; i < hubs.Length; i++)
            {
                if (hubs[i] == null) continue;
                hubs[i].localPosition = defaultHubLocalPositions[i];
                hubs[i].localRotation = Quaternion.identity;
            }
        }

        private bool IsSpawnOccupied(Vector3 point, Vector3 heading)
        {
            Vector3 fwd = new Vector3(heading.x, 0f, heading.z);
            fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
            Vector3 modelSize = VehicleModel.Size;
            Vector3 halfExtents = new Vector3(Mathf.Max(1.45f, modelSize.x * .5f + .18f),
                Mathf.Max(1.0f, modelSize.y * .5f), Mathf.Max(3.6f, modelSize.z * .5f + .30f));
            Collider[] hits = Physics.OverlapBox(point + Vector3.up * halfExtents.y, halfExtents,
                Quaternion.LookRotation(fwd, Vector3.up), ~0, QueryTriggerInteraction.Ignore);
            foreach (var hit in hits)
            {
                if (hit.transform.IsChildOf(transform) || hit is TerrainCollider || IsRecoveryRoad(hit)) continue;
                if (hit.attachedRigidbody != null || hit.bounds.max.y > point.y + .48f)
                    return true;
            }
            return false;
        }

        private RaycastHit FindGroundHit(Vector3 from)
        {
            RaycastHit best = default;
            foreach (var hit in Physics.RaycastAll(from, Vector3.down, 1050f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (!hit.rigidbody && !hit.transform.IsChildOf(transform) && (best.collider == null || hit.distance < best.distance))
                {
                    best = hit;
                }
            }
            return best;
        }

        private RaycastHit FindGroundHitNear(Vector3 nearPoint, bool preferRoadHeight)
        {
            // Check local band first (handles bridges/ramps), then full island height fallback
            Vector3 localOrigin = nearPoint + Vector3.up * 14f;
            RaycastHit best = default;
            float bestScore = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(localOrigin, Vector3.down, 45f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.rigidbody || hit.transform.IsChildOf(transform)) continue;
                // A course can pass under a start gantry or another structure at the same GPS coordinates.
                float score = preferRoadHeight ? Mathf.Abs(hit.point.y - nearPoint.y) : hit.distance;
                if (score < bestScore)
                {
                    best = hit;
                    bestScore = score;
                }
            }
            if (best.collider != null) return best;
            return FindGroundHit(new Vector3(nearPoint.x, 900f, nearPoint.z));
        }

        private void Update()
        {
            // Photo Mode owns the frozen frame: do not zero pedals or advance
            // unscaled turn-signal animation while composing a shot.
            if (AuroraPhotoMode.IsAnyActive) return;
            // Keep auto-headlights responsive to live weather/time transitions even in Lobby or Settings
            AuroraGameSettings settings = AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance : null;
            bool autoSetting = settings == null || settings.AutoHeadlights;
            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            bool autoDark = env != null && env.ShouldAutoHeadlights;
            bool autoToggledOn = autoSetting && !lastAutoHeadlightsSetting;
            lastAutoHeadlightsSetting = autoSetting;
            if (autoDark != lastAutoHeadlights || autoToggledOn)
            {
                lastAutoHeadlights = autoDark;
                if (autoSetting)
                {
                    // Resume auto-headlights on natural day/night transitions or when re-enabled in settings.
                    manualLightOverride = false;
                }
                if (autoSetting && !manualLightOverride)
                {
                    headlightMode = (autoDark || garagePreferredLights) ? HeadlightMode.LowBeam : HeadlightMode.Off;
                }
            }

            // A failed spawn remains observable and retries at a fixed unscaled interval. This also
            // covers one-shot manual resets when the car is not falling and no further input arrives.
            if (RecoveryBlocked && pendingSpawnRetry && Time.unscaledTime >= nextRecoveryAttemptTime)
                SpawnAt(pendingSpawnZone, pendingSpawnParkForShowcase);

            if (AuroraSettingsOverlay.IsOpen || Time.timeScale == 0f || IsShowcaseParked || raceStartHold || RecoveryBlocked)
            {
                pedal = 0f;
                steering = 0f;
                brake = raceStartHold || RecoveryBlocked;
                nitroRequested = false;
                UpdateTurnSignalBlink(Time.unscaledDeltaTime, allowAutoCancel: false);
                return;
            }

            bool Key(KeyCode a, KeyCode b) => Input.GetKey(a) || Input.GetKey(b);
            pedal = (Key(KeyCode.W, KeyCode.UpArrow) ? 1f : 0f) - (Key(KeyCode.S, KeyCode.DownArrow) ? 1f : 0f);
            steering = (Key(KeyCode.D, KeyCode.RightArrow) ? 1f : 0f) - (Key(KeyCode.A, KeyCode.LeftArrow) ? 1f : 0f);
            brake = Input.GetKey(KeyCode.Space);
            nitroRequested = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            if (Input.GetKeyDown(KeyCode.Q))
            {
                SetTurnSignal(TurnSignal == TurnSignalMode.Left ? TurnSignalMode.Off : TurnSignalMode.Left);
            }
            else if (Input.GetKeyDown(KeyCode.E))
            {
                SetTurnSignal(TurnSignal == TurnSignalMode.Right ? TurnSignalMode.Off : TurnSignalMode.Right);
            }
            else if (Input.GetKeyDown(KeyCode.Z))
            {
                SetTurnSignal(TurnSignal == TurnSignalMode.Hazard ? TurnSignalMode.Off : TurnSignalMode.Hazard);
            }

            if (Input.GetKeyDown(KeyCode.R)) RequestRecovery(automatic: false);
            if (Input.GetKeyDown(KeyCode.L))
            {
                CycleHeadlights();
            }
            if (Input.GetKeyDown(KeyCode.H))
            {
                AuroraAudioSystem.Current?.PlayHorn(transform.position);
                AuroraStreetTraffic.Current?.NotifyPlayerHorn(transform.position, transform.forward);
            }

            UpdateTurnSignalBlink(Time.deltaTime, allowAutoCancel: true);
        }

        private void UpdateTurnSignalBlink(float dt, bool allowAutoCancel)
        {
            if (TurnSignal == TurnSignalMode.Off)
            {
                TurnSignalBlinkOn = false;
                turnSignalBlinkTimer = 0f;
                turnCancelArmed = false;
                turnStraightenTimer = 0f;
                return;
            }

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            turnSignalBlinkTimer += safeDt;
            float phase = Mathf.Repeat(turnSignalBlinkTimer * TurnSignalFlashHz, 1f);
            TurnSignalBlinkOn = phase < 0.5f;

            if (!allowAutoCancel || TurnSignal == TurnSignalMode.Hazard) return;

            float signalDir = TurnSignal == TurnSignalMode.Left ? -1f : 1f;
            float speedMs = body != null && !body.isKinematic ? body.linearVelocity.magnitude : 0f;
            float alignedSteer = rack * signalDir;

            if (!turnCancelArmed)
            {
                if (alignedSteer > TurnCancelArmSteer && speedMs > TurnCancelArmSpeedMs)
                {
                    turnCancelArmed = true;
                    turnStraightenTimer = 0f;
                }
            }
            else
            {
                if (Mathf.Abs(rack) < TurnCancelStraightSteer)
                {
                    turnStraightenTimer += safeDt;
                    if (turnStraightenTimer >= TurnCancelStraightHoldSec)
                    {
                        SetTurnSignal(TurnSignalMode.Off);
                    }
                }
                else if (alignedSteer > 0.20f)
                {
                    turnStraightenTimer = 0f;
                }
            }
        }

        private void FixedUpdate()
        {
            if (IsShowcaseParked || body == null || body.isKinematic || AuroraSettingsOverlay.IsOpen) return;

            if (body.position.y < -0.8f)
            {
                RequestRecovery(automatic: true);
                if (RecoveryBlocked)
                {
                    // This early return bypasses normal wheel/nitro processing, including on
                    // throttled retries. Clear stale commands and enforce the blocked hold here.
                    ResetDynamicTransientState(keepSpeed: false);
                    brake = true;
                    Braking = true;
                    foreach (WheelCollider wheel in wheels)
                        if (wheel != null) wheel.brakeTorque = FullBrakeTorqueNm;
                }
                return;
            }

            EnsureDirtCollider(force: false);

            PeakForwardSlip = 0f;
            PeakSideSlip = 0f;

            AuroraGameSettings settings = AuroraGameSettings.Instance;
            float steerSens = settings != null ? settings.SteerSensitivity : 1.0f;
            bool tcEnabled = settings == null || settings.TractionControl;
            bool absEnabled = settings == null || settings.AbsEnabled;

            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            float wetGrip = env != null ? Mathf.Clamp(env.WetGripMultiplier, 0.55f, 1.0f) : 1.0f;
            IsWetSurface = wetGrip < 0.96f;

            // FixedUpdate can run before the next Update after a recovery or countdown transition.
            bool holdBrake = raceStartHold || RecoveryBlocked;
            float activePedal = holdBrake ? 0f : pedal;
            float activeSteering = holdBrake ? 0f : steering;
            bool activeBrake = holdBrake || brake;

            Vector3 velocity = body.linearVelocity;
            float forward = Vector3.Dot(velocity, transform.forward);
            float lateral = Vector3.Dot(velocity, transform.right);
            float speed = Mathf.Abs(forward);
            Vector3 horizVel = Vector3.ProjectOnPlane(velocity, transform.up);
            float horizSpeed = horizVel.magnitude;
            float dt = Time.fixedDeltaTime;

            // Steering rack & speed-sensitive 4WS geometry
            float sensRateScale = Mathf.Lerp(0.75f, 1.38f, Mathf.InverseLerp(0.5f, 1.6f, steerSens));
            rack = Mathf.MoveTowards(rack, activeSteering, dt * (activeSteering == 0f ? 4.8f : 3.0f) * sensRateScale);

            AuroraPlayerCar model = VehicleModel;
            float dirtGrip = model.DirtGrip;
            bool thrust = IsThrustModel;
            float aeroDeploy = (thrust && aero != null) ? aero.Deployment : (thrust ? 1f : 0f);
            float airbrakeFactor = (thrust && aero != null) ? aero.AirbrakeFactor : 0f;
            float activeDownforceCl = model.OffRoad
                ? model.BaseDownforceCl
                : (thrust ? Mathf.Lerp(0.95f, 1.65f, aeroDeploy) : model.BaseDownforceCl);

            Braking = activeBrake || activePedal * forward < -0.02f;
            Reversing = forward < -0.55f || (activePedal < 0f && !Braking);
            // Evaluate surface grip, wheel slip, suspension travel, and grounded count per wheel
            int dirtWheelCount = 0;
            int groundedCount = 0;
            float maxForwardSlip = 0f;
            float maxSideSlip = 0f;

            for (int i = 0; i < wheels.Length; i++)
            {
                var wheel = wheels[i];
                WheelHit hit = default;
                bool grounded = wheel != null && wheel.enabled && wheel.GetGroundHit(out hit);
                wheelGrounded[i] = grounded;
                wheelHits[i] = hit;
                wheelOnDirt[i] = false;
                wheelCompression[i] = 0f;
                if (wheel == null) continue;

                if (grounded)
                {
                    groundedCount++;
                    float fSlip = Mathf.Abs(hit.forwardSlip);
                    float sSlip = Mathf.Abs(hit.sidewaysSlip);
                    if (fSlip > maxForwardSlip) maxForwardSlip = fSlip;
                    if (sSlip > maxSideSlip) maxSideSlip = sSlip;
                    wheel.GetWorldPose(out Vector3 wheelHubWorld, out _);
                    float extension = -Vector3.Dot(wheelHubWorld - wheel.transform.position, wheel.transform.up);
                    wheelCompression[i] = Mathf.Clamp01(1f - extension / Mathf.Max(0.05f, wheel.suspensionDistance));
                }

                bool onDirt = grounded && IsLooseSurface(hit.collider);
                wheelOnDirt[i] = onDirt;
                if (onDirt) dirtWheelCount++;

                float rearDriftMul = (!tcEnabled && i >= 2) ? 0.84f : 1.0f;
                float targetForwardStiff = (onDirt ? dirtGrip : 1.0f) * wetGrip;
                float targetSidewaysStiff = (onDirt ? dirtGrip : 1.0f) * wetGrip * rearDriftMul;

                if (Mathf.Abs(targetForwardStiff - appliedForwardStiffness[i]) > 0.005f)
                {
                    var longitudinal = wheel.forwardFriction;
                    longitudinal.stiffness = targetForwardStiff;
                    wheel.forwardFriction = longitudinal;
                    appliedForwardStiffness[i] = targetForwardStiff;
                }
                if (Mathf.Abs(targetSidewaysStiff - appliedSidewaysStiffness[i]) > 0.005f)
                {
                    var lat = wheel.sidewaysFriction;
                    lat.stiffness = targetSidewaysStiff;
                    wheel.sidewaysFriction = lat;
                    appliedSidewaysStiffness[i] = targetSidewaysStiff;
                }
            }

            // Stabilizing anti-roll bar per axle (pure internal roll couple: zero net vertical force,
            // roll-rate damped, deadbanded at rest, and capped well below single-wheel static load).
            float antiRoll = model.AntiRollStiffness;
            if (antiRoll > 0f && groundedCount >= 2)
            {
                float maxBarForce = body.mass * 9.81f * 0.075f; // <= 30% of single-wheel static weight
                float rollRate = Vector3.Dot(body.angularVelocity, transform.forward); // +Z = left side dropping
                float relRollVel = rollRate * (model.Track * 2f);
                float antiRollDamper = antiRoll * 0.08f;

                for (int axleIdx = 0; axleIdx < 2; axleIdx++)
                {
                    int leftIdx = axleIdx * 2;
                    int rightIdx = leftIdx + 1;
                    if (!wheelGrounded[leftIdx] || !wheelGrounded[rightIdx]) continue;
                    WheelCollider wl = wheels[leftIdx];
                    WheelCollider wr = wheels[rightIdx];
                    if (wl == null || wr == null) continue;

                    float diffMeters = (wheelCompression[leftIdx] - wheelCompression[rightIdx]) * wl.suspensionDistance;
                    if (Mathf.Abs(diffMeters) <= 0.0025f && Mathf.Abs(rollRate) <= 0.01f) continue;

                    // Positive diffMeters means left wheel is more compressed (left side lower):
                    // push left UP (+transform.up) and pull right DOWN (-transform.up) to level the chassis.
                    float effectiveDiff = Mathf.Sign(diffMeters) * Mathf.Max(0f, Mathf.Abs(diffMeters) - 0.0025f);
                    float barForce = Mathf.Clamp(effectiveDiff * antiRoll + relRollVel * antiRollDamper, -maxBarForce, maxBarForce);
                    body.AddForceAtPosition(transform.up * barForce, wl.transform.position, ForceMode.Force);
                    body.AddForceAtPosition(-transform.up * barForce, wr.transform.position, ForceMode.Force);
                }
            }

            OnDirtSurface = dirtWheelCount > 0;
            PeakForwardSlip = maxForwardSlip;
            PeakSideSlip = maxSideSlip;
            GroundedWheelCount = groundedCount;
            vehicleAudio?.UpdateGroundContact(groundedCount, velocity, dt);
            AuroraAudioSystem.Current?.UpdateRoadAndTireAudio(
                horizSpeed,
                Mathf.Max(maxForwardSlip, maxSideSlip),
                OnDirtSurface,
                IsWetSurface,
                groundedCount > 0,
                Braking,
                !IsShowcaseParked && !holdBrake);
            float groundedRatio = groundedCount * 0.25f;
            float surfaceGrip = wetGrip * (OnDirtSurface ? dirtGrip : 1.0f);

            float effectiveFriction = (model.OffRoad ? 1.20f : 1.40f) * wetGrip *
                (OnDirtSurface ? Mathf.Min(1f, dirtGrip + .04f) : 1.0f);
            float maxAngle = Mathf.Lerp(32f, 40f, Mathf.InverseLerp(0.5f, 1.6f, steerSens));
            var angles = RoadsterTireDynamics.Steering(rack, speed * 3.6f, steerSens, effectiveFriction, maxAngle,
                lateralLimitG: model.LateralLimitG, downforceCl: activeDownforceCl,
                wheelbase: model.FrontAxle - model.RearAxle, track: model.Track * 2f, massKg: model.Mass,
                rearSteerScale: model.RearSteerScale);
            if (wheels[0] != null) wheels[0].steerAngle = angles.FrontLeft;
            if (wheels[1] != null) wheels[1].steerAngle = angles.FrontRight;
            if (wheels[2] != null) wheels[2].steerAngle = angles.RearLeft;
            if (wheels[3] != null) wheels[3].steerAngle = angles.RearRight;

            // Update Shift Nitro boost resource state
            UpdateNitroState(dt, !holdBrake && nitroRequested, activePedal, forward, speed);

            // Natural, slipstream & Nitro-boosted speed caps + fast electric AWD torque curve
            float slipstreamBonus = Mathf.Clamp(ExternalSlipstreamBonus, 0f, 0.10f);
            float naturalTopSpeed = NaturalTopSpeed;
            float effectiveTopSpeed = (NitroActive ? naturalTopSpeed * NitroTopSpeedMultiplier : naturalTopSpeed) * (1f + slipstreamBonus);
            float limit = activePedal < 0f ? ReverseTopSpeedMs : effectiveTopSpeed;

            float peakTorque = model.Torque;
            float drivePedal = NitroActive ? Mathf.Max(activePedal, 1f) : activePedal;
            float torque = 0f;
            if (!Braking && Mathf.Abs(drivePedal) > 0.001f)
            {
                float capFade = Mathf.Clamp01((limit - speed) / 6f);
                float speedFalloff = 1f / (1f + speed * SpeedTorqueFalloff);
                torque = drivePedal * peakTorque * capFade * speedFalloff * (1f + slipstreamBonus * 1.4f);
                if (NitroActive && drivePedal > 0f)
                {
                    torque *= 1.32f;
                }
            }

            // ESP stabilizes grounded yaw; traction control below meters each driven
            // wheel independently rather than cutting all four for one spinning tire.
            bool espActive = false;
            if (tcEnabled)
            {
                body.angularDamping = NitroActive ? 1.05f : 0.88f;
                if (groundedCount >= 2 && speed > 6.5f && (Mathf.Abs(lateral) > 1.35f || maxSideSlip > 0.45f))
                {
                    float yawRate = body.angularVelocity.y;
                    float speedFactor = Mathf.Clamp01((speed - 6.5f) / 38f);
                    body.AddTorque(Vector3.up * (-yawRate * body.mass * (0.30f + 0.38f * speedFactor)), ForceMode.Force);
                    body.AddForce(-transform.right * (lateral * body.mass * 0.52f * wetGrip * speedFactor), ForceMode.Force);
                    espActive = true;
                }
            }
            else
            {
                body.angularDamping = NitroActive ? 0.62f : 0.44f;
            }
            float strongestTractionCut = 0f;
            float boostTractionScale = 0f;

            float massScale = model.Mass / 1680f;
            float frontDriveSplit = tcEnabled ? .90f : .74f;
            float rearDriveSplit = tcEnabled ? 1.10f : 1.26f;
            float strongestRelease = 0f;

            for (int i = 0; i < wheels.Length; i++)
            {
                WheelCollider wheel = wheels[i];
                if (wheel == null) continue;
                float requestedTorque = (i < 2 ? frontDriveSplit : rearDriveSplit) * torque;
                float driveTorque = ApplyTractionControl(wheel, i, requestedTorque, tcEnabled && !Braking, dt);
                wheel.motorTorque = driveTorque;
                float delivered = Mathf.Abs(requestedTorque) > 1f ? Mathf.Clamp01(Mathf.Abs(driveTorque / requestedTorque)) : 1f;
                if (Mathf.Abs(requestedTorque) > 1f) strongestTractionCut = Mathf.Max(strongestTractionCut, 1f - delivered);
                if (wheelGrounded[i]) boostTractionScale += delivered * .25f;

                float wheelBrakeScale = massScale * (wheel.radius / 0.34f);
                float baseBrakeTorque;
                if (Braking)
                {
                    // Digital S and Space both request full service braking. ABS distributes
                    // torque by each wheel's actual load, including frontward weight transfer.
                    baseBrakeTorque = (activeBrake ? FullBrakeTorqueNm : FootBrakeTorqueNm) * wheelBrakeScale;
                }
                else
                {
                    baseBrakeTorque = (Mathf.Abs(drivePedal) <= .01f && speed < .65f) ? 1800f * wheelBrakeScale : 0f;
                }

                float demand = baseBrakeTorque;
                float release = 0f;
                if (Braking && absEnabled && wheelGrounded[i])
                {
                    WheelHit hit = wheelHits[i];
                    float patchSpeed = Vector3.Dot(body.GetPointVelocity(hit.point), hit.forwardDir);
                    if (Mathf.Abs(patchSpeed) > AbsMinSpeedMs)
                    {
                        demand = ApplyAbs(wheel, hit, i, patchSpeed, baseBrakeTorque, dt, out release);
                    }
                    else
                    {
                        absPressure[i] = 1f;
                    }
                }
                else
                {
                    absPressure[i] = 1f;
                }
                wheel.brakeTorque = demand;
                strongestRelease = Mathf.Max(strongestRelease, release);
            }

            TractionTorqueReduction = tcEnabled && !Braking ? strongestTractionCut : 0f;
            if (tcEnabled && !Braking && (strongestTractionCut > .06f || espActive)) tractionHoldTimer = .18f;
            else tractionHoldTimer = tcEnabled && !Braking ? Mathf.Max(0f, tractionHoldTimer - dt) : 0f;
            TractionIntervention = tractionHoldTimer > 0f;

            if (strongestRelease > .06f)
                absHoldTimer = AbsHudHoldSeconds;
            else
                absHoldTimer = Braking && absEnabled && speed > AbsMinSpeedMs ? Mathf.Max(0f, absHoldTimer - dt) : 0f;
            AbsActive = absHoldTimer > 0f;
            AbsPulse = AbsActive ? Mathf.Max(strongestRelease, Mathf.MoveTowards(AbsPulse, 0f, dt * 5f)) : 0f;

            // The electric brake blend supplies a bounded share of target deceleration while
            // wheel torque provides the rest; grounded ratio, yaw and wet/dirt grip still apply.
            if (Braking && horizSpeed > .35f && groundedCount > 0)
            {
                float dryG = model.DryBrakeMaxG;
                float gripBrakeG = OnDirtSurface
                    ? model.DirtBrakeMaxG * wetGrip
                    : dryG * wetGrip;
                float cornerLimit = Mathf.Lerp(1f, .72f, Mathf.InverseLerp(.14f, .56f, maxSideSlip));
                float aeroBrakeG = (thrust ? (0.08f + 0.14f * airbrakeFactor) : 0.08f) * Mathf.Clamp01((horizSpeed - 18f) / 62f) * surfaceGrip;
                float targetBrakeDecel = (gripBrakeG * cornerLimit + aeroBrakeG) * 9.81f;
                float maxCoMAssist = absEnabled ? targetBrakeDecel * 0.36f : 0f;

                if (!wasBrakingLastStep)
                {
                    brakeAssistDecel = maxCoMAssist * 0.45f;
                }
                else
                {
                    float actualDecel = (prevHorizontalSpeed - horizSpeed) / dt;
                    brakeAssistDecel = Mathf.Clamp(brakeAssistDecel + (targetBrakeDecel - actualDecel) * .18f,
                        0f, maxCoMAssist);
                }

                float lowSpeedFade = Mathf.InverseLerp(.35f, 1.45f, horizSpeed);
                body.AddForce(-horizVel.normalized * (body.mass * brakeAssistDecel * groundedRatio * lowSpeedFade),
                    ForceMode.Force);
                wasBrakingLastStep = true;
            }
            else
            {
                wasBrakingLastStep = false;
                brakeAssistDecel = 0f;
            }

            // Nitro forward boost force + rear downforce anchored to the active model's rear axle
            if (NitroActive && groundedCount > 0)
            {
                float capMargin = Mathf.Clamp01((effectiveTopSpeed - speed) / 8f);
                float boostAccel = Mathf.Lerp(7.4f, 5.0f, Mathf.Clamp01(speed / effectiveTopSpeed));
                float nitroGripScale = Mathf.Lerp(0.76f, 1.0f, surfaceGrip);
                float groundScale = Mathf.Lerp(0.45f, 1.0f, groundedRatio);
                float controlledBoost = tcEnabled ? boostTractionScale : 1f;
                body.AddForce(transform.forward * (body.mass * boostAccel * capMargin * nitroGripScale * groundScale * controlledBoost), ForceMode.Force);

                float rearDownforce = body.mass * 2.2f * Mathf.Clamp01(speed / 55f) * groundedRatio;
                Vector3 rearAxleWorld = transform.TransformPoint(new Vector3(0f, 0.35f + model.RideLift * 0.6f, model.RearAxle - 0.17f));
                body.AddForceAtPosition(-transform.up * rearDownforce, rearAxleWorld, ForceMode.Force);
            }

            // Realistic aerodynamic drag (including Thrust airbrake drag) & speed-squared downforce
            float aeroDragCoeff = model.Drag * (1f + airbrakeFactor * 0.65f);
            body.AddForce(-velocity * (velocity.magnitude * aeroDragCoeff), ForceMode.Force);

            if (groundedCount > 0 && speed > 15f)
            {
                float downforce = Mathf.Min(13500f, 0.5f * 1.225f * activeDownforceCl * 2.05f * speed * speed) * groundedRatio;
                body.AddForce(-transform.up * downforce, ForceMode.Force);
            }

            // Smooth overspeed coast-down back toward natural top speed after Nitro ends
            if (!NitroActive && !Braking && forward > naturalTopSpeed + 0.5f && groundedCount > 0)
            {
                float excess = forward - naturalTopSpeed;
                body.AddForce(-transform.forward * (excess * body.mass * 0.22f * groundedRatio), ForceMode.Force);
            }

            prevHorizontalSpeed = horizSpeed;
        }

        private float ApplyTractionControl(WheelCollider wheel, int index, float requestedTorque, bool enabled, float dt)
        {
            if (!enabled || Mathf.Abs(requestedTorque) < 1f)
            {
                tractionTorqueScale[index] = 1f;
                return requestedTorque;
            }
            if (!wheelGrounded[index])
            {
                // Avoid free-revving an unloaded wheel; normal torque returns progressively on landing.
                tractionTorqueScale[index] = .10f;
                return requestedTorque * .10f;
            }

            WheelHit hit = wheelHits[index];
            float direction = Mathf.Sign(requestedTorque);
            float patchSpeed = Vector3.Dot(body.GetPointVelocity(hit.point), hit.forwardDir) * direction;
            float tireSpeed = wheel.rpm * wheel.radius * (Mathf.PI / 30f) * direction;
            float spinSpeed = Mathf.Max(0f, tireSpeed - patchSpeed);
            float slip = spinSpeed / Mathf.Max(4f, Mathf.Abs(patchSpeed));
            AuroraPlayerCar model = VehicleModel;
            float surface = wheelOnDirt[index] ? model.DirtGrip : 1f;
            float wet = Mathf.Clamp(appliedForwardStiffness[index] / surface, .55f, 1f);
            float targetSlip = model.TractionSlipTarget * (wheelOnDirt[index] ? 1.25f : 1f) * Mathf.Lerp(.78f, 1f, wet);
            float excess = Mathf.InverseLerp(targetSlip, targetSlip + .55f, slip);
            float targetScale = Mathf.Lerp(1f, .10f, excess);
            tractionTorqueScale[index] = Mathf.MoveTowards(tractionTorqueScale[index], targetScale,
                dt * (targetScale < tractionTorqueScale[index] ? 18f : 3f));

            float nominalLoad = body.mass * Physics.gravity.magnitude * .25f;
            float load = Mathf.Clamp(hit.force, .10f * nominalLoad, 2.15f * nominalLoad);
            float cornerBudget = Mathf.Lerp(1f, .65f, Mathf.InverseLerp(.16f, .65f, Mathf.Abs(hit.sidewaysSlip)));
            float gripTorque = load * model.TireForwardPeak * appliedForwardStiffness[index] *
                wheel.radius * cornerBudget * .96f;
            return direction * Mathf.Min(Mathf.Abs(requestedTorque), gripTorque) * tractionTorqueScale[index];
        }

        private float ApplyAbs(WheelCollider wheel, WheelHit hit, int index, float patchSpeed, float request, float dt,
            out float release)
        {
            float tireSpeed = wheel.rpm * wheel.radius * (Mathf.PI / 30f);
            float slipRatio = Mathf.Clamp01(1f - tireSpeed * Mathf.Sign(patchSpeed) / Mathf.Abs(patchSpeed));
            WheelFrictionCurve friction = wheel.forwardFriction;
            // Use current wheel-speed loss plus the last native tire-slip sample.
            // Scale the lock detector by this tire's curve instead of one fixed threshold.
            float slip = Mathf.Max(Mathf.Abs(hit.forwardSlip), slipRatio * friction.asymptoteSlip);
            float grip = appliedForwardStiffness[index];
            // Keep pressure near the tire's peak, then unload smoothly through the
            // peak-to-asymptote region. The old unitless .12 threshold released too early.
            float targetSlip = friction.extremumSlip * 1.20f;
            float releaseBand = Mathf.Max(.12f, friction.asymptoteSlip - targetSlip);
            float pressureTarget = 1f - Mathf.InverseLerp(targetSlip, targetSlip + releaseBand, slip);
            // Dump pressure near the tire-curve asymptote; rebuild it quickly as wheel speed recovers.
            absPressure[index] = slip >= targetSlip + releaseBand ? 0f : Mathf.MoveTowards(
                absPressure[index], pressureTarget, (pressureTarget < absPressure[index] ? 45f : 40f) * dt);
            release = 1f - absPressure[index];

            float nominalLoad = body.mass * Physics.gravity.magnitude * .25f;
            float load = Mathf.Clamp(hit.force, .12f * nominalLoad, 2.15f * nominalLoad);
            float cornerLimit = Mathf.Lerp(1f, .64f, Mathf.InverseLerp(.12f, .55f, Mathf.Abs(hit.sidewaysSlip)));
            AuroraPlayerCar model = VehicleModel;
            float wetGrip = appliedForwardStiffness[index] / (wheelOnDirt[index] ? model.DirtGrip : 1f);
            float brakeMu = (wheelOnDirt[index] ? model.DirtBrakeMaxG : model.DryBrakeMaxG) * wetGrip;
            float tireMu = wheel.forwardFriction.extremumValue * grip;
            float tractionTorque = Mathf.Min(brakeMu, tireMu * .96f) * load * cornerLimit * wheel.radius;
            return Mathf.Min(request, tractionTorque) * absPressure[index];
        }

        private void UpdateNitroState(float dt, bool requested, float activePedal, float forward, float speed)
        {
            bool eligibleToRun = requested &&
                                 !Reversing && !Braking && forward > -0.5f &&
                                 (activePedal > 0.05f || speed > 4f);

            bool canRun = eligibleToRun && (NitroActive ? NitroLevel > 0.001f : NitroLevel >= NitroMinIgniteLevel);

            if (canRun)
            {
                NitroActive = true;
                NitroRecharging = false;
                nitroCooldownTimer = NitroRechargeCooldown;
                NitroLevel = Mathf.Max(0f, NitroLevel - NitroDrainPerSecond * dt);
                if (NitroLevel <= 0.001f)
                {
                    NitroLevel = 0f;
                    NitroActive = false;
                }
                return;
            }

            NitroActive = false;

            if (nitroCooldownTimer > 0f)
            {
                nitroCooldownTimer = Mathf.Max(0f, nitroCooldownTimer - dt);
                NitroRecharging = false;
                return;
            }

            if (NitroLevel < 1f)
            {
                float rate = NitroBaseRechargeRate;
                if (speed > 5f)
                {
                    rate += Mathf.Clamp01((speed - 5f) / 55f) * 0.045f;
                }
                if (Braking && speed > 4f)
                {
                    rate += 0.055f;
                }
                else if (activePedal <= 0.05f && speed > 4f)
                {
                    rate += 0.035f;
                }
                rate = Mathf.Clamp(rate, NitroBaseRechargeRate, NitroMaxRechargeRate);
                NitroLevel = Mathf.Min(1f, NitroLevel + rate * dt);
                NitroRecharging = NitroLevel < 0.999f;
            }
            else
            {
                NitroRecharging = false;
            }
        }

        private void LateUpdate()
        {
            // Preserve the exact driver/cabin/light/VFX pose during Photo Mode.
            // Physics remains paused by timeScale; do not synthesize a parking pose.
            if (AuroraPhotoMode.IsAnyActive) return;
            if (AuroraSettingsOverlay.IsOpen) return;
            EnsureCabinAndDriver();

            if (IsShowcaseParked)
            {
                SnapHubsToRestPose();
                if (finish != null)
                {
                    finish.UpdateDynamicLightStates(HeadlightsOn, false, false, 1f, HighBeamOn);
                    finish.UpdateTurnSignals(LeftSignalLit, RightSignalLit);
                }
                if (cabinDetail != null)
                {
                    cabinDetail.UpdateLiveTelemetry(0f, "P", 0f, 0f, false, NitroLevel, HeadlightsOn, LeftSignalLit, RightSignalLit, HighBeamOn);
                }
                if (driverAvatar != null)
                {
                    driverAvatar.UpdatePose(0f, 0f, 0f, false, "P");
                }
                if (aero != null) aero.TickMechanism(Time.unscaledDeltaTime, 0f, false, false);
                UpdateRuntimeVfx(Time.unscaledDeltaTime);
                return;
            }

            AuroraPlayerCar model = VehicleModel;
            for (int i = 0; i < wheels.Length; i++)
            {
                var wheel = wheels[i];
                if (wheel == null || hubs[i] == null) continue;
                if (wheel.enabled)
                {
                    wheel.GetWorldPose(out var position, out _);
                    Vector3 localHub = transform.InverseTransformPoint(position);
                    float restY = defaultHubLocalPositions[i].y;
                    float suspLimit = model.Suspension * 0.65f;
                    localHub.x = defaultHubLocalPositions[i].x;
                    localHub.y = Mathf.Clamp(localHub.y, restY - suspLimit, restY + suspLimit);

                    hubs[i].localPosition = localHub;
                    hubs[i].localRotation = Quaternion.Euler(0f, wheel.steerAngle, 0f);
                    // Keep decorative wishbone/coilover suspension aligned with the chassis rather than spinning with steering.
                    if (suspensionVisuals[i] != null)
                        suspensionVisuals[i].localRotation = Quaternion.Euler(0f, -wheel.steerAngle, 0f);
                    spin[i] = Mathf.Repeat(spin[i] + wheel.rpm * 6f * Time.deltaTime, 360f);
                    if (rims[i] != null) rims[i].localRotation = Quaternion.Euler(spin[i], 0f, 0f);
                }
                else
                {
                    hubs[i].localPosition = defaultHubLocalPositions[i];
                    hubs[i].localRotation = Quaternion.identity;
                    if (suspensionVisuals[i] != null) suspensionVisuals[i].localRotation = Quaternion.identity;
                }
            }

            float brakeIntensity = AbsActive ? Mathf.Lerp(0.78f, 1.0f, AbsPulse) : 1.0f;
            bool leftLit = LeftSignalLit;
            bool rightLit = RightSignalLit;
            string gear = Reversing ? "R" : "D";
            float throttle = Braking ? 0f : NitroActive ? 1f : Mathf.Abs(pedal);

            if (finish != null)
            {
                finish.UpdateDynamicLightStates(HeadlightsOn, Braking, Reversing, brakeIntensity, HighBeamOn);
                finish.UpdateTurnSignals(leftLit, rightLit);
            }
            if (cabinDetail != null)
            {
                cabinDetail.UpdateLiveTelemetry(
                    SpeedKmh,
                    gear,
                    rack,
                    throttle,
                    Braking,
                    NitroLevel,
                    HeadlightsOn,
                    leftLit,
                    rightLit,
                    HighBeamOn);
            }
            if (driverAvatar != null)
            {
                driverAvatar.UpdatePose(rack, SpeedKmh, throttle, Braking, gear);
            }
            if (aero != null) aero.TickMechanism(Time.deltaTime, SpeedKmh, Braking, false);
            UpdateRuntimeVfx(Time.deltaTime);
        }

        // =========================================================================
        // Runtime Procedural VFX: Nitro Exhaust Thrusters & Dirt Tire Dust
        // All assets marked HideFlags.DontSave and cleaned up on OnDestroy().
        // MeshRenderer names include "Underbody" so RoadsterColorCustomizer ignores them.
        // =========================================================================

        private void BuildRuntimeVfx()
        {
            if (vfxRoot != null) return;

            vfxRoot = new GameObject("Roadster_Underbody_VfxRoot");
            vfxRoot.hideFlags = HideFlags.DontSave;
            vfxRoot.transform.SetParent(transform, false);
            vfxRoot.transform.localPosition = Vector3.zero;
            vfxRoot.transform.localRotation = Quaternion.identity;

            softGlowTexture = BuildSoftRadialTexture(64);
            nitroConeMesh = BuildThrusterPlumeMesh(16);

            Shader flameShader = Shader.Find("Legacy Shaders/Particles/Additive")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("UI/Default");

            Shader dustShader = Shader.Find("Sprites/Default")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("UI/Default");

            nitroOuterMat = CreateVfxMaterial(flameShader, "Mat_Underbody_NitroOuter", new Color(0.08f, 0.72f, 1.0f, 0.88f), additive: true);
            nitroInnerMat = CreateVfxMaterial(flameShader, "Mat_Underbody_NitroInner", new Color(0.84f, 0.98f, 1.0f, 0.96f), additive: true);
            nitroParticleMat = CreateVfxMaterial(flameShader, "Mat_Underbody_NitroTrail", new Color(0.28f, 0.90f, 1.0f, 0.92f), additive: true);
            dirtDustMat = CreateVfxMaterial(dustShader, "Mat_Underbody_DirtDust", new Color(0.68f, 0.54f, 0.39f, 0.42f), additive: false);
            wetSprayMat = CreateVfxMaterial(dustShader, "Mat_Underbody_WetSpray", new Color(0.82f, 0.89f, 0.96f, 0.30f), additive: false);
            tireSmokeMat = CreateVfxMaterial(dustShader, "Mat_Underbody_TireSmoke", new Color(0.82f, 0.83f, 0.86f, 0.34f), additive: false);
            skidMarkMat = CreateVfxMaterial(dustShader, "Mat_Underbody_SkidMark", new Color(0.06f, 0.06f, 0.07f, 0.58f), additive: false);
            if (skidMarkMat != null)
            {
                if (skidMarkMat.HasProperty("_MainTex")) skidMarkMat.mainTexture = Texture2D.whiteTexture;
                skidMarkMat.renderQueue = 2990;
            }

            // Twin electric-blue/cyan thruster cones tucked cleanly into rear diffuser ports
            nitroOuterCones = new Transform[2];
            nitroInnerCones = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                string sideTag = i == 0 ? "L" : "R";
                nitroOuterCones[i] = CreateThrusterCone("Nitro_Underbody_PlumeOuter_" + sideTag, Vector3.zero, nitroOuterMat);
                nitroInnerCones[i] = CreateThrusterCone("Nitro_Underbody_PlumeInner_" + sideTag, Vector3.zero, nitroInnerMat);
            }

            // Rearward non-shadowed electric-cyan spotlight for nitro glow (no shadow-map cost)
            var lightObj = new GameObject("Nitro_Underbody_GlowLight");
            lightObj.hideFlags = HideFlags.DontSave;
            lightObj.transform.SetParent(vfxRoot.transform, false);
            lightObj.transform.localRotation = Quaternion.Euler(12f, 180f, 0f);
            nitroRearLight = lightObj.AddComponent<Light>();
            nitroRearLight.type = LightType.Spot;
            nitroRearLight.color = new Color(0.18f, 0.84f, 1.0f);
            nitroRearLight.range = 6.2f;
            nitroRearLight.spotAngle = 98f;
            nitroRearLight.innerSpotAngle = 44f;
            nitroRearLight.intensity = 0f;
            nitroRearLight.shadows = LightShadows.None;
            nitroRearLight.renderMode = LightRenderMode.Auto;
            nitroRearLight.enabled = false;

            // Direct native ParticleSystems (zero reflection/GC overhead)
            nitroTrailEmitter = DirectParticleEmitter.Create(
                vfxRoot.transform,
                "Nitro_Underbody_TrailParticles",
                new Vector3(0f, 0.28f, -2.28f),
                Quaternion.Euler(0f, 180f, 0f),
                nitroParticleMat,
                maxParticles: 160,
                lifetimeMin: 0.14f,
                lifetimeMax: 0.30f,
                speedMin: 7.5f,
                speedMax: 15.5f,
                sizeMin: 0.08f,
                sizeMax: 0.22f,
                gravity: -0.05f,
                startColor: new Color(0.32f, 0.90f, 1.0f, 0.90f),
                boxScale: new Vector3(0.76f, 0.10f, 0.10f),
                stretched: true);

            // 4-wheel Dirt Tire Dust, Wet-Road Water Spray, Tire Smoke & Pooled Skidmark Trails
            dirtDustEmitters = new DirectParticleEmitter[4];
            wetSprayEmitters = new DirectParticleEmitter[4];
            tireSmokeEmitters = new DirectParticleEmitter[4];
            skidTrails = new TrailRenderer[4];
            for (int i = 0; i < 4; i++)
            {
                string tag = i == 0 ? "FL" : i == 1 ? "FR" : i == 2 ? "RL" : "RR";
                dirtDustEmitters[i] = DirectParticleEmitter.Create(
                    vfxRoot.transform,
                    "Dirt_Underbody_DustParticles_" + tag,
                    Vector3.zero,
                    Quaternion.Euler(-16f, 180f, 0f),
                    dirtDustMat,
                    maxParticles: 72,
                    lifetimeMin: 0.45f,
                    lifetimeMax: 0.95f,
                    speedMin: 1.4f,
                    speedMax: 3.4f,
                    sizeMin: 0.28f,
                    sizeMax: 0.68f,
                    gravity: -0.05f,
                    startColor: new Color(0.68f, 0.54f, 0.39f, 0.36f),
                    boxScale: new Vector3(0.24f, 0.14f, 0.20f),
                    stretched: false);

                wetSprayEmitters[i] = DirectParticleEmitter.Create(
                    vfxRoot.transform,
                    "Wet_Underbody_SprayParticles_" + tag,
                    Vector3.zero,
                    Quaternion.Euler(-22f, 180f, 0f),
                    wetSprayMat,
                    maxParticles: 64,
                    lifetimeMin: 0.22f,
                    lifetimeMax: 0.48f,
                    speedMin: 2.2f,
                    speedMax: 5.5f,
                    sizeMin: 0.22f,
                    sizeMax: 0.55f,
                    gravity: 0.35f,
                    startColor: new Color(0.84f, 0.90f, 0.97f, 0.28f),
                    boxScale: new Vector3(0.22f, 0.12f, 0.16f),
                    stretched: false);

                tireSmokeEmitters[i] = DirectParticleEmitter.Create(
                    vfxRoot.transform,
                    "Tire_Underbody_SmokeParticles_" + tag,
                    Vector3.zero,
                    Quaternion.Euler(-12f, 180f, 0f),
                    tireSmokeMat,
                    maxParticles: 48,
                    lifetimeMin: 0.38f,
                    lifetimeMax: 0.85f,
                    speedMin: 0.6f,
                    speedMax: 1.8f,
                    sizeMin: 0.26f,
                    sizeMax: 0.78f,
                    gravity: -0.08f,
                    startColor: new Color(0.82f, 0.84f, 0.87f, 0.32f),
                    boxScale: new Vector3(0.20f, 0.10f, 0.16f),
                    stretched: false);

                skidTrails[i] = CreateSkidTrail("Tire_Underbody_SkidTrail_" + tag);
            }

            AlignRuntimeVfxForModel(VehicleModel);
            SetAllVfxOffImmediate(clearTrails: true);
        }

        private TrailRenderer CreateSkidTrail(string objectName)
        {
            var go = new GameObject(objectName) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(vfxRoot.transform, false);
            var tr = go.AddComponent<TrailRenderer>();
            tr.time = 5.5f;
            tr.minVertexDistance = 0.22f;
            tr.startWidth = 0.24f;
            tr.endWidth = 0.22f;
            tr.alignment = LineAlignment.TransformZ;
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.lightProbeUsage = LightProbeUsage.Off;
            tr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            tr.sharedMaterial = skidMarkMat;
            tr.emitting = false;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.06f, 0.06f, 0.07f), 0f), new GradientColorKey(new Color(0.08f, 0.08f, 0.09f), 1f) },
                new[] { new GradientAlphaKey(0.60f, 0f), new GradientAlphaKey(0.45f, 0.72f), new GradientAlphaKey(0f, 1f) });
            tr.colorGradient = grad;
            return tr;
        }

        private void AlignRuntimeVfxForModel(AuroraPlayerCar model)
        {
            if (vfxRoot == null || model == null) return;
            Vector3 nozzle = model.NitroNozzleLocal;
            if (nitroOuterCones != null)
            {
                for (int i = 0; i < 2; i++)
                {
                    float side = i == 0 ? -1f : 1f;
                    Vector3 pos = new Vector3(side * nozzle.x, nozzle.y, nozzle.z);
                    if (nitroOuterCones[i] != null) nitroOuterCones[i].localPosition = pos;
                    if (nitroInnerCones != null && i < nitroInnerCones.Length && nitroInnerCones[i] != null)
                        nitroInnerCones[i].localPosition = pos + new Vector3(0f, 0f, -0.02f);
                }
            }
            if (nitroRearLight != null)
            {
                nitroRearLight.transform.localPosition = new Vector3(0f, nozzle.y + 0.09f, nozzle.z - 0.37f);
            }
            nitroTrailEmitter?.SetLocalPosition(new Vector3(0f, nozzle.y + 0.01f, nozzle.z - 0.10f));

            float skidW = Mathf.Clamp(0.24f * model.WheelWidth, 0.22f, 0.52f);
            for (int i = 0; i < 4; i++)
            {
                Vector3 wp = model.WheelPosition(i);
                float r = i < 2 ? model.FrontRadius : model.RearRadius;
                Vector3 behindWheel = new Vector3(wp.x, Mathf.Max(0.12f, wp.y - r * 0.55f), wp.z - r * 0.95f);
                Vector3 contactBase = new Vector3(wp.x, 0.05f, wp.z);
                dirtDustEmitters?[i]?.SetLocalPosition(behindWheel);
                wetSprayEmitters?[i]?.SetLocalPosition(behindWheel + Vector3.up * 0.04f);
                tireSmokeEmitters?[i]?.SetLocalPosition(contactBase);
                if (skidTrails != null && skidTrails[i] != null)
                {
                    skidTrails[i].emitting = false;
                    skidTrails[i].Clear();
                    skidTrails[i].startWidth = skidW;
                    skidTrails[i].endWidth = skidW * 0.92f;
                    skidTrails[i].transform.localPosition = contactBase;
                }
            }
        }

        private Transform CreateThrusterCone(string objectName, Vector3 localPos, Material mat)
        {
            var go = new GameObject(objectName);
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(vfxRoot.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = nitroConeMesh;

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            go.SetActive(false);
            return go.transform;
        }

        private Material CreateVfxMaterial(Shader shader, string matName, Color tint, bool additive)
        {
            if (shader == null) return null;
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.DontSave
            };
            if (mat.HasProperty("_MainTex")) mat.mainTexture = softGlowTexture;
            if (mat.HasProperty(ColorPropId)) mat.SetColor(ColorPropId, tint);
            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", tint * 0.5f);
            if (mat.HasProperty("_Mode"))
            {
                mat.SetFloat("_Mode", 2f);
                mat.EnableKeyword("_ALPHABLEND_ON");
            }
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
            mat.renderQueue = additive ? 3020 : 3005;
            return mat;
        }

        private void SetAllVfxOffImmediate(bool clearTrails = false)
        {
            nitroVfxIntensity = 0f;
            if (nitroOuterCones != null)
            {
                for (int i = 0; i < nitroOuterCones.Length; i++)
                {
                    if (nitroOuterCones[i] != null) nitroOuterCones[i].gameObject.SetActive(false);
                    if (nitroInnerCones != null && i < nitroInnerCones.Length && nitroInnerCones[i] != null)
                        nitroInnerCones[i].gameObject.SetActive(false);
                }
            }
            if (nitroRearLight != null)
            {
                nitroRearLight.intensity = 0f;
                nitroRearLight.enabled = false;
            }
            nitroTrailEmitter?.SetEmission(0f, false);
            for (int i = 0; i < 4; i++)
            {
                dirtDustEmitters?[i]?.SetEmission(0f, false);
                wetSprayEmitters?[i]?.SetEmission(0f, false);
                tireSmokeEmitters?[i]?.SetEmission(0f, false);
                if (skidTrails != null && i < skidTrails.Length && skidTrails[i] != null)
                {
                    skidTrails[i].emitting = false;
                    if (clearTrails) skidTrails[i].Clear();
                }
            }
        }

        private void UpdateRuntimeVfx(float dt)
        {
            float clampedDt = Mathf.Clamp(dt, 0f, 0.1f);
            bool activeDrive = !IsShowcaseParked && !AuroraSettingsOverlay.IsOpen;
            bool nitroOn = NitroActive && activeDrive;
            float targetNitro = nitroOn ? 1f : 0f;
            nitroVfxIntensity = Mathf.MoveTowards(nitroVfxIntensity, targetNitro, clampedDt * (nitroOn ? 12f : 8f));

            bool showFlame = nitroVfxIntensity > 0.01f;
            float t = Time.time;
            float speedKmh = SpeedKmh;
            float speedFactor = Mathf.Clamp01(speedKmh / 320f);

            if (nitroOuterCones != null)
            {
                for (int i = 0; i < nitroOuterCones.Length; i++)
                {
                    Transform outer = nitroOuterCones[i];
                    Transform inner = nitroInnerCones != null && i < nitroInnerCones.Length ? nitroInnerCones[i] : null;
                    if (outer != null)
                    {
                        if (outer.gameObject.activeSelf != showFlame) outer.gameObject.SetActive(showFlame);
                        if (showFlame)
                        {
                            float flicker = 0.88f + 0.24f * Mathf.Sin(t * 46f + i * 2.1f) * Mathf.Cos(t * 29f + i);
                            float radScale = (0.94f + 0.12f * flicker) * nitroVfxIntensity;
                            float lenScale = (0.85f + 0.48f * speedFactor) * flicker * nitroVfxIntensity;
                            outer.localScale = new Vector3(0.115f * radScale, 0.115f * radScale, 1.18f * lenScale);
                        }
                    }
                    if (inner != null)
                    {
                        if (inner.gameObject.activeSelf != showFlame) inner.gameObject.SetActive(showFlame);
                        if (showFlame)
                        {
                            float coreFlicker = 0.90f + 0.22f * Mathf.Sin(t * 62f + i * 3.4f);
                            float radScale = (0.92f + 0.10f * coreFlicker) * nitroVfxIntensity;
                            float lenScale = (0.78f + 0.35f * speedFactor) * coreFlicker * nitroVfxIntensity;
                            inner.localScale = new Vector3(0.058f * radScale, 0.058f * radScale, 0.72f * lenScale);
                        }
                    }
                }
            }

            if (nitroRearLight != null)
            {
                nitroRearLight.enabled = showFlame;
                if (showFlame)
                {
                    float lightFlicker = 0.90f + 0.18f * Mathf.Sin(t * 53f);
                    nitroRearLight.intensity = 2.35f * nitroVfxIntensity * lightFlicker;
                }
            }

            nitroTrailEmitter?.SetEmission(nitroOn ? Mathf.Lerp(55f, 95f, speedFactor) : 0f, nitroOn);

            AuroraGameSettings settings = AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance : null;
            bool tireFxEnabled = activeDrive && (settings == null || settings.VehicleTireEffects);
            bool offRoad = VehicleModel.OffRoad;

            // Dirty-checked wet/dry tint for dirt dust material
            int wetState = IsWetSurface ? 1 : 0;
            if (dirtDustMat != null && wetState != lastDirtDustWetState)
            {
                lastDirtDustWetState = wetState;
                Color dustColor = IsWetSurface
                    ? new Color(0.45f, 0.36f, 0.27f, 0.34f)
                    : new Color(0.70f, 0.56f, 0.40f, 0.38f);
                dirtDustMat.SetColor(ColorPropId, dustColor);
            }

            for (int i = 0; i < 4; i++)
            {
                bool grounded = tireFxEnabled && wheelGrounded[i];
                bool rear = i >= 2;
                float slip = grounded
                    ? Mathf.Max(Mathf.Abs(wheelHits[i].forwardSlip), Mathf.Abs(wheelHits[i].sidewaysSlip))
                    : 0f;

                // 4-wheel dirt dust on AWD off-roaders, rear 2 on Roadsters
                bool emitDirt = grounded && wheelOnDirt[i] && (offRoad || rear) && speedKmh > 18f;
                float dustRate = emitDirt ? Mathf.Lerp(7f, offRoad ? 28f : 32f, Mathf.Clamp01((speedKmh - 18f) / 130f)) : 0f;
                dirtDustEmitters?[i]?.SetEmission(dustRate, emitDirt);

                // Wet-road tire water spray in rain/storm on paved surfaces
                bool emitSpray = grounded && IsWetSurface && !wheelOnDirt[i] && speedKmh > 25f;
                float sprayRate = emitSpray ? Mathf.Lerp(8f, 34f, Mathf.Clamp01((speedKmh - 25f) / 140f)) : 0f;
                wetSprayEmitters?[i]?.SetEmission(sprayRate, emitSpray);

                // Dry asphalt tire smoke on heavy slip / handbrake drift
                bool emitSmoke = grounded && !wheelOnDirt[i] && !IsWetSurface && speedKmh > 14f && slip > 0.42f;
                float smokeRate = emitSmoke ? Mathf.Lerp(8f, 28f, Mathf.Clamp01((slip - 0.42f) / 0.55f)) : 0f;
                tireSmokeEmitters?[i]?.SetEmission(smokeRate, emitSmoke);

                // Pooled skidmark ribbon placed right on the road contact patch
                if (skidTrails != null && skidTrails[i] != null)
                {
                    bool emitSkid = grounded && speedKmh > 10f && slip > (wheelOnDirt[i] ? 0.34f : 0.38f);
                    if (emitSkid)
                    {
                        WheelHit hit = wheelHits[i];
                        Vector3 normal = hit.normal.sqrMagnitude > 0.01f ? hit.normal.normalized : Vector3.up;
                        skidTrails[i].transform.SetPositionAndRotation(
                            hit.point + normal * 0.025f,
                            Quaternion.LookRotation(normal, transform.forward));
                    }
                    if (skidTrails[i].emitting != emitSkid) skidTrails[i].emitting = emitSkid;
                }
            }
        }

        private void CleanupRuntimeVfx()
        {
            SetAllVfxOffImmediate(clearTrails: true);
            nitroTrailEmitter = null;
            dirtDustEmitters = null;
            wetSprayEmitters = null;
            tireSmokeEmitters = null;
            skidTrails = null;
            nitroOuterCones = null;
            nitroInnerCones = null;
            nitroRearLight = null;

            if (vfxRoot != null)
            {
                SafeDestroy(vfxRoot);
                vfxRoot = null;
            }
            if (nitroConeMesh != null) { SafeDestroy(nitroConeMesh); nitroConeMesh = null; }
            if (softGlowTexture != null) { SafeDestroy(softGlowTexture); softGlowTexture = null; }
            if (nitroOuterMat != null) { SafeDestroy(nitroOuterMat); nitroOuterMat = null; }
            if (nitroInnerMat != null) { SafeDestroy(nitroInnerMat); nitroInnerMat = null; }
            if (nitroParticleMat != null) { SafeDestroy(nitroParticleMat); nitroParticleMat = null; }
            if (dirtDustMat != null) { SafeDestroy(dirtDustMat); dirtDustMat = null; }
            if (wetSprayMat != null) { SafeDestroy(wetSprayMat); wetSprayMat = null; }
            if (tireSmokeMat != null) { SafeDestroy(tireSmokeMat); tireSmokeMat = null; }
            if (skidMarkMat != null) { SafeDestroy(skidMarkMat); skidMarkMat = null; }
        }

        private static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private static Texture2D BuildSoftRadialTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Tex_Underbody_VfxGlow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            Color[] pixels = new Color[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - dist);
                    a = a * a * (3f - 2f * a);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private static Mesh BuildThrusterPlumeMesh(int radialSegments)
        {
            // Open tapered plume extending along -Z from z=0 (nozzle exit) to z=-1 (feathered tip)
            const int lengthRings = 5;
            var verts = new List<Vector3>((radialSegments + 1) * (lengthRings + 1));
            var uvs = new List<Vector2>((radialSegments + 1) * (lengthRings + 1));
            var colors = new List<Color>((radialSegments + 1) * (lengthRings + 1));
            var tris = new List<int>(radialSegments * lengthRings * 6);

            for (int r = 0; r <= lengthRings; r++)
            {
                float t = r / (float)lengthRings;
                // Slight bell-shaped flare right out of diffuser, tapering cleanly to tip
                float radius = Mathf.Lerp(0.95f, 0.06f, Mathf.Pow(t, 0.85f)) + Mathf.Sin(t * Mathf.PI) * 0.14f;
                float z = -t;
                float alpha = Mathf.Pow(1f - t, 1.35f) * Mathf.Clamp01(t * 7f + 0.35f);
                Color ringColor = Color.Lerp(new Color(0.92f, 0.99f, 1f, alpha), new Color(0.08f, 0.62f, 1f, alpha), t);

                for (int s = 0; s <= radialSegments; s++)
                {
                    float u = s / (float)radialSegments;
                    float ang = u * Mathf.PI * 2f;
                    verts.Add(new Vector3(Mathf.Cos(ang) * radius, Mathf.Sin(ang) * radius, z));
                    // Map UV near texture center band so radial glow feathers smoothly without edge seam
                    uvs.Add(new Vector2(0.5f, Mathf.Lerp(0.42f, 0.04f, t)));
                    colors.Add(ringColor);
                }
            }

            int stride = radialSegments + 1;
            for (int r = 0; r < lengthRings; r++)
            {
                for (int s = 0; s < radialSegments; s++)
                {
                    int a = r * stride + s;
                    int b = a + 1;
                    int c = (r + 1) * stride + s;
                    int d = c + 1;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
            }

            var mesh = new Mesh
            {
                name = "Mesh_Underbody_NitroPlume",
                hideFlags = HideFlags.DontSave
            };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Zero-allocation direct wrapper around UnityEngine.ParticleSystem.
        /// Retains the `isEmitting` field expected by AuroraVehiclePlayModeAudit.VfxOff().
        /// </summary>
        private sealed class DirectParticleEmitter
        {
            private ParticleSystem system;
            private ParticleSystem.EmissionModule emission;
            internal bool isEmitting;
            private float lastRate = -1f;

            public static DirectParticleEmitter Create(
                Transform parent,
                string name,
                Vector3 localPos,
                Quaternion localRot,
                Material mat,
                int maxParticles,
                float lifetimeMin,
                float lifetimeMax,
                float speedMin,
                float speedMax,
                float sizeMin,
                float sizeMax,
                float gravity,
                Color startColor,
                Vector3 boxScale,
                bool stretched)
            {
                var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(parent, false);
                go.transform.localPosition = localPos;
                go.transform.localRotation = localRot;

                ParticleSystem ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = maxParticles;
                main.startLifetime = new ParticleSystem.MinMaxCurve(lifetimeMin, lifetimeMax);
                main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
                main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
                main.startColor = new ParticleSystem.MinMaxGradient(startColor);
                main.gravityModifier = new ParticleSystem.MinMaxCurve(gravity);

                var shape = ps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = boxScale;

                var em = ps.emission;
                em.enabled = false;
                em.rateOverTime = new ParticleSystem.MinMaxCurve(0f);

                if (go.TryGetComponent(out ParticleSystemRenderer psRenderer))
                {
                    if (stretched)
                    {
                        psRenderer.renderMode = ParticleSystemRenderMode.Stretch;
                        psRenderer.lengthScale = 3.2f;
                        psRenderer.velocityScale = 0.045f;
                    }
                    psRenderer.sharedMaterial = mat;
                    psRenderer.shadowCastingMode = ShadowCastingMode.Off;
                    psRenderer.receiveShadows = false;
                }

                ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                return new DirectParticleEmitter { system = ps, emission = em, isEmitting = false, lastRate = 0f };
            }

            public void SetLocalPosition(Vector3 localPos)
            {
                if (system != null) system.transform.localPosition = localPos;
            }

            public void SetEmission(float rate, bool active)
            {
                if (system == null) return;
                float clampedRate = active ? rate : 0f;
                if (Mathf.Abs(clampedRate - lastRate) > 0.5f || active != isEmitting)
                {
                    emission.enabled = active;
                    emission.rateOverTime = new ParticleSystem.MinMaxCurve(clampedRate);
                    lastRate = clampedRate;
                }

                if (active && !isEmitting)
                {
                    system.Play(true);
                    isEmitting = true;
                }
                else if (!active && isEmitting)
                {
                    system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    isEmitting = false;
                }
            }
        }
    }
}
