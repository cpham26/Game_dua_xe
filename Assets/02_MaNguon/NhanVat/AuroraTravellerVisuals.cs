using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;

namespace TeslaRoadster.UI
{
    internal enum HumanActivityMode
    {
        Walk,
        CheckPhone,
        TakePhoto,
        Chatting,
        Sitting,
        Exercising
    }

    internal sealed class AuroraTravellerVisuals
    {
        private struct Joint
        {
            internal Transform bone;
            internal Quaternion rest;
            internal Vector3 axis;

            internal Joint(Transform part, Vector3 worldAxis, Quaternion neutral)
            {
                bone = part;
                rest = neutral;
                axis = part.parent.InverseTransformDirection(worldAxis);
            }

            internal void Rotate(float degrees)
            {
                if (bone != null) bone.localRotation = Quaternion.AngleAxis(degrees, axis) * rest;
            }
        }

        private struct DualJoint
        {
            internal Transform bone;
            internal Quaternion rest;
            internal Vector3 yawAxis, pitchAxis;

            internal DualJoint(Transform part, Vector3 worldUp, Vector3 worldRight)
            {
                bone = part;
                if (part != null && part.parent != null)
                {
                    rest = part.localRotation;
                    yawAxis = part.parent.InverseTransformDirection(worldUp).normalized;
                    pitchAxis = part.parent.InverseTransformDirection(worldRight).normalized;
                }
                else
                {
                    rest = Quaternion.identity;
                    yawAxis = Vector3.up;
                    pitchAxis = Vector3.right;
                }
            }

            internal void Apply(float yawDeg, float pitchDeg)
                => Apply(yawDeg, pitchDeg, 0f);

            internal void Apply(float yawDeg, float pitchDeg, float rollDeg)
            {
                if (bone == null) return;
                bone.localRotation = Quaternion.AngleAxis(yawDeg, yawAxis) * Quaternion.AngleAxis(pitchDeg, pitchAxis)
                    * Quaternion.AngleAxis(rollDeg, Vector3.Cross(pitchAxis, yawAxis)) * rest;
            }
        }

        private sealed class LegContact
        {
            private readonly Transform thigh, shin, foot;
            private readonly Vector3 restFoot;
            private readonly Quaternion restFootRotation;
            private readonly float thighLength, shinLength;
            private readonly RaycastHit[] groundHits = new RaycastHit[12];
            private Vector3 plantedPosition, groundNormal = Vector3.up;
            private bool wasPlanted, hasGround;
            private float heightOffset;

            internal float HeightOffset => hasGround ? heightOffset : 0f;
            internal Vector3 Position => foot != null ? foot.position : Vector3.zero;

            internal LegContact(Transform root, Transform thigh, Transform shin, Transform foot)
            {
                this.thigh = thigh;
                this.shin = shin;
                this.foot = foot;
                if (thigh == null || shin == null || foot == null) return;
                restFoot = root.InverseTransformPoint(foot.position);
                restFootRotation = Quaternion.Inverse(root.rotation) * foot.rotation;
                thighLength = Vector3.Distance(thigh.position, shin.position);
                shinLength = Vector3.Distance(shin.position, foot.position);
            }

            internal void Place(Transform root, float travel, float lift, float pitch, float weight, bool planted, float dt)
            {
                if (thighLength < .04f || shinLength < .04f || weight <= .001f) return;
                Vector3 hip = thigh.position;
                Vector3 target = root.TransformPoint(restFoot + new Vector3(0f, lift, travel));
                if (planted && (!wasPlanted || Vector3.ProjectOnPlane(plantedPosition - target, Vector3.up).sqrMagnitude > .65f * .65f))
                    plantedPosition = target;
                if (planted)
                {
                    target.x = plantedPosition.x;
                    target.z = plantedPosition.z;
                }
                wasPlanted = planted;
                Vector3 probe = target;
                probe.y = root.position.y + .60f;
                int count = Physics.RaycastNonAlloc(probe, Vector3.down, groundHits, 1.2f, ~0, QueryTriggerInteraction.Ignore);
                float nearest = float.PositiveInfinity;
                Vector3 surface = default, normal = Vector3.up;
                for (int h = 0; h < count; h++)
                {
                    RaycastHit hit = groundHits[h];
                    if (hit.collider == null || hit.collider.transform.IsChildOf(root) || hit.normal.y < .65f || hit.distance >= nearest) continue;
                    nearest = hit.distance;
                    surface = hit.point;
                    normal = hit.normal;
                }
                hasGround = count < groundHits.Length && !float.IsPositiveInfinity(nearest);
                float targetOffset = hasGround ? Mathf.Clamp(surface.y - root.position.y, -.32f, .32f) : 0f;
                heightOffset = Mathf.MoveTowards(heightOffset, targetOffset, dt * 3.5f);
                groundNormal = Vector3.Slerp(groundNormal, hasGround ? normal : Vector3.up, 1f - Mathf.Exp(-20f * dt));
                // Roll around the heel/toe contact rather than rotating the shoe through the road.
                float soleClearance = planted ? Mathf.Sin(Mathf.Abs(pitch) * Mathf.Deg2Rad) * (pitch > 0f ? .13f : .055f) : 0f;
                target.y += heightOffset + soleClearance;
                Vector3 delta = target - hip;
                float reach = delta.magnitude;
                if (reach <= .001f) return;
                Vector3 direction = delta / reach;
                reach = Mathf.Clamp(reach, Mathf.Abs(thighLength - shinLength) + .005f, thighLength + shinLength - .004f);
                Vector3 kneeForward = Vector3.ProjectOnPlane(root.forward, direction).normalized;
                if (kneeForward.sqrMagnitude < .01f) kneeForward = Vector3.ProjectOnPlane(root.up, direction).normalized;
                float kneeAlong = (thighLength * thighLength - shinLength * shinLength + reach * reach) / (2f * reach);
                Vector3 kneeOffset = direction * kneeAlong + kneeForward * Mathf.Sqrt(Mathf.Max(0f, thighLength * thighLength - kneeAlong * kneeAlong));

                Aim(thigh, shin, kneeOffset, weight);
                Aim(shin, foot, hip + direction * reach - shin.position, weight);
                foot.rotation = Quaternion.Slerp(foot.rotation,
                    Quaternion.FromToRotation(root.up, groundNormal) * root.rotation * Quaternion.AngleAxis(pitch, Vector3.right) * restFootRotation, weight);
            }

            internal void Release()
            {
                wasPlanted = hasGround = false;
                heightOffset = 0f;
                groundNormal = Vector3.up;
            }

            private static void Aim(Transform joint, Transform end, Vector3 direction, float weight)
            {
                Quaternion correction = Quaternion.FromToRotation(end.position - joint.position, direction);
                joint.rotation = Quaternion.Slerp(Quaternion.identity, correction, weight) * joint.rotation;
            }
        }

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly MaterialPropertyBlock SharedBlock = new MaterialPropertyBlock();
        private static readonly Color[] OutfitTints =
        {
            new Color(1.00f, 1.00f, 1.00f, 1f),
            new Color(0.84f, 0.92f, 1.04f, 1f),
            new Color(1.04f, 0.88f, 0.82f, 1f),
            new Color(0.86f, 0.98f, 0.88f, 1f),
            new Color(0.98f, 0.94f, 0.80f, 1f),
            new Color(0.90f, 0.85f, 1.02f, 1f),
            new Color(0.82f, 0.94f, 0.96f, 1f),
            new Color(0.95f, 0.86f, 0.90f, 1f)
        };
        private static Mesh sharedCubeMesh;
        private static Mesh sharedUmbrellaCanopyMesh;
        private static Material sharedBrakeMaterial;
        private static Material sharedSignalMaterial;
        private static Material sharedHeadlightMaterial;
        private static Material sharedTailRunMaterial;
        private static Material sharedTrafficGlassMaterial;
        private static Material sharedTrafficGlassLightMaterial;
        private static Material sharedUmbrellaStickMaterial;
        private static Material sharedPhoneBodyMaterial;
        private static Material sharedPhoneScreenMaterial;
        private static readonly Dictionary<int, Material> UmbrellaCanopyMaterials = new Dictionary<int, Material>();
        private static readonly Color[] UmbrellaColors =
        {
            new Color(0.14f, 0.28f, 0.44f),
            new Color(0.68f, 0.22f, 0.22f),
            new Color(0.18f, 0.46f, 0.40f),
            new Color(0.24f, 0.26f, 0.30f),
            new Color(0.80f, 0.62f, 0.22f),
            new Color(0.46f, 0.30f, 0.52f)
        };
        private static readonly Color[] CivilianCarPaints =
        {
            new Color(0.90f, 0.92f, 0.94f), // Pearl White
            new Color(0.72f, 0.76f, 0.81f), // Liquid Silver
            new Color(0.18f, 0.21f, 0.26f), // Gunmetal Graphite
            new Color(0.09f, 0.24f, 0.56f), // Sapphire Blue
            new Color(0.76f, 0.11f, 0.13f), // Crimson Red
            new Color(0.08f, 0.44f, 0.42f), // Aurora Teal
            new Color(0.74f, 0.34f, 0.14f), // Burnt Copper
            new Color(0.12f, 0.38f, 0.22f), // British Racing Green
            new Color(0.88f, 0.64f, 0.10f), // Sunburst Yellow
            new Color(0.44f, 0.48f, 0.54f), // Titanium Grey
            new Color(0.08f, 0.09f, 0.12f), // Obsidian Black
            new Color(0.20f, 0.48f, 0.74f)  // Coastal Blue
        };
        private static readonly HashSet<AuroraTravellerVisuals> IndicatorOwners = new HashSet<AuroraTravellerVisuals>();
        private static readonly HashSet<AuroraTravellerVisuals> TrafficMaterialOwners = new HashSet<AuroraTravellerVisuals>();
        private static readonly Dictionary<string, Material> TrafficPbrMaterials = new Dictionary<string, Material>(StringComparer.Ordinal);
        private static Shader cachedTrafficBodyShader;
        private static Shader cachedTrafficGlassShader;
        private static Shader cachedTrafficWheelShader;
        private static Shader cachedTrafficStandardShader;
        private static int indicatorAssetGeneration;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            foreach (AuroraTravellerVisuals owner in IndicatorOwners) owner.OnIndicatorAssetsReset();
            IndicatorOwners.Clear();
            TrafficMaterialOwners.Clear();
            Material brake = sharedBrakeMaterial;
            Material signal = sharedSignalMaterial;
            Material headlight = sharedHeadlightMaterial;
            Material tailRun = sharedTailRunMaterial;
            sharedBrakeMaterial = null;
            sharedSignalMaterial = null;
            sharedHeadlightMaterial = null;
            sharedTailRunMaterial = null;
            DestroySharedMaterial(brake);
            DestroySharedMaterial(signal);
            DestroySharedMaterial(headlight);
            DestroySharedMaterial(tailRun);
            ReleaseSharedTrafficMaterials();
            DestroySharedMaterial(sharedUmbrellaStickMaterial);
            DestroySharedMaterial(sharedPhoneBodyMaterial);
            DestroySharedMaterial(sharedPhoneScreenMaterial);
            sharedUmbrellaStickMaterial = sharedPhoneBodyMaterial = sharedPhoneScreenMaterial = null;
            foreach (Material m in UmbrellaCanopyMaterials.Values) DestroySharedMaterial(m);
            UmbrellaCanopyMaterials.Clear();
            if (sharedUmbrellaCanopyMesh != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(sharedUmbrellaCanopyMesh);
                else UnityEngine.Object.DestroyImmediate(sharedUmbrellaCanopyMesh);
                sharedUmbrellaCanopyMesh = null;
            }
            sharedCubeMesh = null;
            indicatorAssetGeneration++;
        }

