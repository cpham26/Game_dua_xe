using System;
using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.UI
{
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
        private static Material sharedBrakeMaterial;
        private static Material sharedSignalMaterial;
        private static readonly HashSet<AuroraTravellerVisuals> IndicatorOwners = new HashSet<AuroraTravellerVisuals>();
        private static int indicatorAssetGeneration;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            foreach (AuroraTravellerVisuals owner in IndicatorOwners) owner.OnIndicatorAssetsReset();
            IndicatorOwners.Clear();
            Material brake = sharedBrakeMaterial;
            Material signal = sharedSignalMaterial;
            sharedBrakeMaterial = null;
            sharedSignalMaterial = null;
            DestroySharedMaterial(brake);
            DestroySharedMaterial(signal);
            sharedCubeMesh = null;
            indicatorAssetGeneration++;
        }

        private readonly Transform modelRoot;
        private readonly Joint[] wheels, legs, knees, arms;
        private readonly float[] wheelRadius, wheelSpin;
        private readonly Vector3[] wheelSteeringAxes;
        private float wheelSteering;
        private float phase, activity;
        private float strideCycle = 1.40f;
        private MeshRenderer brakeLeft, brakeRight, signalLeft, signalRight;
        private bool lastBrakeLit, lastLeftLit, lastRightLit, indicatorsVisible;
        private bool ownsIndicatorAssets;
        private int ownedIndicatorGeneration = -1;

        internal AuroraTravellerVisuals(Transform root, Transform model, bool walking)
        {
            modelRoot = model;
            var transforms = model.GetComponentsInChildren<Transform>();
            if (walking)
            {
                legs = new Joint[2]; knees = new Joint[2]; arms = new Joint[2];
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
                    Bind(arms, "UpperArm", true);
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

        internal void SetCadenceScale(float scale)
        {
            strideCycle = 1.40f / Mathf.Clamp(scale, .85f, 1.20f);
        }

        internal void ApplyOutfitTint(int variantIndex)
        {
            if (modelRoot == null) return;
            Color tint = OutfitTints[((variantIndex % OutfitTints.Length) + OutfitTints.Length) % OutfitTints.Length];
            var renderers = modelRoot.GetComponentsInChildren<Renderer>();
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
                name.IndexOf("shoe", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal void InitVehicleIndicators(Transform root, Vector3 boxCenter, float halfWidth, float halfLength, float height)
        {
            if (root == null) return;
            if (brakeLeft != null)
            {
                EnsureCurrentIndicatorAssets();
                return;
            }
            if (!EnsureSharedIndicatorAssets()) return;

            float rearZ = boxCenter.z - halfLength * .94f;
            float tailY = Mathf.Max(.40f, boxCenter.y - height * .06f);
            float brakeX = Mathf.Max(.14f, halfWidth * .56f);
            float signalX = Mathf.Max(.22f, halfWidth * .82f);
            float brakeWidth = Mathf.Clamp(halfWidth * .32f, .10f, .34f);
            float signalWidth = Mathf.Clamp(halfWidth * .20f, .07f, .22f);

            brakeLeft = CreateIndicatorPart(root, "BrakeLight_L", new Vector3(-brakeX, tailY, rearZ),
                new Vector3(brakeWidth, .09f, .05f), sharedBrakeMaterial);
            brakeRight = CreateIndicatorPart(root, "BrakeLight_R", new Vector3(brakeX, tailY, rearZ),
                new Vector3(brakeWidth, .09f, .05f), sharedBrakeMaterial);
            signalLeft = CreateIndicatorPart(root, "TurnSignal_L", new Vector3(-signalX, tailY, rearZ),
                new Vector3(signalWidth, .09f, .05f), sharedSignalMaterial);
            signalRight = CreateIndicatorPart(root, "TurnSignal_R", new Vector3(signalX, tailY, rearZ),
                new Vector3(signalWidth, .09f, .05f), sharedSignalMaterial);
            RegisterIndicatorOwner();
        }

        internal void UpdateIndicators(bool braking, int turnSignal, bool visible, float time)
        {
            if (brakeLeft == null) return;
            EnsureCurrentIndicatorAssets();
            if (!visible)
            {
                if (!indicatorsVisible) return;
                indicatorsVisible = false;
                SetRendererActive(brakeLeft, false);
                SetRendererActive(brakeRight, false);
                SetRendererActive(signalLeft, false);
                SetRendererActive(signalRight, false);
                lastBrakeLit = lastLeftLit = lastRightLit = false;
                return;
            }

            indicatorsVisible = true;
            bool blinkOn = turnSignal != 0 && Mathf.Repeat(time, .56f) < .28f;
            bool leftLit = blinkOn && turnSignal < 0;
            bool rightLit = blinkOn && turnSignal > 0;

            if (braking != lastBrakeLit)
            {
                lastBrakeLit = braking;
                SetRendererActive(brakeLeft, braking);
                SetRendererActive(brakeRight, braking);
            }
            if (leftLit != lastLeftLit)
            {
                lastLeftLit = leftLit;
                SetRendererActive(signalLeft, leftLit);
            }
            if (rightLit != lastRightLit)
            {
                lastRightLit = rightLit;
                SetRendererActive(signalRight, rightLit);
            }
        }

        private static void SetRendererActive(MeshRenderer renderer, bool active)
        {
            if (renderer != null && renderer.enabled != active) renderer.enabled = active;
        }

        internal void Dispose()
        {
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
            if (signalLeft != null) signalLeft.sharedMaterial = sharedSignalMaterial;
            if (signalRight != null) signalRight.sharedMaterial = sharedSignalMaterial;
            lastBrakeLit = lastLeftLit = lastRightLit = false;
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
            lastBrakeLit = lastLeftLit = lastRightLit = false;
            SetRendererActive(brakeLeft, false);
            SetRendererActive(brakeRight, false);
            SetRendererActive(signalLeft, false);
            SetRendererActive(signalRight, false);
            DetachIndicatorMaterials();
        }

        private void DetachIndicatorMaterials()
        {
            if (brakeLeft != null) brakeLeft.sharedMaterial = null;
            if (brakeRight != null) brakeRight.sharedMaterial = null;
            if (signalLeft != null) signalLeft.sharedMaterial = null;
            if (signalRight != null) signalRight.sharedMaterial = null;
        }

        private static bool EnsureSharedIndicatorAssets()
        {
            EnsureSharedIndicatorAssetsCreated();
            return sharedCubeMesh != null && sharedBrakeMaterial != null && sharedSignalMaterial != null;
        }

        private static void ReleaseSharedIndicatorMaterials()
        {
            Material brake = sharedBrakeMaterial;
            Material signal = sharedSignalMaterial;
            sharedBrakeMaterial = null;
            sharedSignalMaterial = null;
            DestroySharedMaterial(brake);
            DestroySharedMaterial(signal);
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
            phase = Mathf.Repeat(phase + metres * Mathf.PI * 2f / strideCycle, Mathf.PI * 2f);
            activity = Mathf.MoveTowards(activity, Mathf.Clamp01(speed / .7f), dt * 4f);
            for (int i = 0; i < 2; i++)
            {
                float wave = Mathf.Sin(phase + i * Mathf.PI);
                legs[i].Rotate(25f * wave * activity);
                knees[i].Rotate(Mathf.Max(0f, -wave) * 34f * activity);
                arms[i].Rotate(-19f * wave * activity);
            }
        }
    }
}
