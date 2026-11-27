using System;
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
                tip.rotation = Quaternion.LookRotation(tipForward, up) * tipCorrection;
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
            if (avatar.model == null) avatar.TrySelectDriver(AuroraDriverRoster.Selected);
            return avatar;
        }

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
            foreach (var skin in skins) skin.updateWhenOffscreen = true;
            model = candidate;
            head = candidateHead;
            headSkin = candidateHeadSkin;
            bodySkin = Array.Find(skins, skin => skin.name == asset.name + "_Body");
            leftGripShape = FindGripShape(bodySkin, swap ? "RightGrip" : "LeftGrip");
            rightGripShape = FindGripShape(bodySkin, swap ? "LeftGrip" : "RightGrip");
            headRest = head.localRotation;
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
            bool reversing = gear == "R";
            headAngles = Vector3.Lerp(headAngles, new Vector3(braking && speedKmh > 12f ? 4f : 0f,
                steer * 14f + (reversing ? -12f : 0f), -steer * 4f), 1f - Mathf.Exp(-10f * dt));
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
            leftArm.Solve(left, -transform.up - transform.right * .55f, yoke.forward, yoke.up);
            rightArm.Solve(Vector3.Lerp(right, shift, reach), -transform.up + transform.right * .5f,
                Vector3.Slerp(yoke.forward, transform.forward, reach), Vector3.Slerp(yoke.up, transform.up, reach));
            if (bodySkin != null)
            {
                if (leftGripShape >= 0) bodySkin.SetBlendShapeWeight(leftGripShape, 100f);
                if (rightGripShape >= 0) bodySkin.SetBlendShapeWeight(rightGripShape, Mathf.Lerp(100f, 45f, reach));
            }
        }
    }
}
