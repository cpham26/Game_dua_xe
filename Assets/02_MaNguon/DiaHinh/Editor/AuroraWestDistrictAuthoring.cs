using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using static TeslaRoadster.EditorTools.AuroraIslandRoadMesh;

namespace TeslaRoadster.EditorTools
{
    public static partial class AuroraIslandAuthoring
    {
        private static Transform PlaceWestDistrict(Terrain terrain, List<Route> routes, StringBuilder report)
        {
            Transform district = Group("Tây Vịnh · Khu thể thao và nhà vườn");
            Transform sports = Group("Sân vận động và công trình thể thao", district);
            Transform commercial = Group("Khu thương mại và cao tầng Tây Vịnh", district);
            Transform houses = Group("Phố nhà vườn Tây Vịnh", district);
            Transform community = Group("Công viên và chợ cộng đồng Tây Vịnh", district);
            Transform landscaping = Group("Cây xanh và chiếu sáng Tây Vịnh", district);
            var platforms = new Geometry();
            var paths = new Geometry();
            const float plazaY = WestLevel + .18f;
            const float platformY = WestLevel + .23f;
            const float yardY = WestLevel + .10f;
            const float plinthY = WestLevel + .20f + .146f;
            const float skirtY = WestLevel - 1.10f;

            var guard = new DistrictPlacementGuard(routes);
            // Reserve West_Stadium, West_Sports_Arena, West_Aquatic_Centre & perimeter fences (AuroraFacilityParking.Venue bounds)
            guard.ReserveRect(new Rect2D(-3019f, -2801f, 52f, 222f));
            guard.ReserveRect(new Rect2D(-3133f, -3019f, 105f, 186f));
            guard.ReserveRect(new Rect2D(-2777f, -2667f, 103f, 182f));
            // Reserve WestParking & WestNorthMallParking + driveway throats
            guard.ReserveRect(new Rect2D(-2670f, -2550f, 85f, 222f));
            guard.ReserveRect(new Rect2D(-2620f, -2598f, 218f, 236f));
            guard.ReserveRect(new Rect2D(-2842f, -2748f, 270f, 332f));
            guard.ReserveRect(new Rect2D(-2805f, -2785f, 250f, 276f));
            // Reserve WestPromenade & venue forecourts
            guard.ReserveRect(new Rect2D(-3128f, -2460f, 218f, 232f));
            guard.ReserveRect(new Rect2D(-3098f, -3020f, 185f, 222f));
            guard.ReserveRect(new Rect2D(-2786f, -2698f, 185f, 222f));

            float WestRouteClearance(Route r)
            {
                if (IsBoulevard(r.Kind)) return r.Half + SidewalkWidth + 3.0f; // 22.55f
                if (r.Kind == Surface.Dirt) return r.Half + 5.0f;
                return r.Half + 3.0f;
            }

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
            paths.Rect(-2510f, 225.25f, 96f, 10.4f, plazaY);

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

            // Preserve existing 14 Garden Homes (z = -170 +/- 31) and register them in guard.
            string[] models = { "Residence_Limestone_Villa", "Residence_Terracotta_Row", "Residence_Modern_Loft" };
            for (int i = 0; i < 7; i++)
            {
                float x = -2798f - i * 39f;
                foreach (int side in new[] { -1, 1 })
                {
                    float z = WestHomesZ + side * 31f;
                    int variant = (i + (side == 1 ? 1 : 0)) % models.Length;
                    string houseKey = models[variant];
                    Vector3 housePos = new Vector3(x, yardY, z);
                    Vector3 houseFacing = Vector3.back * side;
                    platforms.Box(x - 12f, x + 12f, WestLevel - 1f, yardY, z - 9f, z + 9f);
                    Place(houseKey, houses, housePos, houseFacing).name =
                        $"Nhà vườn {(side == 1 ? 'B' : 'N')}{i + 1:D2}";
                    guard.RegisterExisting(houseKey, housePos, houseFacing);
                    paths.Rect(x, WestHomesZ + side * 25.25f, 4.4f, 11.5f, yardY);

                    Vector3 treePos = new Vector3(x - 17f, WestLevel - .30f, z + side * 7f);
                    float treeScale = .78f + .09f * variant;
                    Place("Park_Shade_Tree", landscaping, treePos, Vector3.forward, scale: treeScale);
                    guard.RegisterExisting("Park_Shade_Tree", treePos, Vector3.forward, treeScale);

                    Vector3 lampPos = new Vector3(x + 16f, WestLevel - .27f, WestHomesZ + side * 20.3f);
                    Place("Street_Lamp", landscaping, lampPos, Vector3.back * side);
                    guard.RegisterExisting("Street_Lamp", lampPos, Vector3.back * side);
                }
            }

            // Promenade palm avenue & north-side roadway street lamps
            foreach (float x in new[] { -3124f, -3045f, -2990f, -2950f, -2868f, -2830f, -2775f, -2685f, -2560f })
            {
                PlaceAndRegister("Palm", landscaping, new Vector3(x, plazaY, 228.5f), Vector3.forward, 1.10f);
                PlaceAndRegister("Street_Lamp", landscaping, new Vector3(x, WestLevel - .26f, 271.2f), Vector3.back);
            }

            // Promenade landscaped flowerbeds, seating benches & matching bins
            foreach (float x in new[] { -3123f, -3036f, -2964f, -2860f, -2790f, -2678f, -2570f })
            {
                PlaceAndRegister("Park_Flowerbed", landscaping, new Vector3(x, plazaY, 223.0f), Vector3.forward);
                PlaceAndRegister("Bench", landscaping, new Vector3(x + 4.5f, plazaY, 223.0f), Vector3.forward);
                PlaceAndRegister("Street_Bin", landscaping, new Vector3(x + 6.7f, plazaY, 223.0f), Vector3.forward);
            }

            // Ceremonial West_Flagpole rows flanking the Stadium, Sports Arena & Aquatic Centre approaches
            foreach (float x in new[] { -2944f, -2936f, -2928f, -2920f, -2900f, -2892f, -2884f, -2876f })
                PlaceAndRegister("West_Flagpole", sports, new Vector3(x, plazaY, 221.2f), Vector3.forward);
            foreach (float x in new[] { -3093f, -3059f })
            {
                PlaceAndRegister("West_Flagpole", sports, new Vector3(x, plazaY, 196f), Vector3.forward);
                PlaceAndRegister("West_Flagpole", sports, new Vector3(x, plazaY, 210f), Vector3.forward);
            }
            foreach (float x in new[] { -2739f, -2705f })
            {
                PlaceAndRegister("West_Flagpole", sports, new Vector3(x, plazaY, 194f), Vector3.forward);
                PlaceAndRegister("West_Flagpole", sports, new Vector3(x, plazaY, 208f), Vector3.forward);
            }

            // Illuminated West_Banner_Totem wayfinding pylons framing all three drop-off entrances
            foreach (float x in new[] { -3075f, -3055f, -2921f, -2899f, -2740f, -2720f })
                PlaceAndRegister("West_Banner_Totem", sports, new Vector3(x, plazaY, 229.0f), Vector3.forward);

            // Promenade & approach lighting for rich dusk/night illumination (all strictly clear of road, sidewalks & palms)
            foreach (float x in new[] { -3108f, -3018f, -2972f, -2934f, -2886f, -2846f, -2804f, -2760f, -2696f, -2632f, -2582f })
                PlaceAndRegister("Street_Lamp", landscaping, new Vector3(x, plazaY, 229.2f), Vector3.back);
            PlaceAndRegister("Street_Lamp", landscaping, new Vector3(-3088f, plazaY, 203f), Vector3.right);
            PlaceAndRegister("Street_Lamp", landscaping, new Vector3(-3064f, plazaY, 203f), Vector3.left);
            PlaceAndRegister("Street_Lamp", landscaping, new Vector3(-2734f, plazaY, 201f), Vector3.right);
            PlaceAndRegister("Street_Lamp", landscaping, new Vector3(-2710f, plazaY, 201f), Vector3.left);

            // Sculptural plaza centerpieces, seating pockets & landscaped beds between the three venues
            PlaceAndRegister("Park_Sculpture", landscaping, new Vector3(-3034f, plazaY, 203f), Vector3.forward);
            PlaceAndRegister("Bench", landscaping, new Vector3(-3034f, plazaY, 198.2f), Vector3.forward);
            PlaceAndRegister("Bench", landscaping, new Vector3(-3034f, plazaY, 207.8f), Vector3.back);

            PlaceAndRegister("Park_Fountain", landscaping, new Vector3(-2768f, plazaY, 201f), Vector3.forward);
            PlaceAndRegister("Bench", landscaping, new Vector3(-2768f, plazaY, 194.5f), Vector3.forward);
            PlaceAndRegister("Bench", landscaping, new Vector3(-2768f, plazaY, 207.5f), Vector3.back);

            foreach (var bed in new[] { (-3092f, 216f), (-3060f, 216f), (-2738f, 215f), (-2706f, 215f) })
            {
                float bedY = NaturalHeight(Point(bed.Item1, bed.Item2)) - .04f;
                PlaceAndRegister("Park_Flowerbed", landscaping, new Vector3(bed.Item1, bedY, bed.Item2), Vector3.forward);
            }
            foreach (var palmPt in new[]
            {
                (-3044f, 211f), (-3024f, 211f), (-3044f, 195f), (-3024f, 195f),
                (-2782f, 211f), (-2754f, 211f), (-2782f, 191f), (-2754f, 191f),
            })
            {
                PlaceAndRegister("Palm", landscaping, new Vector3(palmPt.Item1, WestLevel - .24f, palmPt.Item2), Vector3.forward, 1.06f);
            }

            // =====================================================================
            // EXPANSION 1: North Commercial & High-Rise Strip (z = 278..365, x = -3115..-2475)
            // =====================================================================
            PlinthBox(platforms, -3115f, -2852f, 276f, 366f, plinthY, skirtY);
            PlinthBox(platforms, -2842f, -2748f, 338f, 366f, plinthY, skirtY);
            PlinthBox(platforms, -2740f, -2475f, 276f, 366f, plinthY, skirtY);
            // Continuous stone promenade walkway along north side of stadiumFrontage (z = 274..278, outside parking throat)
            paths.Rect(-2984f, 275.5f, 260f / 3f, 5f, plinthY);
            paths.Rect(-2984f + 260f / 3f, 275.5f, 260f / 3f, 5f, plinthY);
            paths.Rect(-2984f - 260f / 3f, 275.5f, 260f / 3f, 5f, plinthY);
            paths.Rect(-2608f, 275.5f, 92f, 5f, plinthY);
            paths.Rect(-2516f, 275.5f, 92f, 5f, plinthY);
            paths.Rect(-2700f, 275.5f, 92f, 5f, plinthY);

            int commercialCount = 0;
            void PlaceWestBuilding(string key, Transform parent, float x, float z, Vector3 facing, float y, string label = null)
            {
                if (guard.TryPlace(key, parent, new Vector3(x, y, z), facing, 1.6f, WestRouteClearance, customName: label) != null)
                    commercialCount++;
            }

            // West of WestNorthMallParking (-2842): Mall, Convention Center, Offices, Towers, Hotels, Shops
            PlaceWestBuilding("Aurora_Shopping_Mall", commercial, -2882f, 293f, Vector3.back, plinthY);
            PlaceWestBuilding("Bay_Convention_Center", commercial, -2954f, 292f, Vector3.back, plinthY);
            PlaceWestBuilding("Office_Headquarters", commercial, -3016f, 289f, Vector3.back, plinthY);
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -3056f, 288f, Vector3.back, plinthY);
            PlaceWestBuilding("Waterfront_Hotel", commercial, -3092f, 285f, Vector3.back, plinthY);
            // Second row behind Mall/Convention Center (z ~ 332..355)
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -2896f, 342f, Vector3.back, plinthY);
            PlaceWestBuilding("Office_Headquarters", commercial, -2962f, 342f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Sport_Moto", commercial, -3014f, 336f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_EV_Showroom", commercial, -3044f, 336f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Seafood_Bistro", commercial, -3074f, 336f, Vector3.back, plinthY);
            PlaceWestBuilding("Bay_Cafe", commercial, -3100f, 336f, Vector3.back, plinthY);

            // Behind WestNorthMallParking (z = 344..362, x = -2835..-2755)
            PlaceWestBuilding("Shop_Bakery", commercial, -2822f, 348f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Bookstore", commercial, -2794f, 348f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Pharmacy", commercial, -2766f, 348f, Vector3.back, plinthY);

            // East of WestNorthMallParking (-2748): Offices, Towers, Hotels, Specialty Shops & Plaza
            PlaceWestBuilding("Waterfront_Hotel", commercial, -2724f, 285f, Vector3.back, plinthY);
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -2686f, 288f, Vector3.back, plinthY);
            PlaceWestBuilding("Office_Headquarters", commercial, -2642f, 289f, Vector3.back, plinthY);
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -2598f, 288f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Seafood_Bistro", commercial, -2560f, 285f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_EV_Showroom", commercial, -2530f, 285f, Vector3.back, plinthY);
            PlaceWestBuilding("Bay_Cafe", commercial, -2498f, 285f, Vector3.back, plinthY);
            // Second row East
            PlaceWestBuilding("Residence_Corner_Midrise", commercial, -2706f, 342f, Vector3.back, plinthY);
            PlaceWestBuilding("Residence_Corner_Midrise", commercial, -2660f, 342f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Bakery", commercial, -2618f, 340f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Bookstore", commercial, -2586f, 340f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Pharmacy", commercial, -2554f, 340f, Vector3.back, plinthY);
            PlaceWestBuilding("Shop_Sport_Moto", commercial, -2518f, 340f, Vector3.back, plinthY);

            // North strip fountains, flowerbeds, benches, lamps & palms
            foreach (float fx in new[] { -2918f, -2620f })
            {
                guard.TryPlace("Park_Fountain", commercial, new Vector3(fx, plinthY, 314f), Vector3.forward, 1.4f, WestRouteClearance);
                guard.TryPlace("Bench", commercial, new Vector3(fx - 7.5f, plinthY, 314f), Vector3.right, 1.0f, WestRouteClearance);
                guard.TryPlace("Bench", commercial, new Vector3(fx + 7.5f, plinthY, 314f), Vector3.left, 1.0f, WestRouteClearance);
            }
            for (float lx = -3105f; lx <= -2490f; lx += 32f)
            {
                guard.TryPlace("Street_Lamp", landscaping, new Vector3(lx, plinthY, 275f), Vector3.back, 1.2f, WestRouteClearance);
                guard.TryPlace("Palm", landscaping, new Vector3(lx + 14f, plinthY, 275.5f), Vector3.back, 1.4f, WestRouteClearance, 1.02f);
            }

            // =====================================================================
            // EXPANSION 2: East Flank (x = -2410..-2345), West Flank (x = -3290..-3180) & Boulevard North Frontage (z = 28..50)
            // =====================================================================
            PlinthBox(platforms, -2412f, -2342f, 28f, 238f, plinthY, skirtY);
            PlinthBox(platforms, -2412f, -2342f, -278f, -28f, plinthY, skirtY);
            PlinthBox(platforms, -3292f, -3178f, 28f, 238f, plinthY, skirtY);
            PlinthBox(platforms, -3126f, -2676f, 26f, 50f, plinthY, skirtY);
            PlinthBox(platforms, -2544f, -2468f, 26f, 50f, plinthY, skirtY);

            // East Flank North (facing West -X toward stadiumEastAccess at x = -2440)
            PlaceWestBuilding("Office_Headquarters", commercial, -2392f, 212f, Vector3.left, plinthY);
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -2392f, 174f, Vector3.left, plinthY);
            PlaceWestBuilding("Waterfront_Hotel", commercial, -2396f, 138f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Corner_Midrise", commercial, -2395f, 108f, Vector3.left, plinthY);
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -2392f, 74f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Corner_Midrise", commercial, -2395f, 42f, Vector3.left, plinthY);
            guard.TryPlace("Park_Gazebo", community, new Vector3(-2360f, plinthY, 138f), Vector3.left, 1.4f, WestRouteClearance);
            guard.TryPlace("Park_Flowerbed", community, new Vector3(-2360f, plinthY, 122f), Vector3.forward, 1.2f, WestRouteClearance);

            // East Flank South (facing West -X)
            PlaceWestBuilding("Waterfront_Hotel", commercial, -2396f, -52f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Corner_Midrise", commercial, -2395f, -86f, Vector3.left, plinthY);
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -2392f, -124f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Modern_Loft", houses, -2395f, -162f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Limestone_Villa", houses, -2395f, -192f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Terracotta_Row", houses, -2395f, -222f, Vector3.left, plinthY);

            // West Flank North (x = -3290..-3180, facing East +X toward stadiumAccess at -3150, or West -X toward -3320)
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -3194f, 210f, Vector3.right, plinthY);
            PlaceWestBuilding("Waterfront_Hotel", commercial, -3192f, 172f, Vector3.right, plinthY);
            PlaceWestBuilding("Residence_Corner_Midrise", commercial, -3194f, 136f, Vector3.right, plinthY);
            PlaceWestBuilding("Coastal_Apartment_Tower", commercial, -3194f, 98f, Vector3.right, plinthY);
            PlaceWestBuilding("Residence_Corner_Midrise", commercial, -3194f, 60f, Vector3.right, plinthY);
            PlaceWestBuilding("Residence_Modern_Loft", houses, -3272f, 206f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Limestone_Villa", houses, -3272f, 174f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Terracotta_Row", houses, -3272f, 142f, Vector3.left, plinthY);
            PlaceWestBuilding("Residence_Corner_Midrise", commercial, -3272f, 102f, Vector3.left, plinthY);
            PlaceWestBuilding("Waterfront_Hotel", commercial, -3272f, 62f, Vector3.left, plinthY);
            guard.TryPlace("Park_Fountain", community, new Vector3(-3234f, plinthY, 136f), Vector3.forward, 1.4f, WestRouteClearance);
            guard.TryPlace("Park_Pergola", community, new Vector3(-3234f, plinthY, 114f), Vector3.forward, 1.2f, WestRouteClearance);
            guard.TryPlace("Park_Pergola", community, new Vector3(-3234f, plinthY, 158f), Vector3.forward, 1.2f, WestRouteClearance);

            // Boulevard North Frontage (z = 28..50, outside Stadium/Arena/Aquatic fences)
            float blvdNorthY = BoulevardY(routes, -2900f) + .146f;
            var northFrontageSpecs = new[]
            {
                ("Residence_Corner_Midrise", -3102f), ("Waterfront_Hotel", -3072f), ("Shop_Gelato_Tea", -3046f),
                ("Residence_Corner_Midrise", -3002f), ("Coastal_Apartment_Tower", -2964f), ("Waterfront_Hotel", -2930f),
                ("Residence_Corner_Midrise", -2896f), ("Coastal_Apartment_Tower", -2858f), ("Waterfront_Hotel", -2824f),
                ("Residence_Corner_Midrise", -2766f), ("Shop_Convenience", -2734f), ("Residence_Modern_Loft", -2702f),
                ("Residence_Corner_Midrise", -2520f), ("Waterfront_Hotel", -2486f),
            };
            foreach (var (key, fx) in northFrontageSpecs)
            {
                float yLocal = BoulevardY(routes, fx) + .146f;
                BuildingSpec sp = Specs[key];
                PlaceWestBuilding(key, commercial, fx, 25.5f + sp.FrontPlinth, Vector3.back, yLocal);
            }
            // Pocket parks south of Arena (-3076, z=78) and Aquatic Centre (-2722, z=76)
            guard.TryPlace("Park_Pergola", community, new Vector3(-3076f, blvdNorthY, 76f), Vector3.forward, 1.4f, WestRouteClearance);
            guard.TryPlace("Park_Flowerbed", community, new Vector3(-3076f, blvdNorthY, 64f), Vector3.forward, 1.2f, WestRouteClearance);
            guard.TryPlace("Park_Fountain", community, new Vector3(-2722f, blvdNorthY, 76f), Vector3.forward, 1.4f, WestRouteClearance);

            // =====================================================================
            // EXPANSION 3: Expanded South Residential Quarter (x = -3290..-2695, z = -32..-305)
            // =====================================================================
            int southHomesCount = 0;
            void PlaceSouthHome(string key, float x, float z, Vector3 facing, float y, string label)
            {
                if (guard.TryPlace(key, houses, new Vector3(x, y, z), facing, 1.6f, WestRouteClearance, customName: label) != null)
                    southHomesCount++;
            }

            string[] southPool =
            {
                "Residence_Limestone_Villa", "Residence_Terracotta_Row", "Residence_Modern_Loft",
                "Residence_Corner_Midrise", "Townhouse_Teal", "Townhouse_Peach"
            };

            // 3a. Boulevard South Frontage (z = -44, facing North toward Đường ngang Tây Vịnh)
            PlinthBox(platforms, -3290f, -2695f, -56f, -26f, plinthY, skirtY);
            float cursorX = -3282f;
            int bIdx = 0;
            while (cursorX < -2702f)
            {
                // Keep central walkway opening into Community Park around x = -2924..-2896
                if (cursorX > -2932f && cursorX < -2888f)
                {
                    cursorX = -2888f;
                    continue;
                }
                string key = southPool[bIdx % southPool.Length];
                BuildingSpec sp = Specs[key];
                float cx = cursorX + sp.Width * .5f;
                if (cx + sp.Width * .5f > -2698f) break;
                float yLocal = BoulevardY(routes, cx) + .146f;
                PlaceSouthHome(key, cx, -26f - sp.FrontPlinth, Vector3.forward, yLocal, $"Nhà đại lộ Tây Vịnh {++bIdx:D2}");
                cursorX += sp.Width + 2.8f;
            }

            // 3b. Community Park & Market Plaza (x in [-3020..-2800], z in [-124..-64])
            PlinthBox(platforms, -3025f, -2795f, -126f, -62f, plinthY, skirtY);
            paths.Rect(-2910f, -59f, 20f, 36f, plinthY); // north promenade link to boulevard
            PlaceWestBuilding("Harbour_Market", community, -2978f, -84f, Vector3.right, plinthY);
            PlaceWestBuilding("Shop_Bakery", community, -2978f, -104f, Vector3.right, plinthY);
            PlaceWestBuilding("Shop_Convenience", community, -2842f, -94f, Vector3.left, plinthY);
            guard.TryPlace("Park_Fountain", community, new Vector3(-2910f, plinthY, -94f), Vector3.forward, 1.4f, WestRouteClearance);
            guard.TryPlace("Park_Gazebo", community, new Vector3(-2876f, plinthY, -80f), Vector3.left, 1.4f, WestRouteClearance);
            guard.TryPlace("Park_Playground", community, new Vector3(-2942f, plinthY, -108f), Vector3.forward, 1.4f, WestRouteClearance);
            guard.TryPlace("Park_Exercise_Set", community, new Vector3(-2876f, plinthY, -110f), Vector3.forward, 1.4f, WestRouteClearance);
            foreach (float fx in new[] { -2926f, -2894f })
            {
                guard.TryPlace("Park_Flowerbed", community, new Vector3(fx, plinthY, -82f), Vector3.forward, 1.0f, WestRouteClearance);
                guard.TryPlace("Park_Flowerbed", community, new Vector3(fx, plinthY, -106f), Vector3.forward, 1.0f, WestRouteClearance);
            }
            foreach (float bx in new[] { -2920f, -2900f })
            {
                guard.TryPlace("Bench", landscaping, new Vector3(bx, plinthY, -94f), bx < -2910f ? Vector3.right : Vector3.left, 1.0f, WestRouteClearance);
                guard.TryPlace("Street_Lamp", landscaping, new Vector3(bx, plinthY, -70f), Vector3.forward, 1.0f, WestRouteClearance);
            }

            // Flanks of Community Park (z = -94, West x=-3285..-3035 & East x=-2785..-2700)
            PlinthBox(platforms, -3285f, -3035f, -122f, -66f, plinthY, skirtY);
            PlinthBox(platforms, -2785f, -2700f, -122f, -66f, plinthY, skirtY);
            for (float gx = -3270f; gx <= -3050f; gx += 22f)
            {
                string key = southPool[(int)Mathf.Abs(gx) % southPool.Length];
                PlaceSouthHome(key, gx, -94f, Vector3.forward, plinthY, $"Nhà công viên Tây {(int)-gx}");
            }
            for (float gx = -2770f; gx <= -2712f; gx += 22f)
            {
                string key = southPool[(int)Mathf.Abs(gx) % southPool.Length];
                PlaceSouthHome(key, gx, -94f, Vector3.forward, plinthY, $"Nhà công viên Đông {(int)-gx}");
            }

            // 3c. Extensions along Phố nhà vườn Tây Vịnh (z = -170 +/- 31, West x=-3280..-3068 & East x=-2762..-2705)
            PlinthBox(platforms, -3288f, -3060f, -214f, -193f, plinthY, skirtY);
            PlinthBox(platforms, -3288f, -3060f, -147f, -126f, plinthY, skirtY);
            PlinthBox(platforms, -2772f, -2698f, -214f, -193f, plinthY, skirtY);
            PlinthBox(platforms, -2772f, -2698f, -147f, -126f, plinthY, skirtY);
            foreach (float hx in new[] { -3275f, -3242f, -3208f, -3174f, -3140f, -3106f, -3072f, -2756f, -2720f })
            {
                foreach (int side in new[] { -1, 1 })
                {
                    float z = WestHomesZ + side * 31f;
                    string key = southPool[(Mathf.Abs((int)hx) + (side > 0 ? 2 : 0)) % southPool.Length];
                    PlaceSouthHome(key, hx, z, Vector3.back * side, plinthY, $"Nhà phố Tây Vịnh {(side > 0 ? 'B' : 'N')}{(int)-hx}");
                    paths.Rect(hx, WestHomesZ + side * 25.25f, 4.4f, 11.5f, plinthY);
                    guard.TryPlace("Street_Lamp", landscaping, new Vector3(hx + 11f, WestLevel - .27f, WestHomesZ + side * 20.3f),
                        Vector3.back * side, 1.0f, r => IsBoulevard(r.Kind) ? r.Half + 1.8f : WestRouteClearance(r));
                }
            }

            // 3d. South Garden Row (z = -245 & z = -288, facing North/South across a paved garden walkway at z = -226)
            PlinthBox(platforms, -3288f, -2696f, -302f, -230f, plinthY, skirtY);
            paths.Rect(-3140f, -226f, 296f / 3f, 5.5f, plinthY);
            paths.Rect(-3041f, -226f, 296f / 3f, 5.5f, plinthY);
            paths.Rect(-2942f, -226f, 296f / 3f, 5.5f, plinthY);
            paths.Rect(-2843f, -226f, 296f / 3f, 5.5f, plinthY);
            paths.Rect(-2745f, -226f, 98f, 5.5f, plinthY);

            float sxCursor = -3280f;
            int sIdx = 0;
            while (sxCursor < -2704f)
            {
                string key = southPool[sIdx % southPool.Length];
                BuildingSpec sp = Specs[key];
                float cx = sxCursor + sp.Width * .5f;
                if (cx + sp.Width * .5f > -2700f) break;
                PlaceSouthHome(key, cx, -245f, Vector3.forward, plinthY, $"Nhà vườn Nam {++sIdx:D2}");
                if (sIdx % 3 == 0)
                    guard.TryPlace("Street_Lamp", landscaping, new Vector3(cx + sp.Width * .5f + 1.5f, plinthY, -231f),
                        Vector3.forward, 1.0f, WestRouteClearance);
                sxCursor += sp.Width + 4.5f;
            }
            // Second deep garden tier (z = -288)
            for (float gx = -3265f; gx <= -2720f; gx += 34f)
            {
                string key = southPool[((int)-gx + 3) % southPool.Length];
                PlaceSouthHome(key, gx, -288f, Vector3.forward, plinthY, $"Biệt thự Nam {(int)-gx}");
            }

            var random = new System.Random(1297);
            for (int i = 0; i < 18; i++)
            {
                Plant(-3315f + i * 43f, 301f);
                Plant(-3337f + i * 44f, 368f);
                Plant(-3322f + i * 44f, -262f);
                if (i % 2 == 0) Plant(-3286f + i * 41f, -310f);
                if (i % 3 != 0) Plant(-3130f + i * 28f, 54f);
            }
            // Extra lush shade trees in the South Residential Quarter and flanks
            for (float tx = -3270f; tx <= -2710f; tx += 38f)
            {
                Plant(tx, -60f);
                Plant(tx + 16f, -124f);
                Plant(tx + 8f, -224f);
            }

            platforms.Save("Bệ sân vận động và nhà vườn", Baked + "/WestPlatforms.asset", district,
                Mat("WestWarmStone", "B8B1A0", .13f, "EBE8E2"), true);
            paths.Save("Quảng trường và lối vào Tây Vịnh", Baked + "/WestPromenade.asset", district,
                Mat("WestPromenade", "B7B5A7", .16f, "F1E7D3"), true);
            report.AppendLine($"Tây Vịnh: sân vận động 204 × 159 m, nhà thi đấu, trung tâm thể thao dưới nước, {commercialCount} công trình thương mại/tháp/khách sạn và {14 + southHomesCount} nhà ở khu Tây Vịnh.");
            return district;

            void Facility(string key, string label, float x, float z, float width, float depth)
            {
                platforms.Box(x - width * .5f, x + width * .5f, WestLevel - 1.1f, platformY,
                    z - depth * .5f, z + depth * .5f);
                Vector3 pos = new Vector3(x, platformY, z);
                Place(key, sports, pos, Vector3.forward).name = label;
                guard.RegisterExisting(key, pos, Vector3.forward);
            }

            void PlaceAndRegister(string key, Transform parent, Vector3 pos, Vector3 facing, float scale = 1f)
            {
                Place(key, parent, pos, facing, scale);
                guard.RegisterExisting(key, pos, facing, scale);
            }

            void Plant(float x, float z)
            {
                x += (float)random.NextDouble() * 14f - 7f;
                z += (float)random.NextDouble() * 20f - 10f;
                Vector2 p = new Vector2(x, z);
                float scale = .86f + (float)random.NextDouble() * .55f;
                string key = random.Next(4) == 0 ? "Palm" : "Park_Shade_Tree";
                if (!guard.CanPlaceTree(p, 2.2f, WestRouteClearance)) return;
                Vector3 point = new Vector3(x, SampleTerrainY(terrain, x, z) - .26f, z);
                Vector3 facing = Quaternion.Euler(0f, random.Next(360), 0f) * Vector3.forward;
                Place(key, landscaping, point, facing, scale);
                guard.RegisterExisting(key, point, facing, scale);
            }
        }

        private static float BoulevardY(List<Route> routes, float x)
        {
            Route blvd = routes.Find(r => r.Name == "Đường ngang Tây Vịnh");
            if (blvd == null) return WestLevel + .20f;
            float s = blvd.FindExactStation(Point(x, 0f));
            return blvd.At(s, out _).y;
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
