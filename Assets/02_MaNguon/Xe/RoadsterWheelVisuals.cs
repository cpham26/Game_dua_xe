using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.Vehicle
{
    [DisallowMultipleComponent]
    public sealed class RoadsterWheelVisuals : MonoBehaviour
    {
        private static readonly string[] WheelNames = { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR" };
        private readonly Mesh[] wheelMeshes = new Mesh[4];
        private readonly Mesh[] caliperMeshes = new Mesh[4];
        private readonly Mesh[] suspensionMeshes = new Mesh[4];
        private Material suspensionDamperMat, suspensionShaftMat, suspensionSpringMat, suspensionWishboneMat;
        private int modelIndex = -1;

        internal static Transform FindWheel(Transform vehicle, int index) => vehicle.Find(WheelNames[index]);

        internal static void Ensure(Transform vehicle, int selectedModel)
        {
            var visuals = vehicle.GetComponent<RoadsterWheelVisuals>();
            if (visuals == null) visuals = vehicle.gameObject.AddComponent<RoadsterWheelVisuals>();
            visuals.Build(selectedModel);
        }

        private void Build(int selectedModel)
        {
            if (modelIndex == selectedModel) return;
            bool aerospace = selectedModel == 1;
            AuroraPlayerCar model = AuroraPlayerCars.Get(selectedModel);
            Mesh tread = model.OffRoad ? AuroraPlayerCars.LoadPart(model.Asset + "_Tread") : null;

            for (int i = 0; i < WheelNames.Length; i++)
            {
                bool left = i % 2 == 0;
                bool rear = i >= 2;
                Transform wheel = GetOrCreate(transform, WheelNames[i]);
                wheel.localPosition = model.WheelPosition(i);
                Transform spin = GetOrCreate(wheel, "Wheel_SpinRoot");
                Transform caliper = GetOrCreate(wheel, "Wheel_BrakeCaliper");
                float rimRadius = aerospace ? (rear ? .284f : .273f) : (rear ? .248f : .238f);
                AssignMesh(spin, ref wheelMeshes[i], CreateRealisticSupercarWheelMesh(left, rear, aerospace));
                AssignMesh(caliper, ref caliperMeshes[i], CreateContouredCaliperMesh(left, rear, rimRadius * .78f));
                float baseRadius = rear ? .349f : .334f;
                float radius = rear ? model.RearRadius : model.FrontRadius;
                float scale = model.OffRoad ? (radius - .025f) / baseRadius : 1f;
                spin.localScale = new Vector3(model.WheelWidth, scale, scale);
                float calRadiusScale = model.OffRoad ? scale * 0.72f : scale;
                caliper.localScale = new Vector3(Mathf.Min(model.WheelWidth, 1.32f), calRadiusScale, calRadiusScale);
                Transform treadVisual = spin.Find("Tyre_Tread");
                if (tread != null)
                {
                    treadVisual = GetOrCreate(spin, "Tyre_Tread");
                    if (!treadVisual.TryGetComponent(out MeshFilter treadFilter))
                    {
                        treadFilter = treadVisual.gameObject.AddComponent<MeshFilter>();
                        treadVisual.gameObject.AddComponent<MeshRenderer>();
                    }
                    treadFilter.sharedMesh = tread;
                    treadVisual.localScale = new Vector3(1f / model.WheelWidth, 1f / scale, 1f / scale);
                }
                if (treadVisual != null) treadVisual.gameObject.SetActive(tread != null);
                Transform suspension = wheel.Find("Suspension_Coilover_Assembly");
                if (suspension == null && !model.OffRoad) EnsureCoiloverSuspensionStruts(wheel, i);
                else if (suspension != null) suspension.gameObject.SetActive(!model.OffRoad);
            }
            modelIndex = selectedModel;
        }

        private static Transform GetOrCreate(Transform parent, string objectName)
        {
            Transform child = parent.Find(objectName);
            if (child == null)
            {
                child = new GameObject(objectName).transform;
                child.SetParent(parent, false);
            }
            return child;
        }

        private static void AssignMesh(Transform part, ref Mesh owned, Mesh replacement)
        {
            var filter = part.GetComponent<MeshFilter>();
            if (filter == null) filter = part.gameObject.AddComponent<MeshFilter>();
            var renderer = part.GetComponent<MeshRenderer>();
            if (renderer == null) renderer = part.gameObject.AddComponent<MeshRenderer>();
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;
            SafeDestroy(owned);
            owned = replacement;
            filter.sharedMesh = replacement;
        }

        private void OnDestroy()
        {
            foreach (Mesh mesh in wheelMeshes) SafeDestroy(mesh);
            foreach (Mesh mesh in caliperMeshes) SafeDestroy(mesh);
            foreach (Mesh mesh in suspensionMeshes) SafeDestroy(mesh);
            SafeDestroy(suspensionDamperMat);
            SafeDestroy(suspensionShaftMat);
            SafeDestroy(suspensionSpringMat);
            SafeDestroy(suspensionWishboneMat);
        }

        private static void SafeDestroy(Object item)
        {
            // Destroy is deferred in Play Mode; decorative suspension must never enter a physics step.
            if (item is Collider collider) collider.enabled = false;
            RoadsterQuickSetup.SafeDestroy(item);
        }

        private void EnsureCoiloverSuspensionStruts(Transform visual, int wheelIdx)
        {
            Transform oldSusp = visual.Find("Suspension_Coilover_Assembly");
            if (oldSusp != null) SafeDestroy(oldSusp.gameObject);

            GameObject suspRoot = new GameObject("Suspension_Coilover_Assembly");
            suspRoot.transform.SetParent(visual, false);
            suspRoot.transform.localPosition = Vector3.zero;
            suspRoot.transform.localRotation = Quaternion.identity;

            bool isLeft = (wheelIdx == 0 || wheelIdx == 2);
            bool isRear = (wheelIdx >= 2);
            float inSign = isLeft ? 1f : -1f; // Hướng đi vào trong gầm xe (inboard)

            Shader stdShader = Shader.Find("Standard");

            if (suspensionDamperMat == null)
            {
                suspensionDamperMat = new Material(stdShader) { name = "Mat_Suspension_Damper", hideFlags = HideFlags.DontSave };
                suspensionDamperMat.color = new Color(0.92f, 0.72f, 0.12f);
                suspensionDamperMat.SetFloat("_Metallic", 0.88f);
                suspensionDamperMat.SetFloat("_Glossiness", 0.90f);
            }
            if (suspensionShaftMat == null)
            {
                suspensionShaftMat = new Material(stdShader) { name = "Mat_Suspension_Shaft", hideFlags = HideFlags.DontSave };
                suspensionShaftMat.color = new Color(0.95f, 0.95f, 0.98f);
                suspensionShaftMat.SetFloat("_Metallic", 0.98f);
                suspensionShaftMat.SetFloat("_Glossiness", 0.98f);
            }
            if (suspensionSpringMat == null)
            {
                suspensionSpringMat = new Material(stdShader) { name = "Mat_Suspension_Spring", hideFlags = HideFlags.DontSave };
                suspensionSpringMat.color = new Color(0.88f, 0.08f, 0.08f);
                suspensionSpringMat.SetFloat("_Metallic", 0.45f);
                suspensionSpringMat.SetFloat("_Glossiness", 0.85f);
            }
            if (suspensionWishboneMat == null)
            {
                suspensionWishboneMat = new Material(stdShader) { name = "Mat_Suspension_Wishbone", hideFlags = HideFlags.DontSave };
                suspensionWishboneMat.color = new Color(0.25f, 0.27f, 0.30f);
                suspensionWishboneMat.SetFloat("_Metallic", 0.80f);
                suspensionWishboneMat.SetFloat("_Glossiness", 0.65f);
            }

            // Combine all 17 coilover/wishbone decorative primitives into 1 single 4-submesh mesh
            // with shadows disabled (68 shadow-casting draw calls -> 4 non-shadow draw calls total).
            Mesh combined = BuildCoiloverSuspensionMesh(inSign, isRear, wheelIdx);
            int slot = Mathf.Clamp(wheelIdx, 0, suspensionMeshes.Length - 1);
            if (visual.parent == transform)
            {
                SafeDestroy(suspensionMeshes[slot]);
                suspensionMeshes[slot] = combined;
            }
            var mf = suspRoot.AddComponent<MeshFilter>();
            mf.sharedMesh = combined;
            var mr = suspRoot.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new[] { suspensionDamperMat, suspensionShaftMat, suspensionSpringMat, suspensionWishboneMat };
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            // Preserve immediate-disable-before-deferred-Destroy lifecycle invariant for decorative collider audit.
            BoxCollider transientCol = suspRoot.AddComponent<BoxCollider>();
            SafeDestroy(transientCol);
        }

        private static Mesh BuildCoiloverSuspensionMesh(float inSign, bool isRear, int wheelIdx)
        {
            var verts = new List<Vector3>(1024);
            var norms = new List<Vector3>(1024);
            var uvs = new List<Vector2>(1024);
            // Submeshes: 0=Damper, 1=ChromeShaft, 2=Spring, 3=Wishbone
            var subTris = new[] { new List<int>(128), new List<int>(128), new List<int>(512), new List<int>(512) };

            Matrix4x4 strutFrame = Matrix4x4.TRS(
                new Vector3(inSign * 0.14f, 0.08f, 0f),
                Quaternion.Euler(0f, 0f, inSign * -18f),
                Vector3.one);

            // 1. Coilover Strut components
            AppendBox(verts, norms, uvs, subTris[3], strutFrame * Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(0.06f, 0.07f, 0.06f)));
            AppendCylinder(verts, norms, uvs, subTris[1], strutFrame * Matrix4x4.TRS(new Vector3(0f, 0.10f, 0f), Quaternion.identity, new Vector3(0.024f, 0.16f, 0.024f)), 10);
            AppendCylinder(verts, norms, uvs, subTris[0], strutFrame * Matrix4x4.TRS(new Vector3(0f, 0.17f, 0f), Quaternion.identity, new Vector3(0.052f, 0.15f, 0.052f)), 12);
            AppendCylinder(verts, norms, uvs, subTris[3], strutFrame * Matrix4x4.TRS(new Vector3(0f, 0.10f, 0f), Quaternion.identity, new Vector3(0.068f, 0.032f, 0.068f)), 12);
            AppendCylinder(verts, norms, uvs, subTris[3], strutFrame * Matrix4x4.TRS(new Vector3(0f, 0.245f, 0f), Quaternion.identity, new Vector3(0.075f, 0.036f, 0.075f)), 12);

            const int springCoils = 6;
            const float springStartHeight = 0.11f;
            const float springTotalHeight = 0.13f;
            for (int c = 0; c < springCoils; c++)
            {
                float ringY = springStartHeight + (c / (float)(springCoils - 1)) * springTotalHeight;
                Matrix4x4 m = strutFrame * Matrix4x4.TRS(new Vector3(0f, ringY, 0f), Quaternion.Euler(6f, c * 55f, 0f), new Vector3(0.062f, 0.022f, 0.062f));
                AppendCylinder(verts, norms, uvs, subTris[2], m, 12);
            }

            // 2. Double Wishbone A-Arms + Front Tie Rod + Brake Hose
            for (int arm = -1; arm <= 1; arm += 2)
            {
                Matrix4x4 lowerM = Matrix4x4.TRS(new Vector3(inSign * 0.16f, -0.06f, arm * 0.09f),
                    Quaternion.Euler(arm * 22f, 0f, inSign * -78f), new Vector3(0.018f, 0.24f, 0.018f));
                AppendCylinder(verts, norms, uvs, subTris[3], lowerM, 8);

                Matrix4x4 upperM = Matrix4x4.TRS(new Vector3(inSign * 0.16f, 0.18f, arm * 0.07f),
                    Quaternion.Euler(arm * 18f, 0f, inSign * -72f), new Vector3(0.016f, 0.20f, 0.016f));
                AppendCylinder(verts, norms, uvs, subTris[3], upperM, 8);
            }
            if (!isRear)
            {
                Matrix4x4 tieM = Matrix4x4.TRS(new Vector3(inSign * 0.15f, 0.03f, -0.11f),
                    Quaternion.Euler(0f, 0f, inSign * -84f), new Vector3(0.014f, 0.22f, 0.014f));
                AppendCylinder(verts, norms, uvs, subTris[1], tieM, 8);
            }
            Matrix4x4 hoseM = Matrix4x4.TRS(new Vector3(inSign * 0.09f, 0.09f, 0.06f),
                Quaternion.Euler(35f, 0f, inSign * -30f), new Vector3(0.008f, 0.16f, 0.008f));
            AppendCylinder(verts, norms, uvs, subTris[3], hoseM, 6);

            var mesh = new Mesh { name = "Mesh_Coilover_Suspension_" + wheelIdx, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 4;
            for (int s = 0; s < 4; s++) mesh.SetTriangles(subTris[s], s);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendBox(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris, Matrix4x4 xform)
        {
            Vector3[] faceNormals = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down };
            Vector3[] faceU = { Vector3.right, Vector3.left, Vector3.back, Vector3.forward, Vector3.right, Vector3.right };
            Vector3[] faceV = { Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.back, Vector3.forward };
            Matrix4x4 normalM = xform.inverse.transpose;
            for (int f = 0; f < 6; f++)
            {
                int b = verts.Count;
                Vector3 n = faceNormals[f];
                Vector3 u = faceU[f] * 0.5f;
                Vector3 v = faceV[f] * 0.5f;
                Vector3 c = n * 0.5f;
                Vector3 wn = normalM.MultiplyVector(n).normalized;
                verts.Add(xform.MultiplyPoint3x4(c - u - v)); norms.Add(wn); uvs.Add(Vector2.zero);
                verts.Add(xform.MultiplyPoint3x4(c + u - v)); norms.Add(wn); uvs.Add(Vector2.right);
                verts.Add(xform.MultiplyPoint3x4(c + u + v)); norms.Add(wn); uvs.Add(Vector2.one);
                verts.Add(xform.MultiplyPoint3x4(c - u + v)); norms.Add(wn); uvs.Add(Vector2.up);
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
            }
        }

        private static void AppendCylinder(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris, Matrix4x4 xform, int sides)
        {
            Matrix4x4 normalM = xform.inverse.transpose;
            int sideStart = verts.Count;
            for (int i = 0; i <= sides; i++)
            {
                float frac = i / (float)sides;
                float ang = frac * Mathf.PI * 2f;
                float cx = Mathf.Cos(ang) * 0.5f;
                float cz = Mathf.Sin(ang) * 0.5f;
                Vector3 wn = normalM.MultiplyVector(new Vector3(cx, 0f, cz)).normalized;
                verts.Add(xform.MultiplyPoint3x4(new Vector3(cx, -0.5f, cz))); norms.Add(wn); uvs.Add(new Vector2(frac, 0f));
                verts.Add(xform.MultiplyPoint3x4(new Vector3(cx,  0.5f, cz))); norms.Add(wn); uvs.Add(new Vector2(frac, 1f));
                if (i < sides)
                {
                    int a = sideStart + i * 2;
                    tris.Add(a); tris.Add(a + 1); tris.Add(a + 2);
                    tris.Add(a + 2); tris.Add(a + 1); tris.Add(a + 3);
                }
            }
        }

        private static Mesh CreateRealisticSupercarWheelMesh(bool isLeftWheel, bool isRearWheel, bool aerospace = false)
        {
            Mesh m = new Mesh
            {
                name = $"{(aerospace ? "Roadster2026Aero" : "SupercarWheel")}_{(isRearWheel ? "Rear" : "Front")}_{(isLeftWheel ? "L" : "R")}",
                indexFormat = UnityEngine.Rendering.IndexFormat.UInt32
            };

            int segs = aerospace ? 96 : 64;
            float outSign = isLeftWheel ? -1f : 1f; // Hướng ra mặt ngoài bánh xe

            float rTire = isRearWheel ? 0.349f : 0.334f; // Bán kính đỉnh lốp khớp khít hốc bánh trước/sau
            float rRim  = aerospace ? (isRearWheel ? .284f : .273f) : (isRearWheel ? 0.248f : 0.238f);
            float rBarrel = rRim - 0.015f;               // Bán kính lòng thùng vành trong
            float rHub  = 0.064f;                        // Bán kính bầu moay-ơ trung tâm
            float rCap  = 0.036f;                        // Bán kính chụp logo tâm vành
            float rRotor = rRim * 0.78f;                 // Bán kính đĩa phanh thép

            // Bề rộng lốp xe (Bánh sau siêu xe bản rộng 280mm, bánh trước 245mm)
            float xOutSidewall = outSign * (isRearWheel ? 0.118f : 0.112f);
            float xOutRim      = outSign * (isRearWheel ? 0.104f : 0.098f);
            float xHubFace     = outSign * (isRearWheel ? 0.064f : 0.062f); // Độ lõm sâu (Deep Concave Dish) của tâm mâm
            float xRotor       = outSign * (isRearWheel ? 0.030f : 0.030f); // Mặt đĩa phanh nằm ngay sau các chấu mâm
            float xInRim       = -outSign * (isRearWheel ? 0.145f : 0.128f);
            float xInSidewall  = -outSign * (isRearWheel ? 0.155f : 0.136f);

            List<Vector3> verts = new List<Vector3>(4096);
            List<Vector3> norms = new List<Vector3>(4096);
            List<Vector2> uvs   = new List<Vector2>(4096);

            List<int> trisTire   = new List<int>(4096); // Submesh 0
            List<int> trisRim    = new List<int>(4096); // Submesh 1
            List<int> trisBarrel = new List<int>(2048); // Submesh 2
            List<int> trisRotor  = new List<int>(1024); // Submesh 3

            // Hàm phụ tạo 1 vòng tròn gồm (segs + 1) đỉnh tại (x, r) với pháp tuyến (nx, nr)
            System.Func<float, float, float, float, float, int> addRing = (xPos, radius, nx, nr, vCoord) =>
            {
                int startIdx = verts.Count;
                float nLen = Mathf.Sqrt(nx * nx + nr * nr);
                if (nLen > 0.0001f) { nx /= nLen; nr /= nLen; }
                for (int i = 0; i <= segs; i++)
                {
                    float frac = (float)i / segs;
                    float ang = frac * Mathf.PI * 2f;
                    float s = Mathf.Sin(ang);
                    float c = Mathf.Cos(ang);
                    verts.Add(new Vector3(xPos, c * radius, s * radius));
                    norms.Add(new Vector3(nx, c * nr, s * nr));
                    uvs.Add(new Vector2(vCoord, frac * 8f));
                }
                return startIdx;
            };

            // Hàm phụ nối 2 vòng tròn liên tiếp thành dải tứ giác
            System.Action<List<int>, int, int, bool> connectRings = (targetTris, ringA, ringB, flipWinding) =>
            {
                bool inv = isLeftWheel ^ flipWinding;
                for (int i = 0; i < segs; i++)
                {
                    int a0 = ringA + i;
                    int a1 = ringA + i + 1;
                    int b0 = ringB + i;
                    int b1 = ringB + i + 1;
                    if (!inv)
                    {
                        targetTris.Add(a0); targetTris.Add(b0); targetTris.Add(a1);
                        targetTris.Add(a1); targetTris.Add(b0); targetTris.Add(b1);
                    }
                    else
                    {
                        targetTris.Add(a0); targetTris.Add(a1); targetTris.Add(b0);
                        targetTris.Add(a1); targetTris.Add(b1); targetTris.Add(b0);
                    }
                }
            };

            // =========================================================================
            // SUBMESH 0: LỐP CAO SU THỂ THAO MICHELIN 3D (BO TRÒN HÔNG LỐP, VAI LỐP & RÃNH GAI 3D)
            // =========================================================================
            float rSh0 = rRim + (rTire - rRim) * 0.16f;
            float rSh1 = rRim + (rTire - rRim) * 0.52f;
            float rSh2 = rRim + (rTire - rRim) * 0.84f;
            float rSh3 = rTire - 0.004f;
            float rGroove = rTire - 0.0055f; // Rãnh thoát nước dọc lõm thật 5.5mm

            // Tọa độ X trải từ mép vành ngoài (xOutRim) qua mặt gai lốp vào mép vành trong (xInRim)
            float xTreadOut = Mathf.Lerp(xOutSidewall, xInSidewall, 0.14f);
            float xTreadIn  = Mathf.Lerp(xOutSidewall, xInSidewall, 0.86f);

            int tR0  = addRing(xOutRim,                           rRim,    outSign * 0.85f, -0.52f, 0.00f);
            int tR1  = addRing(Mathf.Lerp(xOutRim, xOutSidewall, 0.65f), rSh0, outSign * 0.96f, -0.25f, 0.06f);
            int tR2  = addRing(xOutSidewall,                      rSh1,    outSign * 1.00f,  0.05f, 0.14f);
            int tR3  = addRing(Mathf.Lerp(xOutSidewall, xTreadOut, 0.45f), rSh2, outSign * 0.80f, 0.60f, 0.22f);
            int tR4  = addRing(xTreadOut,                         rSh3,    outSign * 0.38f,  0.92f, 0.28f);

            // Mặt lốp có 3 rãnh thoát nước dọc 3D (Michelin Pilot Sport 4S / Cup 2 tread ribs)
            int tR5  = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.18f), rTire,   0f, 1.0f, 0.36f);
            int tR6  = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.23f), rGroove, 0f, 1.0f, 0.40f);
            int tR7  = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.28f), rTire,   0f, 1.0f, 0.44f);
            int tR8  = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.47f), rTire + 0.0015f, 0f, 1.0f, 0.50f);
            int tR9  = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.53f), rGroove, 0f, 1.0f, 0.54f);
            int tR10 = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.58f), rTire,   0f, 1.0f, 0.58f);
            int tR11 = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.74f), rTire,   0f, 1.0f, 0.66f);
            int tR12 = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.79f), rGroove, 0f, 1.0f, 0.70f);
            int tR13 = addRing(Mathf.Lerp(xTreadOut, xTreadIn, 0.84f), rTire,   0f, 1.0f, 0.74f);

            int tR14 = addRing(xTreadIn,                          rSh3,   -outSign * 0.38f,  0.92f, 0.80f);
            int tR15 = addRing(Mathf.Lerp(xInSidewall, xTreadIn, 0.45f), rSh2, -outSign * 0.80f, 0.60f, 0.86f);
            int tR16 = addRing(xInSidewall,                       rSh1,   -outSign * 1.00f,  0.05f, 0.93f);
            int tR17 = addRing(xInRim,                            rRim,   -outSign * 0.90f, -0.42f, 1.00f);

            int[] tireRings = { tR0, tR1, tR2, tR3, tR4, tR5, tR6, tR7, tR8, tR9, tR10, tR11, tR12, tR13, tR14, tR15, tR16, tR17 };
            for (int r = 0; r < tireRings.Length - 1; r++)
            {
                connectRings(trisTire, tireRings[r], tireRings[r + 1], false);
            }

            // =========================================================================
            // SUBMESH 1: MÂM ĐÚC HỢP KIM SIÊU XE 10 CHẤU KÉP CHỮ V LÕM SÂU 3D (MAT_RIM)
            // =========================================================================
            // 1.1 Viền Lip Vành Ngoài Phay CNC (Stepped Outer Rim Flange Lip):
            int rimLip0 = addRing(xOutRim - outSign * 0.004f, rRim + 0.002f, outSign * 0.95f,  0.30f, 0.0f);
            int rimLip1 = addRing(xOutRim + outSign * 0.003f, rRim - 0.004f, outSign * 0.98f, -0.20f, 0.2f);
            int rimLip2 = addRing(xOutRim,                    rBarrel,       outSign * 0.80f, -0.60f, 0.5f);
            int rimLip3 = addRing(xOutRim - outSign * 0.022f, rBarrel,       0f,              -1.00f, 0.8f);
            connectRings(trisRim, rimLip0, rimLip1, false);
            connectRings(trisRim, rimLip1, rimLip2, false);
            connectRings(trisRim, rimLip2, rimLip3, false);

            // 1.2 Bầu Moay-ơ Trung Tâm & Nắp Chụp Logo Tâm Vành (Center Hub & Cap):
            int hubR0 = addRing(xOutRim - outSign * 0.020f, 0.0005f, outSign, 0f, 0.0f);
            int hubR1 = addRing(xOutRim - outSign * 0.018f, rCap,    outSign * 0.95f, 0.30f, 0.3f);
            int hubR2 = addRing(xHubFace,                   rCap + 0.005f, outSign * 0.70f, 0.70f, 0.5f);
            int hubR3 = addRing(xHubFace,                   rHub,    outSign * 0.95f, 0.30f, 0.8f);
            int hubR4 = addRing(xHubFace - outSign * 0.024f, rHub * 0.92f, 0f, 1.0f, 1.0f);
            connectRings(trisRim, hubR0, hubR1, false);
            connectRings(trisRim, hubR1, hubR2, false);
            connectRings(trisRim, hubR2, hubR3, false);
            connectRings(trisRim, hubR3, hubR4, false);

            // 1.3 Mười (10) Chấu Kép Chữ V Khí Động Học 3D (5 Twin-V Forged Spoke Pairs) + 5 Ốc Tắc-kê (Lug Bolts):
            int spokePairs = aerospace ? 6 : 5;
            for (int p = 0; p < spokePairs; p++)
            {
                float pairCenterAng = (p / (float)spokePairs) * Mathf.PI * 2f;

                // Ốc tắc-kê 3D (Hex Lug Bolt) nằm giữa mỗi cặp chấu chữ V:
                float lugAng = pairCenterAng + (Mathf.PI / spokePairs);
                float lugR = (rCap + rHub) * 0.52f;
                Vector3 lugCenter = new Vector3(xHubFace + outSign * 0.006f, Mathf.Cos(lugAng) * lugR, Mathf.Sin(lugAng) * lugR);
                AddHexLugBolt(verts, norms, uvs, trisRim, lugCenter, outSign, 0.0065f, 0.007f);

                // Hai nhánh trái/phải của mỗi cặp chấu chữ V (tổng cộng 10 chấu 3D sắc lẹm)
                for (int branch = aerospace ? 0 : -1; branch <= (aerospace ? 0 : 1); branch += 2)
                {
                    // Gốc chấu tại bầu moay-ơ và đỉnh chấu mở chữ V tại vành ngoài
                    float angInner = pairCenterAng + branch * 0.115f;
                    float angOuter = pairCenterAng + branch * 0.255f;

                    // Bề rộng chấu thuôn gọn thể thao (rộng ở chân, thanh mảnh sắc cạnh ở thân)
                    float halfWInner = aerospace ? .012f : 0.0145f;
                    float halfWMid   = aerospace ? .0075f : 0.0115f;
                    float halfWOuter = aerospace ? .009f : 0.0135f;

                    // Chia 4 mặt cắt dọc chiều dài chấu để tạo độ uốn cong Concave 3D chân thực
                    int sections = 4;
                    int spokeBaseVert = verts.Count;
                    float spokeDepth = 0.022f; // Độ dày 3D của thanh chấu (22mm)

                    for (int s = 0; s <= sections; s++)
                    {
                        float t = (float)s / sections;
                        float rCur = Mathf.Lerp(rHub - 0.004f, rBarrel + 0.004f, t);
                        float angCur = Mathf.Lerp(angInner, angOuter, t);

                        // Mặt trước của chấu uốn lượn từ xHubFace (lõm sâu) ra sát mép vành xOutRim (lồi nhẹ ở 75% rồi ôm vào vành)
                        float concaveCurve = t * t * (3f - 2f * t);
                        float archBoost = Mathf.Sin(t * Mathf.PI) * 0.006f;
                        float xFront = Mathf.Lerp(xHubFace + outSign * 0.002f, xOutRim - outSign * 0.003f, concaveCurve) + outSign * archBoost;
                        float xBack  = xFront - outSign * spokeDepth;

                        float halfW = (t < 0.5f)
                            ? Mathf.Lerp(halfWInner, halfWMid, t * 2f)
                            : Mathf.Lerp(halfWMid, halfWOuter, (t - 0.5f) * 2f);

                        Vector3 radialDir = new Vector3(0f, Mathf.Cos(angCur), Mathf.Sin(angCur));
                        Vector3 tangDir   = new Vector3(0f, -Mathf.Sin(angCur), Mathf.Cos(angCur));
                        Vector3 outNormal = new Vector3(outSign, 0f, 0f);

                        // 6 đỉnh mặt cắt ngang của 1 chấu 3D có vát cạnh kim cương (Chamfered 3D Blade):
                        // 0: Chân sau trái, 1: Mép vát trước trái, 2: Sống giữa mặt trước,
                        // 3: Mép vát trước phải, 4: Chân sau phải, 5: Đáy sau
                        Vector3 cFront = radialDir * rCur + new Vector3(xFront, 0f, 0f);
                        Vector3 cBack  = radialDir * rCur + new Vector3(xBack, 0f, 0f);

                        Vector3 p0 = cBack  - tangDir * (halfW * 1.18f);
                        Vector3 p1 = cFront - tangDir * (halfW * 0.82f) - outNormal * 0.002f;
                        Vector3 p2 = cFront + outNormal * 0.0025f; // Sống nổi chính giữa chấu bắt sáng cực đẹp
                        Vector3 p3 = cFront + tangDir * (halfW * 0.82f) - outNormal * 0.002f;
                        Vector3 p4 = cBack  + tangDir * (halfW * 1.18f);
                        Vector3 p5 = cBack;

                        verts.Add(p0); norms.Add((-tangDir * 0.85f + outNormal * 0.52f).normalized); uvs.Add(new Vector2(0.0f, t));
                        verts.Add(p1); norms.Add((-tangDir * 0.35f + outNormal * 0.93f).normalized); uvs.Add(new Vector2(0.25f, t));
                        verts.Add(p2); norms.Add(outNormal);                                         uvs.Add(new Vector2(0.5f, t));
                        verts.Add(p3); norms.Add((tangDir * 0.35f + outNormal * 0.93f).normalized);  uvs.Add(new Vector2(0.75f, t));
                        verts.Add(p4); norms.Add((tangDir * 0.85f + outNormal * 0.52f).normalized);  uvs.Add(new Vector2(1.0f, t));
                        verts.Add(p5); norms.Add(-outNormal);                                        uvs.Add(new Vector2(0.5f, t));
                    }

                    for (int s = 0; s < sections; s++)
                    {
                        int rowA = spokeBaseVert + s * 6;
                        int rowB = spokeBaseVert + (s + 1) * 6;
                        for (int k = 0; k < 5; k++)
                        {
                            int a0 = rowA + k;
                            int a1 = rowA + k + 1;
                            int b0 = rowB + k;
                            int b1 = rowB + k + 1;
                            if (!isLeftWheel)
                            {
                                trisRim.Add(a0); trisRim.Add(b0); trisRim.Add(a1);
                                trisRim.Add(a1); trisRim.Add(b0); trisRim.Add(b1);
                            }
                            else
                            {
                                trisRim.Add(a0); trisRim.Add(a1); trisRim.Add(b0);
                                trisRim.Add(a1); trisRim.Add(b1); trisRim.Add(b0);
                            }
                        }
                    }
                }

                if (aerospace)
                {
                    // Six machined aero petals sit between the thin structural
                    // spokes. Their shallow bevels and open roots expose the
                    // existing brake/inner-barrel assembly in close views.
                    float firstAngle = pairCenterAng + .19f;
                    float lastAngle = pairCenterAng + Mathf.PI * 2f / spokePairs - .19f;
                    int petalStart = verts.Count;
                    float faceX = xOutRim - outSign * .008f;
                    float rootAngle = (firstAngle + lastAngle) * .5f;
                    var petal = new Vector3[6];
                    petal[0] = new Vector3(xHubFace + outSign * .009f,
                        Mathf.Cos(rootAngle) * rBarrel * .48f, Mathf.Sin(rootAngle) * rBarrel * .48f);
                    for (int edge = 0; edge < 5; edge++)
                    {
                        float a = Mathf.Lerp(firstAngle, lastAngle, edge / 4f);
                        petal[edge + 1] = new Vector3(faceX, Mathf.Cos(a) * (rBarrel - .005f),
                            Mathf.Sin(a) * (rBarrel - .005f));
                    }
                    for (int point = 0; point < petal.Length; point++)
                    {
                        verts.Add(petal[point]);
                        norms.Add(new Vector3(outSign, 0f, 0f));
                        uvs.Add(new Vector2(petal[point].y / rRim * .5f + .5f, petal[point].z / rRim * .5f + .5f));
                    }
                    for (int edge = 1; edge < 5; edge++)
                    {
                        trisRotor.Add(petalStart);
                        trisRotor.Add(petalStart + (isLeftWheel ? edge + 1 : edge));
                        trisRotor.Add(petalStart + (isLeftWheel ? edge : edge + 1));
                    }
                }
            }

            // =========================================================================
            // SUBMESH 2: LÒNG THÙNG VÀNH TỐI MÀU & TẤM CHẮN KÍN ĐẶC 100% (MAT_WHEEL_BARREL)
            // =========================================================================
            // Lòng thùng hình trụ nằm phía sau các chấu mâm + Vách chắn kín đặc ở cả mặt sau đĩa phanh và mặt trong gầm xe
            int barR0 = addRing(xOutRim - outSign * 0.022f, rBarrel, 0f, -1.0f, 0.0f);
            int barR1 = addRing(xInRim,                     rBarrel, 0f, -1.0f, 1.0f);
            connectRings(trisBarrel, barR0, barR1, false);

            // Vách chắn tối màu nằm ngay sau đĩa phanh (xRotor - outSign * 0.015f) giúp nhìn qua khe nan hoa thấy chiều sâu tối thăm thẳm, chặn 100% xuyên thấu:
            float xShield = xRotor - outSign * 0.016f;
            int shR0 = addRing(xShield, 0.001f,      outSign, 0f, 0.0f);
            int shR1 = addRing(xShield, rBarrel + 0.002f, outSign, 0f, 1.0f);
            connectRings(trisBarrel, shR0, shR1, false);

            // Tấm chắn đáy trong cùng phía gầm xe (xInRim) hướng vào khung gầm:
            int inCap0 = addRing(xInRim, rBarrel + 0.002f, -outSign, 0f, 0.0f);
            int inCap1 = addRing(xInRim, 0.001f,           -outSign, 0f, 1.0f);
            connectRings(trisBarrel, inCap0, inCap1, false);

            // =========================================================================
            // SUBMESH 3: ĐĨA PHANH THÉP PHAY XƯỚC THÔNG GIÓ (MAT_BRAKE_ROTOR)
            // =========================================================================
            float rRotorInner = rHub * 1.08f;
            int rotR0 = addRing(xRotor - outSign * 0.004f, rRotorInner, outSign * 0.8f,  0.6f, 0.2f);
            int rotR1 = addRing(xRotor,                    rRotorInner, outSign * 1.0f,  0.0f, 0.3f);
            int rotR2 = addRing(xRotor,                    rRotor,      outSign * 1.0f,  0.0f, 0.9f);
            int rotR3 = addRing(xRotor - outSign * 0.012f, rRotor,      0f,              1.0f, 1.0f);
            connectRings(trisRotor, rotR0, rotR1, false);
            connectRings(trisRotor, rotR1, rotR2, false);
            connectRings(trisRotor, rotR2, rotR3, false);

            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.subMeshCount = 4;
            m.SetTriangles(trisTire, 0);
            m.SetTriangles(trisRim, 1);
            m.SetTriangles(trisBarrel, 2);
            m.SetTriangles(trisRotor, 3);
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        private static void AddHexLugBolt(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris, Vector3 center, float outSign, float radius, float height)
        {
            int sides = 6;
            int baseIdx = verts.Count;
            Vector3 topCenter = center + new Vector3(outSign * height, 0f, 0f);
            verts.Add(topCenter);
            norms.Add(new Vector3(outSign, 0f, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));

            for (int i = 0; i <= sides; i++)
            {
                float a = (i / (float)sides) * Mathf.PI * 2f;
                float cy = Mathf.Cos(a) * radius;
                float cz = Mathf.Sin(a) * radius;
                verts.Add(new Vector3(topCenter.x, center.y + cy, center.z + cz));
                norms.Add(new Vector3(outSign * 0.85f, Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f).normalized);
                uvs.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
            }

            for (int i = 0; i < sides; i++)
            {
                int c0 = baseIdx + 1 + i;
                int c1 = baseIdx + 1 + i + 1;
                if (outSign > 0f)
                {
                    tris.Add(baseIdx); tris.Add(c0); tris.Add(c1);
                }
                else
                {
                    tris.Add(baseIdx); tris.Add(c1); tris.Add(c0);
                }
            }
        }

        /// <summary>
        /// Tạo Mesh Cùm Phanh Thể Thao Brembo 6-Piston Uốn Cong 3D Ôm Sát Đĩa Phanh (Thay thế khối Cube thô kệch)
        /// </summary>
        private static Mesh CreateContouredCaliperMesh(bool isLeftWheel, bool isRearWheel, float rRotor)
        {
            Mesh m = new Mesh { name = $"BremboCaliper_{(isLeftWheel ? "L" : "R")}" };
            float outSign = isLeftWheel ? -1f : 1f;

            // Đặt cùm phanh ở góc 10 giờ (bánh trước) hoặc 2 giờ (bánh sau) đúng chuẩn siêu xe
            float startDeg = isRearWheel ? -25f : 140f;
            float endDeg   = isRearWheel ?  35f : 205f;
            int arcSteps = 8;

            float rInner = rRotor * 0.66f;
            float rOuter = rRotor * 1.08f;
            float xFront = outSign * 0.046f; // Nằm ngay giữa đĩa phanh (0.030) và mặt sau chấu mâm (0.048)
            float xBack  = outSign * 0.012f;

            List<Vector3> verts = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();

            for (int i = 0; i <= arcSteps; i++)
            {
                float t = (float)i / arcSteps;
                // Bo tròn 2 đầu cùm phanh
                float endTaper = Mathf.Sin(t * Mathf.PI);
                float rInCur = Mathf.Lerp(rInner + 0.008f, rInner, endTaper);
                float rOutCur = Mathf.Lerp(rOuter - 0.008f, rOuter, endTaper);

                float ang = Mathf.Lerp(startDeg, endDeg, t) * Mathf.Deg2Rad;
                Vector3 rad = new Vector3(0f, Mathf.Cos(ang), Mathf.Sin(ang));

                // 4 điểm mặt cắt cùm phanh
                verts.Add(rad * rInCur  + new Vector3(xBack,  0f, 0f));
                verts.Add(rad * rInCur  + new Vector3(xFront, 0f, 0f));
                verts.Add(rad * rOutCur + new Vector3(xFront, 0f, 0f));
                verts.Add(rad * rOutCur + new Vector3(xBack,  0f, 0f));

                uvs.Add(new Vector2(0f, t));
                uvs.Add(new Vector2(0.35f, t));
                uvs.Add(new Vector2(0.70f, t));
                uvs.Add(new Vector2(1f, t));
            }

            for (int i = 0; i < arcSteps; i++)
            {
                int bA = i * 4;
                int bB = (i + 1) * 4;
                for (int k = 0; k < 4; k++)
                {
                    int kNext = (k + 1) % 4;
                    int a0 = bA + k;
                    int a1 = bA + kNext;
                    int c0 = bB + k;
                    int c1 = bB + kNext;
                    if (!isLeftWheel)
                    {
                        tris.Add(a0); tris.Add(c0); tris.Add(a1);
                        tris.Add(a1); tris.Add(c0); tris.Add(c1);
                    }
                    else
                    {
                        tris.Add(a0); tris.Add(a1); tris.Add(c0);
                        tris.Add(a1); tris.Add(c1); tris.Add(c0);
                    }
                }
            }

            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
