using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.Vehicle
{
    public static class RoadsterQuickSetup
    {
        public const string MONOCOQUE_CHASSIS_NAME = "Monocoque_Chassis_V6";

        private static Material sharedCarbonMat;
        private static Mesh cachedMonocoqueMesh;

        public static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(obj);
            else
                UnityEngine.Object.DestroyImmediate(obj);
        }

        /// <summary>
        /// Kiểm tra xem xe đã có khung gầm nguyên khối Monocoque phiên bản mới nhất chưa.
        /// </summary>
        public static bool NeedsCockpitOrUnderbodyUpgrade(Transform carRoot)
        {
            if (carRoot == null) return false;
            Transform cockpit = carRoot.Find("Tesla_Cockpit_Interior");
            if (cockpit == null) return true;
            if (cockpit.Find(MONOCOQUE_CHASSIS_NAME) == null) return true;
            if (cockpit.Find(RoadsterCabinDetail.DetailRootName) == null) return true;
            return false;
        }

        /// <summary>
        /// Tạo nội thất buồng lái Cabin xe điện Tesla Roadster thể thao siêu nét
        /// kèm KHUNG GẦM ĐÚC NGUYÊN KHỐI 1 MẢNH (1-Piece Sculpted Carbon Monocoque)
        /// có 4 hốc khoét bánh xe chuẩn xác, tuyệt đối không lồi ra khỏi thân xe hay chạm bánh.
        /// </summary>
        public static void CreateCockpitInterior(Transform carRoot)
        {
            if (carRoot == null) return;

            Transform existing = carRoot.Find("Tesla_Cockpit_Interior");
            if (existing != null)
            {
                HideLegacyGearShifter(existing);
                if (existing.Find(MONOCOQUE_CHASSIS_NAME) == null)
                {
                    if (cachedMonocoqueMesh == null) cachedMonocoqueMesh = BuildMonocoqueChassisMesh();
                    var tub = new GameObject(MONOCOQUE_CHASSIS_NAME);
                    tub.transform.SetParent(existing, false);
                    tub.AddComponent<MeshFilter>().sharedMesh = cachedMonocoqueMesh;
                    tub.AddComponent<MeshRenderer>().sharedMaterial = RoadsterCabinDetail.GetCarbonMaterial();
                }
                RoadsterCabinDetail.EnsureDetails(carRoot);
                return;
            }

            GameObject interiorObj = new GameObject("Tesla_Cockpit_Interior");
            interiorObj.transform.SetParent(carRoot, false);
            interiorObj.transform.localPosition = Vector3.zero;
            interiorObj.transform.localRotation = Quaternion.identity;

            // Vật liệu nội thất & khung gầm Carbon nguyên khối (chia sẻ qua cache tránh rò rỉ Material)
            Shader stdShader = Shader.Find("Standard");
            if (sharedCarbonMat == null)
            {
                Shader carbonShader = Resources.Load<Shader>("Shaders/MetropolisWheelPBR") ?? Shader.Find("Metropolis/WheelPBR") ?? stdShader;
                sharedCarbonMat = new Material(carbonShader) { name = "Mat_MonocoqueCarbon", hideFlags = HideFlags.DontSave };
                sharedCarbonMat.color = new Color(0.105f, 0.108f, 0.118f);
                sharedCarbonMat.SetColor("_Color", new Color(0.105f, 0.108f, 0.118f));
                sharedCarbonMat.SetFloat("_Metallic", 0.22f);
                sharedCarbonMat.SetFloat("_Glossiness", 0.50f);
            }
            Material matCarbon = sharedCarbonMat;
            RoadsterCabinDetail.ConfigureCarbonMaterial(matCarbon);

            // Đèn chiếu sáng nội thất.
            GameObject fillLightObj = new GameObject("Cabin_Interior_FillLight");
            fillLightObj.transform.SetParent(interiorObj.transform, false);
            fillLightObj.transform.localPosition = new Vector3(0f, 0.94f, 0.04f);
            Light cabinLight = fillLightObj.AddComponent<Light>();
            cabinLight.type = LightType.Point;
            cabinLight.range = 1.45f;
            cabinLight.intensity = 0.30f;
            cabinLight.color = new Color(0.95f, 0.97f, 1.0f);
            cabinLight.shadows = LightShadows.None;

            // 6. KHUNG GẦM & SÀN CABIN ĐÚC NGUYÊN KHỐI 1 MẢNH DUY NHẤT (1-Piece Sculpted Carbon Monocoque)
            // Loại bỏ hoàn toàn kiểu ghép nhiều tấm hộp rời rạc; tích hợp 4 hốc khoét bánh xe chuẩn xác!
            GameObject monocoqueObj = new GameObject(MONOCOQUE_CHASSIS_NAME);
            monocoqueObj.transform.SetParent(interiorObj.transform, false);
            monocoqueObj.transform.localPosition = Vector3.zero;
            monocoqueObj.transform.localRotation = Quaternion.identity;
            monocoqueObj.transform.localScale = Vector3.one;

            if (cachedMonocoqueMesh == null) cachedMonocoqueMesh = BuildMonocoqueChassisMesh();
            MeshFilter mf = monocoqueObj.AddComponent<MeshFilter>();
            mf.sharedMesh = cachedMonocoqueMesh;

            MeshRenderer mr = monocoqueObj.AddComponent<MeshRenderer>();
            mr.sharedMaterial = matCarbon;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
            mr.receiveShadows = true;

            RoadsterCabinDetail.EnsureDetails(carRoot);
        }

        private static void HideLegacyGearShifter(Transform interiorRoot)
        {
            if (interiorRoot == null) return;
            Transform legacy = interiorRoot.Find("Tesla_Gear_Shifter");
            if (legacy != null) legacy.gameObject.SetActive(false);
        }

        private static Mesh BuildMonocoqueChassisMesh()
        {
            const int zSlices = 72;
            const int ringVerts = 11;
            const float zMin = -1.94f;
            const float zMax = 2.00f;

            List<Vector3> verts = new List<Vector3>(1200);
            List<Vector2> uvs = new List<Vector2>(1200);
            List<int> tris = new List<int>(6400);

            // 1. Thân bồn nguyên khối chạy dọc từ đuôi khuếch tán (zMin) tới mũi xe (zMax)
            for (int i = 0; i <= zSlices; i++)
            {
                float tZ = i / (float)zSlices;
                float z = Mathf.Lerp(zMin, zMax, tZ);

                float w = EvaluateMonocoqueHalfWidth(z);
                float yBot = EvaluateMonocoqueBottomY(z);
                EvaluateMonocoqueTopProfile(z, w, out float yFloor, out float yRim, out float wIn);

                float wBot = Mathf.Max(0.20f, w - 0.03f);
                float ySideLow = Mathf.Min(yRim - 0.005f, yBot + 0.028f);

                // Vòng 11 điểm khép kín quanh tiết diện ngang (theo chiều pháp tuyến hướng ra ngoài khối đặc)
                verts.Add(new Vector3(0f, yBot, z));           // 0: Tâm đáy gầm
                verts.Add(new Vector3(wBot, yBot, z));         // 1: Mép vát đáy phải
                verts.Add(new Vector3(w, ySideLow, z));        // 2: Cạnh sườn dưới phải
                verts.Add(new Vector3(w, yRim, z));            // 3: Đỉnh thành ngoài phải
                verts.Add(new Vector3(wIn, yRim, z));          // 4: Đỉnh thành trong phải
                verts.Add(new Vector3(wIn, yFloor, z));        // 5: Chân sàn phải
                verts.Add(new Vector3(-wIn, yFloor, z));       // 6: Chân sàn trái
                verts.Add(new Vector3(-wIn, yRim, z));         // 7: Đỉnh thành trong trái
                verts.Add(new Vector3(-w, yRim, z));           // 8: Đỉnh thành ngoài trái
                verts.Add(new Vector3(-w, ySideLow, z));       // 9: Cạnh sườn dưới trái
                verts.Add(new Vector3(-wBot, yBot, z));        // 10: Mép vát đáy trái

                for (int k = 0; k < ringVerts; k++)
                {
                    uvs.Add(new Vector2(k / (float)ringVerts, tZ * 4f));
                }
            }

            for (int i = 0; i < zSlices; i++)
            {
                int rowA = i * ringVerts;
                int rowB = (i + 1) * ringVerts;
                for (int k = 0; k < ringVerts; k++)
                {
                    int kNext = (k + 1) % ringVerts;
                    int a0 = rowA + k;
                    int a1 = rowA + kNext;
                    int b0 = rowB + k;
                    int b1 = rowB + kNext;

                    tris.Add(a0);
                    tris.Add(a1);
                    tris.Add(b0);

                    tris.Add(a1);
                    tris.Add(b1);
                    tris.Add(b0);
                }
            }

            // 2. Bịt kín mặt đầu & mặt đuôi của khối đúc (Rear & Front End Caps)
            float yRearBot = EvaluateMonocoqueBottomY(zMin);
            EvaluateMonocoqueTopProfile(zMin, EvaluateMonocoqueHalfWidth(zMin), out float yRearTop, out _, out _);
            int rearCenterIdx = verts.Count;
            verts.Add(new Vector3(0f, 0.5f * (yRearBot + yRearTop), zMin));
            uvs.Add(new Vector2(0.5f, 0f));
            for (int k = 0; k < ringVerts; k++)
            {
                int kNext = (k + 1) % ringVerts;
                tris.Add(rearCenterIdx);
                tris.Add(kNext);
                tris.Add(k);
            }

            int frontRingStart = zSlices * ringVerts;
            float yFrontBot = EvaluateMonocoqueBottomY(zMax);
            EvaluateMonocoqueTopProfile(zMax, EvaluateMonocoqueHalfWidth(zMax), out float yFrontTop, out _, out _);
            int frontCenterIdx = verts.Count;
            verts.Add(new Vector3(0f, 0.5f * (yFrontBot + yFrontTop), zMax));
            uvs.Add(new Vector2(0.5f, 1f));
            for (int k = 0; k < ringVerts; k++)
            {
                int kNext = (k + 1) % ringVerts;
                tris.Add(frontCenterIdx);
                tris.Add(frontRingStart + k);
                tris.Add(frontRingStart + kNext);
            }

            // 3. Tích hợp 4 vòm hốc bánh xe cong 3D liền khối (nằm gọn hoàn toàn bên dưới nắp capo & hông xe mới)
            AppendWheelArchHood(verts, uvs, tris, -1f, 1.253f, 0.335f, 0.340f, 0.42f, 0.76f); // Bánh trước trái (FL)
            AppendWheelArchHood(verts, uvs, tris,  1f, 1.253f, 0.335f, 0.340f, 0.42f, 0.76f); // Bánh trước phải (FR)
            AppendWheelArchHood(verts, uvs, tris, -1f, -1.478f, 0.350f, 0.355f, 0.46f, 0.78f); // Bánh sau trái (RL)
            AppendWheelArchHood(verts, uvs, tris,  1f, -1.478f, 0.350f, 0.355f, 0.46f, 0.78f); // Bánh sau phải (RR)

            Mesh mesh = new Mesh { name = "Tesla_Monocoque_1Piece_4WheelCutouts", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float EvaluateMonocoqueHalfWidth(float z)
        {
            // Biên dạng thân xe cơ sở (nằm gọn hoàn toàn bên trong vỏ ngoài TeslaRoadster2026.obj)
            float wBody;
            if (z > 1.66f)
            {
                float t = Mathf.Clamp01((z - 1.66f) / (2.00f - 1.66f));
                wBody = Mathf.Lerp(0.74f, 0.48f, 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI));
            }
            else if (z < -1.04f)
            {
                if (z >= -1.84f)
                {
                    float t = Mathf.Clamp01((-1.04f - z) / 0.80f);
                    wBody = Mathf.Lerp(0.74f, 0.64f, t);
                }
                else
                {
                    float t = Mathf.Clamp01((-1.84f - z) / 0.10f);
                    wBody = Mathf.Lerp(0.64f, 0.48f, 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI));
                }
            }
            else
            {
                wBody = 0.74f;
            }

            float w = wBody;

            // Hốc khoét 2 bánh trước (tâm Z = +1.253m, bán kính lốp = 0.334m, chừa rộng cho góc bẻ lái ±28°)
            float dzFront = Mathf.Abs(z - 1.253f);
            if (dzFront < 0.44f)
            {
                float wFrontCut = 0.42f;
                if (dzFront <= 0.30f)
                {
                    w = Mathf.Min(w, wFrontCut);
                }
                else
                {
                    float t = (dzFront - 0.30f) / 0.14f;
                    float smooth = 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI);
                    w = Mathf.Min(w, Mathf.Lerp(wFrontCut, wBody, smooth));
                }
            }

            // Hốc khoét 2 bánh sau (tâm Z = -1.478m, bán kính lốp = 0.349m)
            float dzRear = Mathf.Abs(z + 1.478f);
            if (dzRear < 0.45f)
            {
                float wRearCut = 0.46f;
                if (dzRear <= 0.32f)
                {
                    w = Mathf.Min(w, wRearCut);
                }
                else
                {
                    float t = (dzRear - 0.32f) / 0.13f;
                    float smooth = 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI);
                    w = Mathf.Min(w, Mathf.Lerp(wRearCut, wBody, smooth));
                }
            }

            return w;
        }

        private static float EvaluateMonocoqueBottomY(float z)
        {
            // Nằm cao hơn mặt đáy vỏ xe ngoài 2.5 - 3.5cm để 100% không bao giờ thò hay nhấp nháy Z-fighting dưới gầm
            if (z > 1.00f)
            {
                float t = Mathf.Clamp01((z - 1.00f) / 1.00f);
                return Mathf.Lerp(0.148f, 0.185f, t * t);
            }
            if (z < -1.75f)
            {
                float t = Mathf.Clamp01((-1.75f - z) / 0.19f);
                return Mathf.Lerp(0.148f, 0.195f, t * t);
            }
            return 0.148f;
        }

        private static void EvaluateMonocoqueTopProfile(float z, float w, out float yFloor, out float yRim, out float wIn)
        {
            // Cao độ mặt sàn liên tục từ khoang trước -> buồng lái -> khoang cốp sau
            if (z >= 0.60f)
            {
                if (z <= 0.84f)
                {
                    float t = Mathf.SmoothStep(0f, 1f, (z - 0.60f) / 0.24f);
                    yFloor = Mathf.Lerp(0.255f, 0.46f, t);
                }
                else if (z <= 1.45f)
                {
                    yFloor = 0.46f;
                }
                else
                {
                    float t = Mathf.SmoothStep(0f, 1f, (z - 1.45f) / 0.55f);
                    yFloor = Mathf.Lerp(0.46f, 0.32f, t);
                }
            }
            else if (z >= -0.36f)
            {
                yFloor = 0.255f;
            }
            else if (z >= -0.62f)
            {
                float t = Mathf.SmoothStep(0f, 1f, (-0.36f - z) / 0.26f);
                yFloor = Mathf.Lerp(0.255f, 0.33f, t);
            }
            else if (z >= -1.12f)
            {
                yFloor = 0.33f;
            }
            else if (z >= -1.32f)
            {
                float t = Mathf.SmoothStep(0f, 1f, (-1.12f - z) / 0.20f);
                yFloor = Mathf.Lerp(0.33f, 0.41f, t);
            }
            else
            {
                float t = Mathf.SmoothStep(0f, 1f, (-1.32f - z) / 0.62f);
                yFloor = Mathf.Lerp(0.41f, 0.30f, t);
            }

            // Thành bồn hai bên (bậc cửa & vách sườn cốp đúc liền khối)
            float cabinFrontBlend = Mathf.SmoothStep(0f, 1f, (0.80f - z) / 0.14f);
            float cabinRearBlend = Mathf.SmoothStep(0f, 1f, (z + 1.04f) / 0.14f);
            float tubMask = cabinFrontBlend * cabinRearBlend;

            yRim = Mathf.Lerp(yFloor + 0.015f, Mathf.Max(yFloor + 0.02f, 0.43f), tubMask);
            float wallThick = Mathf.Lerp(0.03f, 0.055f, tubMask);
            wIn = Mathf.Max(0.22f, w - wallThick);
        }

        private static void AppendWheelArchHood(
            List<Vector3> verts,
            List<Vector2> uvs,
            List<int> tris,
            float sideSign,
            float zCenter,
            float yCenter,
            float radius,
            float xInner,
            float xOuter)
        {
            const int arcSegments = 14;
            const float degStart = 22f;
            const float degEnd = 158f;
            const float shellThickness = 0.006f;

            int baseIdx = verts.Count;
            // Mặt dưới hốc lốp (nhìn từ bánh xe lên) + mặt trên hốc lốp (chắn nhìn xuyên từ khe nắp capo)
            for (int layer = 0; layer < 2; layer++)
            {
                float r = radius + layer * shellThickness;
                for (int s = 0; s <= arcSegments; s++)
                {
                    float t = s / (float)arcSegments;
                    float rad = Mathf.Lerp(degStart, degEnd, t) * Mathf.Deg2Rad;
                    float z = zCenter + r * Mathf.Cos(rad);
                    float y = yCenter + r * Mathf.Sin(rad);

                    verts.Add(new Vector3(sideSign * xInner, y, z));
                    verts.Add(new Vector3(sideSign * xOuter, y, z));
                    uvs.Add(new Vector2(0f, t));
                    uvs.Add(new Vector2(1f, t));
                }
            }

            int stride = (arcSegments + 1) * 2;
            for (int s = 0; s < arcSegments; s++)
            {
                int i0 = baseIdx + s * 2;
                int i1 = i0 + 1;
                int i2 = i0 + 2;
                int i3 = i0 + 3;

                int o0 = i0 + stride;
                int o1 = i1 + stride;
                int o2 = i2 + stride;
                int o3 = i3 + stride;

                if (sideSign > 0f)
                {
                    // Mặt dưới hốc lốp (hướng xuống bánh xe)
                    tris.Add(i0); tris.Add(i2); tris.Add(i1);
                    tris.Add(i1); tris.Add(i2); tris.Add(i3);
                    // Mặt trên hốc lốp
                    tris.Add(o0); tris.Add(o1); tris.Add(o2);
                    tris.Add(o1); tris.Add(o3); tris.Add(o2);
                }
                else
                {
                    tris.Add(i0); tris.Add(i1); tris.Add(i2);
                    tris.Add(i1); tris.Add(i3); tris.Add(i2);

                    tris.Add(o0); tris.Add(o2); tris.Add(o1);
                    tris.Add(o1); tris.Add(o2); tris.Add(o3);
                }
            }
        }

    }
}
