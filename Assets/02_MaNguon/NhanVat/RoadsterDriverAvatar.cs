using System;
using TeslaRoadster.UI;
using UnityEngine;

namespace TeslaRoadster.Vehicle
{
    [DisallowMultipleComponent]
    public sealed class RoadsterDriverAvatar : MonoBehaviour
    {
        public const string DriverRootName = "Tesla_Cockpit_Driver";
        public const float SeatCenterX = -.36f;
        public static readonly Vector3 DriverEyeLocalPosition = new Vector3(SeatCenterX, 1.005f, -.130f);

        private static readonly Vector3 SeatHip = new Vector3(SeatCenterX, .463f, .062f);
        private static readonly Vector3 LeftGrip = new Vector3(-.162f, .002f, -.006f);
        private static readonly Vector3 RightGrip = new Vector3(.162f, .002f, -.006f);
        private static readonly Vector3 LeftFoot = new Vector3(-.565f, .325f, .417f);

        private Transform cockpit;
        private RoadsterCabinDetail detail;
        private Transform model, head;
        private SkinnedMeshRenderer headSkin;
        private SkinnedMeshRenderer bodySkin;
        private int leftGripShape = -1, rightGripShape = -1;
        private Limb leftArm, rightArm, leftLeg, rightLeg;
        private Quaternion headRest;
        private int activeDriver = -1;
        private bool firstPerson;
        private Vector3 headAngles;
        private float brakeBlend;
        private string currentGear = "P";
        private float gearTime = 1f;
        private float leverFrom, leverTarget, leverPosition;
        private AuroraAccessPoint seat;
        private Rigidbody vehicleBody;
        private Transform spine, chest, hips;
        private Quaternion spineRest, chestRest;
        private Vector3 hipsRestPosition, lastVelocity, lastBodyPosition, torsoAngles, torsoVelocity;
        private bool inertiaInitialized;

        private sealed class Limb
        {
            private readonly Transform upper, lower, tip;
            private readonly Quaternion upperRest, lowerRest, tipCorrection;
            private readonly float upperLength, lowerLength;

            public Limb(Transform upper, Transform lower, Transform tip, Transform frame, bool arm)
            {
                this.upper = upper;
                this.lower = lower;
                this.tip = tip;
                upperRest = upper.localRotation;
                lowerRest = lower.localRotation;
                upperLength = Vector3.Distance(upper.position, lower.position);
                lowerLength = Vector3.Distance(lower.position, tip.position);
                Vector3 restDirection = arm ? tip.position - lower.position : frame.forward;
                tipCorrection = Quaternion.Inverse(Quaternion.LookRotation(restDirection, frame.up)) * tip.rotation;
            }

            public void Solve(Vector3 target, Vector3 pole, Vector3 tipForward, Vector3 up)
            {
                upper.localRotation = upperRest;
                lower.localRotation = lowerRest;
                Vector3 origin = upper.position;
                Vector3 delta = target - origin;
                if (delta.sqrMagnitude < .00001f) return;
                Vector3 direction = delta.normalized;
                float distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(upperLength - lowerLength) + .008f,
                    upperLength + lowerLength - .003f);
                float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
                float lift = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
                Vector3 bend = Vector3.ProjectOnPlane(pole, direction).normalized;
                if (bend.sqrMagnitude < .01f) bend = Vector3.ProjectOnPlane(up, direction).normalized;
                Vector3 joint = origin + direction * along + bend * lift;
                Vector3 endpoint = origin + direction * distance;
                upper.rotation = Quaternion.FromToRotation(lower.position - origin, joint - origin) * upper.rotation;
                lower.rotation = Quaternion.FromToRotation(tip.position - lower.position, endpoint - lower.position) * lower.rotation;
                if (tipForward.sqrMagnitude > 1e-6f)
                {
                    Vector3 safeUp = up.sqrMagnitude > 1e-6f ? up : Vector3.up;
                    if (Mathf.Abs(Vector3.Dot(tipForward.normalized, safeUp.normalized)) > 0.995f)
                        safeUp = Vector3.Cross(tipForward, Vector3.right);
                    if (safeUp.sqrMagnitude < 1e-6f) safeUp = Vector3.up;
                    tip.rotation = Quaternion.LookRotation(tipForward, safeUp) * tipCorrection;
                }
            }
        }

