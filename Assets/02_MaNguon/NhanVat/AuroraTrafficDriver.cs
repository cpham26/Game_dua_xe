using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Attaches real articulated 3D human drivers (and motorcycle/scooter/bicycle riders + passengers)
    /// to traffic vehicles with generous distance LOD, steering-wheel/handlebar IK, bicycle pedaling,
    /// and sculpted vehicle-appropriate helmets.
    /// Driven directly from AuroraStreetTraffic so hundreds of vehicles add zero Update overhead.
    /// </summary>
    internal sealed class AuroraTrafficDriver
    {
        private const float DriverShowDistSq = 115f * 115f;
        private const float DriverHideDistSq = 128f * 128f;
        private const float PassengerShowDistSq = 86f * 86f;
        private const float PassengerHideDistSq = 98f * 98f;

        private sealed class Limb
        {
            private readonly Transform upper, lower, tip;
            private readonly Quaternion upperRest, lowerRest, tipCorrection;
            private readonly float upperLength, lowerLength;
            private readonly bool hasTipCorrection;

            internal Limb(Transform upper, Transform lower, Transform tip, Transform frame, bool arm)
            {
                this.upper = upper;
                this.lower = lower;
                this.tip = tip;
                upperRest = upper.localRotation;
                lowerRest = lower.localRotation;
                upperLength = Vector3.Distance(upper.position, lower.position);
                lowerLength = Vector3.Distance(lower.position, tip.position);
                Vector3 restDirection = arm ? tip.position - lower.position : frame.forward;
                if (restDirection.sqrMagnitude > 1e-5f && frame.up.sqrMagnitude > 1e-5f)
                {
                    Vector3 safeUp = Mathf.Abs(Vector3.Dot(restDirection.normalized, frame.up.normalized)) > 0.99f
                        ? frame.right
                        : frame.up;
                    tipCorrection = Quaternion.Inverse(Quaternion.LookRotation(restDirection, safeUp)) * tip.rotation;
                    hasTipCorrection = true;
                }
            }

            internal void Solve(Vector3 target, Vector3 pole, Vector3 tipForward, Vector3 up)
            {
                upper.localRotation = upperRest;
                lower.localRotation = lowerRest;
                Vector3 origin = upper.position;
                Vector3 delta = target - origin;
                if (delta.sqrMagnitude < 1e-5f || upperLength < .04f || lowerLength < .04f) return;

                Vector3 direction = delta.normalized;
                float distance = Mathf.Clamp(delta.magnitude,
                    Mathf.Abs(upperLength - lowerLength) + .008f,
                    upperLength + lowerLength - .003f);
                float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
                float lift = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
                Vector3 bend = Vector3.ProjectOnPlane(pole, direction);
                if (bend.sqrMagnitude < .0004f) bend = Vector3.ProjectOnPlane(up, direction);
                if (bend.sqrMagnitude < .0004f) return;
                bend.Normalize();

                Vector3 joint = origin + direction * along + bend * lift;
                Vector3 endpoint = origin + direction * distance;
                upper.rotation = Quaternion.FromToRotation(lower.position - origin, joint - origin) * upper.rotation;
                lower.rotation = Quaternion.FromToRotation(tip.position - lower.position, endpoint - lower.position) * lower.rotation;

                if (hasTipCorrection && tipForward.sqrMagnitude > 1e-6f)
                {
                    Vector3 safeUp = up.sqrMagnitude > 1e-6f ? up : Vector3.up;
                    if (Mathf.Abs(Vector3.Dot(tipForward.normalized, safeUp.normalized)) > 0.99f)
                        safeUp = Vector3.Cross(tipForward, Vector3.right);
                    if (safeUp.sqrMagnitude < 1e-6f) safeUp = Vector3.up;
                    tip.rotation = Quaternion.LookRotation(tipForward, safeUp) * tipCorrection;
                }
            }
        }

        private sealed class SeatedPerson
        {
            internal Transform holder, root, anchor, hips, spine, chest, neck, head;
            internal Quaternion spineRest, chestRest, neckRest, headRest;
            internal Limb leftArm, rightArm, leftLeg, rightLeg;
            internal bool isDriver;
        }

        private static readonly Color[] HelmetPalette =
        {
            new Color(0.92f, 0.93f, 0.95f), // Pearl White
            new Color(0.84f, 0.18f, 0.18f), // Sport Red
            new Color(0.14f, 0.36f, 0.66f), // Cobalt Blue
            new Color(0.16f, 0.18f, 0.22f), // Matte Charcoal
            new Color(0.90f, 0.66f, 0.16f), // Amber Gold
            new Color(0.14f, 0.56f, 0.52f)  // Aurora Teal
        };

        private static Mesh sharedCyclingHelmetMesh;
        private static Mesh sharedScooterHelmetMesh;
        private static Mesh sharedMotoHelmetMesh;
        private static Mesh sharedScooterVisorMesh;
        private static Mesh sharedMotoVisorMesh;
        private static Material sharedScooterVisorMaterial;
        private static Material sharedMotoVisorMaterial;
        private static readonly Dictionary<int, Material> helmetShellMaterials = new Dictionary<int, Material>();
        private static readonly HashSet<AuroraTrafficDriver> ActiveOwners = new HashSet<AuroraTrafficDriver>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ActiveOwners.Clear();
            ReleaseSharedHelmetAssets();
        }

        private readonly Transform vehicleRoot;
        private readonly Quaternion frameFromVisual;
        private readonly string modelName;
        private readonly IReadOnlyList<GameObject> peoplePool;
        private readonly int seed;
        private readonly bool isTwoWheeler;
        private readonly bool isBicycle;
        private readonly bool isScooter;
        private readonly bool isMotorcycle;
        private readonly bool isOpenTop;
        private readonly bool isLowSportCar;
        private readonly bool isCommercialCab;
        private readonly Transform driverAnchor;
        private readonly Transform fallbackAnchorObj;
        private readonly Transform steeringWheel;
        private readonly Quaternion steeringRest = Quaternion.identity;
        private readonly Vector3 steeringSpinAxisLocal = Vector3.up;
        private readonly Vector3 steeringLeftGripLocal = new Vector3(-0.16f, 0.01f, 0f);
        private readonly Vector3 steeringRightGripLocal = new Vector3(0.16f, 0.01f, 0f);
        private readonly Transform pedalCrank;
        private readonly Quaternion crankRest = Quaternion.identity;
        private readonly Vector3 crankAxisLocal = Vector3.right;
        private readonly Transform leftGrip, rightGrip, leftFootTarget, rightFootTarget;
        private readonly List<Transform> passengerAnchors = new List<Transform>(3);

        private SeatedPerson driver;
        private readonly List<SeatedPerson> passengers = new List<SeatedPerson>(3);
        private float wheelAngle;
        private float crankAngle;
        private float breathPhase;
        private float headYaw;
        private bool driverVisible;
        private bool passengersVisible;

        internal AuroraTrafficDriver(Transform visualRoot, string modelName, IReadOnlyList<GameObject> peoplePool, int seed)
        {
            vehicleRoot = visualRoot;
            this.modelName = modelName ?? string.Empty;
            this.peoplePool = peoplePool;
            this.seed = seed;
            isBicycle = this.modelName == "Bicycle";
            isScooter = this.modelName == "Scooter";
            isMotorcycle = this.modelName == "Motorcycle";
            isTwoWheeler = isBicycle || isScooter || isMotorcycle;
            isOpenTop = this.modelName == "Convertible";
            isLowSportCar = this.modelName == "Supercar" || this.modelName == "Coupe" || this.modelName == "Convertible";
            isCommercialCab = this.modelName == "Bus" || this.modelName == "Truck" || this.modelName == "FireEngine"
                || this.modelName == "DeliveryVan" || this.modelName == "Ambulance";
            breathPhase = (Mathf.Abs(seed) % 31) * .21f;
            crankAngle = (Mathf.Abs(seed) * 47) % 360;

            if (visualRoot == null)
            {
                frameFromVisual = Quaternion.identity;
                return;
            }

            // Blender FBXs export with a -90 deg X rotation on the root object (local +Z points world UP).
            // Applying +90 deg X in visual-local space restores Unity (+X right, +Y up, +Z forward) while
            // preserving any yaw on visualRoot OR its parent AND following body pitch/roll lean!
            if (Vector3.Dot(visualRoot.up, Vector3.up) < 0.5f && Vector3.Dot(visualRoot.forward, Vector3.up) > 0.5f)
            {
                frameFromVisual = Quaternion.Euler(90f, 0f, 0f);
            }
            else if (visualRoot.parent != null && Vector3.Dot(visualRoot.localRotation * Vector3.up, Vector3.up) < 0.5f)
            {
                frameFromVisual = Quaternion.Inverse(visualRoot.localRotation);
            }
            else
            {
                frameFromVisual = Quaternion.identity;
            }

            Quaternion frameRot = GetVehicleFrameRotation();
            Vector3 frameRight = frameRot * Vector3.right;
            Vector3 frameUp = frameRot * Vector3.up;
            Vector3 frameForward = frameRot * Vector3.forward;

            Transform[] all = visualRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == null) continue;
                string n = t.name;
                if (driverAnchor == null && (MatchesAnchor(n, "DriverSeat") || MatchesAnchor(n, "RiderSeat")))
                {
                    driverAnchor = t;
                }
                else if (steeringWheel == null && MatchesAnchor(n, "SteeringWheel"))
                {
                    steeringWheel = t;
                    steeringRest = t.localRotation;
                }
                else if (pedalCrank == null && MatchesAnchor(n, "PedalCrank"))
                {
                    pedalCrank = t;
                    crankRest = t.localRotation;
                }
                else if (leftGrip == null && MatchesAnchor(n, "LeftGrip"))
                {
                    leftGrip = t;
                }
                else if (rightGrip == null && MatchesAnchor(n, "RightGrip"))
                {
                    rightGrip = t;
                }
                else if (leftFootTarget == null && MatchesAnchor(n, "LeftFoot"))
                {
                    leftFootTarget = t;
                }
                else if (rightFootTarget == null && MatchesAnchor(n, "RightFoot"))
                {
                    rightFootTarget = t;
                }
                else if (MatchesAnchor(n, "PassengerSeat"))
                {
                    passengerAnchors.Add(t);
                }
            }

            // Fallback: if a 4-wheel road vehicle somehow lacks DriverSeat but has a SteeringWheel, synthesize one.
            if (driverAnchor == null && steeringWheel != null && !isTwoWheeler)
            {
                var fallback = new GameObject("DriverSeat_Fallback") { hideFlags = HideFlags.DontSave };
                fallback.transform.SetParent(visualRoot, false);
                fallback.transform.position = steeringWheel.position - frameForward * 0.30f - frameUp * 0.33f;
                fallback.transform.rotation = frameRot;
                driverAnchor = fallback.transform;
                fallbackAnchorObj = fallback.transform;
            }

            // Bulletproof lateral left/right ordering in upright vehicle space: prevents crossed arms or legs
            // regardless of Blender X-mirroring conventions.
            if (leftGrip != null && rightGrip != null &&
                Vector3.Dot(leftGrip.position - rightGrip.position, frameRight) > 0f)
            {
                Transform tmp = leftGrip;
                leftGrip = rightGrip;
                rightGrip = tmp;
            }
            if (leftFootTarget != null && rightFootTarget != null &&
                Vector3.Dot(leftFootTarget.position - rightFootTarget.position, frameRight) > 0f)
            {
                Transform tmp = leftFootTarget;
                leftFootTarget = rightFootTarget;
                rightFootTarget = tmp;
            }

            if (steeringWheel != null)
            {
                // Detect exact steering column spin axis pointing back toward driver (-frameForward).
                float dotUp = Vector3.Dot(steeringWheel.up, -frameForward);
                float dotFwd = Vector3.Dot(steeringWheel.forward, -frameForward);
                if (Mathf.Abs(dotUp) >= Mathf.Abs(dotFwd))
                    steeringSpinAxisLocal = dotUp >= 0f ? Vector3.up : Vector3.down;
                else
                    steeringSpinAxisLocal = dotFwd >= 0f ? Vector3.forward : Vector3.back;

                float rimRadius = 0.162f;
                if (steeringWheel.TryGetComponent(out MeshFilter swFilter) && swFilter.sharedMesh != null)
                {
                    Bounds b = swFilter.sharedMesh.bounds;
                    float measured = b.extents.x - 0.018f;
                    if (measured > 0.10f && measured < 0.28f)
                        rimRadius = Mathf.Clamp(measured, 0.145f, 0.195f);
                }

                Vector3 colWorld = steeringWheel.TransformDirection(steeringSpinAxisLocal).normalized;
                Vector3 rimRightWorld = Vector3.ProjectOnPlane(frameRight, colWorld);
                if (rimRightWorld.sqrMagnitude < 0.01f) rimRightWorld = steeringWheel.right;
                rimRightWorld.Normalize();
                Vector3 rimRightLocal = steeringWheel.InverseTransformDirection(rimRightWorld).normalized;
                steeringRightGripLocal = rimRightLocal * rimRadius + steeringSpinAxisLocal * 0.010f;
                steeringLeftGripLocal = -rimRightLocal * rimRadius + steeringSpinAxisLocal * 0.010f;
            }

            if (pedalCrank != null && pedalCrank.parent != null)
            {
                Vector3 axis = pedalCrank.parent.InverseTransformDirection(frameRight);
                crankAxisLocal = axis.sqrMagnitude > 1e-5f ? axis.normalized : Vector3.right;
            }
        }

        private static bool MatchesAnchor(string name, string prefix)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name == prefix) return true;
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) return false;
            char next = name[prefix.Length];
            return next == '.' || next == '_' || next == ' ';
        }

        private Quaternion GetVehicleFrameRotation() =>
            vehicleRoot != null ? vehicleRoot.rotation * frameFromVisual : Quaternion.identity;

        internal void Step(float distSq, float metres, float speed, float steerAngleDeg, float accelMs2, float dt, Vector3 lookTargetWorld, bool hasLookTarget)
        {
            if (driverAnchor == null || peoplePool == null || peoplePool.Count == 0) return;

            bool shouldShowDriver = distSq < (driverVisible ? DriverHideDistSq : DriverShowDistSq);
            if (shouldShowDriver != driverVisible)
            {
                driverVisible = shouldShowDriver;
                if (driverVisible && driver == null) driver = SpawnPerson(driverAnchor, seed, true);
                if (driver != null && driver.holder != null) driver.holder.gameObject.SetActive(driverVisible);
            }

            if (modelName != "Bus" && passengerAnchors.Count > 0)
            {
                bool shouldShowPassengers = driverVisible && distSq < (passengersVisible ? PassengerHideDistSq : PassengerShowDistSq);
                if (shouldShowPassengers != passengersVisible)
                {
                    passengersVisible = shouldShowPassengers;
                    if (passengersVisible && passengers.Count == 0)
                    {
                        int desired = modelName == "Bus"
                            ? Mathf.Min(3, passengerAnchors.Count)
                            : ((Mathf.Abs(seed) % 3 == 0) ? 1 : 0);
                        for (int i = 0; i < desired; i++)
                        {
                            SeatedPerson p = SpawnPerson(passengerAnchors[i], seed + 5 + i * 7, false);
                            if (p != null) passengers.Add(p);
                        }
                    }
                    for (int i = 0; i < passengers.Count; i++)
                        if (passengers[i].holder != null) passengers[i].holder.gameObject.SetActive(passengersVisible);
                }
            }

            if (!driverVisible || driver == null || driver.holder == null) return;

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            bool naturalMotion = !AuroraGameSettings.HasInstance || AuroraGameSettings.Instance.NaturalCharacterMotion;
            Quaternion frameRot = GetVehicleFrameRotation();
            Vector3 frameRight = frameRot * Vector3.right;
            Vector3 frameUp = frameRot * Vector3.up;
            Vector3 frameForward = frameRot * Vector3.forward;

            // Keep seat holder aligned to true upright vehicle frame (plus pitch/roll lean).
            driver.holder.SetPositionAndRotation(driver.anchor.position, frameRot);

            // Steering wheel & bicycle crank animation.
            // Keep casual traffic steering within a natural +-40 deg turn so both hands remain firmly at 9-and-3
            // without over-twisting wrists into the lap or windshield on sharp turns.
            float targetWheelAngle = Mathf.Clamp(steerAngleDeg * 1.65f, -40f, 40f);
            wheelAngle = Mathf.MoveTowards(wheelAngle, targetWheelAngle, safeDt * 280f);
            if (steeringWheel != null)
                steeringWheel.localRotation = steeringRest * Quaternion.AngleAxis(wheelAngle, steeringSpinAxisLocal);

            if (isBicycle && pedalCrank != null)
            {
                crankAngle = Mathf.Repeat(crankAngle + metres * 155f, 360f);
                pedalCrank.localRotation = Quaternion.AngleAxis(crankAngle, crankAxisLocal) * crankRest;
            }

            // Head & upper-body life in upright vehicle frame space (matching RoadsterDriverAvatar).
            float targetHeadYaw = Mathf.Clamp(steerAngleDeg * .65f, -24f, 24f);
            if (naturalMotion && hasLookTarget && driver.head != null)
            {
                Vector3 toTarget = Vector3.ProjectOnPlane(lookTargetWorld - driver.head.position, frameUp);
                if (toTarget.sqrMagnitude > .25f)
                {
                    float glance = Vector3.SignedAngle(frameForward, toTarget, frameUp);
                    if (Mathf.Abs(glance) < 72f) targetHeadYaw = Mathf.Lerp(targetHeadYaw, glance * .55f, .6f);
                }
            }
            headYaw = Mathf.Lerp(headYaw, naturalMotion ? targetHeadYaw : 0f, 1f - Mathf.Exp(-7.5f * safeDt));

            float breath = naturalMotion ? Mathf.Sin(Time.time * 1.9f + breathPhase) : 0f;
            float gPitch = naturalMotion ? Mathf.Clamp(-accelMs2 * .45f, -3.5f, 4.5f) : 0f;
            float headRoll = naturalMotion ? Mathf.Clamp(-steerAngleDeg * .14f, -5f, 5f) : 0f;

            float spinePitch, chestPitch, neckPitch, headPitch;
            if (isBicycle)
            {
                spinePitch = 12f + gPitch * .4f + breath * .6f;
                chestPitch = 8f + gPitch * .4f;
                neckPitch = -10f;
                headPitch = -16f + breath * .7f;
            }
            else if (isMotorcycle)
            {
                spinePitch = 9f + gPitch * .4f + breath * .5f;
                chestPitch = 7f + gPitch * .4f;
                neckPitch = -7f;
                headPitch = -12f + breath * .6f;
            }
            else if (isScooter)
            {
                spinePitch = 4f + gPitch * .4f + breath * .5f;
                chestPitch = 3f + gPitch * .4f;
                neckPitch = -2f;
                headPitch = -3f + breath * .6f;
            }
            else
            {
                spinePitch = -1f + gPitch * .4f + breath * .4f;
                chestPitch = 2f + gPitch * .4f;
                neckPitch = 2f;
                headPitch = 4f + breath * .5f;
            }

            ApplyBoneOffset(driver.spine, driver.spineRest, frameRot, new Vector3(spinePitch, 0f, 0f));
            ApplyBoneOffset(driver.chest, driver.chestRest, frameRot, new Vector3(chestPitch, 0f, 0f));
            ApplyBoneOffset(driver.neck, driver.neckRest, frameRot, new Vector3(neckPitch, headYaw * .35f, 0f));
            ApplyBoneOffset(driver.head, driver.headRest, frameRot, new Vector3(headPitch, headYaw * .65f, headRoll));

            if (isTwoWheeler && leftGrip != null && rightGrip != null)
            {
                // Place wrist just behind/above the handlebar so palms rest on top and fingers drape naturally over the grips.
                Vector3 gripOffset = -frameForward * 0.024f + frameUp * 0.015f;
                Vector3 leftElbowPole = -frameUp * 0.85f - frameRight * 0.55f - frameForward * 0.25f;
                Vector3 rightElbowPole = -frameUp * 0.85f + frameRight * 0.55f - frameForward * 0.25f;
                Vector3 barHandFwd = (frameForward * 0.72f - frameUp * 0.69f).normalized;
                Vector3 barHandUp = (frameUp * 0.72f + frameForward * 0.69f).normalized;
                driver.leftArm?.Solve(leftGrip.position + gripOffset, leftElbowPole, barHandFwd, barHandUp);
                driver.rightArm?.Solve(rightGrip.position + gripOffset, rightElbowPole, barHandFwd, barHandUp);

                if (leftFootTarget != null && rightFootTarget != null)
                {
                    // Foot bone origin is the ankle; lift by sole thickness so shoes rest cleanly ON pedals/floorboard.
                    Vector3 soleOffset = frameUp * 0.075f - frameForward * (isBicycle ? 0.045f : 0.035f);
                    Vector3 leftKneePole = frameForward * 0.90f + frameUp * 0.35f - frameRight * 0.20f;
                    Vector3 rightKneePole = frameForward * 0.90f + frameUp * 0.35f + frameRight * 0.20f;
                    driver.leftLeg?.Solve(leftFootTarget.position + soleOffset, leftKneePole, frameForward, frameUp);
                    driver.rightLeg?.Solve(rightFootTarget.position + soleOffset, rightKneePole, frameForward, frameUp);
                }
            }
            else if (steeringWheel != null)
            {
                Vector3 colWorld = steeringWheel.TransformDirection(steeringSpinAxisLocal).normalized;
                Vector3 lRim = steeringWheel.TransformPoint(steeringLeftGripLocal);
                Vector3 rRim = steeringWheel.TransformPoint(steeringRightGripLocal);
                Vector3 wheelRight = rRim - lRim;
                wheelRight = wheelRight.sqrMagnitude > 1e-5f ? wheelRight.normalized : frameRight;
                Vector3 wheelUp = Vector3.Cross(wheelRight, colWorld);
                wheelUp = wheelUp.sqrMagnitude > 1e-5f ? wheelUp.normalized : frameUp;

                Vector3 lGrip = lRim + colWorld * 0.025f - wheelRight * 0.014f;
                Vector3 rGrip = rRim + colWorld * 0.025f + wheelRight * 0.014f;
                float clampedSteer = Mathf.Clamp(steerAngleDeg / 30f, -1f, 1f);
                Vector3 leftElbowPole = -frameUp * 0.85f - frameRight * (0.54f + Mathf.Max(0f, -clampedSteer) * 0.18f) - frameForward * 0.14f;
                Vector3 rightElbowPole = -frameUp * 0.85f + frameRight * (0.54f + Mathf.Max(0f, clampedSteer) * 0.18f) - frameForward * 0.14f;

                // Cup palms inward around the left/right edges of the rim with thumbs up along 9-and-3
                // and fingers curving inward around the rim rather than jutting flat toward the windshield.
                Vector3 leftHandFwd = (-colWorld * 0.65f + wheelRight * 0.65f - wheelUp * 0.38f).normalized;
                Vector3 leftHandUp = (-wheelRight * 0.85f + colWorld * 0.42f + wheelUp * 0.30f).normalized;
                Vector3 rightHandFwd = (-colWorld * 0.65f - wheelRight * 0.65f - wheelUp * 0.38f).normalized;
                Vector3 rightHandUp = (wheelRight * 0.85f + colWorld * 0.42f + wheelUp * 0.30f).normalized;
                driver.leftArm?.Solve(lGrip, leftElbowPole, leftHandFwd, leftHandUp);
                driver.rightArm?.Solve(rGrip, rightElbowPole, rightHandFwd, rightHandUp);

                float footY = isLowSportCar ? -0.19f : (isCommercialCab ? -0.44f : -0.32f);
                float footZ = isLowSportCar ? 0.56f : (isCommercialCab ? 0.38f : 0.48f);
                Vector3 footL = driver.holder.TransformPoint(new Vector3(-0.15f, footY, footZ));
                Vector3 footR = driver.holder.TransformPoint(new Vector3(0.12f, footY, footZ + 0.02f));
                Vector3 leftKneePole = frameUp * 0.68f + frameForward * 0.68f - frameRight * 0.16f;
                Vector3 rightKneePole = frameUp * 0.68f + frameForward * 0.68f + frameRight * 0.16f;
                driver.leftLeg?.Solve(footL, leftKneePole, frameForward, frameUp);
                driver.rightLeg?.Solve(footR, rightKneePole, frameForward, frameUp);
            }

            if (passengersVisible)
            {
                for (int i = 0; i < passengers.Count; i++)
                {
                    SeatedPerson p = passengers[i];
                    if (p == null || p.holder == null) continue;
                    p.holder.SetPositionAndRotation(p.anchor.position, frameRot);
                    float sway = naturalMotion ? Mathf.Sin(Time.time * 1.4f + breathPhase + i * 1.7f) : 0f;
                    float yaw = naturalMotion ? Mathf.Sin(Time.time * .55f + i) * 14f : 0f;
                    ApplyBoneOffset(p.head, p.headRest, frameRot, new Vector3(3f + sway * 2f, yaw, 0f));

                    float pFootY = isLowSportCar ? -0.19f : (isCommercialCab ? -0.42f : -0.32f);
                    float pFootZ = isLowSportCar ? 0.54f : (isCommercialCab ? 0.38f : 0.46f);
                    p.leftLeg?.Solve(p.holder.TransformPoint(new Vector3(-0.13f, pFootY, pFootZ)),
                        frameUp * 0.68f + frameForward * 0.68f - frameRight * 0.12f, frameForward, frameUp);
                    p.rightLeg?.Solve(p.holder.TransformPoint(new Vector3(0.13f, pFootY, pFootZ)),
                        frameUp * 0.68f + frameForward * 0.68f + frameRight * 0.12f, frameForward, frameUp);
                    p.leftArm?.Solve(p.holder.TransformPoint(new Vector3(-0.17f, -0.02f, 0.24f)),
                        -frameUp * 0.85f - frameRight * 0.38f, frameForward, frameUp);
                    p.rightArm?.Solve(p.holder.TransformPoint(new Vector3(0.17f, -0.02f, 0.24f)),
                        -frameUp * 0.85f + frameRight * 0.38f, frameForward, frameUp);
                }
            }
        }

        private static void ApplyBoneOffset(Transform bone, Quaternion rest, Quaternion frameRot, Vector3 eulerAngles)
        {
            if (bone == null || bone.parent == null) return;
            bone.localRotation = rest;
            bone.rotation = frameRot * Quaternion.Euler(eulerAngles) * Quaternion.Inverse(frameRot) * bone.rotation;
        }

        private float GetSeatedScale()
        {
            if (isTwoWheeler) return 0.92f;
            if (modelName == "Supercar") return 0.84f;
            if (modelName == "Coupe" || modelName == "Convertible") return 0.86f;
            return 0.88f;
        }

        private float GetSeatPitchDegrees()
        {
            if (isBicycle) return 10f;
            if (isMotorcycle) return 6f;
            if (isScooter) return -2f;
            if (isLowSportCar) return -11f;
            if (isCommercialCab) return -4f;
            return -8f;
        }

        private SeatedPerson SpawnPerson(Transform anchor, int personSeed, bool isDriver)
        {
            GameObject prefab = peoplePool[Mathf.Abs(personSeed) % peoplePool.Count];
            if (prefab == null || anchor == null) return null;

            Quaternion frameRot = GetVehicleFrameRotation();
            var holderGo = new GameObject(isDriver ? "TrafficDriverSeat" : "TrafficPassengerSeat")
            {
                hideFlags = HideFlags.DontSave
            };
            holderGo.transform.SetParent(anchor, false);
            holderGo.transform.SetPositionAndRotation(anchor.position, frameRot);

            GameObject go = UnityEngine.Object.Instantiate(prefab, holderGo.transform, false);
            go.name = isDriver ? "TrafficDriver" : "TrafficPassenger";
            go.transform.localPosition = Vector3.zero;
            // Preserve the FBX prefab's root rest rotation (e.g. -90 X) and apply seating tilt in upright seat space.
            go.transform.localRotation = Quaternion.Euler(GetSeatPitchDegrees(), 0f, 0f) * go.transform.localRotation;
            float scale = GetSeatedScale();
            go.transform.localScale *= scale;

            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            var castShadows = (isTwoWheeler || isOpenTop)
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
            foreach (SkinnedMeshRenderer smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                // Driver GameObject is already distance-culled via SetActive; keeping updateWhenOffscreen true
                // prevents false frustum culling after IK shifts limbs away from the standing bind-pose bounds.
                smr.updateWhenOffscreen = true;
                smr.shadowCastingMode = castShadows;
            }

            Transform[] parts = go.GetComponentsInChildren<Transform>(true);
            Transform Bone(string n) => Array.Find(parts, p => p.name == n);
            Transform hips = Bone("Hips");
            Transform head = Bone("Head");
            Transform leftHand = Bone("LeftHand");
            Transform rightHand = Bone("RightHand");
            Transform leftFoot = Bone("LeftFoot");
            Transform rightFoot = Bone("RightFoot");
            if (hips == null || head == null || leftHand == null || rightHand == null ||
                leftFoot == null || rightFoot == null)
            {
                RoadsterQuickSetup.SafeDestroy(holderGo);
                return null;
            }

            // Align character pelvis cleanly onto the seat anchor.
            go.transform.position += anchor.position - hips.position;

            bool swap = holderGo.transform.InverseTransformPoint(leftHand.position).x >
                        holderGo.transform.InverseTransformPoint(rightHand.position).x;
            Limb Bind(bool left, bool arm)
            {
                string side = left != swap ? "Left" : "Right";
                Transform u = Bone(side + (arm ? "UpperArm" : "UpperLeg"));
                Transform l = Bone(side + (arm ? "LowerArm" : "LowerLeg"));
                Transform t = Bone(side + (arm ? "Hand" : "Foot"));
                return u != null && l != null && t != null ? new Limb(u, l, t, holderGo.transform, arm) : null;
            }

            if (isDriver && isTwoWheeler)
                AttachHelmet(head, frameRot * Quaternion.Euler(GetSeatPitchDegrees(), 0f, 0f), scale, personSeed);

            AuroraTravellerVisuals.ApplyOutfitTint(go.transform, personSeed);

            Transform spine = Bone("Spine");
            Transform chest = Bone("Chest");
            Transform neck = Bone("Neck");
            ActiveOwners.Add(this);
            return new SeatedPerson
            {
                holder = holderGo.transform,
                root = go.transform,
                anchor = anchor,
                hips = hips,
                spine = spine,
                chest = chest,
                neck = neck,
                head = head,
                spineRest = spine != null ? spine.localRotation : Quaternion.identity,
                chestRest = chest != null ? chest.localRotation : Quaternion.identity,
                neckRest = neck != null ? neck.localRotation : Quaternion.identity,
                headRest = head.localRotation,
                leftArm = Bind(true, true),
                rightArm = Bind(false, true),
                leftLeg = Bind(true, false),
                rightLeg = Bind(false, false),
                isDriver = isDriver,
            };
        }

        private void AttachHelmet(Transform head, Quaternion frameRot, float characterScale, int personSeed)
        {
            if (head == null) return;
            EnsureSharedHelmetAssets();

            Mesh shellMesh = isBicycle ? sharedCyclingHelmetMesh : (isScooter ? sharedScooterHelmetMesh : sharedMotoHelmetMesh);
            if (shellMesh == null) return;

            Vector3 headUp = frameRot * Vector3.up;
            Vector3 headForward = frameRot * Vector3.forward;

            // Measured NPC anatomy relative to Head bone origin (1.528m): eyes at +0.052m, brow at +0.080m,
            // crown at +0.165m, chin at -0.060m. Center helmets right at eye/cranium center (+0.050..+0.060m)
            // BEFORE parenting to Head so bone roll/scale never misaligns them.
            float upOffset = isBicycle ? 0.060f : (isScooter ? 0.052f : 0.050f);
            float backOffset = isMotorcycle ? 0.010f : 0.012f;
            Vector3 craniumWorld = head.position + headUp * (upOffset * characterScale) - headForward * (backOffset * characterScale);

            var helmet = new GameObject("RiderHelmet") { hideFlags = HideFlags.DontSave };
            helmet.transform.SetPositionAndRotation(craniumWorld, Quaternion.LookRotation(headForward, headUp));
            helmet.transform.localScale = Vector3.one * characterScale;
            helmet.transform.SetParent(head, true);

            helmet.AddComponent<MeshFilter>().sharedMesh = shellMesh;
            MeshRenderer shellMr = helmet.AddComponent<MeshRenderer>();
            shellMr.sharedMaterial = GetHelmetMaterial(Mathf.Abs(personSeed) % HelmetPalette.Length);
            shellMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

            // Only Scooter & Motorcycle wear curved eye-level visors; Bicycle wears sleek open cycling helmet.
            Mesh visorMesh = isScooter ? sharedScooterVisorMesh : (isMotorcycle ? sharedMotoVisorMesh : null);
            if (visorMesh != null)
            {
                var visor = new GameObject("RiderHelmetVisor") { hideFlags = HideFlags.DontSave };
                visor.transform.SetParent(helmet.transform, false);
                visor.transform.localPosition = Vector3.zero;
                visor.transform.localRotation = Quaternion.identity;
                visor.transform.localScale = Vector3.one;
                visor.AddComponent<MeshFilter>().sharedMesh = visorMesh;
                MeshRenderer visorMr = visor.AddComponent<MeshRenderer>();
                visorMr.sharedMaterial = isScooter ? sharedScooterVisorMaterial : sharedMotoVisorMaterial;
                visorMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private static void EnsureSharedHelmetAssets()
        {
            if (sharedCyclingHelmetMesh == null)
                sharedCyclingHelmetMesh = CreateCyclingHelmetMesh();
            if (sharedScooterHelmetMesh == null)
                sharedScooterHelmetMesh = CreateScooterHelmetMesh();
            if (sharedMotoHelmetMesh == null)
                sharedMotoHelmetMesh = CreateMotoHelmetMesh();
            if (sharedScooterVisorMesh == null)
                sharedScooterVisorMesh = CreateCurvedVisorMesh("AuroraScooterVisor", -18f, 24f, 70f, 0.134f, 0.135f, 0.146f);
            if (sharedMotoVisorMesh == null)
                sharedMotoVisorMesh = CreateCurvedVisorMesh("AuroraMotoVisor", -14f, 22f, 72f, 0.138f, 0.139f, 0.152f);

            if (sharedScooterVisorMaterial == null)
            {
                Shader glass = Resources.Load<Shader>("Shaders/MetropolisAutomotiveGlass")
                    ?? Shader.Find("Metropolis/AutomotiveGlass")
                    ?? Shader.Find("Standard")
                    ?? Shader.Find("Diffuse");
                sharedScooterVisorMaterial = new Material(glass)
                {
                    name = "Mat_Aurora_ScooterVisor",
                    hideFlags = HideFlags.DontSave,
                    color = new Color(0.08f, 0.11f, 0.15f, 0.42f)
                };
                if (sharedScooterVisorMaterial.shader != null && sharedScooterVisorMaterial.shader.name == "Metropolis/AutomotiveGlass")
                {
                    if (sharedScooterVisorMaterial.HasProperty("_Glossiness")) sharedScooterVisorMaterial.SetFloat("_Glossiness", 0.96f);
                    if (sharedScooterVisorMaterial.HasProperty("_Reflectivity")) sharedScooterVisorMaterial.SetFloat("_Reflectivity", 0.48f);
                    if (sharedScooterVisorMaterial.HasProperty("_ExteriorOpacity")) sharedScooterVisorMaterial.SetFloat("_ExteriorOpacity", 0f);
                    if (sharedScooterVisorMaterial.HasProperty("_CabinBoxCenter")) sharedScooterVisorMaterial.SetVector("_CabinBoxCenter", new Vector4(0f, -9999f, 0f, 0f));
                }
                else
                {
                    ConfigureTransparentStandard(sharedScooterVisorMaterial, 0.94f, 0.20f);
                }
            }

            if (sharedMotoVisorMaterial == null)
            {
                Shader s = Shader.Find("Standard") ?? Shader.Find("Diffuse");
                sharedMotoVisorMaterial = new Material(s)
                {
                    name = "Mat_Aurora_MotoVisor",
                    hideFlags = HideFlags.DontSave,
                    color = new Color(0.05f, 0.065f, 0.09f, 1f)
                };
                if (sharedMotoVisorMaterial.HasProperty("_Glossiness")) sharedMotoVisorMaterial.SetFloat("_Glossiness", 0.95f);
                if (sharedMotoVisorMaterial.HasProperty("_Metallic")) sharedMotoVisorMaterial.SetFloat("_Metallic", 0.35f);
            }
        }

        private static void ConfigureTransparentStandard(Material mat, float gloss, float metallic)
        {
            if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", 3f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", gloss);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        }

        private static Mesh CreateCyclingHelmetMesh()
        {
            // Deep, properly-fitted modern cycling helmet hugging mid-forehead (+16 deg), temples (+4 deg),
            // and occiput (-16 deg) with sleek aero rear taper and subtle brow peak.
            const int sides = 24;
            const int rings = 8;
            var verts = new List<Vector3>((rings + 1) * sides + 2);
            var tris = new List<int>(rings * sides * 6 + sides * 6);

            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                for (int j = 0; j < sides; j++)
                {
                    float az = Mathf.PI * 2f * j / sides; // 0 = +Z front, pi/2 = +X right
                    float cosAz = Mathf.Cos(az);
                    float sinAz = Mathf.Sin(az);
                    float minElevDeg = cosAz >= 0f
                        ? Mathf.Lerp(4f, 16f, cosAz)
                        : Mathf.Lerp(4f, -16f, -cosAz);
                    float elev = Mathf.Lerp(minElevDeg, 88f, t) * Mathf.Deg2Rad;
                    float cosE = Mathf.Cos(elev);
                    float sinE = Mathf.Sin(elev);
                    float rx = 0.114f;
                    float ry = 0.126f;
                    float rz = cosAz >= 0f ? 0.132f : 0.154f;
                    // Sleek tapered cycling visor brim at front brow.
                    float peak = (r == 0 && cosAz > 0.35f) ? (cosAz - 0.35f) * 0.036f : 0f;
                    verts.Add(new Vector3(sinAz * cosE * rx, sinE * ry, cosAz * cosE * rz + peak));
                }
            }
            int crownIdx = verts.Count;
            verts.Add(new Vector3(0f, 0.127f, -0.008f));

            AddLatheTriangles(tris, sides, rings, crownIdx, closeBottom: true, verts: verts);
            return FinalizeProceduralMesh("AuroraCyclingHelmet", verts, tris);
        }

        private static Mesh CreateScooterHelmetMesh()
        {
            // Open-face 3/4 urban scooter helmet centered at eye level: wraps down over temples, ears (-34 deg),
            // and nape (-38 deg) while curving cleanly across the forehead (+22 deg) above the eyes.
            const int sides = 24;
            const int rings = 9;
            var verts = new List<Vector3>((rings + 1) * sides + 2);
            var tris = new List<int>(rings * sides * 6 + sides * 6);

            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                for (int j = 0; j < sides; j++)
                {
                    float az = Mathf.PI * 2f * j / sides;
                    float cosAz = Mathf.Cos(az);
                    float sinAz = Mathf.Sin(az);
                    float frontOpen = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.72f, cosAz));
                    float rearDrop = Mathf.Clamp01(-cosAz);
                    float minElevDeg = Mathf.Lerp(-34f - rearDrop * 4f, 22f, frontOpen);
                    float elev = Mathf.Lerp(minElevDeg, 88f, t) * Mathf.Deg2Rad;
                    float cosE = Mathf.Cos(elev);
                    float sinE = Mathf.Sin(elev);
                    float rx = 0.128f;
                    float ry = 0.132f;
                    float rz = cosAz >= 0f ? 0.134f : 0.142f;
                    verts.Add(new Vector3(sinAz * cosE * rx, sinE * ry, cosAz * cosE * rz));
                }
            }
            int crownIdx = verts.Count;
            verts.Add(new Vector3(0f, 0.133f, -0.006f));

            AddLatheTriangles(tris, sides, rings, crownIdx, closeBottom: true, verts: verts);
            return FinalizeProceduralMesh("AuroraScooterHelmet", verts, tris);
        }

        private static Mesh CreateMotoHelmetMesh()
        {
            // Full-face aerodynamic sport motorcycle helmet centered at eye level: wraps completely down
            // around crown, ears, hair, jaw, and chin (-54 deg) with a sculpted forward chin bar.
            const int sides = 24;
            const int rings = 10;
            var verts = new List<Vector3>((rings + 1) * sides + 2);
            var tris = new List<int>(rings * sides * 6 + sides * 6);

            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                for (int j = 0; j < sides; j++)
                {
                    float az = Mathf.PI * 2f * j / sides;
                    float cosAz = Mathf.Cos(az);
                    float sinAz = Mathf.Sin(az);
                    float minElevDeg = Mathf.Lerp(-54f, -48f, Mathf.Clamp01(-cosAz));
                    float elev = Mathf.Lerp(minElevDeg, 88f, t) * Mathf.Deg2Rad;
                    float cosE = Mathf.Cos(elev);
                    float sinE = Mathf.Sin(elev);
                    // Slight inward neck taper at the very bottom rim for an authentic full-face shell.
                    float neckTaper = r == 0 ? 0.90f : (r == 1 ? 0.97f : 1.0f);
                    float rx = 0.132f * neckTaper;
                    float ry = 0.136f;
                    float chinBoost = (cosAz > 0.25f && sinE < -0.15f)
                        ? Mathf.Pow(cosAz, 1.4f) * Mathf.Clamp01((-sinE - 0.15f) / 0.65f) * 0.036f
                        : 0f;
                    float tailBoost = (cosAz < -0.3f && sinE > 0.1f) ? (-cosAz - 0.3f) * sinE * 0.026f : 0f;
                    float rz = ((cosAz >= 0f ? 0.142f : 0.148f) + chinBoost + tailBoost) * (cosAz > 0.2f ? 1f : neckTaper);
                    verts.Add(new Vector3(sinAz * cosE * rx, sinE * ry, cosAz * cosE * rz));
                }
            }
            int crownIdx = verts.Count;
            verts.Add(new Vector3(0f, 0.137f, -0.005f));

            AddLatheTriangles(tris, sides, rings, crownIdx, closeBottom: true, verts: verts);
            return FinalizeProceduralMesh("AuroraMotoHelmet", verts, tris);
        }

        private static Mesh CreateCurvedVisorMesh(string meshName, float minElevDeg, float maxElevDeg, float halfAzDeg, float rx, float ry, float rz)
        {
            // Smooth curved eye-level spherical shield visor hugging the front of scooter/motorcycle helmets.
            const int cols = 16;
            const int rows = 6;
            var verts = new List<Vector3>((rows + 1) * (cols + 1));
            var tris = new List<int>(rows * cols * 6);

            for (int r = 0; r <= rows; r++)
            {
                float v = r / (float)rows;
                float elev = Mathf.Lerp(minElevDeg, maxElevDeg, v) * Mathf.Deg2Rad;
                float cosE = Mathf.Cos(elev);
                float sinE = Mathf.Sin(elev);
                for (int c = 0; c <= cols; c++)
                {
                    float u = c / (float)cols;
                    float az = Mathf.Lerp(-halfAzDeg, halfAzDeg, u) * Mathf.Deg2Rad;
                    float x = Mathf.Sin(az) * cosE * rx;
                    float y = sinE * ry;
                    float z = Mathf.Cos(az) * cosE * rz;
                    verts.Add(new Vector3(x, y, z));
                }
            }

            int stride = cols + 1;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    int a = r * stride + c;
                    int b = a + 1;
                    int d = (r + 1) * stride + c;
                    int e = d + 1;
                    tris.Add(a); tris.Add(b); tris.Add(e);
                    tris.Add(a); tris.Add(e); tris.Add(d);
                }
            }

            return FinalizeProceduralMesh(meshName, verts, tris);
        }

        private static void AddLatheTriangles(List<int> tris, int sides, int rings, int crownIdx, bool closeBottom, List<Vector3> verts)
        {
            for (int r = 0; r < rings; r++)
            {
                int row0 = r * sides;
                int row1 = (r + 1) * sides;
                for (int j = 0; j < sides; j++)
                {
                    int jn = (j + 1) % sides;
                    // Outward winding in Unity LH coords: Cross(p01 - p00, p11 - p00) points outward.
                    tris.Add(row0 + j);
                    tris.Add(row0 + jn);
                    tris.Add(row1 + jn);

                    tris.Add(row0 + j);
                    tris.Add(row1 + jn);
                    tris.Add(row1 + j);
                }
            }
            int lastRow = rings * sides;
            for (int j = 0; j < sides; j++)
            {
                int jn = (j + 1) % sides;
                tris.Add(lastRow + j);
                tris.Add(lastRow + jn);
                tris.Add(crownIdx);
            }
            if (closeBottom)
            {
                // Subtle inward rim lip so shell looks thick from below instead of paper-thin.
                int rimStart = verts.Count;
                for (int j = 0; j < sides; j++)
                {
                    Vector3 outer = verts[j];
                    verts.Add(new Vector3(outer.x * 0.86f, outer.y + 0.008f, outer.z * 0.86f));
                }
                for (int j = 0; j < sides; j++)
                {
                    int jn = (j + 1) % sides;
                    tris.Add(j);
                    tris.Add(rimStart + jn);
                    tris.Add(jn);

                    tris.Add(j);
                    tris.Add(rimStart + j);
                    tris.Add(rimStart + jn);
                }
            }
        }

        private static Mesh FinalizeProceduralMesh(string meshName, List<Vector3> verts, List<int> tris)
        {
            var mesh = new Mesh { name = meshName, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material GetHelmetMaterial(int index)
        {
            if (helmetShellMaterials.TryGetValue(index, out Material mat) && mat != null) return mat;
            Shader s = Resources.Load<Shader>("Shaders/MetropolisCarBodyPBR")
                ?? Shader.Find("Metropolis/CarBodyPBR")
                ?? Shader.Find("Standard")
                ?? Shader.Find("Diffuse");
            mat = new Material(s)
            {
                name = "Mat_Aurora_Helmet_" + index,
                hideFlags = HideFlags.DontSave,
                color = HelmetPalette[index]
            };
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.88f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.24f);
            helmetShellMaterials[index] = mat;
            return mat;
        }

        private static void ReleaseSharedHelmetAssets()
        {
            foreach (Material mat in helmetShellMaterials.Values)
                if (mat != null) RoadsterQuickSetup.SafeDestroy(mat);
            helmetShellMaterials.Clear();

            if (sharedScooterVisorMaterial != null)
            {
                RoadsterQuickSetup.SafeDestroy(sharedScooterVisorMaterial);
                sharedScooterVisorMaterial = null;
            }
            if (sharedMotoVisorMaterial != null)
            {
                RoadsterQuickSetup.SafeDestroy(sharedMotoVisorMaterial);
                sharedMotoVisorMaterial = null;
            }
            if (sharedCyclingHelmetMesh != null)
            {
                RoadsterQuickSetup.SafeDestroy(sharedCyclingHelmetMesh);
                sharedCyclingHelmetMesh = null;
            }
            if (sharedScooterHelmetMesh != null)
            {
                RoadsterQuickSetup.SafeDestroy(sharedScooterHelmetMesh);
                sharedScooterHelmetMesh = null;
            }
            if (sharedMotoHelmetMesh != null)
            {
                RoadsterQuickSetup.SafeDestroy(sharedMotoHelmetMesh);
                sharedMotoHelmetMesh = null;
            }
            if (sharedScooterVisorMesh != null)
            {
                RoadsterQuickSetup.SafeDestroy(sharedScooterVisorMesh);
                sharedScooterVisorMesh = null;
            }
            if (sharedMotoVisorMesh != null)
            {
                RoadsterQuickSetup.SafeDestroy(sharedMotoVisorMesh);
                sharedMotoVisorMesh = null;
            }
        }

        internal void Dispose()
        {
            ActiveOwners.Remove(this);
            if (driver != null && driver.holder != null)
            {
                driver.holder.gameObject.SetActive(false);
                RoadsterQuickSetup.SafeDestroy(driver.holder.gameObject);
            }
            driver = null;

            for (int i = 0; i < passengers.Count; i++)
            {
                if (passengers[i] != null && passengers[i].holder != null)
                {
                    passengers[i].holder.gameObject.SetActive(false);
                    RoadsterQuickSetup.SafeDestroy(passengers[i].holder.gameObject);
                }
            }
            passengers.Clear();

            if (fallbackAnchorObj != null)
                RoadsterQuickSetup.SafeDestroy(fallbackAnchorObj.gameObject);

            if (ActiveOwners.Count == 0)
                ReleaseSharedHelmetAssets();
        }
    }
}
