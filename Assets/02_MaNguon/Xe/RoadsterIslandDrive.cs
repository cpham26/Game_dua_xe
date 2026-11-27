using System;
using System.Collections.Generic;
using System.Reflection;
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
        private readonly Vector3[] defaultHubLocalPositions = new Vector3[4];
        private readonly float[] spin = new float[4];
        private readonly float[] appliedForwardStiffness = new float[4];
        private readonly float[] appliedSidewaysStiffness = new float[4];
        private readonly float[] absPressure = { 1f, 1f, 1f, 1f };
        private readonly WheelHit[] wheelHits = new WheelHit[4];
        private readonly bool[] wheelGrounded = new bool[4];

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

        private bool lights;
        private bool garagePreferredLights;
        private bool manualLightOverride;
        private bool lastAutoHeadlights;
        private float turnSignalBlinkTimer;
        private bool turnCancelArmed;
        private float turnStraightenTimer;
        private bool firstPersonInteriorView;

        private float pedal;
        private float steering;
        private float rack;
        private bool brake;
        private bool nitroRequested;

        // ABS & brake-governor runtime state
        private float absHoldTimer;
        private float prevHorizontalSpeed;
        private float brakeAssistDecel;
        private bool wasBrakingLastStep;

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
        private ReflectedParticleEmitter nitroTrailEmitter;
        private ReflectedParticleEmitter[] dirtDustEmitters;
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
        public bool HeadlightsOn => lights;
        public bool IsWetSurface { get; private set; }
        public bool TractionIntervention { get; private set; }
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
            bool changed = lights != on;
            lights = on;
            manualLightOverride = true;
            if (changed) AuroraAudioSystem.Current?.PlayLightSwitch(transform.position);
            if (finish != null)
            {
                finish.UpdateDynamicLightStates(lights, Braking, Reversing);
            }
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

            for (int i = 0; i < wheels.Length; i++)
            {
                hubs[i] = RoadsterWheelVisuals.FindWheel(transform, i);
                rims[i] = hubs[i] != null ? hubs[i].Find("Wheel_SpinRoot") : null;
                defaultHubLocalPositions[i] = model.WheelPosition(i);
                WheelCollider wheel = wheels[i];
                if (wheel == null) continue;
                wheel.transform.localPosition = defaultHubLocalPositions[i] + Vector3.up * model.Suspension * .5f;
                wheel.radius = i < 2 ? model.FrontRadius : model.RearRadius;
                wheel.mass = model.OffRoad ? wheel.radius * 75f : 22f;
                wheel.suspensionDistance = model.Suspension;
                float springScale = model.Mass / 1680f;
                wheel.suspensionSpring = new JointSpring
                {
                    spring = 70000f * springScale * (.20f / model.Suspension),
                    damper = 6300f * springScale,
                    targetPosition = .30f
                };
                wheel.forceAppPointDistance = .15f + model.RideLift * .25f;
            }
            SnapHubsToRestPose();
            ResetGroundContactState();
        }

        private void OnDisable()
        {
            ResetControlAndTelemetryState();
            ClearWheelActuation();
            SetAllVfxOffImmediate();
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
            lights = headlights || autoDark;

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

            if (finish != null) finish.UpdateDynamicLightStates(lights, false, false);
            if (aero != null)
            {
                aero.enabled = !active;
                if (active) aero.SetMode(RoadsterActiveAero.WingMode.Automatic);
            }

            if (!active) SetAllVfxOffImmediate();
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
                SetAllVfxOffImmediate();

                if (aero != null) aero.enabled = false;
                if (finish != null) finish.UpdateDynamicLightStates(lights, false, false);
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

                if (finish != null) finish.UpdateDynamicLightStates(lights, false, false);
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
            foreach (float offset in new[] { 0f, -1.35f, 1.35f })
            {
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
            // Tires sit flush at local Y = +0.001f; showcase uses ~1cm clearance, dynamic driving uses 14cm suspension drop
            float verticalOffset = showcaseHeight ? 0.01f : 0.14f;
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
            SetAllVfxOffImmediate();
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
            Array.Clear(wheelGrounded, 0, wheelGrounded.Length);
            Array.Clear(wheelHits, 0, wheelHits.Length);
            vehicleAudio?.ResetContactAudio();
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
            // Keep auto-headlights responsive to live weather/time transitions even in Lobby or Settings
            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            bool autoDark = env != null && env.ShouldAutoHeadlights;
            if (autoDark != lastAutoHeadlights)
            {
                lastAutoHeadlights = autoDark;
                if (!manualLightOverride)
                {
                    lights = autoDark || garagePreferredLights;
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
                SetHeadlights(!lights);
            }
            if (Input.GetKeyDown(KeyCode.H))
            {
                AuroraAudioSystem.Current?.PlayHorn(transform.position);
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

            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            float wetGrip = env != null ? Mathf.Clamp(env.WetGripMultiplier, 0.55f, 1.0f) : 1.0f;
            IsWetSurface = wetGrip < 0.96f;

            // FixedUpdate can run before the next Update after a recovery or countdown transition.
            float activePedal = raceStartHold || RecoveryBlocked ? 0f : pedal;
            float activeSteering = raceStartHold || RecoveryBlocked ? 0f : steering;
            bool activeBrake = raceStartHold || RecoveryBlocked || brake;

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

            Braking = activeBrake || activePedal * forward < -0.45f;
            Reversing = forward < -0.55f || (activePedal < 0f && !Braking);

            // Evaluate surface grip, wheel slip, and grounded count per wheel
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
                if (wheel == null) continue;

                if (grounded)
                {
                    groundedCount++;
                    float fSlip = Mathf.Abs(hit.forwardSlip);
                    float sSlip = Mathf.Abs(hit.sidewaysSlip);
                    if (fSlip > maxForwardSlip) maxForwardSlip = fSlip;
                    if (sSlip > maxSideSlip) maxSideSlip = sSlip;
                }

                bool onDirt = grounded && IsLooseSurface(hit.collider);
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

            OnDirtSurface = dirtWheelCount > 0;
            PeakForwardSlip = maxForwardSlip;
            PeakSideSlip = maxSideSlip;
            GroundedWheelCount = groundedCount;
            vehicleAudio?.UpdateGroundContact(groundedCount, velocity, dt);
            float groundedRatio = groundedCount * 0.25f;
            float surfaceGrip = wetGrip * (OnDirtSurface ? dirtGrip : 1.0f);

            float effectiveFriction = (model.OffRoad ? 1.20f : 1.40f) * wetGrip *
                (OnDirtSurface ? Mathf.Min(1f, dirtGrip + .04f) : 1.0f);
            float maxAngle = Mathf.Lerp(32f, 40f, Mathf.InverseLerp(0.5f, 1.6f, steerSens));
            var angles = RoadsterTireDynamics.Steering(rack, speed * 3.6f, steerSens, effectiveFriction, maxAngle,
                wheelbase: model.FrontAxle - model.RearAxle, track: model.Track * 2f, massKg: model.Mass);
            if (wheels[0] != null) wheels[0].steerAngle = angles.FrontLeft;
            if (wheels[1] != null) wheels[1].steerAngle = angles.FrontRight;
            if (wheels[2] != null) wheels[2].steerAngle = angles.RearLeft;
            if (wheels[3] != null) wheels[3].steerAngle = angles.RearRight;

            // Update Shift Nitro boost resource state
            UpdateNitroState(dt, !raceStartHold && !RecoveryBlocked && nitroRequested, activePedal, forward, speed);

            // Natural & Nitro-boosted speed caps + fast electric AWD torque curve
            bool thrust = IsThrustModel;
            float naturalTopSpeed = NaturalTopSpeed;
            float effectiveTopSpeed = NitroActive ? naturalTopSpeed * NitroTopSpeedMultiplier : naturalTopSpeed;
            float limit = activePedal < 0f ? ReverseTopSpeedMs : effectiveTopSpeed;

            float peakTorque = model.Torque;
            float drivePedal = NitroActive ? Mathf.Max(activePedal, 1f) : activePedal;
            float torque = 0f;
            if (!Braking && Mathf.Abs(drivePedal) > 0.001f)
            {
                float capFade = Mathf.Clamp01((limit - speed) / 6f);
                float speedFalloff = 1f / (1f + speed * SpeedTorqueFalloff);
                torque = drivePedal * peakTorque * capFade * speedFalloff;
                if (NitroActive && drivePedal > 0f)
                {
                    torque *= 1.32f;
                }
            }

            // Traction Control / ESP: prevent excessive wheelspin and stabilize high-speed yaw
            bool espActive = false;
            if (tcEnabled)
            {
                body.angularDamping = NitroActive ? 1.05f : 0.88f;
                if (Mathf.Abs(torque) > 1f)
                {
                    float slipExcess = Mathf.Max(maxForwardSlip - 0.38f, maxSideSlip - 0.44f);
                    if (slipExcess > 0f)
                    {
                        float cut = Mathf.Lerp(1.0f, 0.56f, Mathf.Clamp01(slipExcess / 0.55f));
                        torque *= cut;
                        espActive = true;
                    }
                }

                if (speed > 6.5f && (Mathf.Abs(lateral) > 1.35f || maxSideSlip > 0.45f))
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
            TractionIntervention = espActive;

            float brakeTorque = Braking
                ? (activeBrake ? FullBrakeTorqueNm : FootBrakeTorqueNm)
                : Mathf.Abs(drivePedal) <= .01f && speed < .65f ? 1800f : 0f;
            float frontDriveSplit = tcEnabled ? .90f : .74f;
            float rearDriveSplit = tcEnabled ? 1.10f : 1.26f;
            float strongestRelease = 0f;

            for (int i = 0; i < wheels.Length; i++)
            {
                WheelCollider wheel = wheels[i];
                if (wheel == null) continue;
                wheel.motorTorque = (i < 2 ? frontDriveSplit : rearDriveSplit) * torque;
                float demand = brakeTorque;
                float release = 0f;
                if (Braking && wheelGrounded[i])
                {
                    WheelHit hit = wheelHits[i];
                    float patchSpeed = Vector3.Dot(body.GetPointVelocity(hit.point), hit.forwardDir);
                    if (Mathf.Abs(patchSpeed) > AbsMinSpeedMs)
                    {
                        demand = ApplyAbs(wheel, hit, i, patchSpeed, brakeTorque, dt, out release);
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

            if (strongestRelease > .06f)
                absHoldTimer = AbsHudHoldSeconds;
            else
                absHoldTimer = Braking && speed > AbsMinSpeedMs ? Mathf.Max(0f, absHoldTimer - dt) : 0f;
            AbsActive = absHoldTimer > 0f;
            AbsPulse = AbsActive ? Mathf.Max(strongestRelease, Mathf.MoveTowards(AbsPulse, 0f, dt * 5f)) : 0f;

            // Blend in the EV's braking assistance while the tire controller releases an individual wheel.
            if (Braking && horizSpeed > .35f && groundedCount > 0)
            {
                float gripBrakeG = OnDirtSurface ? (model.OffRoad ? 1.08f : 1.02f) * wetGrip :
                    Mathf.Lerp(.82f, model.OffRoad ? 1.23f : 1.46f, Mathf.InverseLerp(.55f, 1f, wetGrip));
                float cornerLimit = Mathf.Lerp(1f, .75f, Mathf.InverseLerp(.14f, .56f, maxSideSlip));
                float aeroBrakeG = (thrust ? .15f : .12f) * Mathf.Clamp01((horizSpeed - 18f) / 62f) * surfaceGrip;
                float targetBrakeDecel = (gripBrakeG * cornerLimit + aeroBrakeG) * 9.81f;

                if (!wasBrakingLastStep)
                {
                    brakeAssistDecel = targetBrakeDecel * .70f;
                }
                else
                {
                    float actualDecel = (prevHorizontalSpeed - horizSpeed) / dt;
                    brakeAssistDecel = Mathf.Clamp(brakeAssistDecel + (targetBrakeDecel - actualDecel) * .23f,
                        0f, targetBrakeDecel);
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

            // Nitro forward boost force + subtle rear downforce for high-speed composure
            if (NitroActive && groundedCount > 0)
            {
                float capMargin = Mathf.Clamp01((effectiveTopSpeed - speed) / 8f);
                float boostAccel = Mathf.Lerp(7.4f, 5.0f, Mathf.Clamp01(speed / effectiveTopSpeed));
                float nitroGripScale = Mathf.Lerp(0.76f, 1.0f, surfaceGrip);
                float groundScale = Mathf.Lerp(0.45f, 1.0f, groundedRatio);
                body.AddForce(transform.forward * (body.mass * boostAccel * capMargin * nitroGripScale * groundScale), ForceMode.Force);

                float rearDownforce = body.mass * 2.2f * Mathf.Clamp01(speed / 55f) * groundedRatio;
                Vector3 rearAxleWorld = transform.TransformPoint(new Vector3(0f, 0.35f, -1.65f));
                body.AddForceAtPosition(-transform.up * rearDownforce, rearAxleWorld, ForceMode.Force);
            }

            // Realistic aerodynamic drag & speed-squared downforce
            float aeroDragCoeff = model.Drag;
            body.AddForce(-velocity * (velocity.magnitude * aeroDragCoeff), ForceMode.Force);

            if (groundedCount > 0 && speed > 15f)
            {
                float downforceCl = model.OffRoad ? .35f : thrust ? 1.55f : 1.32f;
                float downforce = Mathf.Min(13500f, 0.5f * 1.225f * downforceCl * 2.05f * speed * speed) * groundedRatio;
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

        private float ApplyAbs(WheelCollider wheel, WheelHit hit, int index, float patchSpeed, float request, float dt,
            out float release)
        {
            float tireSpeed = wheel.rpm * wheel.radius * (Mathf.PI / 30f);
            float slip = Mathf.Clamp01(1f - tireSpeed * Mathf.Sign(patchSpeed) / Mathf.Abs(patchSpeed));
            float grip = appliedForwardStiffness[index];
            float targetSlip = Mathf.Lerp(.19f, .12f, Mathf.InverseLerp(.50f, 1f, grip));
            float pressureTarget = 1f - Mathf.InverseLerp(targetSlip, targetSlip + .16f, slip);
            // Dump pressure completely near lock, then build it back as the contact patch recovers.
            absPressure[index] = slip > targetSlip + .16f ? 0f : Mathf.MoveTowards(
                absPressure[index], pressureTarget, (pressureTarget < absPressure[index] ? 35f : 5f) * dt);
            release = 1f - absPressure[index];

            float nominalLoad = body.mass * Physics.gravity.magnitude * .25f;
            float load = Mathf.Clamp(hit.force, .12f * nominalLoad, 2.15f * nominalLoad);
            float cornerLimit = Mathf.Lerp(1f, .64f, Mathf.InverseLerp(.12f, .55f, Mathf.Abs(hit.sidewaysSlip)));
            float tractionTorque = .78f * load * grip * cornerLimit * wheel.radius;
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
            if (AuroraSettingsOverlay.IsOpen) return;
            EnsureCabinAndDriver();

            if (IsShowcaseParked)
            {
                SnapHubsToRestPose();
                if (finish != null)
                {
                    finish.UpdateDynamicLightStates(lights, false, false, 1f);
                    finish.UpdateTurnSignals(LeftSignalLit, RightSignalLit);
                }
                if (cabinDetail != null)
                {
                    cabinDetail.UpdateLiveTelemetry(0f, "P", 0f, 0f, false, NitroLevel, lights, LeftSignalLit, RightSignalLit);
                }
                if (driverAvatar != null)
                {
                    driverAvatar.UpdatePose(0f, 0f, 0f, false, "P");
                }
                if (aero != null) aero.TickMechanism(Time.unscaledDeltaTime, 0f, false, false);
                UpdateRuntimeVfx(Time.unscaledDeltaTime);
                return;
            }

            for (int i = 0; i < wheels.Length; i++)
            {
                var wheel = wheels[i];
                if (wheel == null || hubs[i] == null) continue;
                if (wheel.enabled)
                {
                    wheel.GetWorldPose(out var position, out _);
                    hubs[i].position = position;
                    hubs[i].localRotation = Quaternion.Euler(0f, wheel.steerAngle, 0f);
                    spin[i] = Mathf.Repeat(spin[i] + wheel.rpm * 6f * Time.deltaTime, 360f);
                    if (rims[i] != null) rims[i].localRotation = Quaternion.Euler(spin[i], 0f, 0f);
                }
                else
                {
                    hubs[i].localPosition = defaultHubLocalPositions[i];
                    hubs[i].localRotation = Quaternion.identity;
                }
            }

            float brakeIntensity = AbsActive ? Mathf.Lerp(0.78f, 1.0f, AbsPulse) : 1.0f;
            bool leftLit = LeftSignalLit;
            bool rightLit = RightSignalLit;
            string gear = Reversing ? "R" : "D";
            float throttle = Braking ? 0f : NitroActive ? 1f : Mathf.Abs(pedal);

            if (finish != null)
            {
                finish.UpdateDynamicLightStates(lights, Braking, Reversing, brakeIntensity);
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
                    lights,
                    leftLit,
                    rightLit);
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

            // Twin electric-blue/cyan thruster cones tucked cleanly into rear diffuser ports
            nitroOuterCones = new Transform[2];
            nitroInnerCones = new Transform[2];
            float[] sideX = { -0.36f, 0.36f };
            for (int i = 0; i < 2; i++)
            {
                string sideTag = i == 0 ? "L" : "R";
                Vector3 nozzlePos = new Vector3(sideX[i], 0.27f, -2.18f);

                nitroOuterCones[i] = CreateThrusterCone("Nitro_Underbody_PlumeOuter_" + sideTag, nozzlePos, nitroOuterMat);
                nitroInnerCones[i] = CreateThrusterCone("Nitro_Underbody_PlumeInner_" + sideTag, nozzlePos + new Vector3(0f, 0f, -0.02f), nitroInnerMat);
            }

            // Subtle rear electric-cyan point light
            var lightObj = new GameObject("Nitro_Underbody_GlowLight");
            lightObj.hideFlags = HideFlags.DontSave;
            lightObj.transform.SetParent(vfxRoot.transform, false);
            lightObj.transform.localPosition = new Vector3(0f, 0.36f, -2.55f);
            nitroRearLight = lightObj.AddComponent<Light>();
            nitroRearLight.type = LightType.Point;
            nitroRearLight.color = new Color(0.18f, 0.84f, 1.0f);
            nitroRearLight.range = 5.4f;
            nitroRearLight.intensity = 0f;
            nitroRearLight.shadows = LightShadows.None;
            nitroRearLight.renderMode = LightRenderMode.Auto;
            nitroRearLight.enabled = false;

            // Trailing Nitro plasma burst particle system (via reflection so minimal manifests still compile)
            nitroTrailEmitter = ReflectedParticleEmitter.TryCreate(
                vfxRoot.transform,
                "Nitro_Underbody_TrailParticles",
                new Vector3(0f, 0.28f, -2.28f),
                Quaternion.Euler(0f, 180f, 0f),
                nitroParticleMat,
                maxParticles: 180,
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

            // Twin subtle Dirt Tire Dust particle systems behind rear wheels (Wheel_RL & Wheel_RR)
            dirtDustEmitters = new ReflectedParticleEmitter[2];
            float[] rearWheelX = { -0.80f, 0.80f };
            for (int i = 0; i < 2; i++)
            {
                string tag = i == 0 ? "L" : "R";
                dirtDustEmitters[i] = ReflectedParticleEmitter.TryCreate(
                    vfxRoot.transform,
                    "Dirt_Underbody_DustParticles_" + tag,
                    new Vector3(rearWheelX[i], 0.15f, -1.84f),
                    Quaternion.Euler(-16f, 180f, 0f),
                    dirtDustMat,
                    maxParticles: 120,
                    lifetimeMin: 0.50f,
                    lifetimeMax: 1.05f,
                    speedMin: 1.4f,
                    speedMax: 3.4f,
                    sizeMin: 0.30f,
                    sizeMax: 0.72f,
                    gravity: -0.05f,
                    startColor: new Color(0.68f, 0.54f, 0.39f, 0.36f),
                    boxScale: new Vector3(0.24f, 0.14f, 0.20f),
                    stretched: false);
            }

            SetAllVfxOffImmediate();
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
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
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

        private void SetAllVfxOffImmediate()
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
            if (dirtDustEmitters != null)
            {
                for (int i = 0; i < dirtDustEmitters.Length; i++)
                {
                    dirtDustEmitters[i]?.SetEmission(0f, false);
                }
            }
        }

        private void UpdateRuntimeVfx(float dt)
        {
            float clampedDt = Mathf.Clamp(dt, 0f, 0.1f);
            bool nitroOn = NitroActive && !IsShowcaseParked && !AuroraSettingsOverlay.IsOpen;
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

            // Subtle dirt tire dust particles behind rear wheels on the Dirt Pass
            bool emitDirt = !IsShowcaseParked && !AuroraSettingsOverlay.IsOpen && OnDirtSurface && speedKmh > 20f;
            float dustRate = emitDirt ? Mathf.Lerp(8f, 34f, Mathf.Clamp01((speedKmh - 20f) / 130f)) : 0f;
            if (dirtDustMat != null && emitDirt)
            {
                Color dustColor = IsWetSurface
                    ? new Color(0.45f, 0.36f, 0.27f, 0.34f)
                    : new Color(0.70f, 0.56f, 0.40f, 0.38f);
                if (dirtDustMat.HasProperty("_Color")) dirtDustMat.SetColor("_Color", dustColor);
            }
            if (dirtDustEmitters != null)
            {
                for (int i = 0; i < dirtDustEmitters.Length; i++)
                {
                    dirtDustEmitters[i]?.SetEmission(dustRate, emitDirt);
                }
            }
        }

        private void CleanupRuntimeVfx()
        {
            SetAllVfxOffImmediate();
            nitroTrailEmitter = null;
            dirtDustEmitters = null;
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
        /// Zero-compile-dependency wrapper around UnityEngine.ParticleSystem via reflection,
        /// allowing full native particles when ParticleSystemModule is present while remaining
        /// cleanly compilable under minimal validation manifests.
        /// </summary>
        private sealed class ReflectedParticleEmitter
        {
            private static bool reflectionChecked;
            private static bool moduleAvailable;
            private static Type psType;
            private static Type minMaxCurveType;
            private static Type minMaxGradientType;
            private static Type simSpaceType;
            private static Type shapeEnumType;
            private static Type stopBehaviorType;
            private static Type rendererType;
            private static Type renderModeType;
            private static PropertyInfo mainProp;
            private static PropertyInfo emissionProp;
            private static PropertyInfo shapeProp;
            private static MethodInfo playMethod;
            private static MethodInfo stopMethod;
            private static object worldSpaceEnum;
            private static object boxShapeEnum;
            private static object stopEmittingEnum;
            private static object stretchRenderEnum;

            private Component system;
            private bool isEmitting;
            private float lastRate = -1f;

            private static bool EnsureReflection()
            {
                if (reflectionChecked) return moduleAvailable;
                reflectionChecked = true;
                try
                {
                    psType = Type.GetType("UnityEngine.ParticleSystem, UnityEngine.ParticleSystemModule");
                    if (psType == null) return false;

                    Assembly asm = psType.Assembly;
                    minMaxCurveType = asm.GetType("UnityEngine.ParticleSystem+MinMaxCurve");
                    minMaxGradientType = asm.GetType("UnityEngine.ParticleSystem+MinMaxGradient");
                    simSpaceType = asm.GetType("UnityEngine.ParticleSystemSimulationSpace");
                    shapeEnumType = asm.GetType("UnityEngine.ParticleSystemShapeType");
                    stopBehaviorType = asm.GetType("UnityEngine.ParticleSystemStopBehavior");
                    rendererType = asm.GetType("UnityEngine.ParticleSystemRenderer");
                    renderModeType = asm.GetType("UnityEngine.ParticleSystemRenderMode");

                    if (minMaxCurveType == null || minMaxGradientType == null ||
                        simSpaceType == null || shapeEnumType == null || stopBehaviorType == null)
                    {
                        return false;
                    }

                    mainProp = psType.GetProperty("main");
                    emissionProp = psType.GetProperty("emission");
                    shapeProp = psType.GetProperty("shape");
                    playMethod = psType.GetMethod("Play", new[] { typeof(bool) });
                    stopMethod = psType.GetMethod("Stop", new[] { typeof(bool), stopBehaviorType });
                    worldSpaceEnum = Enum.Parse(simSpaceType, "World");
                    boxShapeEnum = Enum.Parse(shapeEnumType, "Box");
                    stopEmittingEnum = Enum.Parse(stopBehaviorType, "StopEmitting");
                    if (renderModeType != null) stretchRenderEnum = Enum.Parse(renderModeType, "Stretch");

                    moduleAvailable = mainProp != null && emissionProp != null && shapeProp != null &&
                                      playMethod != null && stopMethod != null;
                }
                catch (Exception)
                {
                    moduleAvailable = false;
                }
                return moduleAvailable;
            }

            public static ReflectedParticleEmitter TryCreate(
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
                if (!EnsureReflection()) return null;
                try
                {
                    var go = new GameObject(name);
                    go.hideFlags = HideFlags.DontSave;
                    go.transform.SetParent(parent, false);
                    go.transform.localPosition = localPos;
                    go.transform.localRotation = localRot;

                    Component ps = go.AddComponent(psType);
                    if (ps == null)
                    {
                        SafeDestroy(go);
                        return null;
                    }

                    object main = mainProp.GetValue(ps);
                    Type mainT = main.GetType();
                    mainT.GetProperty("loop").SetValue(main, true);
                    mainT.GetProperty("playOnAwake").SetValue(main, false);
                    mainT.GetProperty("simulationSpace").SetValue(main, worldSpaceEnum);
                    mainT.GetProperty("maxParticles").SetValue(main, maxParticles);
                    mainT.GetProperty("startLifetime").SetValue(main, MakeCurve(lifetimeMin, lifetimeMax));
                    mainT.GetProperty("startSpeed").SetValue(main, MakeCurve(speedMin, speedMax));
                    mainT.GetProperty("startSize").SetValue(main, MakeCurve(sizeMin, sizeMax));
                    mainT.GetProperty("startColor").SetValue(main, MakeGradient(startColor));
                    mainT.GetProperty("gravityModifier").SetValue(main, MakeCurve(gravity));

                    object shape = shapeProp.GetValue(ps);
                    Type shapeT = shape.GetType();
                    shapeT.GetProperty("enabled").SetValue(shape, true);
                    shapeT.GetProperty("shapeType").SetValue(shape, boxShapeEnum);
                    shapeT.GetProperty("scale").SetValue(shape, boxScale);

                    object emission = emissionProp.GetValue(ps);
                    Type emT = emission.GetType();
                    emT.GetProperty("enabled").SetValue(emission, false);
                    emT.GetProperty("rateOverTime").SetValue(emission, MakeCurve(0f));

                    if (rendererType != null)
                    {
                        Component psRenderer = go.GetComponent(rendererType);
                        if (psRenderer != null)
                        {
                            if (stretched && stretchRenderEnum != null)
                            {
                                rendererType.GetProperty("renderMode")?.SetValue(psRenderer, stretchRenderEnum);
                                rendererType.GetProperty("lengthScale")?.SetValue(psRenderer, 3.2f);
                                rendererType.GetProperty("velocityScale")?.SetValue(psRenderer, 0.045f);
                            }
                            if (psRenderer is Renderer r)
                            {
                                r.sharedMaterial = mat;
                                r.shadowCastingMode = ShadowCastingMode.Off;
                                r.receiveShadows = false;
                            }
                        }
                    }

                    stopMethod.Invoke(ps, new[] { (object)true, stopEmittingEnum });
                    return new ReflectedParticleEmitter { system = ps, isEmitting = false, lastRate = 0f };
                }
                catch (Exception)
                {
                    return null;
                }
            }

            public void SetEmission(float rate, bool active)
            {
                if (system == null) return;
                try
                {
                    if (Mathf.Abs(rate - lastRate) > 0.5f || active != isEmitting)
                    {
                        object emission = emissionProp.GetValue(system);
                        Type emT = emission.GetType();
                        emT.GetProperty("enabled").SetValue(emission, active);
                        emT.GetProperty("rateOverTime").SetValue(emission, MakeCurve(active ? rate : 0f));
                        lastRate = active ? rate : 0f;
                    }

                    if (active && !isEmitting)
                    {
                        playMethod.Invoke(system, new object[] { true });
                        isEmitting = true;
                    }
                    else if (!active && isEmitting)
                    {
                        stopMethod.Invoke(system, new[] { (object)true, stopEmittingEnum });
                        isEmitting = false;
                    }
                }
                catch (Exception)
                {
                    // Ignore runtime reflection errors if object is being torn down
                }
            }

            private static object MakeCurve(float constant)
            {
                return Activator.CreateInstance(minMaxCurveType, new object[] { constant });
            }

            private static object MakeCurve(float min, float max)
            {
                return Activator.CreateInstance(minMaxCurveType, new object[] { min, max });
            }

            private static object MakeGradient(Color color)
            {
                return Activator.CreateInstance(minMaxGradientType, new object[] { color });
            }
        }
    }
}