        public static RoadsterDriverAvatar Ensure(Transform vehicleRoot)
        {
            if (vehicleRoot == null) return null;
            Transform interior = vehicleRoot.Find("Tesla_Cockpit_Interior");
            if (interior == null) return null;
            Transform target = interior.Find(DriverRootName);
            if (target == null)
            {
                target = new GameObject(DriverRootName) { hideFlags = HideFlags.DontSave }.transform;
                target.SetParent(interior, false);
            }
            if (!target.TryGetComponent(out RoadsterDriverAvatar avatar))
                avatar = target.gameObject.AddComponent<RoadsterDriverAvatar>();
            avatar.cockpit = interior;
            avatar.detail = interior.GetComponent<RoadsterCabinDetail>();
            avatar.vehicleBody = vehicleRoot.GetComponent<Rigidbody>();
            if (avatar.model == null) avatar.TrySelectDriver(AuroraDriverRoster.Selected);
            return avatar;
        }

        internal int ActiveDriverIndex => model != null ? activeDriver : AuroraDriverRoster.Selected;

        internal bool TrySelectDriver(int index)
        {
            if (model != null && activeDriver == index) return true;
            GameObject asset = AuroraDriverRoster.LoadModel(index);
            if (asset == null) return false;

            Transform candidate = Instantiate(asset, transform, false).transform;
            candidate.name = AuroraDriverRoster.Drivers[index].Model;
            candidate.gameObject.hideFlags = HideFlags.DontSave;
            candidate.localRotation = Quaternion.Euler(-9f, 0f, 0f) * candidate.localRotation;
            candidate.localScale *= AuroraDriverRoster.Drivers[index].SeatedScale;
            var parts = candidate.GetComponentsInChildren<Transform>(true);
            Transform Bone(string name) => Array.Find(parts, part => part.name == name);
            Transform hips = Bone("Hips");
            Transform candidateHead = Bone("Head");
            var skins = candidate.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var candidateHeadSkin = Array.Find(skins, skin => skin.name == asset.name + "_Head");
            if (hips == null || candidateHead == null || candidateHeadSkin == null ||
                Bone("LeftHand") == null || Bone("RightHand") == null || Bone("LeftFoot") == null || Bone("RightFoot") == null)
            {
                RoadsterQuickSetup.SafeDestroy(candidate.gameObject);
                return false;
            }

            candidate.position += transform.TransformPoint(SeatHip) - hips.position;
            bool swap = transform.InverseTransformPoint(Bone("LeftHand").position).x >
                transform.InverseTransformPoint(Bone("RightHand").position).x;
            Limb Bind(bool left, bool arm)
            {
                string side = left != swap ? "Left" : "Right";
                return new Limb(Bone(side + (arm ? "UpperArm" : "UpperLeg")),
                    Bone(side + (arm ? "LowerArm" : "LowerLeg")),
                    Bone(side + (arm ? "Hand" : "Foot")), transform, arm);
            }
            leftArm = Bind(true, true);
            rightArm = Bind(false, true);
            leftLeg = Bind(true, false);
            rightLeg = Bind(false, false);

            if (model != null)
            {
                model.gameObject.SetActive(false);
                RoadsterQuickSetup.SafeDestroy(model.gameObject);
            }
            foreach (Transform part in parts) part.gameObject.layer = cockpit.gameObject.layer;
            foreach (var skin in skins) skin.updateWhenOffscreen = false;
            model = candidate;
            head = candidateHead;
            headSkin = candidateHeadSkin;
            bodySkin = Array.Find(skins, skin => skin.name == asset.name + "_Body");
            if (bodySkin != null) bodySkin.updateWhenOffscreen = firstPerson;
            leftGripShape = FindGripShape(bodySkin, swap ? "RightGrip" : "LeftGrip");
            rightGripShape = FindGripShape(bodySkin, swap ? "LeftGrip" : "RightGrip");
            headRest = head.localRotation;
            spine = Bone("Spine");
            chest = Bone("Chest");
            this.hips = hips;
            spineRest = spine != null ? spine.localRotation : Quaternion.identity;
            chestRest = chest != null ? chest.localRotation : Quaternion.identity;
            hipsRestPosition = hips.localPosition;
            inertiaInitialized = false;
            torsoAngles = torsoVelocity = Vector3.zero;
            headSkin.enabled = !firstPerson;
            activeDriver = index;
            currentGear = "P";
            gearTime = .82f;
            leverFrom = leverTarget = leverPosition = 0f;
            UpdatePose(0f, 0f, 0f, false, "P");
            return true;
        }