        private readonly Transform modelRoot, motionRoot;
        private readonly Joint[] wheels, legs, knees, arms, forearms, feet;
        private readonly LegContact[] contacts;
        private readonly float[] wheelRadius, wheelSpin;
        private readonly Vector3[] wheelSteeringAxes;
        private readonly Transform hipsBone;
        private readonly Vector3 hipsRestPos, hipsUpLocal, hipsRightLocal;
        private readonly Vector3 modelRestPos;
        private readonly Quaternion modelRestRot;
        private DualJoint hipsRot, spineRot, chestRot, neckRot, headRot;
        private float wheelSteering;
        private float phase, activity, breathPhase, idleSwayPhase, runningBlend, footContactWeight;
        private float lookYawCurrent, lookPitchCurrent, lookYawTarget, lookPitchTarget;
        private float rainShieldBlend, waveBlend, startleBlend;
        private float bodyPitchCurrent, bodyRollCurrent, bodyDriftCurrent;
        private float strideCycle = 1.40f;
        private float pelvisGroundOffset, landingCompression, landingVelocity, verticalMotion;
        private float turnLean, previousHeading, motionLean;
        private bool headingInitialized;
        private Vector3 previousVelocity, previousPosition;
        private MeshRenderer brakeLeft, brakeRight, signalLeft, signalRight;
        private MeshRenderer headlightLeft, headlightRight, frontSignalLeft, frontSignalRight, tailRunLeft, tailRunRight;
        private bool lastBrakeLit, lastLeftLit, lastRightLit, lastHeadlightsOn, indicatorsVisible;
        private bool ownsIndicatorAssets;
        private int ownedIndicatorGeneration = -1;
        private HumanActivityMode humanActivityMode;
        private float activityModeTime;
        private Transform rightHandBone, umbrellaProp, phoneProp;
        private bool propLookedUp, holdingUmbrellaNow, holdingPhoneNow;
        private int umbrellaVariant;

        internal Vector3 HeadlightLocalPos { get; private set; }
        internal bool HasHeadlights { get; private set; }
        internal bool IsTwoWheeler { get; private set; }

        internal AuroraTravellerVisuals(Transform root, Transform model, bool walking)
        {
            motionRoot = root;
            modelRoot = model;
            modelRestPos = model != null ? model.localPosition : Vector3.zero;
            modelRestRot = model != null ? model.localRotation : Quaternion.identity;
            var transforms = model.GetComponentsInChildren<Transform>(true);
            if (walking)
            {
                legs = new Joint[2]; knees = new Joint[2]; arms = new Joint[2];
                forearms = new Joint[2]; feet = new Joint[2];
                contacts = new LegContact[2];
                hipsBone = Array.Find(transforms, t => t.name == "Hips");
                if (hipsBone != null && hipsBone.parent != null)
                {
                    hipsRestPos = hipsBone.localPosition;
                    hipsUpLocal = hipsBone.parent.InverseTransformVector(root.up);
                    hipsRightLocal = hipsBone.parent.InverseTransformVector(root.right);
                    hipsRot = new DualJoint(hipsBone, root.up, root.right);
                }
                spineRot = new DualJoint(Array.Find(transforms, t => t.name == "Spine"), root.up, root.right);
                chestRot = new DualJoint(Array.Find(transforms, t => t.name == "Chest"), root.up, root.right);
                neckRot = new DualJoint(Array.Find(transforms, t => t.name == "Neck"), root.up, root.right);
                headRot = new DualJoint(Array.Find(transforms, t => t.name == "Head"), root.up, root.right);

                for (int i = 0; i < 2; i++)
                {
                    string prefix = i == 0 ? "Left" : "Right";
                    void Bind(Joint[] targets, string suffix, bool relaxArm = false)
                    {
                        var part = Array.Find(transforms, t => t.name == prefix + suffix);
                        if (part == null) return;
                        var rest = part.localRotation;
                        if (relaxArm && part.childCount != 0)
                        {
                            Vector3 current = (part.GetChild(0).position - part.position).normalized;
                            Vector3 relaxed = (Vector3.down + Vector3.Project(current, root.right) * .25f).normalized;
                            Quaternion align = Quaternion.FromToRotation(current, relaxed);
                            rest = Quaternion.Inverse(part.parent.rotation) * align * part.rotation;
                        }
                        targets[i] = new Joint(part, root.right, rest);
                    }
                    Bind(legs, "UpperLeg");
                    Bind(knees, "LowerLeg");
                    Bind(feet, "Foot");
                    Bind(arms, "UpperArm", true);
                    Bind(forearms, "LowerArm");
                    contacts[i] = new LegContact(root, legs[i].bone, knees[i].bone, feet[i].bone);
                    arms[i].Rotate(0f);
                }
            }
            else
            {
                var pivots = new List<Joint>();
                var radii = new List<float>();
                var steeringAxes = new List<Vector3>();
                foreach (var part in transforms)
                {
                    if (!part.name.StartsWith("Wheel_", StringComparison.Ordinal)) continue;
                    pivots.Add(new Joint(part, root.right, part.localRotation));
                    radii.Add(Mathf.Clamp(root.InverseTransformPoint(part.position).y, .13f, .75f));
                    bool front = part.name.EndsWith("_FL", StringComparison.Ordinal) ||
                        part.name.EndsWith("_FR", StringComparison.Ordinal) || part.name.EndsWith("_F", StringComparison.Ordinal);
                    steeringAxes.Add(front ? part.parent.InverseTransformDirection(root.up) : Vector3.zero);
                }
                wheels = pivots.ToArray();
                wheelRadius = radii.ToArray();
                wheelSteeringAxes = steeringAxes.ToArray();
                wheelSpin = new float[wheels.Length];
            }
        }

        internal void SetCadenceScale(float scale, float seed)
        {
            strideCycle = 1.40f / Mathf.Clamp(scale, .85f, 1.20f);
            phase = Mathf.Repeat(seed * 1.67f, 2f * Mathf.PI);
            breathPhase = Mathf.Repeat(seed * 2.31f, 3f);
            idleSwayPhase = Mathf.Repeat(seed, 2f * Mathf.PI);
        }

        internal void ApplyOutfitTint(int variantIndex) => ApplyOutfitTint(modelRoot, variantIndex);

