using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using static TeslaRoadster.EditorTools.AuroraIslandRoadMesh;

namespace TeslaRoadster.EditorTools
{
    public static partial class AuroraIslandAuthoring
    {
        private static Transform PlaceWestDistrict(StringBuilder report)
        {
            Transform district = Group("Tây Vịnh · Khu thể thao và nhà vườn");
            Transform sports = Group("Sân vận động và công trình thể thao", district);
            Transform houses = Group("Phố nhà vườn Tây Vịnh", district);
            Transform landscaping = Group("Cây xanh và chiếu sáng Tây Vịnh", district);
            var platforms = new Geometry();
            var paths = new Geometry();
            var parking = new Geometry();
            var stripes = new Geometry();
            const float plazaY = WestLevel + .18f;
            const float platformY = WestLevel + .23f;
            const float yardY = WestLevel + .10f;

            Facility("West_Stadium", "Sân vận động Tây Vịnh", WestStadium.x, WestStadium.y, 211f, 164f);
            Facility("West_Sports_Arena", "Nhà thi đấu đa năng", -3076f, 145f, 109f, 77f);
            Facility("West_Aquatic_Centre", "Trung tâm thể thao dưới nước", -2722f, 142f, 105f, 76f);

            // Subdivide the 511.5m-wide WestPromenade into 5 clean <=103m segments so PhysX never warns on >500m triangles!
            // Keep strictly south of stadiumFrontage (z=250) south sidewalk (230.45..234.65).
            const int promenadeSegments = 5;
            const float promenadeStartX = -3126f;
            const float promenadeSegW = 511.5f / promenadeSegments; // 102.3m each
            for (int seg = 0; seg < promenadeSegments; seg++)
                paths.Rect(promenadeStartX + (seg + .5f) * promenadeSegW, 225.25f, promenadeSegW, 10.4f, plazaY);
            paths.Rect(-2580.75f, 225.25f, 45.5f, 10.4f, plazaY);

            // Ceremonial forecourts & level entrance approaches connecting promenade to all three sports venues.
            paths.Rect(-3076f, 202.75f, 18f, 38.5f, plazaY);
            paths.Rect(-3076f, 203f, 42f, 18f, plazaY);
            paths.Rect(WestStadium.x, 220.5f, 84f, 3.4f, plazaY);
            paths.Rect(-2722f, 201f, 18f, 42f, plazaY);
            paths.Rect(-2722f, 201f, 42f, 18f, plazaY);
            platforms.Box(-3040f, -3028f, WestLevel - 1.0f, plazaY, 197f, 209f);
            platforms.Box(-2775.5f, -2760.5f, WestLevel - 1.0f, plazaY, 193.5f, 208.5f);
            paths.Rect(WestStadium.x, 232.55f, 16f, 4.2f, plazaY);
            paths.Rect(-3065f, 232.55f, 12f, 4.2f, plazaY);
            paths.Rect(-2730f, 232.55f, 12f, 4.2f, plazaY);

            parking.Rect(-2609f, 157f, 83f, 124f, plazaY);
            parking.Rect(-2609f, 226.8f, 11f, 15.6f, plazaY);
            for (int i = 0; i < 19; i++)
            {
                float z = 105f + i * 5.65f;
                stripes.Rect(-2637f, z, 17f, .22f, plazaY + .025f);
                stripes.Rect(-2581f, z, 17f, .22f, plazaY + .025f);
            }
            stripes.Rect(-2609f, 157f, .24f, 97f, plazaY + .025f);

            string[] models = { "Residence_Limestone_Villa", "Residence_Terracotta_Row", "Residence_Modern_Loft" };
            for (int i = 0; i < 7; i++)
            {
                float x = -2798f - i * 39f;
                foreach (int side in new[] { -1, 1 })
                {
                    float z = WestHomesZ + side * 31f;
                    int variant = (i + (side == 1 ? 1 : 0)) % models.Length;
                    platforms.Box(x - 12f, x + 12f, WestLevel - 1f, yardY, z - 9f, z + 9f);
                    Place(models[variant], houses, new Vector3(x, yardY, z), Vector3.back * side).name =
                        $"Nhà vườn {(side == 1 ? 'B' : 'N')}{i + 1:D2}";
                    paths.Rect(x, WestHomesZ + side * 25.25f, 4.4f, 11.5f, yardY);
                    Place("Park_Shade_Tree", landscaping, new Vector3(x - 17f, WestLevel - .30f, z + side * 7f),
                        Vector3.forward, scale: .78f + .09f * variant);
                    Place("Street_Lamp", landscaping, new Vector3(x + 16f, WestLevel - .27f, WestHomesZ + side * 20.3f),
                        Vector3.back * side);
                }
            }

            // Promenade palm avenue & north-side roadway street lamps
            foreach (float x in new[] { -3124f, -3045f, -2990f, -2950f, -2868f, -2830f, -2775f, -2685f, -2560f })
            {
                Place("Palm", landscaping, new Vector3(x, plazaY, 228.5f), Vector3.forward, scale: 1.10f);
                Place("Street_Lamp", landscaping, new Vector3(x, WestLevel - .26f, 271.2f), Vector3.back);
            }

            // Promenade landscaped flowerbeds, seating benches & matching bins
            foreach (float x in new[] { -3123f, -3036f, -2964f, -2860f, -2790f, -2678f, -2570f })
            {
                Place("Park_Flowerbed", landscaping, new Vector3(x, plazaY, 223.0f), Vector3.forward);
                Place("Bench", landscaping, new Vector3(x + 4.5f, plazaY, 223.0f), Vector3.forward);
                Place("Street_Bin", landscaping, new Vector3(x + 6.7f, plazaY, 223.0f), Vector3.forward);
            }

            // Ceremonial West_Flagpole rows flanking the Stadium, Sports Arena & Aquatic Centre approaches
            foreach (float x in new[] { -2944f, -2936f, -2928f, -2920f, -2900f, -2892f, -2884f, -2876f })
            {
                Place("West_Flagpole", sports, new Vector3(x, plazaY, 221.2f), Vector3.forward);
            }
            foreach (float x in new[] { -3093f, -3059f })
            {
                Place("West_Flagpole", sports, new Vector3(x, plazaY, 196f), Vector3.forward);
                Place("West_Flagpole", sports, new Vector3(x, plazaY, 210f), Vector3.forward);
            }
            foreach (float x in new[] { -2739f, -2705f })
            {
                Place("West_Flagpole", sports, new Vector3(x, plazaY, 194f), Vector3.forward);
                Place("West_Flagpole", sports, new Vector3(x, plazaY, 208f), Vector3.forward);
            }

            // Illuminated West_Banner_Totem wayfinding pylons framing all three drop-off entrances
            foreach (float x in new[] { -3075f, -3055f, -2921f, -2899f, -2740f, -2720f })
            {
                Place("West_Banner_Totem", sports, new Vector3(x, plazaY, 229.0f), Vector3.forward);
            }

            // Promenade & approach lighting for rich dusk/night illumination (all strictly clear of road, sidewalks & palms)
            foreach (float x in new[] { -3108f, -3018f, -2972f, -2934f, -2886f, -2846f, -2804f, -2760f, -2696f, -2632f, -2582f })
            {
                Place("Street_Lamp", landscaping, new Vector3(x, plazaY, 229.2f), Vector3.back);
            }
            Place("Street_Lamp", landscaping, new Vector3(-3088f, plazaY, 203f), Vector3.right);
            Place("Street_Lamp", landscaping, new Vector3(-3064f, plazaY, 203f), Vector3.left);
            Place("Street_Lamp", landscaping, new Vector3(-2734f, plazaY, 201f), Vector3.right);
            Place("Street_Lamp", landscaping, new Vector3(-2710f, plazaY, 201f), Vector3.left);

            // Sculptural plaza centerpieces, seating pockets & landscaped beds between the three venues
            Place("Park_Sculpture", landscaping, new Vector3(-3034f, plazaY, 203f), Vector3.forward);
            Place("Bench", landscaping, new Vector3(-3034f, plazaY, 198.2f), Vector3.forward);
            Place("Bench", landscaping, new Vector3(-3034f, plazaY, 207.8f), Vector3.back);

            Place("Park_Fountain", landscaping, new Vector3(-2768f, plazaY, 201f), Vector3.forward);
            Place("Bench", landscaping, new Vector3(-2768f, plazaY, 194.5f), Vector3.forward);
            Place("Bench", landscaping, new Vector3(-2768f, plazaY, 207.5f), Vector3.back);

            foreach (var bed in new[] { (-3092f, 216f), (-3060f, 216f), (-2738f, 215f), (-2706f, 215f) })
            {
                float bedY = NaturalHeight(Point(bed.Item1, bed.Item2)) - .04f;
                Place("Park_Flowerbed", landscaping, new Vector3(bed.Item1, bedY, bed.Item2), Vector3.forward);
            }
            foreach (var palmPt in new[]
            {
                (-3044f, 211f), (-3024f, 211f), (-3044f, 195f), (-3024f, 195f),
                (-2782f, 211f), (-2754f, 211f), (-2782f, 191f), (-2754f, 191f),
            })
            {
                Place("Palm", landscaping, new Vector3(palmPt.Item1, WestLevel - .24f, palmPt.Item2), Vector3.forward, scale: 1.06f);
            }

            var random = new System.Random(1297);
            for (int i = 0; i < 18; i++)
            {
                Plant(-3315f + i * 43f, 301f);
                Plant(-3337f + i * 44f, 355f);
                Plant(-3322f + i * 44f, -257f);
                if (i % 2 == 0) Plant(-3286f + i * 41f, -304f);
                if (i % 3 != 0) Plant(-3130f + i * 28f, 51f);
            }

            platforms.Save("Bệ sân vận động và nhà vườn", Baked + "/WestPlatforms.asset", district,
                Mat("WestWarmStone", "B8B1A0", .13f, "EBE8E2"), true);
            paths.Save("Quảng trường và lối vào Tây Vịnh", Baked + "/WestPromenade.asset", district,
                Mat("WestPromenade", "B7B5A7", .16f, "F1E7D3"), true);
            parking.Save("Bãi đỗ xe Tây Vịnh", Baked + "/WestParking.asset", district,
                Mat("WestParking", "464F54", .15f, "EBE8E2"), true);
            stripes.Save("Vạch bãi đỗ Tây Vịnh", Baked + "/WestParkingPaint.asset", district,
                Mat("WestMarking", "E8D4AC", .16f), false);
            report.AppendLine("Tây Vịnh: sân vận động 204 × 159 m, nhà thi đấu, trung tâm thể thao dưới nước, quảng trường cờ lễ hội, 14 nhà vườn và bãi đỗ xe.");
            return district;

            void Facility(string key, string label, float x, float z, float width, float depth)
            {
                platforms.Box(x - width * .5f, x + width * .5f, WestLevel - 1.1f, platformY,
                    z - depth * .5f, z + depth * .5f);
                Place(key, sports, new Vector3(x, platformY, z), Vector3.forward).name = label;
            }

            void Plant(float x, float z)
            {
                x += (float)random.NextDouble() * 14f - 7f;
                z += (float)random.NextDouble() * 20f - 10f;
                if (Mathf.Abs(z) < 24f) return;
                if (Mathf.Abs(x + 3150f) < 24f && z > -24f && z < 326f) return;
                if (Mathf.Abs(z - WestFrontageZ) < 24f && x > -3174f && x < -2516f) return;
                if (Mathf.Abs(x + 2660f) < 24f && z > -262f && z < 24f) return;
                if (Mathf.Abs(z - WestHomesZ) < 24f && x > -3344f && x < -2636f) return;
                if (x > -3019f && x < -2801f && z > 51f && z < 223f) return;
                if (x > -3134f && x < -3018f && z > 103f && z < 187f) return;
                if (x > -2778f && x < -2666f && z > 100f && z < 184f) return;
                if (x > -2655f && x < -2563f && z > 91f && z < 236f) return;
                Vector3 point = new Vector3(x, NaturalHeight(Point(x, z)) - .31f, z);
                Place(random.Next(4) == 0 ? "Palm" : "Park_Shade_Tree", landscaping, point,
                    Quaternion.Euler(0f, random.Next(360), 0f) * Vector3.forward, .86f + (float)random.NextDouble() * .55f);
            }
        }

        private static void CaptureWestDistrictIllustration()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            const int width = 1200, height = 720;
            var cameraObject = new GameObject("Ảnh minh họa Tây Vịnh");
            var camera = cameraObject.AddComponent<Camera>();
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                Vector3 lens = new Vector3(-2692f, 177f, 407f);
                camera.transform.SetPositionAndRotation(lens, Quaternion.LookRotation(new Vector3(-2902f, 29f, 131f) - lens));
                camera.fieldOfView = 52f;
                camera.nearClipPlane = 12f;
                camera.farClipPlane = 2600f;
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                image.Apply(false);
                Directory.CreateDirectory(AuroraNavigationBake.Output);
                File.WriteAllBytes(AuroraNavigationBake.Output + "/Stadium.png", image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(image);
            }
        }
    }
}