        public void SetFirstPersonMode(bool firstPerson)
        {
            this.firstPerson = firstPerson;
            if (headSkin != null) headSkin.enabled = !firstPerson;
            if (bodySkin != null) bodySkin.updateWhenOffscreen = firstPerson;
        }

        internal void SetSeat(AuroraAccessPoint next, Vector3 offset)
        {
            seat = next;
            transform.localPosition = offset;
            headAngles = Vector3.zero;
            inertiaInitialized = false;
            torsoAngles = torsoVelocity = Vector3.zero;
            UpdatePose(0f, 0f, 0f, false, "P");
        }

        private static int FindGripShape(SkinnedMeshRenderer skin, string suffix)
        {
            if (skin == null || skin.sharedMesh == null) return -1;
            for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                if (skin.sharedMesh.GetBlendShapeName(i).EndsWith(suffix, StringComparison.Ordinal)) return i;
            return -1;
        }

        public void UpdatePose(float steer, float speedKmh, float throttle, bool braking, string gear)
        {
            if (model == null || detail == null || detail.SteeringYoke == null) return;

            float dt = Mathf.Min(Time.deltaTime, .05f);
            UpdateBodyMotion(dt);
            if (seat != AuroraAccessPoint.Driver)
            {
                PosePassenger();
                return;
            }
            bool reversing = gear == "R";
            float breathNod = speedKmh < 2f ? Mathf.Sin(Time.time * 1.8f) * .85f : 0f;
            float gPitch = (braking && speedKmh > 12f ? 3f : -Mathf.Clamp01(throttle) * 1.2f) + torsoAngles.x * .35f;
            float speedLean = Mathf.Clamp01(speedKmh / 55f);
            float headYaw = steer * Mathf.Lerp(14f, 20f, speedLean) + (reversing ? -14f : 0f);
            float headRoll = -steer * Mathf.Lerp(2.5f, 4.2f, speedLean) - torsoAngles.z * .35f;
            headAngles = Vector3.Lerp(headAngles, new Vector3(gPitch + breathNod,
                headYaw, headRoll), 1f - Mathf.Exp(-10f * dt));
            head.rotation = transform.rotation * Quaternion.Euler(headAngles) * Quaternion.Inverse(transform.rotation)
                * (head.parent.rotation * headRest);

            brakeBlend = Mathf.Lerp(brakeBlend, braking ? 1f : 0f, 1f - Mathf.Exp(-17f * dt));
            Vector3 pedal = Vector3.Lerp(detail.GetPedalContact(false), detail.GetPedalContact(true), brakeBlend);
            float depression = Mathf.Lerp(Mathf.Clamp01(throttle), 1f, brakeBlend);
            Vector3 ankle = pedal + transform.TransformVector(new Vector3(0f, -.046f, -.11f - .028f * (1f - depression)));
            leftLeg.Solve(transform.TransformPoint(LeftFoot), transform.up - transform.right * .22f, transform.forward, transform.up);
            rightLeg.Solve(ankle, transform.up + transform.right * .16f, transform.forward, transform.up);

            if (currentGear != gear)
            {
                currentGear = gear;
                gearTime = 0f;
                leverFrom = leverPosition;
                leverTarget = gear == "R" ? -1f : gear == "D" ? 1f : 0f;
            }
            gearTime = Mathf.Min(.82f, gearTime + dt);
            float reach = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, .24f, gearTime))
                * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.48f, .82f, gearTime)));
            leverPosition = Mathf.SmoothStep(leverFrom, leverTarget, Mathf.InverseLerp(.24f, .48f, gearTime));
            detail.SetSelectorTravel(leverPosition);

            Transform yoke = detail.SteeringYoke;
            Vector3 left = yoke.TransformPoint(LeftGrip) - yoke.forward * .042f;
            Vector3 right = yoke.TransformPoint(RightGrip) - yoke.forward * .042f;
            Vector3 shift = detail.SelectorGrip - transform.forward * .034f - transform.right * .012f;
            float clampedSteer = Mathf.Clamp(steer, -1f, 1f);
            Vector3 leftPole = -transform.up - transform.right * (0.55f + Mathf.Max(0f, -clampedSteer) * 0.24f)
                + transform.forward * (clampedSteer * 0.16f);
            Vector3 rightPole = -transform.up + transform.right * (0.50f + Mathf.Max(0f, clampedSteer) * 0.24f)
                - transform.forward * (clampedSteer * 0.16f);
            Vector3 rightForward = SafeUnitBlend(yoke.forward, transform.forward, reach, transform.forward);
            Vector3 rightUp = SafeUnitBlend(yoke.up, transform.up, reach, transform.up);
            leftArm.Solve(left, leftPole, yoke.forward, yoke.up);
            rightArm.Solve(Vector3.Lerp(right, shift, reach), rightPole, rightForward, rightUp);
            if (bodySkin != null)
            {
                if (leftGripShape >= 0) bodySkin.SetBlendShapeWeight(leftGripShape, 100f);
                if (rightGripShape >= 0) bodySkin.SetBlendShapeWeight(rightGripShape, Mathf.Lerp(100f, 45f, reach));
            }
        }

        private static Vector3 SafeUnitBlend(Vector3 a, Vector3 b, float t, Vector3 fallback)
        {
            if (t <= 0.0001f) return a.sqrMagnitude > 1e-6f ? a.normalized : fallback;
            if (t >= 0.9999f) return b.sqrMagnitude > 1e-6f ? b.normalized : fallback;
            Vector3 blended = Vector3.Dot(a, b) < -0.5f
                ? Vector3.Lerp(a, b, t)
                : Vector3.Slerp(a, b, t);
            return blended.sqrMagnitude > 1e-6f ? blended.normalized : fallback;
        }

        private void UpdateBodyMotion(float dt)
        {
            if (dt <= 0f) return;
            bool natural = !AuroraGameSettings.HasInstance || AuroraGameSettings.Instance.NaturalCharacterMotion;
            Vector3 acceleration = Vector3.zero;
            if (vehicleBody != null)
            {
                Vector3 velocity = vehicleBody.linearVelocity;
                bool continuous = inertiaInitialized && dt > .0001f &&
                    (vehicleBody.position - lastBodyPosition).sqrMagnitude < 144f;
                if (continuous && !vehicleBody.isKinematic)
                    acceleration = transform.InverseTransformDirection((velocity - lastVelocity) / dt);
                lastVelocity = velocity;
                lastBodyPosition = vehicleBody.position;
                inertiaInitialized = true;
                if (!continuous) torsoAngles = torsoVelocity = Vector3.zero;
            }
            Vector3 target = natural ? new Vector3(Mathf.Clamp(-acceleration.z * .38f, -4.5f, 6f),
                0f, Mathf.Clamp(acceleration.x * .40f, -6f, 6f)) : Vector3.zero;
            if (dt > 0f) torsoAngles = Vector3.SmoothDamp(torsoAngles, target, ref torsoVelocity, .16f, 65f, dt);
            float breath = natural ? Mathf.Sin(Time.time * 1.7f) : 0f;
            ApplyTorso(spine, spineRest, torsoAngles * .44f + Vector3.right * (breath * .32f));
            ApplyTorso(chest, chestRest, torsoAngles * .56f + Vector3.right * (breath * .50f));
            if (hips != null)
                hips.localPosition = hipsRestPosition + hips.parent.InverseTransformVector(transform.up * (breath * .0018f));
        }

        private void ApplyTorso(Transform bone, Quaternion rest, Vector3 angles)
        {
            if (bone == null) return;
            bone.localRotation = rest;
            bone.rotation = transform.rotation * Quaternion.Euler(angles) * Quaternion.Inverse(transform.rotation) * bone.rotation;
        }

        private void PosePassenger()
        {
            head.localRotation = headRest * Quaternion.Euler(Mathf.Sin(Time.time * 1.8f) * .7f, 0f, 0f);
            bool rear = seat == AuroraAccessPoint.RearLeft || seat == AuroraAccessPoint.RearRight;
            float toeZ = rear ? .28f : .49f;
            float soleY = rear ? .245f : .30f;
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                Limb leg = i == 0 ? leftLeg : rightLeg;
                Limb arm = i == 0 ? leftArm : rightArm;
                leg.Solve(transform.TransformPoint(new Vector3(SeatCenterX + side * .14f, soleY, toeZ)),
                    transform.up + transform.right * (side * .14f), transform.forward, transform.up);
                arm.Solve(transform.TransformPoint(new Vector3(SeatCenterX + side * .147f, .567f, .265f)),
                    -transform.up + transform.right * (side * .55f), transform.forward, transform.up);
            }
            if (bodySkin == null) return;
            if (leftGripShape >= 0) bodySkin.SetBlendShapeWeight(leftGripShape, 22f);
            if (rightGripShape >= 0) bodySkin.SetBlendShapeWeight(rightGripShape, 22f);
        }
    }
}