        internal static void ApplyOutfitTint(Transform root, int variantIndex)
        {
            if (root == null) return;
            Color tint = OutfitTints[((variantIndex % OutfitTints.Length) + OutfitTints.Length) % OutfitTints.Length];
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer renderer = renderers[r];
                if (renderer == null) continue;
                Material[] mats = renderer.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || !mat.HasProperty(ColorId)) continue;
                    string matName = mat.name;
                    if (mats.Length > 1 && IsBodyPartMaterial(matName)) continue;
                    Color baseCol = mat.GetColor(ColorId);
                    SharedBlock.Clear();
                    SharedBlock.SetColor(ColorId, new Color(
                        Mathf.Clamp01(baseCol.r * tint.r),
                        Mathf.Clamp01(baseCol.g * tint.g),
                        Mathf.Clamp01(baseCol.b * tint.b),
                        baseCol.a));
                    renderer.SetPropertyBlock(SharedBlock, m);
                }
            }
        }

        private static bool IsBodyPartMaterial(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("skin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("eye", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("brow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("lash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("acc", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("aurorapbr_skin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("aurorapbr_eye", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("aurorapbr_hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("aurorapbr_brow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("aurorapbr_lash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("aurorapbr_shoe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("aurorapbr_acc", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("shoe", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private struct VehicleLampLayout
        {
            public bool twoWheeler;
            public Vector3 headPos;
            public Vector2 headSize;
            public Vector3 frontSigPos;
            public Vector2 frontSigSize;
            public Vector3 tailPos;
            public Vector2 tailSize;
            public Vector3 rearSigPos;
            public Vector2 rearSigSize;
        }

        private static VehicleLampLayout GetVehicleLampLayout(string modelName, Vector3 boxCenter, float halfWidth, float halfLength, float height)
        {
            switch (modelName)
            {
                case "Sedan":
                case "Taxi":
                case "PoliceCar":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.585f, 0.695f, 2.265f),
                        headSize = new Vector2(0.26f, 0.09f),
                        frontSigPos = new Vector3(0.72f, 0.695f, 2.255f),
                        frontSigSize = new Vector2(0.11f, 0.08f),
                        tailPos = new Vector3(0.56f, 0.695f, -2.265f),
                        tailSize = new Vector2(0.26f, 0.09f),
                        rearSigPos = new Vector3(0.73f, 0.695f, -2.255f),
                        rearSigSize = new Vector2(0.11f, 0.08f)
                    };
                case "Hatchback":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.58f, 0.66f, 2.04f),
                        headSize = new Vector2(0.26f, 0.08f),
                        frontSigPos = new Vector3(0.74f, 0.65f, 2.03f),
                        frontSigSize = new Vector2(0.10f, 0.07f),
                        tailPos = new Vector3(0.58f, 0.66f, -2.04f),
                        tailSize = new Vector2(0.26f, 0.08f),
                        rearSigPos = new Vector3(0.74f, 0.66f, -2.03f),
                        rearSigSize = new Vector2(0.10f, 0.07f)
                    };
                case "Coupe":
                case "Convertible":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.61f, 0.61f, 2.25f),
                        headSize = new Vector2(0.27f, 0.08f),
                        frontSigPos = new Vector3(0.77f, 0.60f, 2.24f),
                        frontSigSize = new Vector2(0.10f, 0.07f),
                        tailPos = new Vector3(0.60f, 0.61f, -2.25f),
                        tailSize = new Vector2(0.27f, 0.08f),
                        rearSigPos = new Vector3(0.77f, 0.61f, -2.24f),
                        rearSigSize = new Vector2(0.10f, 0.07f)
                    };
                case "Supercar":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.65f, 0.52f, 2.28f),
                        headSize = new Vector2(0.28f, 0.07f),
                        frontSigPos = new Vector3(0.82f, 0.51f, 2.27f),
                        frontSigSize = new Vector2(0.10f, 0.06f),
                        tailPos = new Vector3(0.64f, 0.53f, -2.28f),
                        tailSize = new Vector2(0.30f, 0.07f),
                        rearSigPos = new Vector3(0.82f, 0.53f, -2.27f),
                        rearSigSize = new Vector2(0.10f, 0.06f)
                    };
                case "Minivan":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.62f, 0.76f, 2.48f),
                        headSize = new Vector2(0.28f, 0.09f),
                        frontSigPos = new Vector3(0.80f, 0.75f, 2.47f),
                        frontSigSize = new Vector2(0.11f, 0.08f),
                        tailPos = new Vector3(0.62f, 0.76f, -2.48f),
                        tailSize = new Vector2(0.28f, 0.09f),
                        rearSigPos = new Vector3(0.80f, 0.76f, -2.47f),
                        rearSigSize = new Vector2(0.11f, 0.08f)
                    };
                case "Pickup":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.64f, 0.86f, 2.65f),
                        headSize = new Vector2(0.30f, 0.10f),
                        frontSigPos = new Vector3(0.82f, 0.85f, 2.64f),
                        frontSigSize = new Vector2(0.12f, 0.08f),
                        tailPos = new Vector3(0.64f, 0.86f, -2.65f),
                        tailSize = new Vector2(0.28f, 0.10f),
                        rearSigPos = new Vector3(0.82f, 0.86f, -2.64f),
                        rearSigSize = new Vector2(0.12f, 0.08f)
                    };
                case "Suv":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.625f, 0.845f, 2.435f),
                        headSize = new Vector2(0.28f, 0.09f),
                        frontSigPos = new Vector3(0.77f, 0.845f, 2.425f),
                        frontSigSize = new Vector2(0.12f, 0.08f),
                        tailPos = new Vector3(0.60f, 0.845f, -2.435f),
                        tailSize = new Vector2(0.28f, 0.09f),
                        rearSigPos = new Vector3(0.77f, 0.845f, -2.425f),
                        rearSigSize = new Vector2(0.12f, 0.08f)
                    };
                case "Ambulance":
                case "DeliveryVan":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.655f, 0.77f, 2.715f),
                        headSize = new Vector2(0.30f, 0.09f),
                        frontSigPos = new Vector3(0.81f, 0.77f, 2.705f),
                        frontSigSize = new Vector2(0.12f, 0.08f),
                        tailPos = new Vector3(0.63f, 0.77f, -2.715f),
                        tailSize = new Vector2(0.30f, 0.09f),
                        rearSigPos = new Vector3(0.81f, 0.77f, -2.705f),
                        rearSigSize = new Vector2(0.12f, 0.08f)
                    };
                case "Bus":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.79f, 1.07f, 5.325f),
                        headSize = new Vector2(0.36f, 0.10f),
                        frontSigPos = new Vector3(0.98f, 1.07f, 5.315f),
                        frontSigSize = new Vector2(0.14f, 0.09f),
                        tailPos = new Vector3(0.76f, 1.07f, -5.325f),
                        tailSize = new Vector2(0.36f, 0.10f),
                        rearSigPos = new Vector3(0.98f, 1.07f, -5.315f),
                        rearSigSize = new Vector2(0.14f, 0.09f)
                    };
                case "Truck":
                case "FireEngine":
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(0.78f, 1.04f, 4.225f),
                        headSize = new Vector2(0.34f, 0.10f),
                        frontSigPos = new Vector3(0.97f, 1.04f, 4.215f),
                        frontSigSize = new Vector2(0.14f, 0.09f),
                        tailPos = new Vector3(0.75f, 1.04f, -4.225f),
                        tailSize = new Vector2(0.34f, 0.10f),
                        rearSigPos = new Vector3(0.97f, 1.04f, -4.215f),
                        rearSigSize = new Vector2(0.14f, 0.09f)
                    };
                case "Motorcycle":
                    return new VehicleLampLayout
                    {
                        twoWheeler = true,
                        headPos = new Vector3(0f, 0.92f, 0.71f),
                        headSize = new Vector2(0.16f, 0.13f),
                        frontSigPos = new Vector3(0.14f, 0.89f, 0.66f),
                        frontSigSize = new Vector2(0.06f, 0.06f),
                        tailPos = new Vector3(0f, 0.63f, -0.845f),
                        tailSize = new Vector2(0.14f, 0.06f),
                        rearSigPos = new Vector3(0.13f, 0.63f, -0.835f),
                        rearSigSize = new Vector2(0.06f, 0.06f)
                    };
                case "Scooter":
                    return new VehicleLampLayout
                    {
                        twoWheeler = true,
                        headPos = new Vector3(0f, 0.92f, 0.655f),
                        headSize = new Vector2(0.15f, 0.12f),
                        frontSigPos = new Vector3(0.13f, 0.88f, 0.61f),
                        frontSigSize = new Vector2(0.06f, 0.06f),
                        tailPos = new Vector3(0f, 0.63f, -0.795f),
                        tailSize = new Vector2(0.13f, 0.06f),
                        rearSigPos = new Vector3(0.12f, 0.63f, -0.785f),
                        rearSigSize = new Vector2(0.06f, 0.06f)
                    };
                default:
                    float frontZ = boxCenter.z + halfLength * .94f;
                    float rearZ = boxCenter.z - halfLength * .94f;
                    float tailY = Mathf.Max(.40f, boxCenter.y - height * .06f);
                    float brakeX = Mathf.Max(.14f, halfWidth * .56f);
                    float signalX = Mathf.Max(.22f, halfWidth * .82f);
                    float brakeW = Mathf.Clamp(halfWidth * .32f, .10f, .34f);
                    float signalW = Mathf.Clamp(halfWidth * .20f, .07f, .22f);
                    return new VehicleLampLayout
                    {
                        headPos = new Vector3(brakeX, tailY, frontZ),
                        headSize = new Vector2(brakeW, .09f),
                        frontSigPos = new Vector3(signalX, tailY, frontZ),
                        frontSigSize = new Vector2(signalW, .09f),
                        tailPos = new Vector3(brakeX, tailY, rearZ),
                        tailSize = new Vector2(brakeW, .09f),
                        rearSigPos = new Vector3(signalX, tailY, rearZ),
                        rearSigSize = new Vector2(signalW, .09f)
                    };
            }
        }

        internal void InitVehicleIndicators(Transform root, Vector3 boxCenter, float halfWidth, float halfLength, float height) =>
            InitVehicleIndicatorsForModel(root, null, boxCenter, halfWidth, halfLength, height);

        internal void InitVehicleIndicatorsForModel(Transform root, string modelName, Vector3 boxCenter, float halfWidth, float halfLength, float height)
        {
            if (root == null) return;
            if (brakeLeft != null)
            {
                EnsureCurrentIndicatorAssets();
                return;
            }
            if (!EnsureSharedIndicatorAssets()) return;

            VehicleLampLayout layout = GetVehicleLampLayout(modelName, boxCenter, halfWidth, halfLength, height);
            IsTwoWheeler = layout.twoWheeler;
            HeadlightLocalPos = new Vector3(0f, layout.headPos.y, layout.headPos.z + 0.06f);
            HasHeadlights = true;

            if (layout.twoWheeler)
            {
                brakeLeft = CreateIndicatorPart(root, "BrakeLight_C", layout.tailPos,
                    new Vector3(layout.tailSize.x, layout.tailSize.y, .05f), sharedBrakeMaterial);
                tailRunLeft = CreateIndicatorPart(root, "TailRunLight_C", layout.tailPos,
                    new Vector3(layout.tailSize.x, layout.tailSize.y, .045f), sharedTailRunMaterial);
                headlightLeft = CreateIndicatorPart(root, "Headlight_C", layout.headPos,
                    new Vector3(layout.headSize.x, layout.headSize.y, .05f), sharedHeadlightMaterial);
            }
            else
            {
                brakeLeft = CreateIndicatorPart(root, "BrakeLight_L", new Vector3(-layout.tailPos.x, layout.tailPos.y, layout.tailPos.z),
                    new Vector3(layout.tailSize.x, layout.tailSize.y, .05f), sharedBrakeMaterial);
                brakeRight = CreateIndicatorPart(root, "BrakeLight_R", layout.tailPos,
                    new Vector3(layout.tailSize.x, layout.tailSize.y, .05f), sharedBrakeMaterial);
                tailRunLeft = CreateIndicatorPart(root, "TailRunLight_L", new Vector3(-layout.tailPos.x, layout.tailPos.y, layout.tailPos.z),
                    new Vector3(layout.tailSize.x, layout.tailSize.y, .045f), sharedTailRunMaterial);
                tailRunRight = CreateIndicatorPart(root, "TailRunLight_R", layout.tailPos,
                    new Vector3(layout.tailSize.x, layout.tailSize.y, .045f), sharedTailRunMaterial);
                headlightLeft = CreateIndicatorPart(root, "Headlight_L", new Vector3(-layout.headPos.x, layout.headPos.y, layout.headPos.z),
                    new Vector3(layout.headSize.x, layout.headSize.y, .05f), sharedHeadlightMaterial);
                headlightRight = CreateIndicatorPart(root, "Headlight_R", layout.headPos,
                    new Vector3(layout.headSize.x, layout.headSize.y, .05f), sharedHeadlightMaterial);
            }

            signalLeft = CreateIndicatorPart(root, "TurnSignal_L", new Vector3(-layout.rearSigPos.x, layout.rearSigPos.y, layout.rearSigPos.z),
                new Vector3(layout.rearSigSize.x, layout.rearSigSize.y, .05f), sharedSignalMaterial);
            signalRight = CreateIndicatorPart(root, "TurnSignal_R", layout.rearSigPos,
                new Vector3(layout.rearSigSize.x, layout.rearSigSize.y, .05f), sharedSignalMaterial);
            frontSignalLeft = CreateIndicatorPart(root, "TurnSignal_FL", new Vector3(-layout.frontSigPos.x, layout.frontSigPos.y, layout.frontSigPos.z),
                new Vector3(layout.frontSigSize.x, layout.frontSigSize.y, .05f), sharedSignalMaterial);
            frontSignalRight = CreateIndicatorPart(root, "TurnSignal_FR", layout.frontSigPos,
                new Vector3(layout.frontSigSize.x, layout.frontSigSize.y, .05f), sharedSignalMaterial);
            RegisterIndicatorOwner();
        }

        internal void UpdateIndicators(bool braking, int turnSignal, bool visible, float time) =>
            UpdateIndicatorsWithHeadlights(braking, turnSignal, visible, time, false);

        internal void UpdateIndicatorsWithHeadlights(bool braking, int turnSignal, bool visible, float time, bool headlightsOn)
        {
            if (brakeLeft == null) return;
            EnsureCurrentIndicatorAssets();
            if (!visible)
            {
                if (!indicatorsVisible) return;
                indicatorsVisible = false;
                SetRendererActive(brakeLeft, false);
                SetRendererActive(brakeRight, false);
                SetRendererActive(tailRunLeft, false);
                SetRendererActive(tailRunRight, false);
                SetRendererActive(headlightLeft, false);
                SetRendererActive(headlightRight, false);
                SetRendererActive(signalLeft, false);
                SetRendererActive(signalRight, false);
                SetRendererActive(frontSignalLeft, false);
                SetRendererActive(frontSignalRight, false);
                lastBrakeLit = lastLeftLit = lastRightLit = lastHeadlightsOn = false;
                return;
            }

            indicatorsVisible = true;
            bool blinkOn = turnSignal != 0 && Mathf.Repeat(time, .56f) < .28f;
            bool leftLit = blinkOn && turnSignal < 0;
            bool rightLit = blinkOn && turnSignal > 0;

            if (braking != lastBrakeLit || headlightsOn != lastHeadlightsOn)
            {
                lastBrakeLit = braking;
                SetRendererActive(brakeLeft, braking);
                SetRendererActive(brakeRight, braking);
                bool showTailRun = headlightsOn && !braking;
                SetRendererActive(tailRunLeft, showTailRun);
                SetRendererActive(tailRunRight, showTailRun);
            }
            if (headlightsOn != lastHeadlightsOn)
            {
                lastHeadlightsOn = headlightsOn;
                SetRendererActive(headlightLeft, headlightsOn);
                SetRendererActive(headlightRight, headlightsOn);
            }
            if (leftLit != lastLeftLit)
            {
                lastLeftLit = leftLit;
                SetRendererActive(signalLeft, leftLit);
                SetRendererActive(frontSignalLeft, leftLit);
            }
            if (rightLit != lastRightLit)
            {
                lastRightLit = rightLit;
                SetRendererActive(signalRight, rightLit);
                SetRendererActive(frontSignalRight, rightLit);
            }
        }

        private static void SetRendererActive(MeshRenderer renderer, bool active)
        {
            if (renderer != null && renderer.enabled != active) renderer.enabled = active;
        }

        internal void ApplyTrafficMaterialsAndPaint(string modelName, int colorSeed)
        {
            if (modelRoot == null) return;
            EnsureTrafficShaders();
            EnsureTrafficGlassMaterials();

            bool civilianPaint = modelName == "Sedan" || modelName == "Hatchback" || modelName == "Coupe" ||
                modelName == "Convertible" || modelName == "Supercar" || modelName == "Suv" ||
                modelName == "Minivan" || modelName == "Pickup" || modelName == "Scooter" ||
                modelName == "Motorcycle" || modelName == "Bicycle";
            bool sportGloss = modelName == "Supercar" || modelName == "Coupe" || modelName == "Convertible" || modelName == "Motorcycle";
            int paintIdx = ((colorSeed % CivilianCarPaints.Length) + CivilianCarPaints.Length) % CivilianCarPaints.Length;
            Color paint = CivilianCarPaints[paintIdx];

            bool assignedAny = false;
            var renderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer renderer = renderers[r];
                if (renderer == null) continue;
                Material[] mats = renderer.sharedMaterials;
                bool changed = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null) continue;
                    string matName = mat.name;
                    Material upgraded = ResolveTrafficMaterial(matName, mat, civilianPaint, sportGloss, paintIdx, paint);
                    if (upgraded != null && upgraded != mat)
                    {
                        mats[m] = upgraded;
                        changed = true;
                        assignedAny = true;
                    }
                }
                if (changed)
                {
                    renderer.sharedMaterials = mats;
                    renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;
                }
            }
            if (assignedAny) TrafficMaterialOwners.Add(this);
        }

        private static Material ResolveTrafficMaterial(string matName, Material original, bool civilianPaint, bool sportGloss, int paintIdx, Color civilianColor)
        {
            if (string.IsNullOrEmpty(matName)) return null;
            if (matName.IndexOf("glassLight", StringComparison.OrdinalIgnoreCase) >= 0)
                return sharedTrafficGlassLightMaterial;
            if (matName.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0)
                return sharedTrafficGlassMaterial;

            if (civilianPaint && IsCivilianBodyPaint(matName))
            {
                bool metallicShade = paintIdx == 1 || paintIdx == 2 || paintIdx == 3 || paintIdx == 9 || paintIdx == 11;
                float metal = sportGloss ? (metallicShade ? 0.54f : 0.44f) : (metallicShade ? 0.46f : 0.34f);
                float gloss = sportGloss ? 0.94f : 0.91f;
                string key = (sportGloss ? "PaintSport_" : "PaintCiv_") + paintIdx;
                return GetOrCreateBodyPaintMaterial(key, civilianColor, metal, gloss);
            }

            if (IsTrafficLiveryPaint(matName, out string liveryKey, out Color liveryColor, out float liveryMetal, out float liveryGloss))
            {
                Color baseCol = original.HasProperty(ColorId) ? original.GetColor(ColorId) : liveryColor;
                // Keep service/fleet livery hues rich and clearcoat-glossy (Police navy/pearl, Taxi ochre, Fire crimson, Bus teal).
                Color rich = Color.Lerp(baseCol, liveryColor, 0.55f);
                return GetOrCreateBodyPaintMaterial("Livery_" + liveryKey, rich, liveryMetal, liveryGloss);
            }

            if (matName.IndexOf("alloy", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateWheelPbrMaterial("Traffic_Alloy", new Color(0.84f, 0.87f, 0.91f), 0.90f, 0.88f);
            if (matName.IndexOf("steel", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateWheelPbrMaterial("Traffic_Steel", new Color(0.46f, 0.50f, 0.54f), 0.84f, 0.68f);
            if (matName.IndexOf("caliper", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateWheelPbrMaterial("Traffic_Caliper", new Color(0.84f, 0.12f, 0.12f), 0.68f, 0.84f);
            if (matName.IndexOf("rubber", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateWheelPbrMaterial("Traffic_Rubber", new Color(0.08f, 0.085f, 0.095f), 0.02f, 0.22f);
            if (matName.IndexOf("trim", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateStandardTrafficMaterial("Traffic_Trim", new Color(0.11f, 0.125f, 0.145f), 0.14f, 0.46f, default, false);
            if (matName.IndexOf("cabinDark", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateStandardTrafficMaterial("Traffic_CabinDark", new Color(0.14f, 0.155f, 0.175f), 0.04f, 0.22f, default, false);
            if (matName.IndexOf("leather", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateStandardTrafficMaterial("Traffic_Leather", new Color(0.42f, 0.26f, 0.16f), 0.04f, 0.38f, default, false);
            if (matName.IndexOf("wood", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateStandardTrafficMaterial("Traffic_Wood", new Color(0.46f, 0.30f, 0.18f), 0.02f, 0.30f, default, false);
            if (matName.IndexOf("lamp", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateStandardTrafficMaterial("Traffic_Lamp", new Color(0.96f, 0.94f, 0.88f), 0.18f, 0.94f, new Color(0.95f, 0.92f, 0.82f) * 0.45f, true);
            if (matName.IndexOf("red", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateStandardTrafficMaterial("Traffic_RedLens", new Color(0.72f, 0.07f, 0.07f), 0.18f, 0.92f, new Color(0.82f, 0.08f, 0.06f) * 0.35f, true);
            if (matName.IndexOf("blue", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateStandardTrafficMaterial("Traffic_BlueLens", new Color(0.08f, 0.34f, 0.84f), 0.18f, 0.92f, new Color(0.10f, 0.42f, 0.95f) * 0.35f, true);
            if (matName.IndexOf("orange", StringComparison.OrdinalIgnoreCase) >= 0)
                return GetOrCreateStandardTrafficMaterial("Traffic_OrangeLens", new Color(0.88f, 0.46f, 0.08f), 0.14f, 0.88f, new Color(0.92f, 0.48f, 0.06f) * 0.28f, true);

            return null;
        }

        private static bool IsCivilianBodyPaint(string matName)
        {
            return matName.IndexOf("coral", StringComparison.OrdinalIgnoreCase) >= 0 ||
                matName.IndexOf("enamel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                matName.IndexOf("silver", StringComparison.OrdinalIgnoreCase) >= 0 ||
                matName.IndexOf("crimson", StringComparison.OrdinalIgnoreCase) >= 0 ||
                matName.IndexOf("ochre", StringComparison.OrdinalIgnoreCase) >= 0 ||
                matName.IndexOf("graphite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                matName.IndexOf("lime", StringComparison.OrdinalIgnoreCase) >= 0 ||
                matName.IndexOf("sea", StringComparison.OrdinalIgnoreCase) >= 0 ||
                matName.IndexOf("navy", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsTrafficLiveryPaint(string matName, out string key, out Color color, out float metallic, out float gloss)
        {
            if (matName.IndexOf("pearl", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Pearl"; color = new Color(0.92f, 0.93f, 0.94f); metallic = 0.20f; gloss = 0.90f; return true; }
            if (matName.IndexOf("navy", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Navy"; color = new Color(0.09f, 0.18f, 0.36f); metallic = 0.38f; gloss = 0.92f; return true; }
            if (matName.IndexOf("ochre", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Ochre"; color = new Color(0.90f, 0.64f, 0.12f); metallic = 0.26f; gloss = 0.90f; return true; }
            if (matName.IndexOf("crimson", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Crimson"; color = new Color(0.76f, 0.10f, 0.12f); metallic = 0.34f; gloss = 0.92f; return true; }
            if (matName.IndexOf("sea", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Sea"; color = new Color(0.08f, 0.44f, 0.42f); metallic = 0.30f; gloss = 0.89f; return true; }
            if (matName.IndexOf("enamel", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Enamel"; color = new Color(0.11f, 0.32f, 0.44f); metallic = 0.32f; gloss = 0.89f; return true; }
            if (matName.IndexOf("coral", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Coral"; color = new Color(0.78f, 0.22f, 0.16f); metallic = 0.30f; gloss = 0.90f; return true; }
            if (matName.IndexOf("silver", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Silver"; color = new Color(0.72f, 0.76f, 0.80f); metallic = 0.56f; gloss = 0.91f; return true; }
            if (matName.IndexOf("graphite", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Graphite"; color = new Color(0.20f, 0.23f, 0.27f); metallic = 0.44f; gloss = 0.90f; return true; }
            if (matName.IndexOf("lime", StringComparison.OrdinalIgnoreCase) >= 0)
            { key = "Lime"; color = new Color(0.26f, 0.56f, 0.22f); metallic = 0.28f; gloss = 0.90f; return true; }
            key = null; color = default; metallic = 0f; gloss = 0f;
            return false;
        }

        private static void EnsureTrafficShaders()
        {
            if (cachedTrafficStandardShader == null)
                cachedTrafficStandardShader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (cachedTrafficBodyShader == null)
            {
                Shader s = Resources.Load<Shader>("Shaders/MetropolisCarBodyPBR") ?? Shader.Find("Metropolis/CarBodyPBR");
                cachedTrafficBodyShader = (s != null && s.isSupported) ? s : cachedTrafficStandardShader;
            }
            if (cachedTrafficGlassShader == null)
            {
                Shader s = Resources.Load<Shader>("Shaders/MetropolisAutomotiveGlass") ?? Shader.Find("Metropolis/AutomotiveGlass");
                cachedTrafficGlassShader = (s != null && s.isSupported) ? s : cachedTrafficStandardShader;
            }
            if (cachedTrafficWheelShader == null)
            {
                Shader s = Resources.Load<Shader>("Shaders/MetropolisWheelPBR") ?? Shader.Find("Metropolis/WheelPBR");
                cachedTrafficWheelShader = (s != null && s.isSupported) ? s : cachedTrafficStandardShader;
            }
        }

        private static Material GetOrCreateBodyPaintMaterial(string key, Color color, float metallic, float gloss)
        {
            if (TrafficPbrMaterials.TryGetValue(key, out Material cached) && cached != null) return cached;
            var mat = new Material(cachedTrafficBodyShader)
            {
                name = "Mat_Aurora_" + key,
                hideFlags = HideFlags.DontSave,
                color = color,
                enableInstancing = true
            };
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", gloss);
            if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 1f);
            if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", 1f);
            TrafficPbrMaterials[key] = mat;
            return mat;
        }

        private static Material GetOrCreateWheelPbrMaterial(string key, Color color, float metallic, float gloss)
        {
            if (TrafficPbrMaterials.TryGetValue(key, out Material cached) && cached != null) return cached;
            var mat = new Material(cachedTrafficWheelShader)
            {
                name = "Mat_Aurora_" + key,
                hideFlags = HideFlags.DontSave,
                color = color,
                enableInstancing = true
            };
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", gloss);
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0f);
            TrafficPbrMaterials[key] = mat;
            return mat;
        }

        private static Material GetOrCreateStandardTrafficMaterial(string key, Color color, float metallic, float gloss, Color emission, bool emissive)
        {
            if (TrafficPbrMaterials.TryGetValue(key, out Material cached) && cached != null) return cached;
            var mat = new Material(cachedTrafficStandardShader)
            {
                name = "Mat_Aurora_" + key,
                hideFlags = HideFlags.DontSave,
                color = color,
                enableInstancing = true
            };
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", gloss);
            if (emissive && mat.HasProperty(EmissionColorId))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor(EmissionColorId, emission);
            }
            TrafficPbrMaterials[key] = mat;
            return mat;
        }

        private static void EnsureTrafficGlassMaterials()
        {
            if (sharedTrafficGlassMaterial != null && sharedTrafficGlassLightMaterial != null) return;
            EnsureTrafficShaders();
            Shader shader = cachedTrafficGlassShader ?? cachedTrafficStandardShader;
            bool isAutoGlass = shader != null && shader.name == "Metropolis/AutomotiveGlass";
            Material MakeGlass(string name, Color col, float reflectivity, float fresnelScale)
            {
                var mat = new Material(shader) { name = name, hideFlags = HideFlags.DontSave, color = col, enableInstancing = true };
                if (isAutoGlass)
                {
                    mat.DisableKeyword("_ALPHATEST_ON");
                    mat.DisableKeyword("_ALPHABLEND_ON");
                    mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.96f);
                    if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.16f);
                    if (mat.HasProperty("_FresnelPower")) mat.SetFloat("_FresnelPower", 3.2f);
                    if (mat.HasProperty("_FresnelScale")) mat.SetFloat("_FresnelScale", fresnelScale);
                    if (mat.HasProperty("_Reflectivity")) mat.SetFloat("_Reflectivity", reflectivity);
                    if (mat.HasProperty("_InteriorClarity")) mat.SetFloat("_InteriorClarity", 0.95f);
                    if (mat.HasProperty("_ExteriorOpacity")) mat.SetFloat("_ExteriorOpacity", 0f);
                    if (mat.HasProperty("_CabinBoxCenter")) mat.SetVector("_CabinBoxCenter", new Vector4(0f, -9999f, 0f, 0f));
                    if (mat.HasProperty("_CabinBoxHalf")) mat.SetVector("_CabinBoxHalf", new Vector4(0.01f, 0.01f, 0.01f, 0f));
                    mat.renderQueue = -1;
                }
                else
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
                    if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.95f);
                    if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.18f);
                }
                return mat;
            }
            // Crisp dark-tinted automotive glass that catches sky/sun highlights while staying clearly see-through
            // so drivers seated inside cabins are unmistakable from outside.
            if (sharedTrafficGlassMaterial == null)
                sharedTrafficGlassMaterial = MakeGlass("Mat_Aurora_TrafficGlass", new Color(0.05f, 0.09f, 0.13f, 0.34f), 0.42f, 0.65f);
            if (sharedTrafficGlassLightMaterial == null)
                sharedTrafficGlassLightMaterial = MakeGlass("Mat_Aurora_TrafficGlassLight", new Color(0.14f, 0.21f, 0.27f, 0.24f), 0.34f, 0.52f);
        }

        private static void ReleaseSharedTrafficMaterials()
        {
            DestroySharedMaterial(sharedTrafficGlassMaterial);
            DestroySharedMaterial(sharedTrafficGlassLightMaterial);
            sharedTrafficGlassMaterial = sharedTrafficGlassLightMaterial = null;
            foreach (Material m in TrafficPbrMaterials.Values) DestroySharedMaterial(m);
            TrafficPbrMaterials.Clear();
        }

        internal void Dispose()
        {
            if (TrafficMaterialOwners.Remove(this) && TrafficMaterialOwners.Count == 0)
                ReleaseSharedTrafficMaterials();

            DetachIndicatorMaterials();
            if (!ownsIndicatorAssets) return;
            ownsIndicatorAssets = false;
            if (ownedIndicatorGeneration != indicatorAssetGeneration)
            {
                ownedIndicatorGeneration = -1;
                return;
            }
            ownedIndicatorGeneration = -1;
            IndicatorOwners.Remove(this);
            if (IndicatorOwners.Count == 0) ReleaseSharedIndicatorMaterials();
        }

        private void EnsureCurrentIndicatorAssets()
        {
            if (ownsIndicatorAssets && ownedIndicatorGeneration == indicatorAssetGeneration) return;
            if (!EnsureSharedIndicatorAssets()) return;
            RegisterIndicatorOwner();
            if (brakeLeft != null) brakeLeft.sharedMaterial = sharedBrakeMaterial;
            if (brakeRight != null) brakeRight.sharedMaterial = sharedBrakeMaterial;
            if (tailRunLeft != null) tailRunLeft.sharedMaterial = sharedTailRunMaterial;
            if (tailRunRight != null) tailRunRight.sharedMaterial = sharedTailRunMaterial;
            if (headlightLeft != null) headlightLeft.sharedMaterial = sharedHeadlightMaterial;
            if (headlightRight != null) headlightRight.sharedMaterial = sharedHeadlightMaterial;
            if (signalLeft != null) signalLeft.sharedMaterial = sharedSignalMaterial;
            if (signalRight != null) signalRight.sharedMaterial = sharedSignalMaterial;
            if (frontSignalLeft != null) frontSignalLeft.sharedMaterial = sharedSignalMaterial;
            if (frontSignalRight != null) frontSignalRight.sharedMaterial = sharedSignalMaterial;
            lastBrakeLit = lastLeftLit = lastRightLit = lastHeadlightsOn = false;
        }

        private void RegisterIndicatorOwner()
        {
            if (ownsIndicatorAssets && ownedIndicatorGeneration == indicatorAssetGeneration) return;
            IndicatorOwners.Add(this);
            ownsIndicatorAssets = true;
            ownedIndicatorGeneration = indicatorAssetGeneration;
        }

        private void OnIndicatorAssetsReset()
        {
            ownsIndicatorAssets = false;
            ownedIndicatorGeneration = -1;
            indicatorsVisible = false;
            lastBrakeLit = lastLeftLit = lastRightLit = lastHeadlightsOn = false;
            SetRendererActive(brakeLeft, false);
            SetRendererActive(brakeRight, false);
            SetRendererActive(tailRunLeft, false);
            SetRendererActive(tailRunRight, false);
            SetRendererActive(headlightLeft, false);
            SetRendererActive(headlightRight, false);
            SetRendererActive(signalLeft, false);
            SetRendererActive(signalRight, false);
            SetRendererActive(frontSignalLeft, false);
            SetRendererActive(frontSignalRight, false);
            DetachIndicatorMaterials();
        }

        private void DetachIndicatorMaterials()
        {
            if (brakeLeft != null) brakeLeft.sharedMaterial = null;
            if (brakeRight != null) brakeRight.sharedMaterial = null;
            if (tailRunLeft != null) tailRunLeft.sharedMaterial = null;
            if (tailRunRight != null) tailRunRight.sharedMaterial = null;
            if (headlightLeft != null) headlightLeft.sharedMaterial = null;
            if (headlightRight != null) headlightRight.sharedMaterial = null;
            if (signalLeft != null) signalLeft.sharedMaterial = null;
            if (signalRight != null) signalRight.sharedMaterial = null;
            if (frontSignalLeft != null) frontSignalLeft.sharedMaterial = null;
            if (frontSignalRight != null) frontSignalRight.sharedMaterial = null;
        }

        private static bool EnsureSharedIndicatorAssets()
        {
            EnsureSharedIndicatorAssetsCreated();
            return sharedCubeMesh != null && sharedBrakeMaterial != null && sharedSignalMaterial != null
                && sharedHeadlightMaterial != null && sharedTailRunMaterial != null;
        }

        private static void ReleaseSharedIndicatorMaterials()
        {
            Material brake = sharedBrakeMaterial;
            Material signal = sharedSignalMaterial;
            Material headlight = sharedHeadlightMaterial;
            Material tailRun = sharedTailRunMaterial;
            sharedBrakeMaterial = null;
            sharedSignalMaterial = null;
            sharedHeadlightMaterial = null;
            sharedTailRunMaterial = null;
            DestroySharedMaterial(brake);
            DestroySharedMaterial(signal);
            DestroySharedMaterial(headlight);
            DestroySharedMaterial(tailRun);
        }

        private static void DestroySharedMaterial(Material material)
        {
            if (material == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(material);
            else UnityEngine.Object.DestroyImmediate(material);
        }

        private static MeshRenderer CreateIndicatorPart(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = sharedCubeMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.enabled = false;
            return mr;
        }

        private static void EnsureSharedIndicatorAssetsCreated()
        {
            if (sharedCubeMesh == null)
            {
                GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                if (tmp.TryGetComponent(out MeshFilter mf)) sharedCubeMesh = mf.sharedMesh;
                UnityEngine.Object.DestroyImmediate(tmp);
            }
            if (sharedBrakeMaterial == null)
                sharedBrakeMaterial = CreateEmissiveIndicatorMaterial("Mat_Aurora_NpcBrake", new Color(1.0f, 0.14f, 0.10f, 1f), 2.1f);
            if (sharedSignalMaterial == null)
                sharedSignalMaterial = CreateEmissiveIndicatorMaterial("Mat_Aurora_NpcSignal", new Color(1.0f, 0.62f, 0.08f, 1f), 1.9f);
            if (sharedHeadlightMaterial == null)
                sharedHeadlightMaterial = CreateEmissiveIndicatorMaterial("Mat_Aurora_NpcHeadlight", new Color(1.0f, 0.96f, 0.86f, 1f), 2.2f);
            if (sharedTailRunMaterial == null)
                sharedTailRunMaterial = CreateEmissiveIndicatorMaterial("Mat_Aurora_NpcTailRun", new Color(0.92f, 0.08f, 0.06f, 1f), 0.95f);
        }

        private static Material CreateEmissiveIndicatorMaterial(string matName, Color color, float emissionMul)
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.DontSave,
                color = color
            };
            if (mat.HasProperty(EmissionColorId))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor(EmissionColorId, color * emissionMul);
            }
            return mat;
        }

        private Transform doorHips;
        private Vector3 doorHipsPosition, doorHipsUp;
        private Joint doorHipsPitch;
        private float doorCrouchWeight;
        private float airborneBlend;

        internal float GaitPhase => phase;
        internal int FootfallIndex => Mathf.FloorToInt((phase + Mathf.PI * .5f) / Mathf.PI);

        internal Vector3 FootPosition(int side) => contacts != null && side >= 0 && side < contacts.Length
            ? contacts[side].Position : motionRoot.position;

        internal void SetVerticalMotion(float speed) => verticalMotion = Mathf.Clamp(speed, -28f, 8f);

        internal void NotifyLanding(float impactSpeed)
        {
            landingCompression = Mathf.Max(landingCompression, Mathf.Lerp(.025f, .15f, Mathf.InverseLerp(2.4f, 12f, impactSpeed)));
            landingVelocity = 0f;
        }

        internal void BindDoorPose(Transform root)
        {
            doorHips = Array.Find(modelRoot.GetComponentsInChildren<Transform>(true), item => item.name == "Hips");
            if (doorHips == null) return;
            doorHipsPosition = doorHips.localPosition;
            doorHipsUp = doorHips.parent.InverseTransformVector(root.up);
            doorHipsPitch = new Joint(doorHips, root.right, doorHips.localRotation);
        }

        internal void ApplyDoorCrouch(float crouch)
        {
            doorCrouchWeight = Mathf.Clamp01(crouch);
            if (doorHips == null) return;
            doorHips.localPosition = doorHipsPosition - doorHipsUp * (.56f * doorCrouchWeight);
            doorHipsPitch.Rotate(23f * doorCrouchWeight);
            for (int i = 0; i < legs.Length; i++)
            {
                float wave = Mathf.Sin(phase + i * Mathf.PI) * activity;
                legs[i].Rotate(Mathf.Lerp(25f * wave, i == 0 ? -67f : -51f, doorCrouchWeight));
                knees[i].Rotate(Mathf.Lerp(Mathf.Max(0f, -wave) * 34f, i == 0 ? 86f : 71f, doorCrouchWeight));
                arms[i].Rotate(Mathf.Lerp(-19f * wave, i == 0 ? -36f : -16f, doorCrouchWeight));
            }
        }

        internal void SetHumanExpression(float lookYawDeg, float lookPitchDeg, bool shieldRain, bool waving, bool startled, float dt)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float blend = 1f - Mathf.Exp(-7.5f * safeDt);
            lookYawTarget = Mathf.Clamp(lookYawDeg, -55f, 55f);
            lookPitchTarget = Mathf.Clamp(lookPitchDeg, -18f, 22f);
            lookYawCurrent = Mathf.Lerp(lookYawCurrent, lookYawTarget, blend);
            lookPitchCurrent = Mathf.Lerp(lookPitchCurrent, lookPitchTarget, blend);
            rainShieldBlend = Mathf.MoveTowards(rainShieldBlend, shieldRain ? 1f : 0f, safeDt * 3.2f);
            waveBlend = Mathf.MoveTowards(waveBlend, waving ? 1f : 0f, safeDt * 4.0f);
            startleBlend = Mathf.MoveTowards(startleBlend, startled ? 1f : 0f, safeDt * 8.0f);
        }

        internal void SetHumanActivity(HumanActivityMode mode, bool holdUmbrella, bool holdPhone, float time)
        {
            humanActivityMode = mode;
            activityModeTime = time;
            if (holdUmbrella != holdingUmbrellaNow || holdPhone != holdingPhoneNow)
                UpdateHandProps(holdUmbrella, holdPhone);
        }

        internal void SetUmbrellaVariant(int variant) => umbrellaVariant = variant;

        private void UpdateHandProps(bool holdUmbrella, bool holdPhone)
        {
            if (modelRoot == null) return;
            if (!propLookedUp)
            {
                propLookedUp = true;
                var all = modelRoot.GetComponentsInChildren<Transform>(true);
                rightHandBone = Array.Find(all, t => t.name == "RightHand");
            }
            if (rightHandBone == null) return;
            holdingUmbrellaNow = holdUmbrella;
            holdingPhoneNow = holdPhone && !holdUmbrella;
            if (holdingUmbrellaNow && umbrellaProp == null) umbrellaProp = CreateUmbrellaProp(rightHandBone, umbrellaVariant);
            if (umbrellaProp != null && umbrellaProp.gameObject.activeSelf != holdingUmbrellaNow)
                umbrellaProp.gameObject.SetActive(holdingUmbrellaNow);
            if (holdingPhoneNow && phoneProp == null) phoneProp = CreatePhoneProp(rightHandBone);
            if (phoneProp != null && phoneProp.gameObject.activeSelf != holdingPhoneNow)
                phoneProp.gameObject.SetActive(holdingPhoneNow);
        }

        private static Transform CreateUmbrellaProp(Transform hand, int variant)
        {
            EnsureHumanPropAssets();
            var root = new GameObject("AuroraRainUmbrella");
            root.transform.SetParent(hand, false);
            root.transform.localPosition = new Vector3(0f, .04f, .02f);
            root.transform.localRotation = Quaternion.Euler(78f, 0f, 0f);

            var shaft = new GameObject("Shaft");
            shaft.transform.SetParent(root.transform, false);
            shaft.transform.localPosition = new Vector3(0f, .36f, 0f);
            shaft.transform.localScale = new Vector3(.018f, .76f, .018f);
            shaft.AddComponent<MeshFilter>().sharedMesh = sharedCubeMesh;
            MeshRenderer smr = shaft.AddComponent<MeshRenderer>();
            smr.sharedMaterial = sharedUmbrellaStickMaterial;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var canopy = new GameObject("Canopy");
            canopy.transform.SetParent(root.transform, false);
            canopy.transform.localPosition = new Vector3(0f, .72f, 0f);
            canopy.AddComponent<MeshFilter>().sharedMesh = sharedUmbrellaCanopyMesh;
            MeshRenderer cmr = canopy.AddComponent<MeshRenderer>();
            int idx = ((variant % UmbrellaColors.Length) + UmbrellaColors.Length) % UmbrellaColors.Length;
            if (!UmbrellaCanopyMaterials.TryGetValue(idx, out Material cmat) || cmat == null)
            {
                Shader s = Shader.Find("Standard") ?? Shader.Find("Diffuse");
                cmat = new Material(s) { name = "Mat_Aurora_Umbrella_" + idx, hideFlags = HideFlags.DontSave, color = UmbrellaColors[idx] };
                if (cmat.HasProperty("_Glossiness")) cmat.SetFloat("_Glossiness", .38f);
                UmbrellaCanopyMaterials[idx] = cmat;
            }
            cmr.sharedMaterial = cmat;
            cmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return root.transform;
        }

        private static Transform CreatePhoneProp(Transform hand)
        {
            EnsureHumanPropAssets();
            var root = new GameObject("AuroraSmartphone");
            root.transform.SetParent(hand, false);
            root.transform.localPosition = new Vector3(0f, .05f, .025f);
            root.transform.localRotation = Quaternion.Euler(15f, 0f, 0f);
            root.transform.localScale = new Vector3(.074f, .145f, .010f);
            root.AddComponent<MeshFilter>().sharedMesh = sharedCubeMesh;
            MeshRenderer bodyMr = root.AddComponent<MeshRenderer>();
            bodyMr.sharedMaterial = sharedPhoneBodyMaterial;
            bodyMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var screen = new GameObject("Screen");
            screen.transform.SetParent(root.transform, false);
            screen.transform.localPosition = new Vector3(0f, 0f, -.52f);
            screen.transform.localScale = new Vector3(.86f, .88f, .12f);
            screen.AddComponent<MeshFilter>().sharedMesh = sharedCubeMesh;
            MeshRenderer scrMr = screen.AddComponent<MeshRenderer>();
            scrMr.sharedMaterial = sharedPhoneScreenMaterial;
            scrMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return root.transform;
        }

        private static void EnsureHumanPropAssets()
        {
            if (sharedCubeMesh == null)
            {
                GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                if (tmp.TryGetComponent(out MeshFilter mf)) sharedCubeMesh = mf.sharedMesh;
                RoadsterQuickSetup.SafeDestroy(tmp);
            }
            if (sharedUmbrellaCanopyMesh == null)
            {
                var mesh = new Mesh { name = "AuroraUmbrellaCanopy", hideFlags = HideFlags.DontSave };
                const int sides = 10;
                const float r = .56f, drop = .17f;
                var verts = new Vector3[sides + 1];
                verts[0] = new Vector3(0f, .06f, 0f);
                for (int i = 0; i < sides; i++)
                {
                    float a = Mathf.PI * 2f * i / sides;
                    verts[i + 1] = new Vector3(Mathf.Cos(a) * r, -drop, Mathf.Sin(a) * r);
                }
                var tris = new int[sides * 6];
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides + 1;
                    tris[i * 6 + 0] = 0; tris[i * 6 + 1] = next; tris[i * 6 + 2] = i + 1;
                    tris[i * 6 + 3] = 0; tris[i * 6 + 4] = i + 1; tris[i * 6 + 5] = next;
                }
                mesh.vertices = verts;
                mesh.triangles = tris;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                sharedUmbrellaCanopyMesh = mesh;
            }
            Shader s = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (sharedUmbrellaStickMaterial == null)
                sharedUmbrellaStickMaterial = new Material(s) { name = "Mat_Aurora_UmbrellaStick", hideFlags = HideFlags.DontSave, color = new Color(.14f, .15f, .17f) };
            if (sharedPhoneBodyMaterial == null)
                sharedPhoneBodyMaterial = new Material(s) { name = "Mat_Aurora_PhoneBody", hideFlags = HideFlags.DontSave, color = new Color(.12f, .13f, .15f) };
            if (sharedPhoneScreenMaterial == null)
            {
                sharedPhoneScreenMaterial = new Material(s) { name = "Mat_Aurora_PhoneScreen", hideFlags = HideFlags.DontSave, color = new Color(.78f, .90f, 1f) };
                if (sharedPhoneScreenMaterial.HasProperty(EmissionColorId))
                {
                    sharedPhoneScreenMaterial.EnableKeyword("_EMISSION");
                    sharedPhoneScreenMaterial.SetColor(EmissionColorId, new Color(.55f, .78f, 1f) * 1.15f);
                }
            }
        }

        internal void ApplyVehicleBodyMotion(float accelMs2, float speed, float steerAngleDeg, float lateralDriftOffset, float dt)
        {
            if (modelRoot == null) return;
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float targetPitch = Mathf.Clamp(-accelMs2 * 0.24f, -1.6f, 2.2f);
            float targetRoll = IsTwoWheeler
                ? -Mathf.Clamp(steerAngleDeg * speed * 0.055f, -15f, 15f)
                : Mathf.Clamp(steerAngleDeg * speed * 0.0085f, -2.6f, 2.6f);
            float damp = 1f - Mathf.Exp(-9f * safeDt);
            bodyPitchCurrent = Mathf.Lerp(bodyPitchCurrent, targetPitch, damp);
            bodyRollCurrent = Mathf.Lerp(bodyRollCurrent, targetRoll, damp);
            bodyDriftCurrent = Mathf.Lerp(bodyDriftCurrent, lateralDriftOffset, 1f - Mathf.Exp(-3.5f * safeDt));
            // Apply pitch and roll in upright parent space so FBX -90 X root rotations lean/dive cleanly
            // instead of yawing sideways around the rotated local Z axis.
            modelRoot.localRotation = Quaternion.Euler(bodyPitchCurrent, 0f, bodyRollCurrent) * modelRestRot;
            modelRoot.localPosition = modelRestPos + new Vector3(bodyDriftCurrent, 0f, 0f);
        }

        internal void Step(float metres, float speed, float dt, float steerAngle)
        {
            if (wheels != null)
            {
                wheelSteering = Mathf.MoveTowards(wheelSteering, steerAngle, dt * 95f);
                for (int i = 0; i < wheels.Length; i++)
                {
                    Joint wheel = wheels[i];
                    if (wheel.bone == null) continue;
                    wheelSpin[i] = Mathf.Repeat(wheelSpin[i] + metres / wheelRadius[i] * Mathf.Rad2Deg, 360f);
                    Quaternion roll = Quaternion.AngleAxis(wheelSpin[i], wheel.axis) * wheel.rest;
                    Vector3 axis = wheelSteeringAxes[i];
                    wheel.bone.localRotation = axis == Vector3.zero ? roll : Quaternion.AngleAxis(wheelSteering, axis) * roll;
                }
                return;
            }

            StepHumanGrounded(metres, speed, dt, false, true);
        }

        internal void StepHuman(float metres, float speed, float dt, bool detailedContacts) =>
            StepHumanGrounded(metres, speed, dt, detailedContacts, true);

        internal void StepHumanGrounded(float metres, float speed, float dt, bool detailedContacts, bool grounded)
        {
            if (legs == null || dt <= 0f) return;
            float safeDt = Mathf.Clamp(dt, 0f, .10f);
            bool natural = !AuroraGameSettings.HasInstance || AuroraGameSettings.Instance.NaturalCharacterMotion;
            float heading = motionRoot.eulerAngles.y;
            Vector3 deltaPosition = motionRoot.position - previousPosition;
            bool continuous = headingInitialized && deltaPosition.sqrMagnitude < 4f;
            Vector3 velocity = continuous ? deltaPosition / Mathf.Max(dt, .001f) : Vector3.zero;
            Vector3 acceleration = continuous ? (velocity - previousVelocity) / Mathf.Max(dt, .001f) : Vector3.zero;
            float angularSpeed = continuous ? Mathf.DeltaAngle(previousHeading, heading) / Mathf.Max(dt, .001f) : 0f;
            turnLean = Mathf.Lerp(turnLean, natural ? Mathf.Clamp(-angularSpeed * speed * .012f, -8f, 8f) : 0f, 1f - Mathf.Exp(-9f * safeDt));
            motionLean = Mathf.Lerp(motionLean, natural ? Mathf.Clamp(Vector3.Dot(acceleration, motionRoot.forward) * .42f, -5f, 6f) : 0f,
                1f - Mathf.Exp(-8f * safeDt));
            previousVelocity = velocity;
            previousPosition = motionRoot.position;
            previousHeading = heading;
            headingInitialized = true;
            if (!continuous)
            {
                turnLean = motionLean = 0f;
                foreach (LegContact contact in contacts) contact.Release();
            }
            landingCompression = Mathf.SmoothDamp(landingCompression, 0f, ref landingVelocity, .13f, 2f, safeDt);
            float paceBlend = 1f - Mathf.Exp(-9f * safeDt);
            runningBlend = Mathf.Lerp(runningBlend, Mathf.InverseLerp(1.9f, 3.65f, speed), paceBlend);
            airborneBlend = Mathf.MoveTowards(airborneBlend, grounded ? 0f : 1f, safeDt * 8.5f);
            float run = runningBlend;
            float stride = strideCycle * Mathf.Lerp(1f, 1.57f, run);
            if (grounded)
                phase = Mathf.Repeat(phase + metres * (2f * Mathf.PI) / stride, 2f * Mathf.PI);
            activity = Mathf.Lerp(activity, Mathf.SmoothStep(0f, 1f, speed / .60f), paceBlend);
            footContactWeight = Mathf.MoveTowards(footContactWeight, natural && detailedContacts && grounded ? 1f : 0f, safeDt * 6f);
            if (!grounded || !natural) foreach (LegContact contact in contacts) contact.Release();
            breathPhase = Mathf.Repeat(breathPhase + safeDt * 2.1f, 2f * Mathf.PI);
            idleSwayPhase = Mathf.Repeat(idleSwayPhase + safeDt * .85f, 2f * Mathf.PI);

            float strideSin = Mathf.Sin(phase);
            float idleWeight = 1f - activity;
            float breath = Mathf.Sin(breathPhase);
            float bodyShift = (Mathf.Sin(phase - .45f) * Mathf.Lerp(.026f, .016f, run) * activity
                + Mathf.Sin(idleSwayPhase) * .010f * idleWeight) * (1f - airborneBlend);

            if (hipsBone != null && doorCrouchWeight <= 0.001f)
            {
                float groundBob = (Mathf.Cos(phase * 2f - .25f) * Mathf.Lerp(.014f, .032f, run) - .055f) * activity
                    + breath * .003f * idleWeight;
                float groundOffset = Mathf.Min(contacts[0].HeightOffset, contacts[1].HeightOffset);
                pelvisGroundOffset = Mathf.MoveTowards(pelvisGroundOffset, groundOffset * footContactWeight * .8f, safeDt * 1.5f);
                float compression = natural ? landingCompression : 0f;
                float verticalBob = Mathf.Lerp(groundBob + pelvisGroundOffset - compression, .025f, airborneBlend);
                hipsBone.localPosition = hipsRestPos + hipsUpLocal * verticalBob + hipsRightLocal * bodyShift;
                float yawTwist = -strideSin * Mathf.Lerp(5f, 8f, run) * activity * (1f - airborneBlend);
                float hipPitch = Mathf.Lerp(-2f * activity, 4f, airborneBlend);
                hipsRot.Apply(yawTwist, hipPitch + compression * 32f, -bodyShift * 113f + turnLean * .32f);
            }

            float torsoForwardLean = Mathf.Lerp(Mathf.Lerp(2.2f, 9.5f, run) * activity, 7.5f, airborneBlend)
                + rainShieldBlend * 5.5f
                - startleBlend * 5.0f
                + breath * 1.4f * idleWeight + motionLean + (natural ? landingCompression * 42f : 0f);
            float counterTwist = strideSin * Mathf.Lerp(3.0f, 6.2f, run) * activity * (1f - airborneBlend);
            spineRot.Apply(counterTwist * .45f, torsoForwardLean * .45f, bodyShift * 65f + turnLean * .40f);
            chestRot.Apply(counterTwist * .55f + lookYawCurrent * .12f, torsoForwardLean * .55f, bodyShift * 29f + turnLean * .28f);

            float idleMicroYaw = Mathf.Sin(idleSwayPhase) * 6.5f * idleWeight;
            float totalYaw = Mathf.Clamp(lookYawCurrent + idleMicroYaw, -60f, 60f);
            float headPitch = lookPitchCurrent - breath * 1.1f * idleWeight - startleBlend * 6f;
            neckRot.Apply(totalYaw * 0.35f, headPitch * 0.35f);
            headRot.Apply(totalYaw * .65f, headPitch * .65f, -bodyShift * 21f - turnLean * .35f);

            float contactWeight = grounded ? footContactWeight * (1f - airborneBlend) : 0f;
            for (int i = 0; i < 2; i++)
            {
                float wave = Mathf.Sin(phase + i * Mathf.PI);
                float cycle = Mathf.Repeat(phase / (2f * Mathf.PI) + i * .5f + .25f, 1f);
                float stance = Mathf.Lerp(.60f, .47f, run);
                bool planted = cycle < stance;
                float progress = planted ? cycle / stance : (cycle - stance) / (1f - stance);
                float swingHeight = planted ? 0f : Mathf.Sin(Mathf.PI * progress);
                float kneeBend = (swingHeight * Mathf.Lerp(45f, 73f, run) + (planted ? 9f * Mathf.Sin(Mathf.PI * progress) : 0f)) * activity;
                float legAngle = Mathf.Lerp(25f, 42f, run) * wave * activity;
                float kneeAngle = kneeBend + startleBlend * 6f;
                float ankle = (planted ? Mathf.Lerp(-9f, 19f, Mathf.SmoothStep(0f, 1f, progress)) :
                    Mathf.Lerp(19f, -9f, Mathf.SmoothStep(0f, 1f, progress))) * activity;
                float footAngle = ankle - kneeBend * .31f;

                if (airborneBlend > 0.001f)
                {
                    legAngle = Mathf.Lerp(legAngle, i == 0 ? -24f : 14f, airborneBlend);
                    float tuck = Mathf.InverseLerp(-5f, 4f, verticalMotion);
                    kneeAngle = Mathf.Lerp(kneeAngle, Mathf.Lerp(18f, i == 0 ? 55f : 38f, tuck), airborneBlend);
                    footAngle = Mathf.Lerp(footAngle, 12f, airborneBlend);
                }

                legs[i].Rotate(legAngle);
                knees[i].Rotate(kneeAngle);
                feet[i].Rotate(footAngle);
                if (contactWeight > .001f)
                {
                    // During stance the foot travels back at the same speed the actor advances.
                    float halfTravel = stride * stance * .5f;
                    float travel = planted ? Mathf.Lerp(halfTravel, -halfTravel, progress) :
                        Mathf.Lerp(-halfTravel, halfTravel, Mathf.SmoothStep(0f, 1f, progress));
                    float lift = swingHeight * swingHeight * Mathf.Lerp(.11f, .29f, run);
                    contacts[i].Place(motionRoot, travel * activity, lift * activity, ankle, contactWeight, planted || activity < .1f, safeDt);
                }

                float armPhase = Mathf.Sin(phase + i * Mathf.PI - .23f);
                float armSwing = -Mathf.Lerp(17f, 34f, run) * armPhase * activity + breath * 1.5f * idleWeight;
                float elbowFlex = -(Mathf.Lerp(11f, 51f, run) * activity + Mathf.Max(0f, -armPhase) * Mathf.Lerp(17f, 33f, run) * activity + 6f * idleWeight);

                if (airborneBlend > 0.001f)
                {
                    armSwing = Mathf.Lerp(armSwing, i == 0 ? -28f : -16f, airborneBlend);
                    elbowFlex = Mathf.Lerp(elbowFlex, -42f, airborneBlend);
                }

                if (i == 1 && holdingUmbrellaNow)
                {
                    armSwing = -76f + Mathf.Sin(breathPhase * .6f) * 2.5f;
                    elbowFlex = -82f;
                }
                else if (i == 1)
                {
                    if (rainShieldBlend > 0.01f)
                    {
                        armSwing = Mathf.Lerp(armSwing, -112f, rainShieldBlend);
                        elbowFlex = Mathf.Lerp(elbowFlex, -108f, rainShieldBlend);
                    }
                    if (waveBlend > 0.01f)
                    {
                        float waveOsc = Mathf.Sin(breathPhase * 5f) * 16f;
                        armSwing = Mathf.Lerp(armSwing, -124f, waveBlend);
                        elbowFlex = Mathf.Lerp(elbowFlex, -64f + waveOsc, waveBlend);
                    }
                }
                if (startleBlend > 0.01f && !holdingUmbrellaNow)
                {
                    armSwing = Mathf.Lerp(armSwing, -26f, startleBlend);
                    elbowFlex = Mathf.Lerp(elbowFlex, -48f, startleBlend);
                }

                // Natural social & public-life poses
                if (humanActivityMode == HumanActivityMode.CheckPhone && i == 1 && !holdingUmbrellaNow)
                {
                    armSwing = -54f;
                    elbowFlex = -92f;
                }
                else if (humanActivityMode == HumanActivityMode.TakePhoto && !holdingUmbrellaNow)
                {
                    armSwing = -98f;
                    elbowFlex = -86f;
                }
                else if (humanActivityMode == HumanActivityMode.Chatting && !holdingUmbrellaNow)
                {
                    float talk = Mathf.Sin(activityModeTime * 2.6f + i * 2.1f);
                    if (talk > .15f)
                    {
                        armSwing = Mathf.Lerp(armSwing, -38f - talk * 14f, .75f);
                        elbowFlex = Mathf.Lerp(elbowFlex, -72f - talk * 16f, .75f);
                    }
                }
                else if (humanActivityMode == HumanActivityMode.Exercising)
                {
                    float stretch = Mathf.Sin(activityModeTime * 2.4f + i * Mathf.PI);
                    armSwing = -80f + stretch * 52f;
                    elbowFlex = -32f - Mathf.Max(0f, stretch) * 44f;
                }
                else if (humanActivityMode == HumanActivityMode.Sitting)
                {
                    legAngle = -84f;
                    kneeAngle = 86f;
                    footAngle = 4f;
                    if (!holdingUmbrellaNow && !(i == 1 && holdingPhoneNow))
                    {
                        armSwing = -14f;
                        elbowFlex = -54f;
                    }
                }

                if (humanActivityMode == HumanActivityMode.Sitting)
                {
                    legs[i].Rotate(legAngle);
                    knees[i].Rotate(kneeAngle);
                    feet[i].Rotate(footAngle);
                }
                arms[i].Rotate(armSwing);
                if (forearms != null) forearms[i].Rotate(elbowFlex);
            }
            if (humanActivityMode == HumanActivityMode.Sitting && hipsBone != null && doorCrouchWeight <= 0.001f)
            {
                hipsBone.localPosition = hipsRestPos - hipsUpLocal * .42f;
                hipsRot.Apply(0f, -6f, 0f);
            }
        }
    }
}
