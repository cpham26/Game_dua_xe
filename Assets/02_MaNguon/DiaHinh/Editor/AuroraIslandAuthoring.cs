using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using static TeslaRoadster.EditorTools.AuroraIslandRoadMesh;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static partial class AuroraIslandAuthoring
    {
        internal const string ArtFolder = "Assets/05_DiaHinh/Art";
        internal const string PersonArt = "Assets/04_NhanVat";
        private const string Baked = "Assets/05_DiaHinh/Baked";
        private const string IslandMaterials = "Assets/07_VatLieu/AuroraIsland";
        private const string AsphaltColour = "414548";
        private const string IslandTextures = "Assets/09_HinhAnh/AuroraIsland";
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";
        internal const string HighwayGuardrailCollisionName = "Va chạm hộ lan đường nhựa";
        internal const string AirportGuardrailName = "Hộ lan đường vào sân bay";
        internal const string AirportGuardrailCollisionName = "Va chạm hộ lan đường vào sân bay";
        private const float PlinthLift = .146f;
        private const float ParkGrassLift = .165f;
        private const float SkirtBottom = Town - .55f;
        private const float TerraceDepth = 28f;
        private static readonly Dictionary<string, GameObject> Models = new Dictionary<string, GameObject>();
        private static readonly Dictionary<Route, (float x0, float x1, float z0, float z1)> RouteBoundsCache =
            new Dictionary<Route, (float, float, float, float)>();
        private static readonly List<(string label, string skipModel, Rect2D rect)> CivicAsphaltZones =
            new List<(string, string, Rect2D)>();
        private static readonly Dictionary<Vector2Int, List<(Vector2 pos, float radius)>> OutdoorPropGrid =
            new Dictionary<Vector2Int, List<(Vector2, float)>>();
        private const float OutdoorGridCell = 20f;

        private readonly struct Rect2D
        {
            internal readonly float X0, X1, Z0, Z1;
            internal float CenterX => (X0 + X1) * .5f;
            internal float CenterZ => (Z0 + Z1) * .5f;
            internal float Width => X1 - X0;
            internal float Depth => Z1 - Z0;

            internal Rect2D(float x0, float x1, float z0, float z1)
            {
                X0 = Mathf.Min(x0, x1);
                X1 = Mathf.Max(x0, x1);
                Z0 = Mathf.Min(z0, z1);
                Z1 = Mathf.Max(z0, z1);
            }

            internal bool Overlaps(Rect2D other, float margin = 0f)
            {
                return X0 < other.X1 + margin && X1 > other.X0 - margin &&
                       Z0 < other.Z1 + margin && Z1 > other.Z0 - margin;
            }

            internal bool Contains(Rect2D inner, float eps = .01f)
            {
                return inner.X0 >= X0 - eps && inner.X1 <= X1 + eps &&
                       inner.Z0 >= Z0 - eps && inner.Z1 <= Z1 + eps;
            }

            internal List<Rect2D> Subtract(Rect2D hole)
            {
                var result = new List<Rect2D>(4);
                if (!Overlaps(hole, -.005f))
                {
                    result.Add(this);
                    return result;
                }
                float hx0 = Mathf.Max(X0, hole.X0), hx1 = Mathf.Min(X1, hole.X1);
                float hz0 = Mathf.Max(Z0, hole.Z0), hz1 = Mathf.Min(Z1, hole.Z1);
                if (hz0 > Z0 + .01f) result.Add(new Rect2D(X0, X1, Z0, hz0));
                if (Z1 > hz1 + .01f) result.Add(new Rect2D(X0, X1, hz1, Z1));
                if (hx0 > X0 + .01f && hz1 > hz0 + .01f) result.Add(new Rect2D(X0, hx0, hz0, hz1));
                if (X1 > hx1 + .01f && hz1 > hz0 + .01f) result.Add(new Rect2D(hx1, X1, hz0, hz1));
                return result;
            }
        }

        private sealed class FootprintRegistry
        {
            private readonly List<Rect2D> occupied = new List<Rect2D>();
            internal int BuildingCount { get; private set; }

            internal void Reserve(Rect2D rect) => occupied.Add(rect);

            internal bool CanPlace(Rect2D rect, float margin = .15f)
            {
                for (int i = 0; i < occupied.Count; i++)
                    if (occupied[i].Overlaps(rect, margin)) return false;
                return true;
            }

            internal bool TryReserve(Rect2D rect, float margin = .15f, bool countAsBuilding = true)
            {
                if (!CanPlace(rect, margin)) return false;
                occupied.Add(rect);
                if (countAsBuilding) BuildingCount++;
                return true;
            }
        }

        private readonly struct BuildingSpec
        {
            internal readonly float Width, FrontPlinth, BackDepth;
            internal BuildingSpec(float width, float frontPlinth, float backDepth)
            {
                Width = width;
                FrontPlinth = frontPlinth;
                BackDepth = backDepth;
            }
        }

        private static readonly Dictionary<string, BuildingSpec> Specs = new Dictionary<string, BuildingSpec>
        {
            // Existing kit (exact front-plinth & footprint extents from aurora_buildings.py / Asset-Catalog.json)
            ["Townhouse_Teal"] = new BuildingSpec(7.10f, 5.54f, 4.53f),
            ["Townhouse_Peach"] = new BuildingSpec(7.10f, 5.54f, 4.53f),
            ["Bay_Cafe"] = new BuildingSpec(9.29f, 3.70f, 3.85f),
            ["Harbour_Market"] = new BuildingSpec(11.25f, 5.55f, 4.45f),
            ["Waterfront_Hotel"] = new BuildingSpec(12.43f, 4.80f, 4.85f),
            ["Pit_Garage"] = new BuildingSpec(16.08f, 4.24f, 4.24f),
            // Verified 8 architectural landmarks (exact bounds from Landmarks-Catalog.json)
            ["Aurora_Shopping_Mall"] = new BuildingSpec(46.00f, 13.00f, 13.00f),
            ["Bay_Convention_Center"] = new BuildingSpec(44.00f, 12.00f, 12.00f),
            ["Coastal_Apartment_Tower"] = new BuildingSpec(22.00f, 8.00f, 8.00f),
            ["Office_Headquarters"] = new BuildingSpec(24.00f, 9.00f, 9.00f),
            ["Harbour_Terminal"] = new BuildingSpec(36.00f, 8.00f, 8.00f),
            ["Race_Grandstand"] = new BuildingSpec(54.00f, 7.50f, 7.50f),
            ["Race_Control_Tower"] = new BuildingSpec(26.00f, 6.50f, 6.50f),
            // 12 Specialty Commercial Shops (exact ground footprint & front_plinth_y from Shops-Catalog.json)
            ["Shop_Bakery"] = new BuildingSpec(8.60f, 4.30f, 4.30f),
            ["Shop_Bookstore"] = new BuildingSpec(9.40f, 4.40f, 4.40f),
            ["Shop_Pharmacy"] = new BuildingSpec(8.20f, 4.20f, 4.20f),
            ["Shop_Seafood_Bistro"] = new BuildingSpec(12.40f, 4.80f, 4.80f),
            ["Shop_Fashion_Boutique"] = new BuildingSpec(10.20f, 4.50f, 4.50f),
            ["Shop_EV_Showroom"] = new BuildingSpec(13.60f, 5.00f, 5.00f),
            ["Shop_Gelato_Tea"] = new BuildingSpec(8.00f, 4.10f, 4.10f),
            ["Shop_Convenience"] = new BuildingSpec(10.60f, 4.40f, 4.40f),
            ["Shop_Electronics"] = new BuildingSpec(11.40f, 4.60f, 4.60f),
            ["Shop_Florist_Studio"] = new BuildingSpec(8.40f, 4.20f, 4.20f),
            ["Shop_Art_Gallery"] = new BuildingSpec(10.80f, 4.50f, 4.50f),
            ["Shop_Sport_Moto"] = new BuildingSpec(11.80f, 4.70f, 4.70f),
            // 4 Unbranded Coastal Residences (exact ground footprint & front_plinth_y from Shops-Catalog.json)
            ["Residence_Limestone_Villa"] = new BuildingSpec(8.80f, 4.50f, 4.50f),
            ["Residence_Terracotta_Row"] = new BuildingSpec(7.80f, 4.40f, 4.40f),
            ["Residence_Modern_Loft"] = new BuildingSpec(9.60f, 4.60f, 4.60f),
            ["Residence_Corner_Midrise"] = new BuildingSpec(15.60f, 5.50f, 5.50f),
            // 9 Park & 3 Mountain Pass Assets (exact bounds from Parks-Mountain-Catalog.json)
            ["Park_Fountain"] = new BuildingSpec(8.40f, 4.20f, 4.20f),
            ["Park_Gazebo"] = new BuildingSpec(7.20f, 3.60f, 3.60f),
            ["Park_Pergola"] = new BuildingSpec(10.40f, 2.10f, 2.10f),
            ["Park_Playground"] = new BuildingSpec(11.60f, 4.30f, 4.30f),
            ["Park_Sculpture"] = new BuildingSpec(4.20f, 2.10f, 2.10f),
            ["Park_Flowerbed"] = new BuildingSpec(6.40f, 1.40f, 1.40f),
            ["Park_Kiosk"] = new BuildingSpec(6.80f, 2.80f, 2.80f),
            ["Park_Exercise_Set"] = new BuildingSpec(7.00f, 2.40f, 2.40f),
            ["Park_Shade_Tree"] = new BuildingSpec(7.39f, 3.49f, 3.42f),
            ["Mountain_Rock_Cluster"] = new BuildingSpec(9.84f, 3.63f, 3.62f),
            ["Mountain_Overlook_Lodge"] = new BuildingSpec(18.00f, 6.00f, 6.00f),
            ["Mountain_Viewing_Deck"] = new BuildingSpec(14.00f, 3.40f, 3.40f),
        };

        private static readonly string[] AllCommercialShops =
        {
            "Shop_Bakery", "Shop_Bookstore", "Shop_Pharmacy", "Shop_Seafood_Bistro",
            "Shop_Fashion_Boutique", "Shop_EV_Showroom", "Shop_Gelato_Tea", "Shop_Convenience",
            "Shop_Electronics", "Shop_Florist_Studio", "Shop_Art_Gallery", "Shop_Sport_Moto",
            "Bay_Cafe", "Harbour_Market", "Townhouse_Teal", "Townhouse_Peach",
        };

        private static readonly string[] LowRiseCommercialShops =
        {
            "Shop_Bakery", "Shop_Bookstore", "Shop_Pharmacy", "Shop_Seafood_Bistro",
            "Shop_EV_Showroom", "Shop_Gelato_Tea", "Shop_Convenience", "Shop_Florist_Studio",
            "Shop_Art_Gallery", "Shop_Sport_Moto", "Bay_Cafe", "Harbour_Market",
            "Townhouse_Teal", "Townhouse_Peach",
        };

        private static readonly string[] AllResidences =
        {
            "Residence_Limestone_Villa", "Residence_Terracotta_Row",
            "Residence_Modern_Loft", "Residence_Corner_Midrise",
        };

        private static readonly string[] LowRiseResidences =
        {
            "Residence_Limestone_Villa",
        };

        private static readonly string[] AllParkAssets =
        {
            "Park_Fountain", "Park_Gazebo", "Park_Pergola", "Park_Playground",
            "Park_Sculpture", "Park_Flowerbed", "Park_Kiosk", "Park_Exercise_Set", "Park_Shade_Tree",
        };

        private static readonly HashSet<string> CommercialShopSet = new HashSet<string>(AllCommercialShops);
        private static readonly HashSet<string> ResidenceSet = new HashSet<string>(AllResidences);
        private const float MinSameShopSpacing = 115f;

        private sealed class ShopDiversityTracker
        {
            private readonly Dictionary<string, HashSet<string>> usedByZone = new Dictionary<string, HashSet<string>>();
            private readonly Dictionary<string, List<Vector2>> positionsByShop = new Dictionary<string, List<Vector2>>();
            private readonly Dictionary<string, int> globalCounts = new Dictionary<string, int>();

            internal ShopDiversityTracker()
            {
                foreach (string key in AllCommercialShops)
                {
                    positionsByShop[key] = new List<Vector2>();
                    globalCounts[key] = 0;
                }
            }

            internal int GlobalCount(string shopKey) =>
                globalCounts.TryGetValue(shopKey, out int count) ? count : 0;

            internal bool CanPlaceShop(string shopKey, string zoneId, Vector2 worldPos)
            {
                if (!CommercialShopSet.Contains(shopKey)) return true;
                if (usedByZone.TryGetValue(zoneId, out HashSet<string> zoneSet) && zoneSet.Contains(shopKey))
                    return false;
                if (positionsByShop.TryGetValue(shopKey, out List<Vector2> positions))
                {
                    float minSq = MinSameShopSpacing * MinSameShopSpacing;
                    for (int i = 0; i < positions.Count; i++)
                        if ((positions[i] - worldPos).sqrMagnitude < minSq) return false;
                }
                return true;
            }

            internal void RecordPlacement(string key, string zoneId, Vector2 worldPos)
            {
                if (!CommercialShopSet.Contains(key)) return;
                if (!usedByZone.TryGetValue(zoneId, out HashSet<string> zoneSet))
                    usedByZone[zoneId] = zoneSet = new HashSet<string>();
                if (!zoneSet.Add(key))
                    throw new InvalidOperationException($"Duplicate commercial shop {key} recorded in zone {zoneId}.");
                positionsByShop[key].Add(worldPos);
                globalCounts[key] = globalCounts.TryGetValue(key, out int count) ? count + 1 : 1;
            }
        }

        internal readonly struct OverlookFrame
        {
            internal readonly float Station;
            internal readonly Vector3 Origin;
            internal readonly Vector3 Forward;
            internal readonly Vector3 Right;
            internal readonly float PadY;

            internal OverlookFrame(Route dirt)
            {
                Station = dirt.FindExactStation(Point(552f, 4862f));
                Origin = dirt.At(Station, out Vector3 r);
                Right = new Vector3(r.x, 0f, r.z).normalized;
                Forward = Vector3.Cross(Right, Vector3.up).normalized;
                PadY = dirt.At(Mathf.Min(dirt.Distance, Station + 15f), out _).y - .015f;
            }

            internal Vector3 ToWorld(float along, float outRight, float y) =>
                new Vector3(Origin.x + Forward.x * along + Right.x * outRight, y,
                    Origin.z + Forward.z * along + Right.z * outRight);

            internal void ToLocal(Vector2 worldXZ, out float along, out float outRight)
            {
                float dx = worldXZ.x - Origin.x;
                float dz = worldXZ.y - Origin.z;
                along = dx * Forward.x + dz * Forward.z;
                outRight = dx * Right.x + dz * Right.z;
            }
        }

        public static void BuildBatch()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run the island bake in a batch project.");
            try
            {
                Build();
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder(Baked)) AssetDatabase.CreateFolder("Assets/05_DiaHinh", "Baked");
            if (!AssetDatabase.IsValidFolder(IslandMaterials)) AssetDatabase.CreateFolder("Assets/07_VatLieu", "AuroraIsland");
            if (!AssetDatabase.IsValidFolder(IslandTextures)) AssetDatabase.CreateFolder("Assets/09_HinhAnh", "AuroraIsland");
            Models.Clear();
            RouteBoundsCache.Clear();
            CivicAsphaltZones.Clear();
            OutdoorPropGrid.Clear();
            List<Route> routes = Routes();
            var roadbed = new Roadbed(routes);
            var overlook = new OverlookFrame(routes[3]);
            var report = new StringBuilder();
            report.AppendLine("Aurora Island · terrain and roads");
            Terrain terrain = BakeTerrain(roadbed, routes[3], overlook, out Texture2D coastalDepth);
            BakeSeascape(coastalDepth);
            Transform roads = Group("Mạng đường");
            Transform city = Group("Phố và bến ven vịnh");
            Transform motorsport = Group("Trường đua Aurora");
            Transform forest = Group("Đèo đất và sườn núi");
            var tracks = new Strands();
            foreach (Route route in routes)
            {
                tracks.SurfaceGeometry(route);
                tracks.Mark(route);
            }
            tracks.TownIntersections();
            BakeRoadMeshes(tracks, roads);
            PlaceMedianTrees(Group("Cây trên dải phân cách"), routes);
            Vector3 quayViewAnchor = PlaceTown(city, terrain, routes[5], report);
            PlaceCircuit(motorsport, terrain, routes, report);
            Transform westDistrict = PlaceWestDistrict(terrain, routes, report);
            Vector3 dirtCamPos = overlook.ToWorld(-44f, -26f, overlook.Origin.y + 17.5f);
            Vector3 dirtCamTarget = overlook.ToWorld(2f, 14f, overlook.PadY + 2.5f);
            PlaceMountain(forest, terrain, roadbed, routes[0], routes[3], routes, overlook, dirtCamPos, dirtCamTarget, report);
            Route ringRoute = routes.Find(route => route.Kind == Surface.CoastalRing);
            Transform coastalScenery = Group("Cảnh quan vành đai ven biển");
            PlaceCoastalRingScenery(coastalScenery, terrain, ringRoute, routes, report);
            Transform openIslandScenery = Group("Rặng cây và mỏm đá các miền đảo");
            PlaceOpenIslandScenery(openIslandScenery, terrain, routes, quayViewAnchor, report);
            var airport = AuroraAirportIsland.PlaceAirport(scene, terrain, routes.Find(route => route.Name == AirportRoadName), report);
            AuroraRoadSurfaceBake.UnifyMaterials(roads, airport.transform);
            AuroraRoadSurfaceBake.RaiseVerges(terrain, roads, airport.transform, routes);
            AuroraRoadPaintBake.Fit(roads, terrain, airport.transform);
            AuroraFacilityParking.Build(city, westDistrict, airport.transform, motorsport);
            AuroraTownTrafficAuthoring.Build(routes);
            Transform harbour = AuroraHarbourAuthoring.Build(quayViewAnchor, terrain);
            AuroraIslandFurnishings.Place(scene);
            AuroraTownTrafficAuthoring.InstallTransit(scene,routes);
            SetLighting();
            var cameraObject = new GameObject("Camera lái xe");
            cameraObject.tag = "MainCamera";
            var camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 65f;
            camera.nearClipPlane = .12f;
            camera.farClipPlane = 1600f;
            var start = new Vector3(RoadsterIslandDrive.TownRoadsideSpawn.x, Town, RoadsterIslandDrive.TownRoadsideSpawn.y);
            var lens = start + new Vector3(-6.3f, 3.27f, 0f);
            cameraObject.transform.SetPositionAndRotation(lens,
                Quaternion.LookRotation(start + new Vector3(2.6f, 1.32f, 0f) - lens));
            cameraObject.AddComponent<AuroraIslandCamera>();

            Validate(terrain, routes, tracks, report);
            AuditAllPropsAndColliders(routes, new[] { city, motorsport, forest, coastalScenery, openIslandScenery, westDistrict }, harbour, roads, report);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new InvalidOperationException("AuroraIsland scene was not saved.");
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory("Library/AuroraIslandBuild");
            File.WriteAllText("Library/AuroraIslandBuild/Build-Report.txt", report.ToString());
            CaptureWestDistrictIllustration();
            AuroraNavigationBake.Build(routes);
            Debug.Log(report);
        }

        private static Transform Group(string name, Transform parent = null)
        {
            var root = new GameObject(name);
            if (parent != null) root.transform.SetParent(parent, false);
            return root.transform;
        }

        private static Terrain BakeTerrain(Roadbed bed, Route dirtPass, OverlookFrame overlook, out Texture2D coastalDepth)
        {
            const int heightResolution = 1025;
            const int paint = 384;
            var data = new TerrainData
            {
                name = "Đảo Aurora · địa hình",
                heightmapResolution = heightResolution,
                alphamapResolution = 1024,
                baseMapResolution = 1024,
                size = new Vector3(Width, Height, Length),
            };
            var heights = new float[heightResolution, heightResolution];
            for (int z = 0; z < heightResolution; z++)
            for (int x = 0; x < heightResolution; x++)
            {
                var position = TerrainPoint(x, z, heightResolution);
                float h = bed.HeightAt(position);
                if (Mathf.Abs(position.x - overlook.Origin.x) < 72f && Mathf.Abs(position.y - overlook.Origin.z) < 72f)
                {
                    overlook.ToLocal(position, out float along, out float outRight);
                    if (outRight > dirtPass.Half + 4.2f)
                    {
                        float dAlong = Mathf.Max(0f, Mathf.Max(-21f - along, along - 24f));
                        float dOut = Mathf.Max(0f, Mathf.Max((dirtPass.Half + 6.5f) - outRight, outRight - (dirtPass.Half + 29.5f)));
                        float distOut = Mathf.Sqrt(dAlong * dAlong + dOut * dOut);
                        float pocketW = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 14f, distOut))) *
                            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(dirtPass.Half + 4.2f, dirtPass.Half + 7.2f, outRight));
                        if (pocketW > 0f)
                            h = Mathf.Lerp(h, Mathf.Min(h, overlook.PadY - .48f), pocketW);
                    }
                }
                heights[z, x] = Mathf.Clamp01((h - Floor) / Height);
            }
            data.SetHeights(0, 0, heights);
            data.terrainLayers = new[]
            {
                Layer("Cỏ biển và đồng cỏ", "748357", "929B71", 39f),
                Layer("Rừng sườn núi", "304C38", "4F6849", 48f),
                Layer("Sườn đá", "6E6860", "8D8578", 34f),
                Layer("Cát và phù sa", "B7A887", "D2C5A3", 28f),
                Layer("Nền đô thị", "A6A294", "BCB9A8", 25f),
            };
            AssetDatabase.CreateAsset(data, Baked + "/Terrain.asset");

            // Pre-sample 04 · Đèo đất Rừng Thông every 28m for crisp organic alpine forest & granite embankment blending.
            int sampleCount = Mathf.Max(2, Mathf.CeilToInt(dirtPass.Distance / 28f) + 1);
            var passSamples = new Vector2[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                Vector3 sp = dirtPass.At(Mathf.Lerp(0f, dirtPass.Distance, (float)i / (sampleCount - 1)), out _);
                passSamples[i] = new Vector2(sp.x, sp.z);
            }

            int map = data.alphamapResolution;
            var weights = new float[map, map, data.terrainLayers.Length];
            for (int z = 0; z < map; z++)
            for (int x = 0; x < map; x++)
            {
                var p = TerrainPoint(x, z, map);
                float u = (float)x / (map - 1), v = (float)z / (map - 1);
                float h = data.GetInterpolatedHeight(u, v) + Floor;
                float slope = data.GetSteepness(u, v);
                float beach = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 12f, h));
                float developed = Mathf.Max(RectangleWeight(p, 1520f, 3600f, -860f, 470f, 95f),
                    WestDistrictWeight(p) * .35f) * (1f - beach);

                float passCorridor = 0f;
                float passEmbankment = 0f;
                if (p.y > 2800f && p.x > -2700f && p.x < 1900f)
                {
                    float minSq = float.MaxValue;
                    for (int i = 0; i < passSamples.Length; i++)
                    {
                        float sq = (passSamples[i] - p).sqrMagnitude;
                        if (sq < minSq) minSq = sq;
                    }
                    float dist = Mathf.Sqrt(minSq);
                    passCorridor = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 480f, dist));
                    passEmbankment = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(14f, 68f, dist));
                }

                float alpineNoise = Mathf.PerlinNoise(p.x / 180f + 31f, p.y / 180f + 17f);
                float screeNoise = Mathf.PerlinNoise(p.x / 72f + 5f, p.y / 72f + 43f);
                float mountainHeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(62f, 165f, h));
                float rockSlope = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(18f, 36f, slope));
                float alpineRock = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(13f, 28f, slope)) *
                    Mathf.Clamp01(passEmbankment * (.68f + .32f * screeNoise) + mountainHeight * .36f * screeNoise);
                float rock = Mathf.Clamp01(Mathf.Max(rockSlope, alpineRock)) * (1f - developed) * (1f - beach);
                float lowland = Mathf.Max(0f, 1f - beach - developed - rock);

                float regionalShade = Mathf.PerlinNoise(p.x / 1260f + 9f, p.y / 980f + 14f);
                float baseUpland = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(145f, 320f, h + 150f * regionalShade));
                float pineBoost = Mathf.Max(passCorridor * (.84f + .16f * alpineNoise),
                    mountainHeight * (p.y > 2400f ? .82f + .18f * alpineNoise : .24f));
                float upland = Mathf.Clamp01(Mathf.Max(baseUpland, pineBoost));

                float w0 = lowland * (1f - upland);
                float w1 = lowland * upland;
                float w2 = rock;
                float w3 = beach;
                float w4 = developed;
                float sum = w0 + w1 + w2 + w3 + w4;
                if (sum < 1e-5f) { w0 = 1f; sum = 1f; }
                weights[z, x, 0] = w0 / sum;
                weights[z, x, 1] = w1 / sum;
                weights[z, x, 2] = w2 / sum;
                weights[z, x, 3] = w3 / sum;
                weights[z, x, 4] = w4 / sum;
            }
            data.SetAlphamaps(0, 0, weights);
            data.SyncTexture(TerrainData.AlphamapTextureName);
            data.SetBaseMapDirty();
            EditorUtility.SetDirty(data);
            GameObject obj = Terrain.CreateTerrainGameObject(data);
            obj.name = "Địa hình nổi và thềm ven bờ";
            obj.transform.position = new Vector3(-Width * .5f, Floor, -Length * .5f);
            obj.isStatic = true;
            var terrain = obj.GetComponent<Terrain>();
            ConfigureTerrainSurface(terrain);
            terrain.heightmapPixelError = 1f;
            terrain.basemapDistance = 1350f;
            terrain.Flush();

            coastalDepth = new Texture2D(paint, paint, TextureFormat.RGBA32, false, true)
            {
                name = "Độ sâu ven bờ",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[paint * paint];
            for (int z = 0; z < paint; z++)
            for (int x = 0; x < paint; x++)
            {
                Vector2 uv = new Vector2((float)x / (paint - 1), (float)z / (paint - 1));
                float h = data.GetInterpolatedHeight(uv.x, uv.y) + Floor;
                byte sample = (byte)Mathf.RoundToInt(255f * Mathf.InverseLerp(-30f, 0f, Mathf.Min(h, 0f)));
                pixels[z * paint + x] = new Color32(sample, sample, sample, 255);
            }
            coastalDepth.SetPixels32(pixels);
            coastalDepth.Apply(false);
            AssetDatabase.CreateAsset(coastalDepth, IslandTextures + "/CoastalDepth.asset");
            return terrain;
        }

        internal static void ConfigureTerrainSurface(Terrain terrain)
        {
            // Grass, rock and sand should not reflect the sky like the ocean at grazing angles.
            const string path = IslandMaterials + "/TerrainGround.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                Shader shader = Shader.Find("Nature/Terrain/Diffuse");
                if (!shader) throw new InvalidOperationException("The diffuse terrain shader is missing.");
                material = new Material(shader) { name = "Terrain Ground" };
                AssetDatabase.CreateAsset(material, path);
            }
            // Declare Terrain's instanced rendering before the player strips unused shader variants.
            if (!material.enableInstancing)
            {
                material.enableInstancing = true;
                EditorUtility.SetDirty(material);
            }
            terrain.materialTemplate = material;
            terrain.drawInstanced = true;
        }

        private static Vector2 TerrainPoint(int x, int z, int resolution)
        {
            return new Vector2(((float)x / (resolution - 1) - .5f) * Width,
                ((float)z / (resolution - 1) - .5f) * Length);
        }

        private static TerrainLayer Layer(string name, string low, string high, float tile)
        {
            var layer = new TerrainLayer
            {
                name = name,
                diffuseTexture = Grain(name + " Grain", low, high, 128),
                tileSize = new Vector2(tile, tile),
                metallic = 0f,
                smoothness = .03f,
            };
            AssetDatabase.CreateAsset(layer, Baked + "/Layer_" + tile + ".terrainlayer");
            AssetDatabase.AddObjectToAsset(layer.diffuseTexture, layer);
            return layer;
        }

        private static Color Hex(string value)
        {
            if (!ColorUtility.TryParseHtmlString("#" + value, out Color result))
                throw new ArgumentException("Invalid colour: " + value);
            return result;
        }

        private static Texture2D Grain(string name, string low, string high, int side)
        {
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                anisoLevel = 8,
            };
            Color a = Hex(low), b = Hex(high);
            var colours = new Color32[side * side];
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                uint shuffle = unchecked((uint)(x + y * side) * 747796405u + 2891336453u);
                shuffle = unchecked(((shuffle >> (int)((shuffle >> 28) + 4u)) ^ shuffle) * 277803737u);
                float noise = .63f * (shuffle & 1023u) / 1023f + .37f * Mathf.PerlinNoise(x * .091f, y * .091f);
                colours[y * side + x] = Color.Lerp(a, b, noise);
            }
            texture.SetPixels32(colours);
            texture.Apply();
            return texture;
        }

        private static Material Mat(string id, string colour, float shine, string high = null)
        {
            var material = new Material(Shader.Find("Standard")) { name = id, color = Hex(colour) };
            material.SetFloat("_Glossiness", shine);
            Texture2D texture = high == null ? null : Grain(id + " Grain", "B7B7B7", high, 64);
            AssetDatabase.CreateAsset(material, IslandMaterials + "/" + id + ".mat");
            if (texture != null)
            {
                AssetDatabase.AddObjectToAsset(texture, material);
                material.mainTexture = texture;
                EditorUtility.SetDirty(material);
            }
            return material;
        }

        private static void BakeSeascape(Texture2D depth)
        {
            Shader waterShader = Shader.Find("Aurora Island/Coastal Water");
            if (waterShader == null || !waterShader.isSupported) throw new InvalidOperationException("Coast shader did not compile.");
            var sea = new Material(waterShader) { name = "Coastal Water" };
            sea.SetTexture("_CoastalDepth", depth);
            sea.SetColor("_Deep", Hex("2D6372"));
            sea.SetColor("_Shoal", Hex("57A69A"));
            AssetDatabase.CreateAsset(sea, IslandMaterials + "/CoastalWater.mat");
            var plane = new Geometry();
            plane.Rect(0f, 0f, 90000f, 90000f, Sea);
            plane.Save("Biển Aurora", Baked + "/Sea.asset", null, sea, false);
        }

        private static uint HashGrid(int x, int y, uint seed)
        {
            uint h = unchecked((uint)x * 374761393u + (uint)y * 668265263u + seed * 1442695041u);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }

        private static float HashFloat(int x, int y, uint seed) => (HashGrid(x, y, seed) & 0xFFFFu) / 65535f;

        private static int WrapInt(int v, int period)
        {
            int r = v % period;
            return r < 0 ? r + period : r;
        }

        private static float PeriodicValueNoise(float u, float v, int periodX, int periodY, uint seed)
        {
            float fx = u * periodX;
            float fy = v * periodY;
            int ix = Mathf.FloorToInt(fx);
            int iy = Mathf.FloorToInt(fy);
            float tx = fx - ix;
            float ty = fy - iy;
            tx = tx * tx * tx * (tx * (tx * 6f - 15f) + 10f);
            ty = ty * ty * ty * (ty * (ty * 6f - 15f) + 10f);
            int x0 = WrapInt(ix, periodX);
            int x1 = WrapInt(ix + 1, periodX);
            int y0 = WrapInt(iy, periodY);
            int y1 = WrapInt(iy + 1, periodY);
            float a = HashFloat(x0, y0, seed);
            float b = HashFloat(x1, y0, seed);
            float c = HashFloat(x0, y1, seed);
            float d = HashFloat(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        private static float PeriodicFbm(float u, float v, int basePx, int basePy, int octaves, uint seed)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            int px = basePx, py = basePy;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * PeriodicValueNoise(u, v, px, py, seed + (uint)i * 193u);
                norm += amp;
                amp *= 0.5f;
                px *= 2;
                py *= 2;
            }
            return sum / norm;
        }

        private static float SmoothRange(float edge0, float edge1, float x) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge0, edge1, x));

        private static void PeriodicPebbles(float u, float v, int cellsX, int cellsY, uint seed,
            out float stoneHeight, out float stoneTone, out float creviceAo)
        {
            float fx = u * cellsX;
            float fy = v * cellsY;
            int cx = Mathf.FloorToInt(fx);
            int cy = Mathf.FloorToInt(fy);
            stoneHeight = 0f;
            stoneTone = 0.5f;
            creviceAo = 0f;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int wx = WrapInt(cx + dx, cellsX);
                int wy = WrapInt(cy + dy, cellsY);
                if (HashFloat(wx, wy, seed + 17u) < 0.34f) continue;
                float px = (cx + dx) + 0.18f + 0.64f * HashFloat(wx, wy, seed + 31u);
                float py = (cy + dy) + 0.18f + 0.64f * HashFloat(wx, wy, seed + 53u);
                float rad = 0.14f + 0.20f * HashFloat(wx, wy, seed + 79u);
                float aspect = 0.62f + 0.68f * HashFloat(wx, wy, seed + 101u);
                float rot = HashFloat(wx, wy, seed + 113u) * Mathf.PI;
                float cr = Mathf.Cos(rot), sr = Mathf.Sin(rot);
                float rx = fx - px, ry = fy - py;
                float lx = (rx * cr + ry * sr) / rad;
                float ly = (-rx * sr + ry * cr) / (rad * aspect);
                // Angular crushed-rock facet perturbation so stones look jagged/natural, never round bubbles!
                float ang = Mathf.Atan2(ly, lx);
                float p1 = HashFloat(wx, wy, seed + 127u) * 6.28318f;
                float p2 = HashFloat(wx, wy, seed + 139u) * 6.28318f;
                float angularMod = 1f + 0.22f * Mathf.Sin(3f * ang + p1) + 0.14f * Mathf.Cos(5f * ang + p2);
                float d = Mathf.Sqrt(lx * lx + ly * ly) / angularMod;
                if (d < 1.24f)
                {
                    if (d < 1.0f)
                    {
                        float dome = Mathf.Pow(Mathf.Max(0f, 1f - d * d), 0.45f);
                        if (dome > stoneHeight)
                        {
                            stoneHeight = dome;
                            stoneTone = HashFloat(wx, wy, seed + 157u);
                        }
                    }
                    else
                    {
                        float ring = 1f - Mathf.InverseLerp(1.0f, 1.24f, d);
                        if (ring > creviceAo) creviceAo = ring;
                    }
                }
            }
        }

        private static Texture2D SavePngTexture(string fileName, Texture2D source, bool isNormalMap, int aniso = 8)
        {
            string assetPath = IslandTextures + "/" + fileName;
            byte[] png = source.EncodeToPNG();
            int maxDim = Mathf.Max(source.width, source.height);
            Object.DestroyImmediate(source);
            File.WriteAllBytes(assetPath, png);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = isNormalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
                importer.sRGBTexture = !isNormalMap;
                importer.convertToNormalmap = false;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = aniso;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = Mathf.Max(256, maxDim);
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (imported == null) throw new InvalidOperationException("Failed to import baked texture: " + assetPath);
            return imported;
        }

        private static Texture2D BuildNormalMapFromHeight(string fileName, float[] heights, int width, int height,
            float strength, bool wrapU = true, bool wrapV = true)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                int ym = wrapV ? (y == 0 ? height - 1 : y - 1) : Mathf.Max(0, y - 1);
                int yp = wrapV ? (y == height - 1 ? 0 : y + 1) : Mathf.Min(height - 1, y + 1);
                int row = y * width, rowM = ym * width, rowP = yp * width;
                for (int x = 0; x < width; x++)
                {
                    int xm = wrapU ? (x == 0 ? width - 1 : x - 1) : Mathf.Max(0, x - 1);
                    int xp = wrapU ? (x == width - 1 ? 0 : x + 1) : Mathf.Min(width - 1, x + 1);
                    // 3x3 Sobel gradient for clean, alias-free tangent-space normals (OpenGL +Y = +V)
                    float tl = heights[rowP + xm], t = heights[rowP + x], tr = heights[rowP + xp];
                    float l = heights[row + xm], r = heights[row + xp];
                    float bl = heights[rowM + xm], b = heights[rowM + x], br = heights[rowM + xp];
                    float gx = (tr + 2f * r + br - tl - 2f * l - bl) * 0.25f * strength;
                    float gy = (tl + 2f * t + tr - bl - 2f * b - br) * 0.25f * strength;
                    Vector3 n = new Vector3(-gx, -gy, 1f).normalized;
                    pixels[row + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false);
            return SavePngTexture(fileName, tex, isNormalMap: true);
        }

        private static Material CreatePbrMaterial(string id, Texture2D albedo, Texture2D normal, float bumpScale, float gloss)
        {
            var material = new Material(Shader.Find("Standard")) { name = id, color = Color.white };
            material.mainTexture = albedo;
            material.SetTexture("_BumpMap", normal);
            material.SetFloat("_BumpScale", bumpScale);
            material.EnableKeyword("_NORMALMAP");
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Glossiness", gloss);
            AssetDatabase.CreateAsset(material, IslandMaterials + "/" + id + ".mat");
            return material;
        }

        // High-res procedural packed-earth & gravel rally mountain road (directional road-space UV: u=width, v=length).
        private static Material BuildDirtRoadMaterial()
        {
            const int size = 1024;
            var albedo = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var pixels = new Color32[size * size];
            var heights = new float[size * size];

            Color deepLoam = Hex("5B422E");
            Color compactedRut = Hex("6F5138");
            Color packedSoil = Hex("8E6A49");
            Color warmClay = Hex("A67E59");
            Color dustyTan = Hex("C1A581");
            Color gravelVerge = Hex("877964");
            Color stoneLight = Hex("B4A893");
            Color stoneMid = Hex("887F72");
            Color stoneDark = Hex("5B564E");
            Color alpineFleck = Hex("55613D");

            float[] rutCenters = { 0.21f, 0.36f, 0.64f, 0.79f };
            float inv = 1f / size;

            for (int y = 0; y < size; y++)
            {
                float v = y * inv;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float u = x * inv;

                    // Organic gentle meander along station so ruts & verges flow naturally along the pass
                    float wobble = (PeriodicFbm(u, v, 1, 2, 2, 11u) - 0.5f) * 0.032f
                                 + (PeriodicFbm(u, v, 2, 5, 2, 23u) - 0.5f) * 0.012f;
                    float uw = Mathf.Clamp01(u + wobble);

                    // Multi-scale soil, moisture & fine grit fields (100% periodic along v)
                    float macroSoil = PeriodicFbm(u, v, 3, 4, 4, 41u);
                    float streakV = PeriodicFbm(u, v, 18, 4, 3, 53u); // subtle tire-drag longitudinal streaks!
                    float medClod = PeriodicFbm(u, v, 14, 18, 3, 67u);
                    float fineGrit = PeriodicFbm(u, v, 48, 64, 3, 97u);
                    float microSand = HashFloat(x, y, 149u);

                    // Compacted dual wheel-track ruts in both lanes + subtle displaced outer dirt berms
                    float rutMod = 0.80f + 0.28f * PeriodicFbm(u, v, 2, 4, 2, 173u);
                    float rutWeight = 0f;
                    float bermWeight = 0f;
                    for (int r = 0; r < rutCenters.Length; r++)
                    {
                        float d = Mathf.Abs(uw - rutCenters[r]);
                        float g = Mathf.Exp(-(d * d) / (0.056f * 0.056f));
                        if (g > rutWeight) rutWeight = g;
                        float bd = d - 0.078f;
                        float b = Mathf.Exp(-(bd * bd) / (0.026f * 0.026f));
                        if (b > bermWeight) bermWeight = b;
                    }
                    rutWeight = Mathf.Clamp01(rutWeight * rutMod);
                    bermWeight = Mathf.Clamp01(bermWeight * (1f - rutWeight * 0.65f));

                    // Dusty loose-gravel center crown & gravelly stony outer verges (strictly at u < 0.14 & u > 0.86!)
                    float crown = Mathf.Exp(-Mathf.Pow((uw - 0.50f) / 0.082f, 2f));
                    float edgeDist = Mathf.Min(uw, 1f - uw);
                    float verge = 1f - SmoothRange(0.02f, 0.15f, edgeDist);
                    float outerMargin = 1f - SmoothRange(0.004f, 0.065f, edgeDist);

                    // Subtle washboard / tire-traction corduroy ripples along v inside compacted wheel tracks
                    float washboard = Mathf.Sin((v * 28f + wobble * 10f + (macroSoil - 0.5f) * 0.7f) * Mathf.PI * 2f)
                                    * rutWeight * 0.065f;

                    // Dual periodic crushed-gravel pebble layers (realistic 3-10cm stones, sparse in ruts, denser on crown & verges)
                    PeriodicPebbles(u, v, 62, 84, 211u, out float bigStoneH, out float bigStoneTone, out float bigAo);
                    PeriodicPebbles(u, v, 118, 156, 263u, out float medStoneH, out float medStoneTone, out float medAo);

                    float coarseDensity = Mathf.Clamp01(0.16f + 0.84f * verge + 0.56f * crown - 0.55f * rutWeight);
                    float bigH = bigStoneH * coarseDensity;
                    float medH = medStoneH * Mathf.Clamp01(0.42f + 0.58f * verge + 0.32f * crown - 0.30f * rutWeight);

                    // Rich layered warm packed-earth soil color blend
                    Color c = Color.Lerp(packedSoil, warmClay, SmoothRange(0.24f, 0.78f, macroSoil));
                    c = Color.Lerp(c, dustyTan, Mathf.Clamp01((medClod - 0.42f) * 0.42f + crown * 0.50f + bermWeight * 0.24f));
                    // Deeper compacted moist-earth dual wheel tracks with subtle tire-drag streaks
                    Color rutCol = Color.Lerp(deepLoam, compactedRut, 0.40f + 0.60f * streakV);
                    c = Color.Lerp(c, rutCol, rutWeight * 0.68f);
                    // Loose stony mountain-gravel verges along outer 14% margins blending into Shoulders.mat
                    c = Color.Lerp(c, gravelVerge, verge * (0.64f + 0.24f * medClod));

                    // Subtle sparse dry pine-needle / alpine herb flecks ONLY on center crown & outermost 6% verge
                    float fleckMask = PeriodicFbm(u, v, 16, 22, 3, 311u);
                    float fleckWeight = SmoothRange(0.64f, 0.82f, fleckMask) * Mathf.Clamp01(crown * 0.32f + outerMargin * 0.55f);
                    c = Color.Lerp(c, alpineFleck, fleckWeight * 0.48f);

                    // Fine grit, tire-drag texture & micro-silt tonal richness
                    float gritDelta = (fineGrit - 0.5f) * 0.14f + (streakV - 0.5f) * 0.055f + (microSand - 0.5f) * 0.055f;
                    c.r = Mathf.Clamp01(c.r + gritDelta);
                    c.g = Mathf.Clamp01(c.g + gritDelta * 0.93f);
                    c.b = Mathf.Clamp01(c.b + gritDelta * 0.85f);

                    // Subtle contact AO + crushed granite/sandstone gravel stones
                    float stoneAo = Mathf.Clamp01(bigAo * coarseDensity * 0.18f + medAo * 0.09f);
                    c = Color.Lerp(c, deepLoam * 0.65f, stoneAo);

                    if (medH > 0.10f)
                    {
                        Color medStoneCol = Color.Lerp(stoneDark, stoneLight, medStoneTone);
                        c = Color.Lerp(c, medStoneCol, SmoothRange(0.10f, 0.62f, medH) * 0.48f);
                    }
                    if (bigH > 0.10f)
                    {
                        Color bigStoneCol = bigStoneTone < 0.35f
                            ? Color.Lerp(stoneDark, stoneMid, bigStoneTone / 0.35f)
                            : Color.Lerp(stoneMid, stoneLight, (bigStoneTone - 0.35f) / 0.65f);
                        c = Color.Lerp(c, bigStoneCol, SmoothRange(0.10f, 0.56f, bigH) * 0.76f);
                    }
                    c.a = 1f;
                    pixels[row + x] = c;

                    // Composite heightfield driving DirtNormal.png (ruts recessed, crown & berms raised, angular gravel relief)
                    heights[row + x] =
                        macroSoil * 0.20f
                        + streakV * 0.08f
                        + medClod * 0.16f
                        + fineGrit * 0.14f
                        + microSand * 0.025f
                        + crown * 0.20f
                        + bermWeight * 0.13f
                        - rutWeight * 0.42f
                        + washboard
                        + bigH * 0.40f
                        + medH * 0.22f;
                }
            }

            albedo.SetPixels32(pixels);
            albedo.Apply(false);
            Texture2D albedoTex = SavePngTexture("DirtAlbedo.png", albedo, isNormalMap: false, aniso: 8);
            Texture2D normalTex = BuildNormalMapFromHeight("DirtNormal.png", heights, size, size, strength: 3.2f, wrapU: false, wrapV: true);
            return CreatePbrMaterial("Dirt", albedoTex, normalTex, bumpScale: 0.76f, gloss: 0.09f);
        }

        // Rich stony/earth crushed-gravel verge material matching the outer dirt pass edge & mountain embankments.
        private static Material BuildShouldersMaterial()
        {
            const int size = 512;
            var albedo = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var pixels = new Color32[size * size];
            var heights = new float[size * size];

            Color earthDark = Hex("635443");
            Color gravelBase = Hex("887A65");
            Color gravelLight = Hex("A6977E");
            Color alpineMoss = Hex("5E6848");
            Color stoneDark = Hex("59554F");
            Color stoneLight = Hex("B3A894");

            float inv = 1f / size;
            for (int y = 0; y < size; y++)
            {
                float v = y * inv;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float u = x * inv;
                    float macro = PeriodicFbm(u, v, 3, 3, 4, 401u);
                    float clod = PeriodicFbm(u, v, 12, 12, 3, 431u);
                    float grit = PeriodicFbm(u, v, 36, 36, 3, 461u);
                    float micro = HashFloat(x, y, 491u);

                    PeriodicPebbles(u, v, 40, 40, 509u, out float bigH, out float bigTone, out float bigAo);
                    PeriodicPebbles(u, v, 84, 84, 547u, out float medH, out float medTone, out float medAo);

                    Color c = Color.Lerp(earthDark, gravelBase, SmoothRange(0.18f, 0.76f, macro));
                    c = Color.Lerp(c, gravelLight, Mathf.Clamp01((clod - 0.38f) * 0.55f));
                    float mossPatch = SmoothRange(0.62f, 0.84f, PeriodicFbm(u, v, 6, 6, 3, 577u));
                    c = Color.Lerp(c, alpineMoss, mossPatch * 0.28f);

                    float delta = (grit - 0.5f) * 0.14f + (micro - 0.5f) * 0.06f;
                    c.r = Mathf.Clamp01(c.r + delta);
                    c.g = Mathf.Clamp01(c.g + delta * 0.96f);
                    c.b = Mathf.Clamp01(c.b + delta * 0.90f);

                    c = Color.Lerp(c, earthDark * 0.65f, Mathf.Clamp01(bigAo * 0.22f + medAo * 0.10f));
                    if (medH > 0.08f)
                        c = Color.Lerp(c, Color.Lerp(stoneDark, stoneLight, medTone), SmoothRange(0.08f, 0.56f, medH) * 0.56f);
                    if (bigH > 0.08f)
                        c = Color.Lerp(c, Color.Lerp(stoneDark, stoneLight, bigTone), SmoothRange(0.08f, 0.50f, bigH) * 0.80f);
                    c.a = 1f;
                    pixels[row + x] = c;

                    heights[row + x] = macro * 0.22f + clod * 0.18f + grit * 0.14f + bigH * 0.50f + medH * 0.28f;
                }
            }

            albedo.SetPixels32(pixels);
            albedo.Apply(false);
            Texture2D albedoTex = SavePngTexture("ShouldersAlbedo.png", albedo, isNormalMap: false, aniso: 8);
            Texture2D normalTex = BuildNormalMapFromHeight("ShouldersNormal.png", heights, size, size, strength: 3.1f, wrapU: true, wrapV: true);
            return CreatePbrMaterial("Shoulders", albedoTex, normalTex, bumpScale: 0.78f, gloss: 0.06f);
        }

        // Coursed alpine mountain granite masonry texture & normal map for retaining walls & overlook terrace.
        private static Material BuildMountainStoneWallMaterial()
        {
            const int size = 512;
            var albedo = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var pixels = new Color32[size * size];
            var heights = new float[size * size];

            Color mortar = Hex("514B43");
            Color stoneA = Hex("93897A");
            Color stoneB = Hex("7C766C");
            Color stoneC = Hex("A5947D");
            Color stoneD = Hex("6E6961");
            Color mossCrevice = Hex("566644");

            const int rows = 8;
            const int cols = 4;
            float inv = 1f / size;

            for (int y = 0; y < size; y++)
            {
                float v = y * inv;
                int rowOff = y * size;
                for (int x = 0; x < size; x++)
                {
                    float u = x * inv;
                    float warpU = (PeriodicFbm(u, v, 8, 8, 2, 613u) - 0.5f) * 0.016f;
                    float warpV = (PeriodicFbm(u, v, 8, 8, 2, 641u) - 0.5f) * 0.014f;
                    float ru = (u + warpU + 1f) % 1f;
                    float rv = (v + warpV + 1f) % 1f;

                    float fy = rv * rows;
                    int rIdx = WrapInt(Mathf.FloorToInt(fy), rows);
                    float localV = fy - Mathf.Floor(fy);

                    float rowShift = (rIdx % 2 == 0 ? 0f : 0.48f) + (HashFloat(rIdx, 3, 673u) - 0.5f) * 0.16f;
                    float fx = ((ru + rowShift + 2f) % 1f) * cols;
                    int cIdx = WrapInt(Mathf.FloorToInt(fx), cols);
                    float localU = fx - Mathf.Floor(fx);

                    // Beveled mortar joint distance (using SmoothRange 0..1!)
                    float edgeU = Mathf.Min(localU, 1f - localU);
                    float edgeV = Mathf.Min(localV, 1f - localV);
                    float mortarU = SmoothRange(0.020f, 0.062f, edgeU);
                    float mortarV = SmoothRange(0.042f, 0.125f, edgeV);
                    float blockMask = mortarU * mortarV;

                    // Per-block warm granite hue + chiseled stone surface texture
                    float tone = HashFloat(cIdx, rIdx, 701u);
                    float chiseling = PeriodicFbm(u, v, 16, 16, 4, 733u);
                    float grain = PeriodicFbm(u, v, 44, 44, 2, 761u);

                    Color blockCol = tone < 0.33f
                        ? Color.Lerp(stoneD, stoneB, tone / 0.33f)
                        : (tone < 0.68f ? Color.Lerp(stoneB, stoneA, (tone - 0.33f) / 0.35f)
                                        : Color.Lerp(stoneA, stoneC, (tone - 0.68f) / 0.32f));
                    float shade = (chiseling - 0.5f) * 0.18f + (grain - 0.5f) * 0.08f;
                    blockCol.r = Mathf.Clamp01(blockCol.r + shade);
                    blockCol.g = Mathf.Clamp01(blockCol.g + shade * 0.96f);
                    blockCol.b = Mathf.Clamp01(blockCol.b + shade * 0.91f);

                    Color c = Color.Lerp(mortar, blockCol, blockMask);
                    float moss = (1f - blockMask) * SmoothRange(0.50f, 0.80f, PeriodicFbm(u, v, 5, 5, 3, 797u));
                    c = Color.Lerp(c, mossCrevice, moss * 0.42f);
                    c.a = 1f;
                    pixels[rowOff + x] = c;

                    float blockRelief = (0.82f + 0.30f * HashFloat(cIdx, rIdx, 821u)) * blockMask;
                    heights[rowOff + x] = blockRelief * 0.76f + chiseling * 0.22f * blockMask + grain * 0.08f;
                }
            }

            albedo.SetPixels32(pixels);
            albedo.Apply(false);
            Texture2D albedoTex = SavePngTexture("MountainStoneWallAlbedo.png", albedo, isNormalMap: false, aniso: 8);
            Texture2D normalTex = BuildNormalMapFromHeight("MountainStoneWallNormal.png", heights, size, size, strength: 3.6f, wrapU: true, wrapV: true);
            return CreatePbrMaterial("MountainStoneWall", albedoTex, normalTex, bumpScale: 0.88f, gloss: 0.08f);
        }

        private static void BakeRoadMeshes(Strands model, Transform roads)
        {
            Save(model.Asphalt, "Mặt nhựa và nút giao", "Asphalt", AsphaltColour, .16f, "EFEFEF", true);
            var asphalt = AssetDatabase.LoadAssetAtPath<Material>(IslandMaterials + "/Asphalt.mat");
            model.AirportAccess.Save(AirportRoadName, Baked + "/AirportAccessMesh.asset", roads,
                asphalt, true);
            SaveCustom(model.Dirt, "Mặt đèo đất nện", "Dirt", BuildDirtRoadMaterial(), true);
            Save(model.Concrete, "Bó vỉa và vỉa hè", "Sidewalk", "B8B0A6", .08f, "F1F1F1", true);
            var concrete = AssetDatabase.LoadAssetAtPath<Material>(IslandMaterials + "/Sidewalk.mat");
            SaveCustom(model.PublicSidewalk, "Vỉa hè đường công cộng", "PublicSidewalk", concrete, true);
            SaveCustom(model.MedianCurbs, "Bó vỉa dải phân cách", "MedianCurbs", concrete, true);
            Save(model.MedianLawn, "Thảm cỏ dải phân cách", "MedianLawn", "788354", .03f, "C7D19C", true);
            Material shouldersMat = BuildShouldersMaterial();
            SaveCustom(model.Gravel, "Lề sỏi và đất", "Shoulders", shouldersMat, true);
            SaveCustom(model.DirtVerge, "Lề đất đèo Rừng Thông", "DirtVerge", shouldersMat, true);
            SaveCustom(model.DirtBoundary, "Hàng rào gỗ ngoài đường đua đèo", "DirtBoundary", AuroraDirtPassBake.BoundaryMaterial(), true);
            Save(model.White, "Vạch trắng · phân làn, mép và vạch dừng", "WhitePaint", "F7F3E6", .12f, null, false);
            Save(model.Yellow, "Vạch vàng · tim đường hai chiều", "YellowPaint", "F4C444", .12f, null, false);
            Save(model.Red, "Gờ cua đỏ trường đua", "RaceRed", "B9342B", .16f, null, false);
            Save(model.Dark, "Mạch vỉa hè và ô cờ đen", "DarkPaint", "34383A", .08f, null, false);
            SaveCustom(model.CircuitRunoff, "Vùng thoát hiểm nhựa trường đua", "CircuitRunoff", asphalt, true);
            Save(model.CircuitWall, "Tường bao bảo vệ trường đua", "CircuitWall", "DCD9D2", .08f, "F2F2F2", true);
            Save(model.CircuitWallAccent, "Dải nhận diện tường trường đua", "CircuitWallAccent", "247E7A", .16f, null, false);
            Save(model.CircuitFence, "Lưới và trụ chắn mảnh vỡ trường đua", "CircuitFence", "697278", .24f, null, true);
            Save(model.HighwayGuardrail, "Hộ lan thép hai bên tuyến đường", "HighwayGuardrail", "869094", .28f, "ECECEC", false);
            SaveCustom(model.HighwayGuardrailCollision, HighwayGuardrailCollisionName, "HighwayGuardrailCollision", null, true);
            BakeAirportGuardrails(model, roads);

            void Save(Geometry mesh, string name, string id, string colour, float gloss, string texture, bool collider)
            {
                var item = mesh.Save(name, Baked + "/" + id + "Mesh.asset", roads, Mat(id, colour, gloss, texture), collider);
                TileRoadDetails(item, id);
            }

            void SaveCustom(Geometry mesh, string name, string id, Material material, bool collider)
            {
                var item = mesh.Save(name, Baked + "/" + id + "Mesh.asset", roads, material, collider);
                TileRoadDetails(item, id);
            }
        }

        private static void PlaceMedianTrees(Transform parent, List<Route> routes)
        {
            foreach (Route route in routes)
            {
                float spacing = route.Kind == Surface.CoastalRing ? 63f : 37f;
                CivicLot school = route.Walkway ? CivicFrontage(route, -1f) : null;
                float schoolCross = school != null && school.Model == "Island_School"
                    ? school.CrossingX - route.Positions[0].x : float.NegativeInfinity;
                foreach (var span in MedianSpans(route))
                {
                    float treeStart, treeEnd;
                    if (route.Walkway)
                    {
                        treeStart = Mathf.Max(span.Start + 6f, 38f);
                        treeEnd = Mathf.Min(span.End - 6f, route.Distance - 38f);
                    }
                    else
                    {
                        float pad = route.Closed && span.Start <= 0.05f && span.End >= route.Distance - 0.05f ? 0f : 7f;
                        treeStart = span.Start + pad;
                        treeEnd = span.End - pad;
                    }
                    if (treeEnd - treeStart < 2f) continue;
                    int count = Mathf.FloorToInt((treeEnd - treeStart) / spacing);
                    for (int i = 0; i < count; i++)
                    {
                        float station = Mathf.Lerp(treeStart, treeEnd, (i + .5f) / count);
                        if (Mathf.Abs(station - schoolCross) < 8f) continue;
                        Vector3 point = route.At(station, out Vector3 right);
                        Vector3 facing = Vector3.Cross(right, Vector3.up);
                        string model = i % 4 == 2 ? "Park_Shade_Tree" : "Palm";
                        float scale = model == "Palm" ? 1.02f : .82f;
                        Place(model, parent, point + Vector3.up * .22f, facing, scale);
                    }
                }
            }
        }

        internal static void BakeAirportGuardrails(Strands model, Transform roads)
        {
            var steel = AssetDatabase.LoadAssetAtPath<Material>(IslandMaterials + "/HighwayGuardrail.mat");
            Save(model.AirportGuardrail, AirportGuardrailName, "AirportGuardrail", steel, false);
            Save(model.AirportGuardrailCollision, AirportGuardrailCollisionName, "AirportGuardrailCollision", null, true);

            void Save(Geometry geometry, string name, string id, Material material, bool collider)
            {
                if (roads.Find(name)) return;
                var item = geometry.Save(name, Baked + "/" + id + "Mesh.asset", roads, material, collider);
                if (item) TileRoadDetails(item, id);
            }
        }

        private static void AddVerticalCapsule(Transform placed, float radius, float height, float centerY)
        {
            var cap = placed.gameObject.AddComponent<CapsuleCollider>();
            cap.radius = radius;
            cap.height = height;
            Vector3 localUp = placed.InverseTransformDirection(Vector3.up);
            if (Mathf.Abs(localUp.y) >= Mathf.Abs(localUp.x) && Mathf.Abs(localUp.y) >= Mathf.Abs(localUp.z))
            {
                cap.direction = 1;
                cap.center = new Vector3(0f, Mathf.Sign(localUp.y) * centerY, 0f);
            }
            else if (Mathf.Abs(localUp.z) >= Mathf.Abs(localUp.x))
            {
                cap.direction = 2;
                cap.center = new Vector3(0f, 0f, Mathf.Sign(localUp.z) * centerY);
            }
            else
            {
                cap.direction = 0;
                cap.center = new Vector3(Mathf.Sign(localUp.x) * centerY, 0f, 0f);
            }
        }

        private static GameObject Place(string key, Transform parent, Vector3 position, Vector3 facing,
            float scale = 1f)
        {
            if (!Models.TryGetValue(key, out GameObject model))
            {
                string modelFolder = key.StartsWith("NPC_", StringComparison.Ordinal) ? PersonArt : ArtFolder;
                model = AssetDatabase.LoadAssetAtPath<GameObject>(modelFolder + "/" + key + ".fbx");
                if (model == null) throw new InvalidOperationException("Missing imported model " + key);
                Models[key] = model;
            }
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            Transform placed = instance.transform;
            Quaternion importedOrientation = placed.localRotation;
            placed.SetPositionAndRotation(position, Quaternion.LookRotation(facing, Vector3.up) * importedOrientation);
            placed.localScale *= scale;

            if (key == "Palm")
            {
                AddVerticalCapsule(placed, .24f, 5.5f, 2.75f);
            }
            else if (key == "Pine")
            {
                AddVerticalCapsule(placed, .30f, 6.5f, 3.25f);
            }
            else if (key == "Park_Shade_Tree")
            {
                AddVerticalCapsule(placed, .42f, 4.2f, 2.1f);
            }
            else if (key == "NPC_Duy" || key == "NPC_Lan" || key == "NPC_Khoa")
            {
                AddVerticalCapsule(placed, .30f, 1.72f, .86f);
            }
            else if (key == "Rally_Start_Arch")
            {
                // Solid BoxColliders strictly on left & right side pillars (+ overhead banner above 6.35m)
                // so the 14.70m x 6.40m open carriageway tunnel has ZERO physics obstruction!
                AddRallyArchColliders(placed);
            }
            else
            {
                int added = 0;
                foreach (MeshFilter mf in instance.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0) continue;
                    var mc = mf.gameObject.GetComponent<MeshCollider>();
                    if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();
                    mc.convex = false;
                    mc.sharedMesh = mf.sharedMesh;
                    added++;
                }
                if (added == 0)
                    throw new InvalidOperationException($"Placed asset '{key}' has no valid MeshFilter for MeshCollider.");
            }
            return instance;
        }

        private static void AddRallyArchColliders(Transform archRoot)
        {
            // Classify vertices in WORLD vertical height & horizontal span (rotation-agnostic for Blender -90X FBX roots!)
            // then build exact BoxColliders in archRoot local space strictly for Left Pillar, Right Pillar, and Overhead Beam.
            bool hasLeft = false, hasRight = false, hasOverhead = false;
            Bounds leftB = default, rightB = default, overB = default;
            Vector3 archOrigin = archRoot.position;
            Vector3 spanAxis = new Vector3(archRoot.right.x, 0f, archRoot.right.z).normalized;

            foreach (MeshFilter mf in archRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null || mesh.vertexCount == 0) continue;
                Vector3[] verts = mesh.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 worldP = mf.transform.TransformPoint(verts[i]);
                    Vector3 localP = archRoot.InverseTransformPoint(worldP);
                    float worldHeight = worldP.y - archOrigin.y;
                    if (worldHeight < 6.25f)
                    {
                        float lateral = Vector3.Dot(worldP - archOrigin, spanAxis);
                        if (lateral < -1.0f)
                        {
                            if (!hasLeft) { leftB = new Bounds(localP, Vector3.zero); hasLeft = true; }
                            else leftB.Encapsulate(localP);
                        }
                        else if (lateral > 1.0f)
                        {
                            if (!hasRight) { rightB = new Bounds(localP, Vector3.zero); hasRight = true; }
                            else rightB.Encapsulate(localP);
                        }
                    }
                    else
                    {
                        if (!hasOverhead) { overB = new Bounds(localP, Vector3.zero); hasOverhead = true; }
                        else overB.Encapsulate(localP);
                    }
                }
            }

            if (!hasLeft || !hasRight || !hasOverhead)
                throw new InvalidOperationException($"Rally_Start_Arch collider partition incomplete (L={hasLeft}, R={hasRight}, O={hasOverhead}).");

            void AttachBox(Bounds b)
            {
                var box = archRoot.gameObject.AddComponent<BoxCollider>();
                box.center = b.center;
                box.size = b.size;
            }
            AttachBox(leftB);
            AttachBox(rightB);
            AttachBox(overB);
        }

        private static void TessellatedQuad(Geometry g, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            // Keep planar plinth tops and skirts below PhysX's 500m triangle threshold.
            const float MaxEdge = 100f;
            int across = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Vector3.Distance(a, d), Vector3.Distance(b, c)) / MaxEdge));
            int along = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Vector3.Distance(a, b), Vector3.Distance(d, c)) / MaxEdge));
            for (int x = 0; x < across; x++)
            for (int z = 0; z < along; z++)
            {
                float x0 = (float)x / across, x1 = (float)(x + 1) / across;
                float z0 = (float)z / along, z1 = (float)(z + 1) / along;
                Vector3 left0 = Vector3.Lerp(a, d, x0);
                Vector3 left1 = Vector3.Lerp(a, d, x1);
                Vector3 right0 = Vector3.Lerp(b, c, x0);
                Vector3 right1 = Vector3.Lerp(b, c, x1);
                g.Quad(Vector3.Lerp(left0, right0, z0), Vector3.Lerp(left0, right0, z1),
                    Vector3.Lerp(left1, right1, z1), Vector3.Lerp(left1, right1, z0));
            }
        }

        private static void PlinthBox(Geometry g, float x0, float x1, float z0, float z1, float topY, float botY,
            bool west = true, bool east = true, bool south = true, bool north = true)
        {
            if (x1 <= x0 + .01f || z1 <= z0 + .01f) return;
            TessellatedQuad(g, new Vector3(x0, topY, z0), new Vector3(x0, topY, z1),
                new Vector3(x1, topY, z1), new Vector3(x1, topY, z0));
            if (botY >= topY - .001f) return;
            if (west) TessellatedQuad(g, new Vector3(x0, botY, z1), new Vector3(x0, topY, z1),
                new Vector3(x0, topY, z0), new Vector3(x0, botY, z0));
            if (east) TessellatedQuad(g, new Vector3(x1, botY, z0), new Vector3(x1, topY, z0),
                new Vector3(x1, topY, z1), new Vector3(x1, botY, z1));
            if (south) TessellatedQuad(g, new Vector3(x0, botY, z0), new Vector3(x0, topY, z0),
                new Vector3(x1, topY, z0), new Vector3(x1, botY, z0));
            if (north) TessellatedQuad(g, new Vector3(x1, botY, z1), new Vector3(x1, topY, z1),
                new Vector3(x0, topY, z1), new Vector3(x0, botY, z1));
        }

        private static void CurbFrame(Geometry g, float x0, float x1, float z0, float z1, float border, float topY, float botY)
        {
            PlinthBox(g, x0 - border, x1 + border, z0 - border, z0, topY, botY);
            PlinthBox(g, x0 - border, x1 + border, z1, z1 + border, topY, botY);
            PlinthBox(g, x0 - border, x0, z0, z1, topY, botY);
            PlinthBox(g, x1, x1 + border, z0, z1, topY, botY);
        }

        private static List<Rect2D> SubtractAll(Rect2D area, IEnumerable<Rect2D> holes)
        {
            var current = new List<Rect2D> { area };
            foreach (Rect2D hole in holes)
            {
                var next = new List<Rect2D>();
                for (int i = 0; i < current.Count; i++)
                    next.AddRange(current[i].Subtract(hole));
                current = next;
                if (current.Count == 0) break;
            }
            return current;
        }

        private static Rect2D CivicRect(CivicLot lot)
        {
            float near = lot.CurbZ + lot.Side * SidewalkWidth;
            float far = near + lot.Side * lot.Depth;
            return new Rect2D(lot.Origin.x - lot.Width * .5f, lot.Origin.x + lot.Width * .5f,
                Mathf.Min(near, far), Mathf.Max(near, far));
        }

        private static float AvenueMidX(int block)
        {
            float a = StreetsX[block] + HalfWidth(NorthSouth(block));
            float b = StreetsX[block + 1] - HalfWidth(NorthSouth(block + 1));
            return (a + b) * .5f;
        }

        private static void ComputeFlushPlacement(string key, float edgeCoord, float alongCoord,
            bool isEWStreet, float sideSign, float groundY, out Vector3 pos, out Vector3 facing, out Rect2D rect)
        {
            BuildingSpec spec = Specs[key];
            if (isEWStreet)
            {
                facing = sideSign > 0f ? Vector3.back : Vector3.forward;
                pos = new Vector3(alongCoord, groundY, edgeCoord + sideSign * spec.FrontPlinth);
                float z0 = sideSign > 0f ? edgeCoord : edgeCoord - (spec.FrontPlinth + spec.BackDepth);
                float z1 = sideSign > 0f ? edgeCoord + (spec.FrontPlinth + spec.BackDepth) : edgeCoord;
                rect = new Rect2D(alongCoord - spec.Width * .5f, alongCoord + spec.Width * .5f, z0, z1);
            }
            else
            {
                facing = sideSign > 0f ? Vector3.left : Vector3.right;
                pos = new Vector3(edgeCoord + sideSign * spec.FrontPlinth, groundY, alongCoord);
                float x0 = sideSign > 0f ? edgeCoord : edgeCoord - (spec.FrontPlinth + spec.BackDepth);
                float x1 = sideSign > 0f ? edgeCoord + (spec.FrontPlinth + spec.BackDepth) : edgeCoord;
                rect = new Rect2D(x0, x1, alongCoord - spec.Width * .5f, alongCoord + spec.Width * .5f);
            }
        }

        private static bool CanPlaceFlush(string key, float edgeCoord, float alongCoord,
            bool isEWStreet, float sideSign, Rect2D clipBounds, FootprintRegistry registry, out Vector2 worldXZ)
        {
            ComputeFlushPlacement(key, edgeCoord, alongCoord, isEWStreet, sideSign, Town + PlinthLift,
                out Vector3 pos, out _, out Rect2D rect);
            worldXZ = new Vector2(pos.x, pos.z);
            return clipBounds.Contains(rect, .05f) && registry.CanPlace(rect, .15f);
        }

        private static bool TryPlaceFlush(string key, Transform parent, float edgeCoord, float alongCoord,
            bool isEWStreet, float sideSign, float groundY, Rect2D clipBounds, FootprintRegistry registry,
            out Vector3 placedPos)
        {
            ComputeFlushPlacement(key, edgeCoord, alongCoord, isEWStreet, sideSign, groundY,
                out placedPos, out Vector3 facing, out Rect2D rect);
            if (!clipBounds.Contains(rect, .05f)) return false;
            if (!registry.TryReserve(rect, .15f)) return false;
            Place(key, parent, placedPos, facing);
            return true;
        }

        private static void PlaceRequiredLandmark(string key, Transform parent, float edgeCoord, float alongCoord,
            bool isEWStreet, float sideSign, float groundY, Rect2D clipBounds, FootprintRegistry registry)
        {
            if (!TryPlaceFlush(key, parent, edgeCoord, alongCoord, isEWStreet, sideSign, groundY, clipBounds, registry, out _))
                throw new InvalidOperationException($"Required landmark {key} failed placement at along={alongCoord:F1}, edge={edgeCoord:F1}");
        }

        private static void FillStreetWall(Transform parent, float edgeCoord, float startAlong, float endAlong,
            bool isEWStreet, float sideSign, Rect2D clipBounds, FootprintRegistry registry,
            ShopDiversityTracker tracker, string zoneId, float shopRatio, int maxShops,
            System.Random random, float gapMin = .45f, float gapMax = .85f,
            Func<float, bool> lowRiseOnly = null)
        {
            float cursor = startAlong + .25f;
            int guard = 0;
            int shopsPlaced = 0;
            string prev1 = null, prev2 = null;
            var candidates = new List<string>(16);

            string PickShop(bool forceLow)
            {
                candidates.Clear();
                string[] pool = forceLow ? LowRiseCommercialShops : AllCommercialShops;
                for (int i = 0; i < pool.Length; i++)
                {
                    string key = pool[i];
                    if (key == prev1 || key == prev2) continue;
                    BuildingSpec spec = Specs[key];
                    float center = cursor + spec.Width * .5f;
                    if (center + spec.Width * .5f > endAlong - .20f) continue;
                    if (!CanPlaceFlush(key, edgeCoord, center, isEWStreet, sideSign, clipBounds, registry, out Vector2 worldXZ))
                        continue;
                    if (!tracker.CanPlaceShop(key, zoneId, worldXZ)) continue;
                    candidates.Add(key);
                }
                if (candidates.Count == 0) return null;
                string best = candidates[0];
                float bestScore = tracker.GlobalCount(best) + (float)random.NextDouble() * 2.2f;
                for (int i = 1; i < candidates.Count; i++)
                {
                    float score = tracker.GlobalCount(candidates[i]) + (float)random.NextDouble() * 2.2f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = candidates[i];
                    }
                }
                return best;
            }

            string PickResidence(bool forceLow)
            {
                string[] pool = forceLow ? LowRiseResidences : AllResidences;
                for (int pass = 0; pass < 3; pass++)
                {
                    candidates.Clear();
                    for (int i = 0; i < pool.Length; i++)
                    {
                        string key = pool[i];
                        if (pass == 0 && (key == prev1 || key == prev2)) continue;
                        if (pass == 1 && key == prev1) continue;
                        BuildingSpec spec = Specs[key];
                        float center = cursor + spec.Width * .5f;
                        if (center + spec.Width * .5f > endAlong - .20f) continue;
                        if (!CanPlaceFlush(key, edgeCoord, center, isEWStreet, sideSign, clipBounds, registry, out _))
                            continue;
                        candidates.Add(key);
                    }
                    if (candidates.Count > 0) return candidates[random.Next(candidates.Count)];
                }
                return null;
            }

            while (cursor < endAlong - 7.3f && guard++ < 150)
            {
                bool forceLow = lowRiseOnly != null && lowRiseOnly(cursor + 5f);
                bool prevWasShop = prev1 != null && CommercialShopSet.Contains(prev1);
                float effectiveShopRatio = prevWasShop ? shopRatio * .55f : Mathf.Min(.88f, shopRatio * 1.25f);
                bool wantShop = shopsPlaced < maxShops && random.NextDouble() < effectiveShopRatio;
                string chosen = wantShop ? (PickShop(forceLow) ?? PickResidence(forceLow))
                    : (PickResidence(forceLow) ?? (shopsPlaced < maxShops ? PickShop(forceLow) : null));
                if (chosen != null)
                {
                    BuildingSpec spec = Specs[chosen];
                    float center = cursor + spec.Width * .5f;
                    if (TryPlaceFlush(chosen, parent, edgeCoord, center, isEWStreet, sideSign,
                        Town + PlinthLift, clipBounds, registry, out Vector3 placedPos))
                    {
                        if (CommercialShopSet.Contains(chosen))
                        {
                            tracker.RecordPlacement(chosen, zoneId, new Vector2(placedPos.x, placedPos.z));
                            shopsPlaced++;
                        }
                        prev2 = prev1;
                        prev1 = chosen;
                        cursor += spec.Width + gapMin + (float)random.NextDouble() * (gapMax - gapMin);
                        continue;
                    }
                }
                cursor += 2.5f;
            }
        }

        private static Vector3 PlaceTown(Transform parent, Terrain ground, Route coastRoad, StringBuilder report)
        {
            Transform buildings = Group("Dãy phố và công trình", parent);
            Transform parks = Group("Công viên và quảng trường", parent);
            Transform furniture = Group("Đèn, trạm xe buýt và cây", parent);
            var paving = new Geometry();
            var parkingPaint = new Geometry();
            var serviceLanes = new Geometry();
            var lawns = new Geometry();
            var registry = new FootprintRegistry();
            var tracker = new ShopDiversityTracker();
            var random = new System.Random(28147);

            float plinthY = Town + PlinthLift;
            float townWestEdge = StreetsX[0] - HalfWidth(NorthSouth(0)) - SidewalkWidth;
            float townEastEdge = StreetsX[StreetsX.Length - 1] + HalfWidth(NorthSouth(StreetsX.Length - 1)) + SidewalkWidth;
            float townSouthEdge = StreetsZ[0] - HalfWidth(EastWest(0)) - SidewalkWidth;
            float townNorthEdge = StreetsZ[StreetsZ.Length - 1] + HalfWidth(EastWest(StreetsZ.Length - 1)) + SidewalkWidth;
            float aveNorth = StreetsZ[2] + HalfWidth(EastWest(2)) + SidewalkWidth;
            float aveSouth = StreetsZ[2] - HalfWidth(EastWest(2)) - SidewalkWidth;
            float coastWest = StreetsX[5] - HalfWidth(NorthSouth(5)) - SidewalkWidth;

            // Collect recessed CivicLot pockets, Grand Central Park entrance ramp, and mid-block Avenue driveway/parking courts.
            var recessedPockets = new List<Rect2D>();
            var parkingCourts = new List<(Rect2D rect, float midX, float nearZ, float sign)>();
            foreach (CivicLot civic in CivicLots)
            {
                Rect2D r = CivicRect(civic);
                recessedPockets.Add(r);
                registry.Reserve(r);
            }
            float centralParkMidX = AvenueMidX(1);
            var centralParkRamp = new Rect2D(centralParkMidX - 3.45f, centralParkMidX + 3.45f, aveSouth - 3.80f, aveSouth);
            recessedPockets.Add(centralParkRamp);

            for (int block = 0; block < StreetsX.Length - 1; block++)
            {
                float midX = AvenueMidX(block);
                float aveHalf = HalfWidth(EastWest(2));
                foreach (float sign in new[] { -1f, 1f })
                {
                    if (block == 1 && sign < 0f) continue; // Block 1 South hosts Grand Central Avenue Park!
                    CivicLot civic = Array.Find(CivicLots, p => p.Row == 2 && p.Block == block && p.Side == sign);
                    if (civic != null) continue;
                    float nearZ = StreetsZ[2] + sign * (aveHalf + SidewalkWidth);
                    // Clean 10.4m driveway throat opening directly from the 6.8m lowered curb ramp into a 36x22m parking court.
                    float farZ = nearZ + sign * 34f;
                    var throat = new Rect2D(midX - 5.2f, midX + 5.2f, Mathf.Min(nearZ, farZ), Mathf.Max(nearZ, farZ));
                    float courtNear = nearZ + sign * 12f;
                    float courtFar = nearZ + sign * 34f;
                    var court = new Rect2D(midX - 18f, midX + 18f, Mathf.Min(courtNear, courtFar), Mathf.Max(courtNear, courtFar));
                    recessedPockets.Add(throat);
                    recessedPockets.Add(court);
                    registry.Reserve(throat);
                    registry.Reserve(court);
                    parkingCourts.Add((court, midX, nearZ, sign));
                }
            }

            // 1. Continuous edge-to-edge Block Plinths (TownPlots) across all 20 interior blocks (0.00m gap against sidewalks!).
            var blockBounds = new Rect2D[StreetsX.Length - 1, StreetsZ.Length - 1];
            for (int block = 0; block < StreetsX.Length - 1; block++)
            for (int band = 0; band < StreetsZ.Length - 1; band++)
            {
                float bx0 = StreetsX[block] + HalfWidth(NorthSouth(block)) + SidewalkWidth;
                float bx1 = StreetsX[block + 1] - HalfWidth(NorthSouth(block + 1)) - SidewalkWidth;
                float bz0 = StreetsZ[band] + HalfWidth(EastWest(band)) + SidewalkWidth;
                float bz1 = StreetsZ[band + 1] - HalfWidth(EastWest(band + 1)) - SidewalkWidth;
                var fullBlock = new Rect2D(bx0, bx1, bz0, bz1);
                blockBounds[block, band] = fullBlock;

                var holes = new List<Rect2D>();
                for (int i = 0; i < recessedPockets.Count; i++)
                    if (fullBlock.Overlaps(recessedPockets[i], -.005f)) holes.Add(recessedPockets[i]);

                List<Rect2D> pieces = SubtractAll(fullBlock, holes);
                foreach (Rect2D piece in pieces)
                {
                    bool sW = piece.X0 > bx0 + .05f, sE = piece.X1 < bx1 - .05f;
                    bool sS = piece.Z0 > bz0 + .05f, sN = piece.Z1 < bz1 - .05f;
                    PlinthBox(paving, piece.X0, piece.X1, piece.Z0, piece.Z1, plinthY, Town - .05f, sW, sE, sS, sN);
                }
            }

            // Smooth pedestrian stone entrance ramp joining Central Avenue lowered curb (midX=2157.5) up to Grand Central Park plinth.
            paving.Quad(
                new Vector3(centralParkRamp.X0, plinthY, centralParkRamp.Z0),
                new Vector3(centralParkRamp.X0, Town + .016f, centralParkRamp.Z1),
                new Vector3(centralParkRamp.X1, Town + .016f, centralParkRamp.Z1),
                new Vector3(centralParkRamp.X1, plinthY, centralParkRamp.Z0));

            // Emit recessed Avenue parking courts + driveway throats cleanly at Town + 0.040f.
            foreach (var item in parkingCourts)
            {
                float nearZ = item.nearZ, sign = item.sign, midX = item.midX;
                float zMin = Mathf.Min(nearZ, nearZ + sign * 12f), zMax = Mathf.Max(nearZ, nearZ + sign * 12f);
                PlinthBox(paving, midX - 5.2f, midX + 5.2f, zMin, zMax, Town + .040f, Town - .30f, false, false, false, false);
                PlinthBox(paving, item.rect.X0, item.rect.X1, item.rect.Z0, item.rect.Z1, Town + .040f, Town - .30f, false, false, false, false);
                serviceLanes.Rect(midX, nearZ + sign * 6.2f, 6.8f, 12.4f, Town + .052f);
                CivicAsphaltZones.Add(($"Avenue drive throat ({midX:F0})", null,
                    new Rect2D(midX - 3.4f, midX + 3.4f, Mathf.Min(nearZ, nearZ + sign * 12.4f), Mathf.Max(nearZ, nearZ + sign * 12.4f))));
                CivicAsphaltZones.Add(($"Avenue parking court ({midX:F0})", null,
                    new Rect2D(midX - 15.8f, midX + 15.8f, nearZ + sign * 22.8f - 9.75f, nearZ + sign * 22.8f + 9.75f)));
            }

            // 2. 28m-deep Outer Perimeter Terraces + T-intersection outer curb aprons with vertical skirts down to Town - 0.55f.
            var southTerrace = new Rect2D(townWestEdge - TerraceDepth, townEastEdge + TerraceDepth,
                townSouthEdge - TerraceDepth, townSouthEdge);
            var northTerrace = new Rect2D(townWestEdge - TerraceDepth, townEastEdge + TerraceDepth,
                townNorthEdge, townNorthEdge + TerraceDepth);
            var westTerraceS = new Rect2D(townWestEdge - TerraceDepth, townWestEdge, townSouthEdge, aveSouth);
            var westTerraceN = new Rect2D(townWestEdge - TerraceDepth, townWestEdge, aveNorth, townNorthEdge);
            var eastTerraceS = new Rect2D(townEastEdge, townEastEdge + TerraceDepth, townSouthEdge, aveSouth);
            var eastTerraceN = new Rect2D(townEastEdge, townEastEdge + TerraceDepth, aveNorth, townNorthEdge);

            PlinthBox(paving, southTerrace.X0, southTerrace.X1, southTerrace.Z0, southTerrace.Z1, plinthY, SkirtBottom);
            PlinthBox(paving, northTerrace.X0, northTerrace.X1, northTerrace.Z0, northTerrace.Z1, plinthY, SkirtBottom);
            PlinthBox(paving, westTerraceS.X0, westTerraceS.X1, westTerraceS.Z0, westTerraceS.Z1, plinthY, SkirtBottom);
            PlinthBox(paving, westTerraceN.X0, westTerraceN.X1, westTerraceN.Z0, westTerraceN.Z1, plinthY, SkirtBottom);
            PlinthBox(paving, eastTerraceS.X0, eastTerraceS.X1, eastTerraceS.Z0, eastTerraceS.Z1, plinthY, SkirtBottom);
            PlinthBox(paving, eastTerraceN.X0, eastTerraceN.X1, eastTerraceN.Z0, eastTerraceN.Z1, plinthY, SkirtBottom);

            // Fill outer T-intersection curb mouths along perimeter streets where TownIntersections omits outer corner blocks.
            for (int i = 0; i < StreetsX.Length; i++)
            {
                float sx = StreetsX[i], reach = HalfWidth(NorthSouth(i)) + SidewalkWidth;
                PlinthBox(paving, sx - reach, sx + reach, townSouthEdge, StreetsZ[0] - HalfWidth(EastWest(0)), plinthY, SkirtBottom, false, false, false, true);
                PlinthBox(paving, sx - reach, sx + reach, StreetsZ[4] + HalfWidth(EastWest(4)), townNorthEdge, plinthY, SkirtBottom, false, false, true, false);
            }
            for (int j = 0; j < StreetsZ.Length; j++)
            {
                if (j == 2) continue;
                float sz = StreetsZ[j], reach = HalfWidth(EastWest(j)) + SidewalkWidth;
                PlinthBox(paving, townWestEdge, StreetsX[0] - HalfWidth(NorthSouth(0)), sz - reach, sz + reach, plinthY, SkirtBottom, false, true, false, false);
                PlinthBox(paving, StreetsX[5] + HalfWidth(NorthSouth(5)), townEastEdge, sz - reach, sz + reach, plinthY, SkirtBottom, true, false, false, false);
            }

            // 3. Reserve 3 Signature Streetfront Public Parks BEFORE landmarks/streetwalls so zero buildings encroach.
            var centralPark = new Rect2D(2015f, 2225f, aveSouth - CentralParkDepth, aveSouth);
            registry.Reserve(centralPark);

            float schoolSouthEdge = StreetsZ[1] - HalfWidth(EastWest(1)) - SidewalkWidth;
            var schoolPlaza = new Rect2D(2822f, 2948f, schoolSouthEdge - 42f, schoolSouthEdge);
            registry.Reserve(schoolPlaza);

            var bayfrontPark = new Rect2D(townEastEdge, townEastEdge + TerraceDepth, 125f, 255f);
            registry.Reserve(bayfrontPark);

            // 4. Signature Landmarks placed FLUSH against sidewalkOuter (y = Town + 0.146f).
            // Keep the plaza frontage beside its driveway as the avenue and coastal boulevard widen.
            float plazaMallX = AvenueMidX(4) - 43f;
            float waterfrontHotelX = coastWest - 17.5f;
            PlaceRequiredLandmark("Aurora_Shopping_Mall", buildings, aveNorth, plazaMallX, true, 1f, plinthY, blockBounds[4, 2], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveNorth, 3298f, true, 1f, plinthY, blockBounds[4, 2], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveNorth, 3334f, true, 1f, plinthY, blockBounds[4, 2], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveNorth, 3110f, true, 1f, plinthY, blockBounds[4, 2], registry);
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, aveNorth, waterfrontHotelX, true, 1f, plinthY, blockBounds[4, 2], registry);

            // Block 4 South: Bay Convention Center + Towers (low-rise corridor at 3175..3246 preserves Aurora Plaza camera)
            PlaceRequiredLandmark("Bay_Convention_Center", buildings, aveSouth, 3308f, true, -1f, plinthY, blockBounds[4, 1], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 3132f, true, -1f, plinthY, blockBounds[4, 1], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 3356f, true, -1f, plinthY, blockBounds[4, 1], registry);
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, aveSouth, waterfrontHotelX, true, -1f, plinthY, blockBounds[4, 1], registry);

            // Block 3 North & South (signature 2685, -210 intersection & Bay Library / Fire Station flanks)
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, aveNorth, 2714f, true, 1f, plinthY, blockBounds[3, 2], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveNorth, 2798f, true, 1f, plinthY, blockBounds[3, 2], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveNorth, 2948f, true, 1f, plinthY, blockBounds[3, 2], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveNorth, 3036f, true, 1f, plinthY, blockBounds[3, 2], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 2784f, true, -1f, plinthY, blockBounds[3, 1], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveSouth, 2962f, true, -1f, plinthY, blockBounds[3, 1], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 3038f, true, -1f, plinthY, blockBounds[3, 1], registry);

            // Block 2 North & South (Hospital flanks & SW/NW downtown skyline; low-rise around x=2475..2530 South for Hospital cam)
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveNorth, 2374f, true, 1f, plinthY, blockBounds[2, 2], registry);
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, aveNorth, 2410f, true, 1f, plinthY, blockBounds[2, 2], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveNorth, 2588f, true, 1f, plinthY, blockBounds[2, 2], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 2394f, true, -1f, plinthY, blockBounds[2, 1], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 2610f, true, -1f, plinthY, blockBounds[2, 1], registry);

            // Blocks 0 & 1 Main Avenue Western Gateway (Block 1 South Tower relocated clear of Grand Central Park [2015,2225])
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveNorth, 2060f, true, 1f, plinthY, blockBounds[1, 2], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveNorth, 2242f, true, 1f, plinthY, blockBounds[1, 2], registry);
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, aveNorth, 2306f, true, 1f, plinthY, blockBounds[1, 2], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveSouth, 2252f, true, -1f, plinthY, blockBounds[1, 1], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 2292f, true, -1f, plinthY, blockBounds[1, 1], registry);
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, aveNorth, 1678f, true, 1f, plinthY, blockBounds[0, 2], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, aveNorth, 1752f, true, 1f, plinthY, blockBounds[0, 2], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 1726f, true, -1f, plinthY, blockBounds[0, 1], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, aveSouth, 1906f, true, -1f, plinthY, blockBounds[0, 1], registry);

            // Coastal Boulevard (StreetsX[5] = 3460) skyline anchors facing East & West
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, coastWest, -130f, false, -1f, plinthY, blockBounds[4, 2], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, coastWest, -60f, false, -1f, plinthY, blockBounds[4, 2], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, coastWest, 20f, false, -1f, plinthY, blockBounds[4, 2], registry);
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, coastWest, -278f, false, -1f, plinthY, blockBounds[4, 1], registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, coastWest, -345f, false, -1f, plinthY, blockBounds[4, 1], registry);
            PlaceRequiredLandmark("Office_Headquarters", buildings, coastWest, -415f, false, -1f, plinthY, blockBounds[4, 1], registry);
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, townEastEdge, -145f, false, 1f, plinthY, eastTerraceN, registry);
            PlaceRequiredLandmark("Bay_Convention_Center", buildings, townEastEdge, -35f, false, 1f, plinthY, eastTerraceN, registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, townEastEdge, 85f, false, 1f, plinthY, eastTerraceN, registry);
            PlaceRequiredLandmark("Waterfront_Hotel", buildings, townEastEdge, -280f, false, 1f, plinthY, eastTerraceS, registry);
            PlaceRequiredLandmark("Coastal_Apartment_Tower", buildings, townEastEdge, -390f, false, 1f, plinthY, eastTerraceS, registry);

            // 5. Continuous flush terraced streetwalls in visual-priority order (Central Avenue first, then Coastal Blvd & Core, then outer streets).
            //    ShopDiversityTracker enforces <= 1 commercial shop per type per block/zone and >= 115m global spacing!
            int[] rowOrder = { 2, 1, 3, 0, 4 };
            foreach (int row in rowOrder)
            for (int block = 0; block < StreetsX.Length - 1; block++)
            {
                float z = StreetsZ[row], half = HalfWidth(EastWest(row));
                float x0 = StreetsX[block] + HalfWidth(NorthSouth(block)) + SidewalkWidth;
                float x1 = StreetsX[block + 1] - HalfWidth(NorthSouth(block + 1)) - SidewalkWidth;
                foreach (float sign in new[] { -1f, 1f })
                {
                    float edgeZ = z + sign * (half + SidewalkWidth);
                    bool outerSouth = row == 0 && sign < 0f;
                    bool outerNorth = row == StreetsZ.Length - 1 && sign > 0f;
                    int bandIdx = sign > 0f ? row : row - 1;
                    Rect2D bounds = outerSouth ? southTerrace : outerNorth ? northTerrace : blockBounds[block, bandIdx];
                    string zoneId = outerSouth ? "southTerrace" : outerNorth ? "northTerrace" : $"block_{block}_{bandIdx}";
                    bool isAvenue = row == 2;
                    bool isCore = row >= 1 && row <= 3 && block >= 1;
                    float shopRatio = isAvenue ? .54f : isCore ? .38f : .26f;
                    int maxShops = isAvenue ? 15 : isCore ? 6 : 3;
                    Func<float, bool> lowCheck = x =>
                        (row == 2 && sign < 0f && ((block == 3 && x < 2755f) || (block == 2 && x > 2465f && x < 2535f) || (block == 4 && x > 3165f && x < 3255f))) ||
                        (row == 1 && sign < 0f && block == 3 && x > 2820f && x < 2945f);

                    if (isAvenue || isCore)
                    {
                        FillStreetWall(buildings, edgeZ, x0, x1, true, sign, bounds, registry, tracker, zoneId,
                            shopRatio, maxShops, random, .45f, .90f, lowCheck);
                    }
                    else
                    {
                        float span = (x1 - x0) * .36f;
                        FillStreetWall(buildings, edgeZ, x0, x0 + span, true, sign, bounds, registry, tracker, zoneId,
                            shopRatio, 2, random, .50f, 1.0f, lowCheck);
                        FillStreetWall(buildings, edgeZ, x1 - span, x1, true, sign, bounds, registry, tracker, zoneId,
                            shopRatio, 2, random, .50f, 1.0f, lowCheck);
                    }
                }
            }

            // N-S street frontages (Coastal Blvd first, then central N-S corridors, then outer residential streets).
            int[] colOrder = { 5, 3, 2, 4, 1, 0 };
            foreach (int col in colOrder)
            for (int band = 0; band < StreetsZ.Length - 1; band++)
            {
                float x = StreetsX[col], half = HalfWidth(NorthSouth(col));
                float z0 = StreetsZ[band] + HalfWidth(EastWest(band)) + SidewalkWidth;
                float z1 = StreetsZ[band + 1] - HalfWidth(EastWest(band + 1)) - SidewalkWidth;
                foreach (float side in new[] { -1f, 1f })
                {
                    bool outerWest = col == 0 && side < 0f;
                    bool outerEast = col == StreetsX.Length - 1 && side > 0f;
                    int blockIdx = side > 0f ? col : col - 1;
                    Rect2D bounds = outerWest ? (band < 2 ? westTerraceS : westTerraceN)
                        : outerEast ? (band < 2 ? eastTerraceS : eastTerraceN)
                        : blockBounds[blockIdx, band];
                    string zoneId = outerWest ? (band < 2 ? "westTerraceS" : "westTerraceN")
                        : outerEast ? (band < 2 ? "eastTerraceS" : "eastTerraceN")
                        : $"block_{blockIdx}_{band}";
                    float edgeX = x + side * (half + SidewalkWidth);
                    bool isCoast = col == StreetsX.Length - 1;
                    bool isCentralNS = col >= 2 && col <= 4 && (band == 1 || band == 2);
                    float shopRatio = isCoast ? .45f : isCentralNS ? .32f : .22f;
                    int maxShops = isCoast ? 6 : isCentralNS ? 4 : 2;
                    Func<float, bool> lowCheck = z =>
                        (col == 3 && side > 0f && band == 1 && z > -265f);

                    if (isCoast || isCentralNS)
                    {
                        FillStreetWall(buildings, edgeX, z0, z1, false, side, bounds, registry, tracker, zoneId,
                            shopRatio, maxShops, random, .55f, 1.1f, lowCheck);
                    }
                    else
                    {
                        float span = (z1 - z0) * .34f;
                        FillStreetWall(buildings, edgeX, z0, z0 + span, false, side, bounds, registry, tracker, zoneId,
                            shopRatio, 2, random, .60f, 1.1f, lowCheck);
                        FillStreetWall(buildings, edgeX, z1 - span, z1, false, side, bounds, registry, tracker, zoneId,
                            shopRatio, 2, random, .60f, 1.1f, lowCheck);
                    }
                }
            }

            // 6. Lush Signature Public Parks + All 20 Block Interior Courtyard Parks (all 9 new Park_* models!).
            Material parkGrassMat = Mat("ParkGrass", "6D8354", .05f, "ECECEC");
            BuildCentralAvenuePark(centralPark, centralParkMidX, paving, lawns, parks, furniture, random);
            BuildSchoolPark(schoolPlaza, paving, lawns, parks, furniture);
            BuildBayfrontPark(bayfrontPark, paving, lawns, parks, furniture);

            var courtyardExclusions = new List<Rect2D>(recessedPockets);
            courtyardExclusions.Add(centralPark);
            courtyardExclusions.Add(schoolPlaza);
            PopulateBlockCourtyards(blockBounds, courtyardExclusions, paving, lawns, parks, furniture, random);

            // 7. Civic lots meet the city sidewalk at the outer curb.
            foreach (CivicLot civic in CivicLots)
                PlaceCivic(civic, buildings, paving, parkingPaint, serviceLanes, lawns);

            serviceLanes.Save("Lối xe ra vào công trình", Baked + "/CivicDrives.asset", parent,
                AssetDatabase.LoadAssetAtPath<Material>(IslandMaterials + "/Asphalt.mat"), false);
            lawns.Save("Thảm cỏ khu công cộng", Baked + "/CivicGardens.asset", parent, parkGrassMat, false);

            // 8. Street Furniture: Lamps, Palms, Bus Shelters, Bins, Bollards, Benches, Signals, NPCs.
            PlaceStreetFurniture(furniture, paving);

            // 9. Expanded Harbour Quay Plaza at end of 06 · Đường xuống bến ven vịnh (with vertical seawall skirts!).
            Vector3 quayAnchor = BuildHarbourQuay(coastRoad, buildings, furniture, paving, tracker);

            paving.Save("Lối vào và sân đỗ ven phố", Baked + "/TownPlots.asset", parent,
                Mat("TownPaving", "B5ADA0", .07f, "EAEAEA"), true);
            parkingPaint.Save("Vạch ô đỗ", Baked + "/TownParkingPaint.asset", parent,
                AssetDatabase.LoadAssetAtPath<Material>(IslandMaterials + "/WhitePaint.mat"), false);

            report.AppendLine($"Town layout: {registry.BuildingCount} streetfront buildings placed flush with sidewalks (0 overlaps).");
            AuditTown(report, buildings, furniture, parks);
            return quayAnchor;
        }

        private static void EmitLawnBed(Geometry paving, Geometry lawns, Transform parks,
            float x0, float x1, float z0, float z1, System.Random random, float treeStep = 22f, float shadeChance = .68f)
        {
            if (x1 - x0 < 5f || z1 - z0 < 5f) return;
            float plinthY = Town + PlinthLift;
            float grassY = Town + ParkGrassLift + .020f;
            CurbFrame(paving, x0, x1, z0, z1, .45f, plinthY + .068f, plinthY);
            PlinthBox(lawns, x0, x1, z0, z1, grassY, plinthY);
            float w = x1 - x0, d = z1 - z0;
            if (w < 8.5f || d < 8.5f) return;
            int cols = Mathf.Clamp(Mathf.RoundToInt(w / treeStep), 1, 5);
            int rows = Mathf.Clamp(Mathf.RoundToInt(d / treeStep), 1, 5);
            float marginX = Mathf.Min(6.5f, w * .28f);
            float marginZ = Mathf.Min(6.5f, d * .28f);
            for (int cx = 0; cx < cols; cx++)
            for (int cz = 0; cz < rows; cz++)
            {
                float u = cols == 1 ? .5f : (float)cx / (cols - 1);
                float v = rows == 1 ? .5f : (float)cz / (rows - 1);
                float jitterX = cols > 1 ? ((float)random.NextDouble() - .5f) * 3.2f : 0f;
                float jitterZ = rows > 1 ? ((float)random.NextDouble() - .5f) * 3.2f : 0f;
                float px = Mathf.Clamp(Mathf.Lerp(x0 + marginX, x1 - marginX, u) + jitterX, x0 + 4.2f, x1 - 4.2f);
                float pz = Mathf.Clamp(Mathf.Lerp(z0 + marginZ, z1 - marginZ, v) + jitterZ, z0 + 4.2f, z1 - 4.2f);
                bool shade = random.NextDouble() < shadeChance;
                float yaw = (float)random.NextDouble() * 360f;
                float sc = shade ? .88f + (float)random.NextDouble() * .26f : .84f + (float)random.NextDouble() * .22f;
                Place(shade ? "Park_Shade_Tree" : "Palm", parks, new Vector3(px, grassY, pz),
                    Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, scale: sc);
            }
        }

        private static void BuildCentralAvenuePark(Rect2D park, float rampMidX, Geometry paving, Geometry lawns,
            Transform parks, Transform furniture, System.Random random)
        {
            Transform site = Group("Công viên Trung tâm Aurora", parks);
            float y = Town + PlinthLift;
            float cx = park.CenterX;
            float cz = park.CenterZ;

            // Central 3-tier Marble Fountain Plaza (tight human-scale 24m x 24m stone plaza!)
            Place("Park_Fountain", site, new Vector3(cx, y, cz), Vector3.forward);

            // Twin floral Pergolas along the E-W Cross Promenade + Grand Entry Pergola along N-S Central Promenade
            Place("Park_Pergola", site, new Vector3(cx - 22f, y, cz), Vector3.forward);
            Place("Park_Pergola", site, new Vector3(cx + 22f, y, cz), Vector3.forward);
            Place("Park_Pergola", site, new Vector3(cx, y, park.Z1 - 24f), Vector3.right);

            // 4 corner flowerbeds around Fountain Plaza + 4 welcoming entrance flowerbeds along Central Avenue
            foreach (float dx in new[] { -10.0f, 10.0f })
            foreach (float dz in new[] { -10.0f, 10.0f })
                Place("Park_Flowerbed", site, new Vector3(cx + dx, y, cz + dz), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(cx - 4.7f, y, park.Z1 - 4.4f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(cx + 4.7f, y, park.Z1 - 4.4f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(rampMidX - 8.2f, y, park.Z1 - 4.4f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(rampMidX + 8.2f, y, park.Z1 - 4.4f), Vector3.forward);

            // Fountain plaza seating, lighting & bins
            Place("Bench", furniture, new Vector3(cx, y, cz + 7.6f), Vector3.back);
            Place("Bench", furniture, new Vector3(cx, y, cz - 7.6f), Vector3.forward);
            Place("Bench", furniture, new Vector3(cx - 7.6f, y, cz), Vector3.right);
            Place("Bench", furniture, new Vector3(cx + 7.6f, y, cz), Vector3.left);
            foreach (float dx in new[] { -12.5f, 12.5f })
            foreach (float dz in new[] { -12.5f, 12.5f })
                Place("Street_Lamp", furniture, new Vector3(cx + dx, y, cz + dz), dx < 0f ? Vector3.right : Vector3.left);
            Place("Street_Bin", furniture, new Vector3(cx - 10.2f, y, cz + 6.4f), Vector3.right);
            Place("Street_Bin", furniture, new Vector3(cx + 10.2f, y, cz - 6.4f), Vector3.left);

            // NW Quadrant: Aurora Sail Sculpture Plaza framed closely by lush broadleaf shade-tree lawns
            Place("Park_Sculpture", site, new Vector3(2066.0f, y, -250.0f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(2066.0f, y, -240.5f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(2066.0f, y, -259.5f), Vector3.forward);
            Place("Bench", furniture, new Vector3(2060.2f, y, -250.0f), Vector3.right);
            Place("Bench", furniture, new Vector3(2071.8f, y, -250.0f), Vector3.left);
            Place("Street_Lamp", furniture, new Vector3(2059.5f, y, -242.5f), Vector3.right);
            Place("Street_Bin", furniture, new Vector3(2071.8f, y, -253.5f), Vector3.left);
            float northLawnEdge = park.Z1 - 2f;
            EmitLawnBed(paving, lawns, site, 2020f, 2057f, -271.5f, northLawnEdge, random, 14f, .74f);
            EmitLawnBed(paving, lawns, site, 2075f, 2112f, -271.5f, northLawnEdge, random, 14f, .74f);

            // NE Quadrant: Garden Cafe Kiosk ("CÀ PHÊ VƯỜN") & Octagonal Gazebo closely framed by lawns (open sightline to Center Fountain!)
            float grassY = Town + ParkGrassLift + .020f;
            CurbFrame(paving, 2128f, 2152.5f, -271.5f, northLawnEdge, .45f, y + .068f, y);
            PlinthBox(lawns, 2128f, 2152.5f, -271.5f, northLawnEdge, grassY, y);
            Place("Park_Shade_Tree", site, new Vector3(2136f, grassY, -234.5f), Vector3.forward, scale: .92f);
            Place("Palm", site, new Vector3(2146f, grassY, -236.0f), Vector3.back, scale: .88f);
            Place("Park_Flowerbed", site, new Vector3(2140.2f, grassY, -252.5f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(2140.2f, grassY, -264.0f), Vector3.forward);
            Place("Park_Kiosk", site, new Vector3(2171.5f, y, -246.0f), Vector3.forward);
            Place("Park_Gazebo", site, new Vector3(2185.0f, y, -257.5f), Vector3.left);
            Place("Park_Flowerbed", site, new Vector3(2171.5f, y, -237.5f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(2185.0f, y, -244.0f), Vector3.forward);
            Place("Bench", furniture, new Vector3(2164.0f, y, -256.5f), Vector3.right);
            Place("Bench", furniture, new Vector3(2176.5f, y, -264.0f), Vector3.forward);
            Place("Street_Lamp", furniture, new Vector3(2164.0f, y, -239.0f), Vector3.right);
            Place("Street_Bin", furniture, new Vector3(2164.0f, y, -248.0f), Vector3.right);
            EmitLawnBed(paving, lawns, site, 2194f, 2220f, -271.5f, northLawnEdge, random, 13f, .74f);
            EmitLawnBed(paving, lawns, site, 2163f, 2192f, -234.5f, northLawnEdge, random, 12f, .75f);

            // SW Quadrant: Children's Playground Plaza framed tightly by shade groves
            Place("Park_Playground", site, new Vector3(2066.0f, y, -304.0f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(2066.0f, y, -293.0f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(2066.0f, y, -315.0f), Vector3.forward);
            Place("Bench", furniture, new Vector3(2056.8f, y, -300.5f), Vector3.right);
            Place("Bench", furniture, new Vector3(2056.8f, y, -307.5f), Vector3.right);
            Place("Bench", furniture, new Vector3(2075.2f, y, -304.0f), Vector3.left);
            Place("Street_Lamp", furniture, new Vector3(2056.5f, y, -295.0f), Vector3.right);
            Place("Street_Bin", furniture, new Vector3(2075.2f, y, -300.5f), Vector3.left);
            EmitLawnBed(paving, lawns, site, 2020f, 2053.5f, -327.0f, -281.5f, random, 14f, .76f);
            EmitLawnBed(paving, lawns, site, 2078.5f, 2112f, -327.0f, -281.5f, random, 14f, .76f);

            // SE Quadrant: Outdoor Fitness & Stone Chess Park + Second Gazebo closely framed by lawns
            Place("Park_Exercise_Set", site, new Vector3(2162.5f, y, -304.0f), Vector3.forward);
            Place("Park_Gazebo", site, new Vector3(2179.5f, y, -304.0f), Vector3.left);
            Place("Park_Flowerbed", site, new Vector3(2171.0f, y, -293.5f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(2171.0f, y, -314.5f), Vector3.forward);
            Place("Bench", furniture, new Vector3(2155.0f, y, -304.0f), Vector3.right);
            Place("Bench", furniture, new Vector3(2171.0f, y, -310.5f), Vector3.forward);
            Place("Street_Lamp", furniture, new Vector3(2187.5f, y, -295.0f), Vector3.left);
            Place("Street_Bin", furniture, new Vector3(2155.0f, y, -300.5f), Vector3.right);
            EmitLawnBed(paving, lawns, site, 2128f, 2152f, -327.0f, -281.5f, random, 13f, .74f);
            EmitLawnBed(paving, lawns, site, 2190f, 2220f, -327.0f, -281.5f, random, 13f, .74f);
            EmitLawnBed(paving, lawns, site, 2154f, 2188f, -327.0f, -318.5f, random, 12f, .75f);

            // Avenue streetfront promenade bollards, benches & lamps (cleanly open at Grand Promenade & ADA Ramp!)
            for (float bx = park.X0 + 2.5f; bx <= park.X1 - 2.5f; bx += 4.5f)
            {
                if (Mathf.Abs(bx - cx) < 7.8f || Mathf.Abs(bx - rampMidX) < 4.5f) continue;
                Place("Bollard", furniture, new Vector3(bx, y, park.Z1 - .65f), Vector3.forward);
            }
            for (float lx = park.X0 + 14f; lx <= park.X1 - 14f; lx += 32f)
            {
                if (Mathf.Abs(lx - cx) < 6f || Mathf.Abs(lx - rampMidX) < 6f) continue;
                Place("Street_Lamp", furniture, new Vector3(lx, y, park.Z1 - 2.6f), Vector3.back);
                Place("Bench", furniture, new Vector3(lx + 4.5f, y, park.Z1 - 2.6f), Vector3.back);
            }
            Place("NPC_Duy", furniture, new Vector3(cx + 5.4f, y, cz + 5.6f), Vector3.back);
        }

        private static void BuildSchoolPark(Rect2D plaza, Geometry paving, Geometry lawns,
            Transform parks, Transform furniture)
        {
            Transform site = Group("Công viên Học đường", parks);
            float y = Town + PlinthLift;
            float grassY = Town + ParkGrassLift + .020f;
            float cx = plaza.CenterX; // 2885.0
            float cz = plaza.CenterZ; // -513.15

            // Center Sculpture Plaza framed by 2 lush low lawn beds (keeps Island_School sightline 100% open!)
            Place("Park_Sculpture", site, new Vector3(cx, y, cz + 2.5f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(cx, y, plaza.Z1 - 5.2f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(cx - 22f, y, plaza.Z1 - 4.2f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(cx + 22f, y, plaza.Z1 - 4.2f), Vector3.forward);

            // Lush central-flanking lawns right in front of Island_School (low grass + flowerbeds, zero tall trees in center!)
            var innerWestLawn = new Rect2D(cx - 15.5f, cx - 5.5f, plaza.Z0 + 5f, plaza.Z1 - 8.5f);
            var innerEastLawn = new Rect2D(cx + 5.5f, cx + 15.5f, plaza.Z0 + 5f, plaza.Z1 - 8.5f);
            foreach (Rect2D bed in new[] { innerWestLawn, innerEastLawn })
            {
                CurbFrame(paving, bed.X0, bed.X1, bed.Z0, bed.Z1, .45f, y + .068f, y);
                PlinthBox(lawns, bed.X0, bed.X1, bed.Z0, bed.Z1, grassY, y);
                Place("Park_Flowerbed", site, new Vector3(bed.CenterX, grassY, bed.CenterZ + 5.5f), Vector3.forward);
            }

            // West wing: Exercise Set & Playground; East wing: Gazebo & seating (pulled cleanly into view!)
            Place("Park_Exercise_Set", site, new Vector3(cx - 21.5f, y, cz + 2f), Vector3.forward);
            Place("Park_Playground", site, new Vector3(cx - 36.5f, y, cz), Vector3.forward);
            Place("Park_Gazebo", site, new Vector3(cx + 23.5f, y, cz + 1f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(cx + 23.5f, y, plaza.Z0 + 6.5f), Vector3.forward);

            // Benches, lamps & bins along north promenade facing Island_School
            foreach (float bx in new[] { cx - 10.5f, cx + 10.5f, cx - 29f, cx + 31f })
                Place("Bench", furniture, new Vector3(bx, y, plaza.Z1 - 2.1f), Vector3.forward);
            foreach (float lx in new[] { cx - 44f, cx - 14f, cx + 14f, cx + 44f })
                Place("Street_Lamp", furniture, new Vector3(lx, y, plaza.Z1 - 2.6f), Vector3.forward);
            Place("Street_Bin", furniture, new Vector3(cx - 13f, y, plaza.Z1 - 2.2f), Vector3.forward);
            Place("Street_Bin", furniture, new Vector3(cx + 13f, y, plaza.Z1 - 2.2f), Vector3.forward);

            // Framed Outer West & East Lawn Beds with Shade Trees & Palms (framing view without obstructing Island_School)
            var westLawn = new Rect2D(plaza.X0 + 2.5f, plaza.X0 + 18.0f, plaza.Z0 + 3.5f, plaza.Z1 - 6.5f);
            var eastLawn = new Rect2D(plaza.X1 - 29.0f, plaza.X1 - 2.5f, plaza.Z0 + 3.5f, plaza.Z1 - 6.5f);
            foreach (Rect2D bed in new[] { westLawn, eastLawn })
            {
                CurbFrame(paving, bed.X0, bed.X1, bed.Z0, bed.Z1, .45f, y + .068f, y);
                PlinthBox(lawns, bed.X0, bed.X1, bed.Z0, bed.Z1, grassY, y);
                Place("Park_Shade_Tree", site, new Vector3(bed.CenterX, grassY, bed.Z0 + 8f), Vector3.forward, scale: .92f);
                Place("Park_Shade_Tree", site, new Vector3(bed.CenterX, grassY, bed.Z1 - 8f), Vector3.back, scale: .88f);
                Place("Palm", site, new Vector3(bed.CenterX, grassY, bed.CenterZ), Vector3.forward, scale: .86f);
            }
        }

        private static void BuildBayfrontPark(Rect2D park, Geometry paving, Geometry lawns,
            Transform parks, Transform furniture)
        {
            Transform site = Group("Công viên Ven Vịnh", parks);
            float y = Town + PlinthLift;
            float grassY = Town + ParkGrassLift + .020f;
            float cx = park.CenterX; // 3484.5
            float cz = park.CenterZ; // 190.0

            // Center Marble Fountain flanked by Flowerbeds
            Place("Park_Fountain", site, new Vector3(cx, y, cz), Vector3.left);
            Place("Park_Flowerbed", site, new Vector3(cx, y, cz - 10.5f), Vector3.forward);
            Place("Park_Flowerbed", site, new Vector3(cx, y, cz + 10.5f), Vector3.forward);

            // North Bay Promenade Wing: Floral Pergola (N-S) + Gazebo
            Place("Park_Pergola", site, new Vector3(cx, y, cz + 25f), Vector3.right);
            Place("Park_Gazebo", site, new Vector3(cx, y, cz + 44f), Vector3.left);

            // South Bay Promenade Wing: Garden Cafe Kiosk + Sculpture + Flowerbed
            Place("Park_Kiosk", site, new Vector3(cx, y, cz - 26f), Vector3.left);
            Place("Park_Sculpture", site, new Vector3(cx, y, cz - 44f), Vector3.left);
            Place("Park_Flowerbed", site, new Vector3(cx, y, cz - 53f), Vector3.forward);

            // Bayfront lawn pockets with Shade Trees & Palms at North & South caps
            var southBed = new Rect2D(park.X0 + 6f, park.X1 - 6f, park.Z0 + 2.5f, park.Z0 + 11.5f);
            var northBed = new Rect2D(park.X0 + 6f, park.X1 - 6f, park.Z1 - 15.5f, park.Z1 - 2.5f);
            foreach (Rect2D bed in new[] { southBed, northBed })
            {
                CurbFrame(paving, bed.X0, bed.X1, bed.Z0, bed.Z1, .45f, y + .068f, y);
                PlinthBox(lawns, bed.X0, bed.X1, bed.Z0, bed.Z1, grassY, y);
                Place("Park_Shade_Tree", site, new Vector3(bed.CenterX - 3.2f, grassY, bed.CenterZ), Vector3.left, scale: .92f);
                Place("Palm", site, new Vector3(bed.CenterX + 3.5f, grassY, bed.CenterZ), Vector3.right, scale: .90f);
            }
            // Extra coastal shade trees tucked cleanly along west promenade pockets
            foreach (float tz in new[] { cz - 35f, cz - 16f, cz + 16f, cz + 35f })
                Place("Park_Shade_Tree", site, new Vector3(park.X0 + 4.8f, y, tz), Vector3.right, scale: .84f);

            // Bayfront viewing benches facing East toward Aurora Bay, lamps, bins & safety bollards
            for (float bz = park.Z0 + 6f; bz <= park.Z1 - 6f; bz += 6f)
                Place("Bollard", furniture, new Vector3(park.X1 - .70f, y, bz), Vector3.right);
            for (float pz = park.Z0 + 18f; pz <= park.Z1 - 18f; pz += 22f)
            {
                Place("Bench", furniture, new Vector3(park.X1 - 2.6f, y, pz), Vector3.right);
                Place("Street_Lamp", furniture, new Vector3(park.X1 - 3.0f, y, pz + 7f), Vector3.left);
            }
            Place("Street_Bin", furniture, new Vector3(park.X1 - 2.8f, y, cz - 14f), Vector3.right);
            Place("Street_Bin", furniture, new Vector3(park.X1 - 2.8f, y, cz + 14f), Vector3.right);
        }

        private static void PopulateBlockCourtyards(Rect2D[,] blockBounds, List<Rect2D> exclusionsList,
            Geometry paving, Geometry lawns, Transform parks, Transform furniture, System.Random random)
        {
            float y = Town + PlinthLift;
            for (int block = 0; block < StreetsX.Length - 1; block++)
            for (int band = 0; band < StreetsZ.Length - 1; band++)
            {
                Rect2D b = blockBounds[block, band];
                var inner = new Rect2D(b.X0 + 28f, b.X1 - 28f, b.Z0 + 28f, b.Z1 - 28f);
                if (inner.Width < 36f || inner.Depth < 36f) continue;

                var exclusions = new List<Rect2D>();
                for (int i = 0; i < exclusionsList.Count; i++)
                {
                    Rect2D p = exclusionsList[i];
                    var padded = new Rect2D(p.X0 - 6f, p.X1 + 6f, p.Z0 - 6f, p.Z1 + 6f);
                    if (inner.Overlaps(padded)) exclusions.Add(padded);
                }

                List<Rect2D> courts = SubtractAll(inner, exclusions);
                int theme = (block * 4 + band) % 4;
                foreach (Rect2D court in courts)
                {
                    if (court.Width < 24f || court.Depth < 24f) continue;
                    float midX = court.CenterX, midZ = court.CenterZ;

                    if (court.Width >= 82f && court.Depth >= 72f)
                    {
                        // Large full neighborhood courtyard park with paved Central Plaza, Cardinal Amenity Arms & 4 lush corner lawns!
                        string centerpiece = theme == 0 ? "Park_Fountain" : theme == 1 ? "Park_Gazebo"
                            : theme == 2 ? "Park_Sculpture" : "Park_Fountain";
                        Place(centerpiece, parks, new Vector3(midX, y, midZ), Vector3.forward);

                        // 4 corner flowerbeds + benches + lamps around Central Plaza (19m x 19m)
                        foreach (float dx in new[] { -8.5f, 8.5f })
                        foreach (float dz in new[] { -8.5f, 8.5f })
                            Place("Park_Flowerbed", parks, new Vector3(midX + dx, y, midZ + dz), Vector3.forward);
                        Place("Bench", furniture, new Vector3(midX - 6.8f, y, midZ), Vector3.right);
                        Place("Bench", furniture, new Vector3(midX + 6.8f, y, midZ), Vector3.left);
                        Place("Bench", furniture, new Vector3(midX, y, midZ - 6.8f), Vector3.forward);
                        Place("Bench", furniture, new Vector3(midX, y, midZ + 6.8f), Vector3.back);
                        Place("Street_Lamp", furniture, new Vector3(midX - 11.2f, y, midZ - 11.2f), Vector3.right);
                        Place("Street_Lamp", furniture, new Vector3(midX + 11.2f, y, midZ + 11.2f), Vector3.left);
                        Place("Street_Bin", furniture, new Vector3(midX - 8.2f, y, midZ - 2.6f), Vector3.right);

                        // 4 Corner Lush Lawn Beds with broadleaf Park_Shade_Tree + Palm groves
                        EmitLawnBed(paving, lawns, parks, court.X0, midX - 14.5f, court.Z0, midZ - 14.5f, random, 22f, .68f);
                        EmitLawnBed(paving, lawns, parks, midX + 14.5f, court.X1, court.Z0, midZ - 14.5f, random, 22f, .68f);
                        EmitLawnBed(paving, lawns, parks, court.X0, midX - 14.5f, midZ + 14.5f, court.Z1, random, 22f, .68f);
                        EmitLawnBed(paving, lawns, parks, midX + 14.5f, court.X1, midZ + 14.5f, court.Z1, random, 22f, .68f);

                        // West & East Cardinal Amenity Arms (Pergola, Playground, Exercise Set, Kiosk, Gazebo!)
                        float westArm = (midX - 14.5f) - court.X0;
                        float eastArm = court.X1 - (midX + 14.5f);
                        if (westArm >= 16f)
                        {
                            Place("Park_Pergola", parks, new Vector3(midX - 21.5f, y, midZ), Vector3.forward);
                            if (westArm >= 38f)
                            {
                                string westFeature = (theme % 2 == 0) ? "Park_Playground" : "Park_Exercise_Set";
                                Place(westFeature, parks, new Vector3(midX - 38.5f, y, midZ), Vector3.forward);
                                EmitLawnBed(paving, lawns, parks, court.X0, midX - 48.0f, midZ - 9.5f, midZ + 9.5f, random, 18f, .70f);
                            }
                        }
                        if (eastArm >= 16f)
                        {
                            string eastNear = (theme % 2 == 0) ? "Park_Kiosk" : "Park_Pergola";
                            Place(eastNear, parks, new Vector3(midX + 21.5f, y, midZ), Vector3.left);
                            if (eastArm >= 38f)
                            {
                                string eastFar = theme == 0 ? "Park_Exercise_Set" : theme == 1 ? "Park_Playground"
                                    : theme == 2 ? "Park_Gazebo" : "Park_Kiosk";
                                Place(eastFar, parks, new Vector3(midX + 38.5f, y, midZ), Vector3.left);
                                EmitLawnBed(paving, lawns, parks, midX + 48.0f, court.X1, midZ - 9.5f, midZ + 9.5f, random, 18f, .70f);
                            }
                        }

                        // North & South Cardinal Arms: central 6.4m stroll path flanked by narrow shade-tree lawn strips & pergolas
                        float southArm = (midZ - 14.5f) - court.Z0;
                        float northArm = court.Z1 - (midZ + 14.5f);
                        if (southArm >= 16f)
                        {
                            Place("Park_Pergola", parks, new Vector3(midX, y, midZ - 21.5f), Vector3.right);
                            if (southArm >= 32f)
                            {
                                EmitLawnBed(paving, lawns, parks, midX - 10.5f, midX - 4.2f, court.Z0, midZ - 29.0f, random, 18f, .70f);
                                EmitLawnBed(paving, lawns, parks, midX + 4.2f, midX + 10.5f, court.Z0, midZ - 29.0f, random, 18f, .70f);
                            }
                        }
                        if (northArm >= 16f)
                        {
                            string northFeature = (theme == 1 || theme == 3) ? "Park_Sculpture" : "Park_Gazebo";
                            Place(northFeature, parks, new Vector3(midX, y, midZ + 22.0f), Vector3.back);
                            if (northArm >= 34f)
                            {
                                EmitLawnBed(paving, lawns, parks, midX - 10.5f, midX - 4.2f, midZ + 29.5f, court.Z1, random, 18f, .70f);
                                EmitLawnBed(paving, lawns, parks, midX + 4.2f, midX + 10.5f, midZ + 29.5f, court.Z1, random, 18f, .70f);
                            }
                        }
                    }
                    else if (court.Width >= 46f && court.Depth >= 46f)
                    {
                        // Medium pocket park: paved 14m central amenity plaza + 4 surrounding shade-tree lawns
                        string feature = theme == 0 ? "Park_Gazebo" : theme == 1 ? "Park_Kiosk"
                            : theme == 2 ? "Park_Exercise_Set" : "Park_Sculpture";
                        Place(feature, parks, new Vector3(midX, y, midZ), Vector3.forward);
                        Place("Park_Flowerbed", parks, new Vector3(midX, y, midZ - 6.8f), Vector3.forward);
                        Place("Park_Flowerbed", parks, new Vector3(midX, y, midZ + 6.8f), Vector3.forward);
                        Place("Bench", furniture, new Vector3(midX - 5.6f, y, midZ), Vector3.right);
                        Place("Bench", furniture, new Vector3(midX + 5.6f, y, midZ), Vector3.left);
                        Place("Street_Lamp", furniture, new Vector3(midX + 6.8f, y, midZ - 5.8f), Vector3.left);

                        EmitLawnBed(paving, lawns, parks, court.X0, midX - 9.5f, court.Z0, midZ - 9.5f, random, 18f, .68f);
                        EmitLawnBed(paving, lawns, parks, midX + 9.5f, court.X1, court.Z0, midZ - 9.5f, random, 18f, .68f);
                        EmitLawnBed(paving, lawns, parks, court.X0, midX - 9.5f, midZ + 9.5f, court.Z1, random, 18f, .68f);
                        EmitLawnBed(paving, lawns, parks, midX + 9.5f, court.X1, midZ + 9.5f, court.Z1, random, 18f, .68f);
                    }
                    else
                    {
                        // Compact garden square: raised shade-tree lawn + flowerbed & bench
                        EmitLawnBed(paving, lawns, parks, court.X0 + 3.5f, court.X1 - 3.5f, court.Z0 + 3.5f, court.Z1 - 3.5f, random, 16f, .70f);
                        Place("Park_Flowerbed", parks, new Vector3(midX, y, court.Z0 + 1.6f), Vector3.forward);
                        Place("Bench", furniture, new Vector3(midX, y, court.Z1 - 1.6f), Vector3.back);
                    }
                }
            }
        }

        private static void PlaceStreetFurniture(Transform furniture, Geometry paving)
        {
            var fixedFurniture = new List<Vector2>();

            bool ClearOfFixedFurniture(Vector2 p, float minDist = 3.5f)
            {
                float minSq = minDist * minDist;
                for (int i = 0; i < fixedFurniture.Count; i++)
                    if ((fixedFurniture[i] - p).sqrMagnitude < minSq) return false;
                return true;
            }

            // 1. Place Bus_Shelter, Street_Bin, Bench, Bollard, and Traffic_Signal FIRST so lamps & palms maintain >= 3.5m clearance!
            for (int block = 0; block < StreetsX.Length - 1; block++)
            {
                float z = StreetsZ[2], west = StreetsX[block], east = StreetsX[block + 1];
                float half = HalfWidth(EastWest(2));
                float midX = AvenueMidX(block);
                foreach (float sign in new[] { -1f, 1f })
                {
                    CivicLot civic = Array.Find(CivicLots, p => p.Row == 2 && p.Block == block && p.Side == sign);
                    if (civic != null) continue;
                    Vector3 front = sign > 0f ? Vector3.back : Vector3.forward;
                    float shelterX = midX + 24f;
                    if (shelterX < east - 34f)
                    {
                        Vector3 sp = new Vector3(shelterX, Town + .15f, z + sign * (half + 1.60f));
                        Vector3 bp = new Vector3(shelterX + 3.4f, Town + .15f, z + sign * (half + 2.02f));
                        Place("Bus_Shelter", furniture, sp, front);
                        Place("Street_Bin", furniture, bp, front);
                        fixedFurniture.Add(new Vector2(sp.x, sp.z));
                        fixedFurniture.Add(new Vector2(bp.x, bp.z));
                    }
                    if (midX - 24f > west + 34f)
                    {
                        Vector3 benchPos = new Vector3(midX - 24f, Town + .15f, z + sign * (half + 2.02f));
                        Place("Bench", furniture, benchPos, front);
                        fixedFurniture.Add(new Vector2(benchPos.x, benchPos.z));
                    }
                }
            }

            Material[] lit = { LampMaterial("SignalRed", "FF3127"), LampMaterial("SignalAmber", "FFB629"),
                LampMaterial("SignalGreen", "23DE86") };
            Material dark = Mat("SignalUnlit", "283235", .33f);
            for (int i = 1; i < StreetsX.Length; i++)
            {
                float x = StreetsX[i], z = StreetsZ[2], xHalf = HalfWidth(NorthSouth(i));
                Vector3 junction = new Vector3(x, Town, z);
                float avenue = HalfWidth(EastWest(2));
                bool harbour = i == StreetsX.Length - 1;
                var sigW = Signal(junction, Vector3.left, xHalf, avenue, i, furniture, lit, dark);
                var sigE = Signal(junction, Vector3.right, xHalf, harbour ? HalfWidth(Surface.Highway) : avenue,
                    i, furniture, lit, dark);
                var sigN = Signal(junction, Vector3.forward, avenue, xHalf, i, furniture, lit, dark);
                var sigS = Signal(junction, Vector3.back, avenue, xHalf, i, furniture, lit, dark);
                fixedFurniture.Add(new Vector2(sigW.x, sigW.z));
                fixedFurniture.Add(new Vector2(sigE.x, sigE.z));
                fixedFurniture.Add(new Vector2(sigN.x, sigN.z));
                fixedFurniture.Add(new Vector2(sigS.x, sigS.z));
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 jBench = new Vector3(x + (xHalf + 10.95f) * side, Town + .15f, z + side * (avenue + 2.02f));
                    Place("Bench", furniture, jBench, Vector3.back * side);
                    fixedFurniture.Add(new Vector2(jBench.x, jBench.z));
                    for (int b = 0; b < 3; b++)
                    {
                        Vector3 bol = new Vector3(x + side * (xHalf + 5.2f + b * 1.8f),
                            Town + .15f, z + side * (avenue + .42f));
                        Place("Bollard", furniture, bol, Vector3.back * side);
                        fixedFurniture.Add(new Vector2(bol.x, bol.z));
                    }
                }
            }

            // 2. Place Street_Lamp and Palm along E-W and N-S streets strictly >= 3.5m clear of all Bus_Shelter/Bin/Bench/Signal/Bollard!
            for (int row = 0; row < StreetsZ.Length; row++)
            for (int block = 0; block < StreetsX.Length - 1; block++)
            {
                float z = StreetsZ[row], west = StreetsX[block], east = StreetsX[block + 1];
                float half = HalfWidth(EastWest(row));
                bool isAvenue = row == 2;
                float midX = AvenueMidX(block);
                foreach (float sign in new[] { -1f, 1f })
                {
                    CivicLot civic = Array.Find(CivicLots, p => p.Row == row && p.Block == block && p.Side == sign);
                    CivicLot school = row == 1 ? Array.Find(CivicLots, p => p.Model == "Island_School" && p.Block == block) : null;
                    Vector3 front = sign > 0f ? Vector3.back : Vector3.forward;

                    bool ClearOfOpenings(float x, float pad)
                    {
                        if (civic != null && Mathf.Abs(x - civic.GateX) < civic.GateHalf + pad) return false;
                        if (civic?.Model == "Bay_Library" && Mathf.Abs(x - civic.Origin.x) < 16.5f) return false;
                        if (civic?.Model == "Island_Hospital" && Mathf.Abs(x - civic.HospitalExitX) < 4.8f + pad) return false;
                        if (school != null && Mathf.Abs(x - school.CrossingX) < 3.6f + pad) return false;
                        if (isAvenue && civic == null && Mathf.Abs(x - midX) < 5.8f + pad) return false;
                        if (isAvenue && block == 1 && sign < 0f && Mathf.Abs(x - 2120f) < 8.5f + pad) return false;
                        return true;
                    }

                    float step = isAvenue ? 36f : 64f;
                    for (float x = west + 28f; x < east - 24f; x += step)
                    {
                        float lampZ = z + sign * (half + .65f);
                        if (ClearOfOpenings(x, 1.5f) && ClearOfFixedFurniture(new Vector2(x, lampZ), 3.5f))
                            Place("Street_Lamp", furniture, new Vector3(x, Town + .15f, lampZ), front);
                        float palmX = x + 18f;
                        float palmZ = z + sign * (half + .72f);
                        if (isAvenue && palmX < east - 28f && ClearOfOpenings(palmX, 3.0f) &&
                            ClearOfFixedFurniture(new Vector2(palmX, palmZ), 3.5f))
                            Place("Palm", furniture, new Vector3(palmX, Town + .15f, palmZ), front, scale: .86f);
                    }
                }
            }

            for (int col = 0; col < StreetsX.Length; col++)
            for (int band = 0; band < StreetsZ.Length - 1; band++)
            {
                float x = StreetsX[col], half = HalfWidth(NorthSouth(col));
                bool isCoast = col == StreetsX.Length - 1;
                float step = isCoast ? 44f : 72f;
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 front = Vector3.left * side;
                    for (float z = StreetsZ[band] + 34f; z < StreetsZ[band + 1] - 30f; z += step)
                    {
                        float lampX = x + side * (half + .65f);
                        if (ClearOfFixedFurniture(new Vector2(lampX, z), 3.5f))
                            Place("Street_Lamp", furniture, new Vector3(lampX, Town + .15f, z), front);
                        float palmX = x + side * (half + .72f);
                        float palmZ = z + 22f;
                        if (isCoast && palmZ < StreetsZ[band + 1] - 34f &&
                            ClearOfFixedFurniture(new Vector2(palmX, palmZ), 3.5f))
                            Place("Palm", furniture, new Vector3(palmX, Town + .15f, palmZ), front, scale: .88f);
                    }
                }
            }
        }

        private static Vector3 BuildHarbourQuay(Route coastRoad, Transform buildings, Transform furniture,
            Geometry paving, ShopDiversityTracker tracker)
        {
            Vector3 quayEnd = coastRoad.At(coastRoad.Distance, out _);
            float quayY = quayEnd.y - .01f;
            float x0 = quayEnd.x - 1.5f, x1 = quayEnd.x + 74f;
            float z0 = quayEnd.z - 42f, z1 = quayEnd.z + 48f;
            // Solid masonry harbour plaza with deep vertical seawall skirts anchored below sea floor.
            PlinthBox(paving, x0, x1, z0, z1, quayY, Sea - 4.5f);
            // Extended stone ferry pier projecting East right into Aurora Bay so water frames the harbour!
            float pierEnd = x1 + 195f;
            PlinthBox(paving, x1, pierEnd, quayEnd.z - 11f, quayEnd.z + 11f, quayY - .18f, Sea - 4.5f, false, true, true, true);
            PlinthBox(paving, x1, pierEnd + 3f, quayEnd.z - 13f, quayEnd.z - 11f, quayY - .55f, Sea - 4.5f, false, true, true, false);
            PlinthBox(paving, x1, pierEnd + 3f, quayEnd.z + 11f, quayEnd.z + 13f, quayY - .55f, Sea - 4.5f, false, true, false, true);

            Place("Harbour_Terminal", buildings, new Vector3(quayEnd.x + 28f, quayY, quayEnd.z + 31f), Vector3.back);
            Vector3 marketPos = new Vector3(quayEnd.x + 17f, quayY, quayEnd.z - 28f);
            Vector3 cafePos = new Vector3(quayEnd.x + 33f, quayY, quayEnd.z - 29f);
            Place("Harbour_Market", buildings, marketPos, Vector3.forward);
            Place("Bay_Cafe", buildings, cafePos, Vector3.forward);
            tracker.RecordPlacement("Harbour_Market", "harbourQuay", new Vector2(marketPos.x, marketPos.z));
            tracker.RecordPlacement("Bay_Cafe", "harbourQuay", new Vector2(cafePos.x, cafePos.z));

            // Seawall mooring bollards along plaza waterfront edges and both sides of the bay ferry jetty.
            for (float bz = z0 + 2f; bz <= z1 - 2f; bz += 4.5f)
            {
                if (bz > quayEnd.z - 11f && bz < quayEnd.z + 11f) continue;
                Place("Bollard", furniture, new Vector3(x1 - .75f, quayY, bz), Vector3.right);
            }
            for (float bx = x0 + 6f; bx <= x1 - 4f; bx += 6.5f)
            {
                Place("Bollard", furniture, new Vector3(bx, quayY, z1 - .75f), Vector3.forward);
                Place("Bollard", furniture, new Vector3(bx, quayY, z0 + .75f), Vector3.back);
            }
            for (float px = x1 + 8f; px <= pierEnd - 4f; px += 9f)
            {
                Place("Bollard", furniture, new Vector3(px, quayY - .18f, quayEnd.z + 10.2f), Vector3.forward);
                Place("Bollard", furniture, new Vector3(px, quayY - .18f, quayEnd.z - 10.2f), Vector3.back);
            }
            for (float px = x1 + 18f; px <= pierEnd - 12f; px += 28f)
            {
                Place("Street_Lamp", furniture, new Vector3(px, quayY - .18f, quayEnd.z + 9.2f), Vector3.back);
                Place("Street_Lamp", furniture, new Vector3(px, quayY - .18f, quayEnd.z - 9.2f), Vector3.forward);
            }
            // Flanking harbour square lamps (kept clear of 15.35m harbour road & Harbour_Terminal facade).
            foreach (float lx in new[] { quayEnd.x + 6f, quayEnd.x + 54f })
            {
                Place("Street_Lamp", furniture, new Vector3(lx, quayY, quayEnd.z + 18f), Vector3.back);
                Place("Street_Lamp", furniture, new Vector3(lx, quayY, quayEnd.z - 18f), Vector3.forward);
            }
            foreach (float bx in new[] { quayEnd.x + 52f, quayEnd.x + 62f })
            {
                Place("Bench", furniture, new Vector3(bx, quayY, quayEnd.z + 19f), Vector3.back);
                Place("Bench", furniture, new Vector3(bx, quayY, quayEnd.z - 19f), Vector3.forward);
            }
            Place("Street_Bin", furniture, new Vector3(quayEnd.x + 57f, quayY, quayEnd.z + 19f), Vector3.back);
            Place("Palm", furniture, new Vector3(quayEnd.x + 5f, quayY, quayEnd.z + 33f), Vector3.back, scale: .92f);
            Place("Palm", furniture, new Vector3(quayEnd.x + 56f, quayY, quayEnd.z + 33f), Vector3.back, scale: .95f);
            Place("Palm", furniture, new Vector3(quayEnd.x + 64f, quayY, quayEnd.z - 28f), Vector3.forward, scale: .92f);
            Place("Palm", furniture, new Vector3(quayEnd.x + 48f, quayY, quayEnd.z - 28f), Vector3.forward, scale: .88f);
            return new Vector3(quayEnd.x, quayY, quayEnd.z);
        }

        private static void PlaceCivic(CivicLot lot, Transform town, Geometry pad, Geometry paint, Geometry lanes, Geometry lawns)
        {
            Transform site = Group(lot.Label, town);
            Vector3 origin = lot.Origin;
            Place(lot.Model, site, origin, lot.Front);
            float near = lot.CurbZ + lot.Side * SidewalkWidth;
            float midZ = near + lot.Side * lot.Depth * .5f;
            pad.Rect(origin.x, midZ, lot.Width, lot.Depth, Town + .040f);

            void AddDrive(string part, float cx, float cz, float w, float d, float y)
            {
                lanes.Rect(cx, cz, w, d, y);
                CivicAsphaltZones.Add(($"{lot.Label} {part}", lot.Model,
                    new Rect2D(cx - w * .5f, cx + w * .5f, cz - d * .5f, cz + d * .5f)));
            }

            if (lot.Model == "Island_School")
            {
                AddDrive("gate", lot.GateX, near + lot.Side * 3.2f, 2f * lot.GateHalf, 6.4f, Town + .055f);
                foreach (float side in new[] { -1f, 1f })
                {
                    float rim = origin.x + side * (lot.Width * .5f - 2.7f);
                    lawns.Rect(rim, midZ, 4.2f, lot.Depth - 1.4f, Town + .064f);
                }
                for (int j = 0; j < 4; j++)
                {
                    float x = origin.x + (j < 2 ? -1 : 1) * (lot.Width * .5f - 3.2f);
                    float z = near + lot.Side * (j % 2 == 0 ? 5f : lot.Depth - 5f);
                    Place("Palm", site, new Vector3(x, Town + .040f, z), lot.Front, scale: .9f);
                }
                Place("Bench", site, new Vector3(origin.x - lot.Width * .5f + 15f, Town + .040f,
                    near + lot.Side * 3.5f), lot.Front);
                return;
            }

            if (lot.Model == "Bay_Library")
            {
                AddDrive("gate", lot.GateX, near + lot.Side * .75f, 2f * lot.GateHalf, 1.5f, Town + .055f);
                foreach (float side in new[] { -1f, 1f })
                {
                    float rim = origin.x + side * (lot.Width * .5f - 3.5f);
                    lawns.Rect(rim, midZ, 5.5f, lot.Depth - 2.0f, Town + .064f);
                    Place("Palm", site, new Vector3(rim, Town + .064f, near + lot.Side * 5f), lot.Front, scale: .88f);
                    Place("Palm", site, new Vector3(rim, Town + .064f, near + lot.Side * (lot.Depth - 6f)), lot.Front, scale: .90f);
                }
                Place("Bench", site, new Vector3(origin.x + lot.Width * .5f - 10f, Town + .040f,
                    near + lot.Side * 4.2f), lot.Front);
                return;
            }

            float pX = origin.x - lot.Width * .5f + (lot.Model == "Fire_Station" ? 11.5f : 14f);
            float left = pX - 8f, right = lot.GateX + lot.GateHalf;
            float crossZ = near + lot.Side * (lot.Model == "Fire_Station" ? 6.0f : 7.25f);
            float crossD = lot.Model == "Fire_Station" ? 5.0f : 5.5f;
            AddDrive("cross", (left + right) * .5f, crossZ, right - left, crossD, Town + .055f);
            AddDrive("gate", lot.GateX, near + lot.Side * 2.25f, 2f * lot.GateHalf, 4.5f, Town + .055f);

            float end = lot.Setback - (lot.Model == "Island_Hospital" ? 6.2f : 6.9f) - SidewalkWidth;
            float bayWidth = lot.Model == "Fire_Station" ? 23.5f : 10.8f;
            float laneStart = lot.Model == "Fire_Station" ? 8.5f : 10.0f;
            AddDrive("bay", lot.GateX, near + lot.Side * (end + laneStart) * .5f, bayWidth, end - laneStart, Town + .056f);
            if (lot.Model == "Fire_Station")
                foreach (float boundary in new[] { -4f, 4f })
                    paint.Rect(lot.GateX + boundary, near + lot.Side * (end + laneStart) * .5f,
                        .14f, end - laneStart, Town + .074f);
            if (lot.Model == "Island_Hospital")
            {
                float branch = lot.Setback - 10.5f - SidewalkWidth;
                float exit = lot.HospitalExitX;
                AddDrive("emergency-branch", (lot.GateX + exit) * .5f, near + lot.Side * branch, exit - lot.GateX, 6.6f, Town + .058f);
                AddDrive("emergency-exit", exit, near + lot.Side * (branch + 3.3f) * .5f, 6.6f, branch + 3.3f, Town + .059f);
                foreach (bool leaving in new[] { false, true })
                {
                    Vector3 along = leaving ? lot.Front : -lot.Front;
                    Vector3 p = new Vector3(leaving ? exit : lot.GateX, Town + .082f, near + lot.Side * 4f);
                    paint.Stamp(p, along, .20f, 2.0f);
                    Vector3 wing = Vector3.Cross(Vector3.up, along) * .62f;
                    Vector3 nose = p + along * 1.75f;
                    paint.Quad(nose, p + along * .65f + wing, p + along * .65f, p + along * .65f - wing);
                }
            }
            foreach (float side in new[] { -1f, 1f })
            {
                float rim = origin.x + side * (lot.Width * .5f - 2.7f);
                lawns.Rect(rim, midZ, 4.2f, lot.Depth - 1.4f, Town + .064f);
                bool island = lot.Model == "Island_Hospital" && side > 0f;
                float vergeX = island ? (lot.GateX + lot.HospitalExitX) * .5f : lot.GateX + side * (lot.GateHalf + 8f);
                lawns.Rect(vergeX, near + lot.Side * 2.0f, island ? 6f : 12f, 2.7f, Town + .064f);
                Place("Palm", site, new Vector3(vergeX, Town + .064f, near + lot.Side * 2.0f), lot.Front, scale: .86f);
            }
            for (int j = 0; j < 4; j++)
            {
                float x = origin.x + (j < 2 ? -1 : 1) * (lot.Width * .5f - 2.7f);
                float z = near + lot.Side * (j % 2 == 0 ? 4f : lot.Depth - 4f);
                Place("Palm", site, new Vector3(x, Town + .064f, z), lot.Front, scale: .9f);
            }
            if (lot.Model == "Island_Hospital")
                Place("Bench", site, new Vector3(origin.x - 6f, Town + .040f, near + lot.Side * 2.2f), lot.Front);
            else
                Place("Bench", site, new Vector3(origin.x + lot.Width * .5f - 9f, Town + .040f,
                    near + lot.Side * 4.2f), lot.Front);
        }

        private static Material LampMaterial(string id, string colour)
        {
            var material = Mat(id, colour, .39f);
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Hex(colour) * 1.4f);
            return material;
        }

        private static Vector3 Signal(Vector3 junction, Vector3 outward, float junctionHalf, float laneHalf,
            int index, Transform parent, Material[] lit, Material dark, bool nearSide = false)
        {
            Vector3 driverRight = Vector3.Cross(outward, Vector3.up);
            Vector3 basePoint = junction + outward * ((nearSide ? 1f : -1f) * (junctionHalf + 1.12f))
                + driverRight * (laneHalf + 1.12f) + Vector3.up * .15f;
            var pole = Place("Traffic_Signal", parent, basePoint, outward);
            var scale = pole.transform.localScale;
            pole.transform.localScale = new Vector3(-scale.x, scale.y, scale.z);
            var mesh = pole.GetComponentInChildren<MeshFilter>();
            var housing = mesh.GetComponent<Renderer>();
            Material[] materials = housing.sharedMaterials;
            int Slot(string name) => Array.FindIndex(materials, material => material.name == name);
            int[] lenses = { Slot("Kính đèn đỏ"), Slot("Kính đèn vàng"), Slot("Kính đèn xanh") };
            if (Array.Exists(lenses, s => s < 0)) throw new InvalidOperationException("Missing signal lens.");
            Bounds LensBounds(int slot)
            {
                Vector3[] vertices = mesh.sharedMesh.vertices;
                int[] indices = mesh.sharedMesh.GetIndices(slot);
                var bounds = new Bounds(mesh.transform.TransformPoint(vertices[indices[0]]), Vector3.zero);
                foreach (int v in indices) bounds.Encapsulate(mesh.transform.TransformPoint(vertices[v]));
                return bounds;
            }
            Vector3 front = LensBounds(lenses[0]).center - LensBounds(Slot("Hốc cửa")).center;
            front.y = 0f;
            if (Vector3.Dot(front.normalized, outward) < .98f)
                throw new InvalidOperationException("Signal lens faces away from its approach at " + basePoint);
            Vector3[] points = mesh.sharedMesh.vertices;
            int count = 0;
            Vector3 overhead = Vector3.zero;
            foreach (int v in mesh.sharedMesh.GetIndices(lenses[0]))
            {
                Vector3 p = mesh.transform.TransformPoint(points[v]);
                if (p.y < basePoint.y + 5f) continue;
                overhead += p;
                count++;
            }
            overhead /= Mathf.Max(1, count);
            float lateral = Vector3.Dot(overhead - junction, driverRight);
            if (count == 0 || lateral <= 0f || lateral >= laneHalf)
                throw new InvalidOperationException("Signal head misses its incoming lane at " + basePoint);
            Physics.SyncTransforms();
            foreach (float station in new[] { junctionHalf + 30f, junctionHalf + 5.41f })
            {
                Vector3 eye = junction + outward * station + driverRight * lateral + Vector3.up * 1.68f;
                Vector3 toHead = overhead - eye;
                float dist = toHead.magnitude;
                if (dist > 1e-4f && RaycastIgnoringHierarchy(eye, toHead / dist, dist, pole.transform, out RaycastHit obstruction))
                    throw new InvalidOperationException($"Signal obscured by {obstruction.collider.name} at {obstruction.point} (signal base {basePoint})");
            }
            pole.AddComponent<AuroraTrafficSignal>().Configure(housing, lenses, lit, dark,
                Mathf.Abs(outward.x) > .5f, (index - 1) * 4f);
            return basePoint;
        }

        private static bool RaycastIgnoringHierarchy(Vector3 origin, Vector3 direction, float maxDistance,
            Transform ignoredRoot, out RaycastHit nearestHit)
        {
            RaycastHit[] hits = Physics.RaycastAll(origin, direction, maxDistance, ~0, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            nearestHit = default;
            bool found = false;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i].collider;
                if (col == null) continue;
                if (ignoredRoot != null && col.transform.IsChildOf(ignoredRoot)) continue;
                if (hits[i].distance < bestDist)
                {
                    bestDist = hits[i].distance;
                    nearestHit = hits[i];
                    found = true;
                }
            }
            return found;
        }

        private static string ClassifyZone(Vector3 pos)
        {
            if (pos.x >= 3550f) return "harbourQuay";
            if (pos.z < StreetsZ[0]) return "southTerrace";
            if (pos.z >= StreetsZ[StreetsZ.Length - 1]) return "northTerrace";
            if (pos.x < StreetsX[0]) return pos.z < StreetsZ[2] ? "westTerraceS" : "westTerraceN";
            if (pos.x >= StreetsX[StreetsX.Length - 1]) return pos.z < StreetsZ[2] ? "eastTerraceS" : "eastTerraceN";
            int bx = 0, bz = 0;
            for (int i = 0; i < StreetsX.Length - 1; i++)
                if (pos.x >= StreetsX[i] && pos.x < StreetsX[i + 1]) { bx = i; break; }
            for (int j = 0; j < StreetsZ.Length - 1; j++)
                if (pos.z >= StreetsZ[j] && pos.z < StreetsZ[j + 1]) { bz = j; break; }
            return $"block_{bx}_{bz}";
        }

        private static void AuditTown(StringBuilder report, Transform buildings, Transform furniture, Transform parks)
        {
            int signals = furniture.GetComponentsInChildren<AuroraTrafficSignal>().Length;
            if (signals != 4 * (StreetsX.Length - 1)) throw new InvalidOperationException("Missing controlled approach.");
            Physics.SyncTransforms();
            foreach (var signal in furniture.GetComponentsInChildren<AuroraTrafficSignal>())
            {
                Vector3 foot = signal.transform.position;
                bool hasHit = RaycastIgnoringHierarchy(foot + Vector3.up * .25f, Vector3.down, .32f, signal.transform, out var hit);
                if (!hasHit || Mathf.Abs(hit.point.y - foot.y) > .025f)
                    throw new InvalidOperationException($"Unsupported traffic signal at {foot} (hit={(hasHit ? $"{hit.collider.name}@{hit.point:F3}" : "none")})");
            }
            foreach (var lot in CivicLots)
            {
                float front = lot.Setback - (lot.Model == "Island_Hospital" ? 15f :
                    lot.Model == "Bay_Library" || lot.Model == "Island_School" ? 11f : 7f);
                for (float s = 0f; s < front; s += .5f)
                foreach (float lateral in new[] { -1f, 0f, 1f })
                {
                    var p = new Vector3(lot.GateX + lateral, Town + 1f, lot.CurbZ + lot.Side * s);
                    if (!Physics.Raycast(p, Vector3.down, out var hit, 1.2f) || Mathf.Abs(hit.point.y - Town) > .075f)
                        throw new InvalidOperationException("Blocked or uneven site entrance at " + lot.Label + " " + p);
                }
                report.AppendLine(lot.Label + ": paved access and curb opening clear.");
                if (lot.Model == "Island_Hospital")
                {
                    Vector3 turn = lot.Origin + lot.Front * 10.5f;
                    Vector3 a = new Vector3(lot.GateX, Town + 1.5f, turn.z);
                    Vector3 b = new Vector3(lot.HospitalExitX, a.y, turn.z);
                    Vector3 c = new Vector3(b.x, b.y, lot.CurbZ);
                    foreach (Vector3 step in new[] { a, b, c })
                        if (!Physics.Raycast(step, Vector3.down, out var surface, 1.7f) || Mathf.Abs(surface.point.y - Town) > .075f)
                            throw new InvalidOperationException("Emergency exit lacks continuous pavement.");
                    if (Physics.SphereCast(a, 1.12f, (b - a).normalized, out _, Vector3.Distance(a, b)) ||
                        Physics.SphereCast(b, 1.12f, (c - b).normalized, out _, Vector3.Distance(b, c)))
                        throw new InvalidOperationException("Obstruction in ambulance return lane.");
                    report.AppendLine("Emergency canopy to separate avenue exit: 2.24 m clearance swept.");
                }
            }
            report.AppendLine($"{signals} signal heads checked for optical direction and overhead position. " +
                $"{signals * 2} driver sightlines clear.");

            // Ground-truth audit of commercial shop diversity, intra-zone repetition, spacing, residences & park amenities.
            var shopCounts = new Dictionary<string, int>();
            var residenceCounts = new Dictionary<string, int>();
            var shopPositions = new Dictionary<string, List<Vector2>>();
            var zoneShopCounts = new Dictionary<string, Dictionary<string, int>>();
            foreach (string s in AllCommercialShops) { shopCounts[s] = 0; shopPositions[s] = new List<Vector2>(); }
            foreach (string r in AllResidences) residenceCounts[r] = 0;

            int totalShops = 0, totalResidences = 0;
            for (int i = 0; i < buildings.childCount; i++)
            {
                Transform child = buildings.GetChild(i);
                Object src = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
                string key = src != null ? src.name : child.name;
                if (CommercialShopSet.Contains(key))
                {
                    totalShops++;
                    shopCounts[key]++;
                    Vector3 pos = child.position;
                    shopPositions[key].Add(new Vector2(pos.x, pos.z));
                    string zone = ClassifyZone(pos);
                    if (!zoneShopCounts.TryGetValue(zone, out var map))
                        zoneShopCounts[zone] = map = new Dictionary<string, int>();
                    map[key] = map.TryGetValue(key, out int c) ? c + 1 : 1;
                }
                else if (ResidenceSet.Contains(key))
                {
                    totalResidences++;
                    residenceCounts[key]++;
                }
            }

            int maxShopRepeatsInAnyZone = 0;
            string worstZone = "";
            foreach (var zoneEntry in zoneShopCounts)
            foreach (var shopEntry in zoneEntry.Value)
            {
                if (shopEntry.Value > maxShopRepeatsInAnyZone)
                {
                    maxShopRepeatsInAnyZone = shopEntry.Value;
                    worstZone = $"{zoneEntry.Key}/{shopEntry.Key}";
                }
            }
            if (maxShopRepeatsInAnyZone != 1)
                throw new InvalidOperationException($"Commercial shop repetition violation: maxShopRepeatsInAnyZone={maxShopRepeatsInAnyZone} at {worstZone}.");

            int uniqueShopsPlaced = 0;
            foreach (string s in AllCommercialShops)
            {
                if (shopCounts[s] <= 0)
                    throw new InvalidOperationException($"Commercial shop type never placed across city: {s}");
                uniqueShopsPlaced++;
            }
            int uniqueResidencesPlaced = 0;
            foreach (string r in AllResidences)
            {
                if (residenceCounts[r] <= 0)
                    throw new InvalidOperationException($"Residence type never placed across city: {r}");
                uniqueResidencesPlaced++;
            }

            float minSameShopDist = float.PositiveInfinity;
            string closestPair = "";
            foreach (var kv in shopPositions)
            {
                List<Vector2> list = kv.Value;
                for (int a = 0; a < list.Count; a++)
                for (int b = a + 1; b < list.Count; b++)
                {
                    float d = Vector2.Distance(list[a], list[b]);
                    if (d < minSameShopDist) { minSameShopDist = d; closestPair = kv.Key; }
                }
            }
            if (minSameShopDist < 110f)
                throw new InvalidOperationException($"Same-shop spacing violation for {closestPair}: {minSameShopDist:F1}m < 110m.");

            var parkCounts = new Dictionary<string, int>();
            foreach (string pk in AllParkAssets) parkCounts[pk] = 0;
            int totalParkItems = 0;
            foreach (Transform item in parks.GetComponentsInChildren<Transform>())
            {
                if (item == parks || !PrefabUtility.IsAnyPrefabInstanceRoot(item.gameObject)) continue;
                Object src = PrefabUtility.GetCorrespondingObjectFromSource(item.gameObject);
                string key = src != null ? src.name : item.name;
                if (!parkCounts.ContainsKey(key)) continue;
                parkCounts[key]++;
                totalParkItems++;
            }
            foreach (string pk in AllParkAssets)
                if (parkCounts[pk] <= 0)
                    throw new InvalidOperationException($"Park amenity never placed: {pk}");

            report.AppendLine($"Shop diversity: {uniqueShopsPlaced}/{AllCommercialShops.Length} commercial shop types ({totalShops} shops) + " +
                $"{uniqueResidencesPlaced}/{AllResidences.Length} residence types ({totalResidences} residences); " +
                $"maxShopRepeatsInAnyZone={maxShopRepeatsInAnyZone}; minSameShopSpacing={minSameShopDist:F1}m (>= 110m).");
            report.AppendLine($"Public parks: {AllParkAssets.Length}/{AllParkAssets.Length} amenity types placed ({totalParkItems} park structures & shade trees across 3 signature parks + 20 block courtyards).");
        }

        private sealed class DistrictPlacementGuard
        {
            private readonly List<Route> routes;
            private readonly List<Rect2D> reservedRects = new List<Rect2D>();
            private readonly List<PropAuditItem> placed = new List<PropAuditItem>(512);
            private readonly Dictionary<Vector2Int, List<int>> grid = new Dictionary<Vector2Int, List<int>>(512);
            private const float CellSize = 24f;

            internal DistrictPlacementGuard(List<Route> routes)
            {
                this.routes = routes;
            }

            internal void ReserveRect(Rect2D rect) => reservedRects.Add(rect);

            private static (float halfU, float halfV) ExtraExtents(string key)
            {
                switch (key)
                {
                    case "Street_Lamp": return (.85f, .85f);
                    case "West_Flagpole": return (.75f, .75f);
                    case "West_Banner_Totem": return (1.05f, 1.05f);
                    case "Bench": return (1.35f, .75f);
                    case "Street_Bin": return (.65f, .65f);
                    case "Race_Barrier": return (1.20f, .60f);
                    case "Bollard": return (.45f, .45f);
                    case "West_Stadium": return (105.5f, 82.0f);
                    case "West_Sports_Arena": return (54.5f, 38.5f);
                    case "West_Aquatic_Centre": return (52.5f, 38.0f);
                    default: return (2.0f, 2.0f);
                }
            }

            internal static PropAuditItem BuildItem(string key, Vector3 pos, Vector3 facing, float scale = 1f)
            {
                if (IsCapsulePropKey(key))
                {
                    float rad = Mathf.Max((key == "Palm" ? .24f : key == "Pine" ? .30f : key == "Park_Shade_Tree" ? .42f : .30f) * scale, 1.50f);
                    var c = new Vector2(pos.x, pos.z);
                    return new PropAuditItem
                    {
                        Key = key,
                        Pos = pos,
                        Center = c,
                        AxisU = Vector2.right,
                        AxisV = Vector2.up,
                        HalfU = rad,
                        HalfV = rad,
                        MinX = c.x - rad,
                        MaxX = c.x + rad,
                        MinZ = c.y - rad,
                        MaxZ = c.y + rad,
                        IsCapsule = true,
                    };
                }

                Vector2 f = new Vector2(facing.x, facing.z);
                if (f.sqrMagnitude < 1e-4f) f = Vector2.up; else f.Normalize();
                Vector2 u = new Vector2(f.y, -f.x);
                float offsetF = 0f, halfU, halfV;
                if (Specs.TryGetValue(key, out BuildingSpec spec))
                {
                    offsetF = (spec.FrontPlinth - spec.BackDepth) * .5f * scale;
                    halfU = spec.Width * .5f * scale;
                    halfV = (spec.FrontPlinth + spec.BackDepth) * .5f * scale;
                }
                else
                {
                    var ext = ExtraExtents(key);
                    halfU = ext.halfU * scale;
                    halfV = ext.halfV * scale;
                }
                Vector2 center = new Vector2(pos.x, pos.z) + f * offsetF;
                float extX = Mathf.Abs(u.x) * halfU + Mathf.Abs(f.x) * halfV;
                float extZ = Mathf.Abs(u.y) * halfU + Mathf.Abs(f.y) * halfV;
                return new PropAuditItem
                {
                    Key = key,
                    Pos = pos,
                    Center = center,
                    AxisU = u,
                    AxisV = f,
                    HalfU = halfU,
                    HalfV = halfV,
                    MinX = center.x - extX,
                    MaxX = center.x + extX,
                    MinZ = center.y - extZ,
                    MaxZ = center.y + extZ,
                    IsCapsule = false,
                };
            }

            internal bool CanPlaceItem(in PropAuditItem cand, float obbGap, Func<Route, float> minRouteDist, float rectMargin = .4f)
            {
                for (int i = 0; i < reservedRects.Count; i++)
                    if (ObbOverlapsRect(cand, reservedRects[i], -rectMargin)) return false;

                if (routes != null && minRouteDist != null)
                {
                    float diag = Mathf.Sqrt(cand.HalfU * cand.HalfU + cand.HalfV * cand.HalfV);
                    for (int r = 0; r < routes.Count; r++)
                    {
                        Route route = routes[r];
                        float minD = minRouteDist(route);
                        if (minD <= 0f) continue;
                        float pad = minD + diag;
                        var b = GetRouteBounds(route);
                        if (cand.Center.x < b.x0 - pad || cand.Center.x > b.x1 + pad ||
                            cand.Center.y < b.z0 - pad || cand.Center.y > b.z1 + pad)
                            continue;
                        Vector3[] pts = route.Positions;
                        for (int s = 1; s < pts.Length; s++)
                        {
                            float edgeDist = DistanceSegmentToObb2D(
                                new Vector2(pts[s - 1].x, pts[s - 1].z),
                                new Vector2(pts[s].x, pts[s].z), cand);
                            if (edgeDist < minD) return false;
                        }
                    }
                }

                int x0 = Mathf.FloorToInt((cand.MinX - obbGap) / CellSize);
                int x1 = Mathf.FloorToInt((cand.MaxX + obbGap) / CellSize);
                int z0 = Mathf.FloorToInt((cand.MinZ - obbGap) / CellSize);
                int z1 = Mathf.FloorToInt((cand.MaxZ + obbGap) / CellSize);
                for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!grid.TryGetValue(new Vector2Int(cx, cz), out List<int> bucket)) continue;
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        PropAuditItem other = placed[bucket[k]];
                        if (cand.MaxX + obbGap <= other.MinX || other.MaxX + obbGap <= cand.MinX ||
                            cand.MaxZ + obbGap <= other.MinZ || other.MaxZ + obbGap <= cand.MinZ)
                            continue;
                        if (ObbOverlaps(cand, other, -obbGap)) return false;
                    }
                }
                return true;
            }

            internal void RegisterItem(in PropAuditItem item)
            {
                int idx = placed.Count;
                placed.Add(item);
                int x0 = Mathf.FloorToInt(item.MinX / CellSize), x1 = Mathf.FloorToInt(item.MaxX / CellSize);
                int z0 = Mathf.FloorToInt(item.MinZ / CellSize), z1 = Mathf.FloorToInt(item.MaxZ / CellSize);
                for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                {
                    var key = new Vector2Int(cx, cz);
                    if (!grid.TryGetValue(key, out List<int> list))
                        grid[key] = list = new List<int>(8);
                    list.Add(idx);
                }
            }

            internal void RegisterExisting(string key, Vector3 pos, Vector3 facing, float scale = 1f)
            {
                RegisterItem(BuildItem(key, pos, facing, scale));
            }

            internal bool CanPlaceTree(Vector2 p, float radius, Func<Route, float> minRouteDist)
            {
                var cand = new PropAuditItem
                {
                    Key = "Park_Shade_Tree",
                    Pos = new Vector3(p.x, 0f, p.y),
                    Center = p,
                    AxisU = Vector2.right,
                    AxisV = Vector2.up,
                    HalfU = radius,
                    HalfV = radius,
                    MinX = p.x - radius,
                    MaxX = p.x + radius,
                    MinZ = p.y - radius,
                    MaxZ = p.y + radius,
                    IsCapsule = true,
                };
                return CanPlaceItem(cand, .4f, minRouteDist, .6f);
            }

            internal GameObject TryPlace(string key, Transform parent, Vector3 pos, Vector3 facing,
                float obbGap, Func<Route, float> minRouteDist, float scale = 1f, float rectMargin = .4f,
                string customName = null)
            {
                PropAuditItem cand = BuildItem(key, pos, facing, scale);
                if (!CanPlaceItem(cand, obbGap, minRouteDist, rectMargin)) return null;
                GameObject go = Place(key, parent, pos, facing, scale);
                if (!string.IsNullOrEmpty(customName)) go.name = customName;
                RegisterItem(cand);
                return go;
            }
        }

        private static void PlaceCircuit(Transform parent, Terrain terrain, List<Route> routes, StringBuilder report)
        {
            float y = Paddock;
            float padY = y + .040f;
            float skirtY = y - .55f;
            float concourseSkirtY = y - .85f;
            var apron = new Geometry();
            var lines = new Geometry();

            Route track = routes.Find(r => r.Kind == Surface.Track)
                ?? throw new InvalidOperationException("Missing circuit track route.");
            Route access = routes.Find(r => r.Name == "02 · Đường vào trường đua");
            Route resortWest = routes.Find(r => r.Name == "Đường Tây Khu đô thị Trường đua");
            Route resortNorth = routes.Find(r => r.Name == "Đại lộ Khu đô thị Trường đua");
            Route resortEast = routes.Find(r => r.Name == "Đường Đông Khu đô thị Trường đua");

            // Continuous North Paddock Service Plaza (butt-joined flush to Pit Lane north edge z = -4344.0 and U-wall x in [510,940], z = -4304.0).
            PlinthBox(apron, 510f, 940f, -4344.0f, -4304.0f, padY, skirtY);
            // Flush sub-apron closing curved Pit Entry/Exit wedges between CircuitRunoff (-4348.5) and North Paddock (-4344.0) strictly below Pit Lane (+0.014f).
            PlinthBox(apron, 510f, 940f, -4348.6f, -4343.95f, y - .014f, skirtY, true, true, false, false);

            // Start/Finish Gantry centered over exact Start/Finish at (684, Paddock, -4370) facing -X (MeshCollider preserves open 26.1m x 6.28m tunnel!).
            Place("Race_Start_Gantry", parent, new Vector3(684f, y, -4370f), Vector3.left);

            // Race Control Tower on North Pit Apron flanked by 4 Pit Garage buildings.
            Vector3 towerPos = new Vector3(684f, padY, -4324f);
            Place("Race_Control_Tower", parent, towerPos, Vector3.back);
            float[] garageXs = { 632f, 652f, 716f, 736f };
            foreach (float px in garageXs)
                Place("Pit_Garage", parent, new Vector3(px, padY, -4324f), Vector3.back);

            // Track Marshal NPC_Khoa in front of Race Control / Pit 3.
            Vector3 khoaPos = new Vector3(698f, padY, -4335f);
            Place("NPC_Khoa", parent, khoaPos, Vector3.back);

            // Pit-box markings in front of all 4 pit garages + working-lane line along pit apron edge.
            lines.Rect(725f, -4343.4f, 320f, .18f, padY + .022f);
            foreach (float px in garageXs)
            {
                for (int stall = -1; stall <= 2; stall++)
                    lines.Rect(px - 7.8f + (stall + 1) * 5.2f, -4336.8f, .14f, 6.2f, padY + .022f);
                lines.Rect(px, -4339.9f, 15.6f, .14f, padY + .022f);
            }

            // North paddock floodlights and pit-end barriers.
            var guard = new DistrictPlacementGuard(routes);
            guard.ReserveRect(new Rect2D(435f, 510f, -4385f, -4290f));
            guard.ReserveRect(new Rect2D(506f, 944f, -4352f, -4300f));
            guard.ReserveRect(new Rect2D(672f, 696f, -4385f, -4355f));
            // Strictly reserve CircuitResortParking (x in [-182..-88], z in [-4024..-3958]) + driveway throat
            guard.ReserveRect(new Rect2D(-185f, -85f, -4026f, -3956f));
            guard.ReserveRect(new Rect2D(-145f, -125f, -3966f, -3936f));

            guard.RegisterExisting("Race_Control_Tower", towerPos, Vector3.back);
            foreach (float px in garageXs)
                guard.RegisterExisting("Pit_Garage", new Vector3(px, padY, -4324f), Vector3.back);
            guard.RegisterExisting("NPC_Khoa", khoaPos, Vector3.back);

            for (int i = 0; i < 12; i++)
            {
                Vector3 lp = new Vector3(540f + i * 32f, padY, -4312f);
                Place("Street_Lamp", parent, lp, Vector3.back);
                guard.RegisterExisting("Street_Lamp", lp, Vector3.back);
            }
            for (int i = 0; i < 5; i++)
            {
                Vector3 b0 = new Vector3(568f + i * 2.3f, padY, -4336f);
                Vector3 b1 = new Vector3(868f + i * 2.3f, padY, -4336f);
                Place("Race_Barrier", parent, b0, Vector3.back);
                Place("Race_Barrier", parent, b1, Vector3.back);
                guard.RegisterExisting("Race_Barrier", b0, Vector3.back);
                guard.RegisterExisting("Race_Barrier", b1, Vector3.back);
            }

            float CircuitRouteClearance(Route r)
            {
                if (r.Kind == Surface.Track) return 16.0f;
                if (IsBoulevard(r.Kind)) return r.Half + SidewalkWidth + 3.0f; // 22.55f
                if (r.Kind == Surface.Pit) return r.Half + 2.5f;
                return r.Half + 5.0f;
            }

            // 1. Continuous, seamless paved Spectator Concourse Terraces in apron (PitApron.asset)
            int steps = Mathf.CeilToInt(track.Distance / 9.5f);
            float stepDs = track.Distance / steps;
            const float concourseInner = 14.66f;
            const float concourseOuter = 35.50f;

            bool IsInNorthComplex(Vector3 p) => p.x >= 435f && p.x <= 965f && p.z > -4410f;
            bool IsSouthStraight(Vector3 p) => p.x >= 155f && p.x <= 1225f && p.z > -4430f && p.z < -4340f;
            bool IsInfieldSector(Vector3 p) => IsSouthStraight(p) || (p.z < -4445f && (
                (p.x >= 880f && p.x <= 1660f) ||
                (p.x >= -260f && p.x <= 880f && p.z <= -4580f)));

            bool IsPointClearOfOpposingTrackAndAccess(Vector2 pt, float sMid, float minTrackClear)
            {
                for (int i = 1; i < track.Positions.Length; i++)
                {
                    float segS = (track.Stations[i - 1] + track.Stations[i]) * .5f;
                    float ds = Mathf.Abs(segS - sMid);
                    ds = Mathf.Min(ds, track.Distance - ds);
                    if (ds < 58f) continue;
                    if (DistancePointToSegment2D(pt,
                        new Vector2(track.Positions[i - 1].x, track.Positions[i - 1].z),
                        new Vector2(track.Positions[i].x, track.Positions[i].z)) < minTrackClear)
                        return false;
                }
                if (access != null)
                {
                    for (int i = 1; i < access.Positions.Length; i++)
                    {
                        if (DistancePointToSegment2D(pt,
                            new Vector2(access.Positions[i - 1].x, access.Positions[i - 1].z),
                            new Vector2(access.Positions[i].x, access.Positions[i].z)) < access.Half + SidewalkWidth + 1.0f)
                            return false;
                    }
                }
                return true;
            }

            var outerActive = new bool[steps];
            var infieldActive = new bool[steps];
            for (int sideSign = -1; sideSign <= 1; sideSign += 2)
            {
                bool[] flags = sideSign < 0 ? outerActive : infieldActive;
                for (int i = 0; i < steps; i++)
                {
                    float s0 = i * stepDs;
                    float s1 = (i + 1) * stepDs;
                    float sMid = (s0 + s1) * .5f;
                    Vector3 p0 = track.AtWrapped(s0, out Vector3 r0);
                    Vector3 p1 = track.AtWrapped(s1, out Vector3 r1);
                    Vector3 pMid = track.AtWrapped(sMid, out Vector3 rMid);

                    if (sideSign < 0 && IsInNorthComplex(pMid)) continue;
                    if (sideSign > 0 && !IsInfieldSector(pMid)) continue;

                    Vector3 in0 = p0 + r0 * (sideSign * concourseInner);
                    Vector3 in1 = p1 + r1 * (sideSign * concourseInner);
                    Vector3 out0 = p0 + r0 * (sideSign * concourseOuter);
                    Vector3 out1 = p1 + r1 * (sideSign * concourseOuter);
                    Vector3 fwdDir = (in1 - in0);
                    Vector3 outStep = (out1 - out0);
                    if (fwdDir.sqrMagnitude < 1e-4f || Vector3.Dot(outStep.normalized, fwdDir.normalized) < .30f) continue;

                    Vector3 outMid = pMid + rMid * (sideSign * concourseOuter);
                    if (!IsPointClearOfOpposingTrackAndAccess(new Vector2(outMid.x, outMid.z), sMid, 16.5f)) continue;
                    flags[i] = true;
                }

                for (int i = 0; i < steps; i++)
                {
                    if (!flags[i]) continue;
                    float s0 = i * stepDs;
                    float s1 = (i + 1) * stepDs;
                    Vector3 p0 = track.AtWrapped(s0, out Vector3 r0);
                    Vector3 p1 = track.AtWrapped(s1, out Vector3 r1);

                    Vector3 in0 = p0 + r0 * (sideSign * concourseInner); in0.y = padY;
                    Vector3 in1 = p1 + r1 * (sideSign * concourseInner); in1.y = padY;
                    Vector3 out0 = p0 + r0 * (sideSign * concourseOuter); out0.y = padY;
                    Vector3 out1 = p1 + r1 * (sideSign * concourseOuter); out1.y = padY;

                    Vector3 in0B = new Vector3(in0.x, concourseSkirtY, in0.z);
                    Vector3 in1B = new Vector3(in1.x, concourseSkirtY, in1.z);
                    Vector3 out0B = new Vector3(out0.x, concourseSkirtY, out0.z);
                    Vector3 out1B = new Vector3(out1.x, concourseSkirtY, out1.z);

                    if (sideSign < 0)
                    {
                        apron.Quad(out0, out1, in1, in0);
                        apron.WallQuad(out0B, out1B, out1, out0, 0f, stepDs / 4f);
                        apron.WallQuad(in1B, in0B, in0, in1, stepDs / 4f, 0f);
                    }
                    else
                    {
                        apron.Quad(in0, in1, out1, out0);
                        apron.WallQuad(out1B, out0B, out0, out1, stepDs / 4f, 0f);
                        apron.WallQuad(in0B, in1B, in1, in0, 0f, stepDs / 4f);
                    }

                    int prevIdx = (i - 1 + steps) % steps;
                    int nextIdx = (i + 1) % steps;
                    if (!flags[prevIdx])
                    {
                        if (sideSign < 0) apron.WallQuad(in0B, out0B, out0, in0, 0f, 5f);
                        else apron.WallQuad(out0B, in0B, in0, out0, 0f, 5f);
                    }
                    if (!flags[nextIdx])
                    {
                        if (sideSign < 0) apron.WallQuad(out1B, in1B, in1, out1, 0f, 5f);
                        else apron.WallQuad(in1B, out1B, out1, in1, 0f, 5f);
                    }
                }
            }

            // 2. Wrap-Around Race_Grandstand Bowl & Concourse Furniture
            Transform grandstandGroup = Group("Khán đài trường đua", parent);
            Transform concourseFurniture = Group("Đèn, cờ và tiện ích khán đài", parent);
            var placedGrandstands = new List<(Vector3 center, Vector3 fwd, Vector3 outDir, int side)>();
            int grandstandsPlaced = 0;

            void TryAddGrandstand(Vector3 pos, Vector3 facing, Vector3 fwd, int sideSign)
            {
                pos.y = padY;
                if (guard.TryPlace("Race_Grandstand", grandstandGroup, pos, facing, 1.75f, CircuitRouteClearance) != null)
                {
                    placedGrandstands.Add((pos, fwd, -facing, sideSign));
                    grandstandsPlaced++;
                }
            }

            // 2a. South Main Straight (side = +1, x = 185..1160)
            for (float gx = 212f; gx <= 1135f; gx += 57.5f)
                TryAddGrandstand(new Vector3(gx, padY, -4370f - 24.0f), Vector3.forward, Vector3.right, 1);

            // 2b. North Main Straight West Wing (side = -1, x = 165..410) & East Wing (side = -1, x = 980..1240)
            foreach (float gx in new[] { 195f, 253f, 311f, 369f })
                TryAddGrandstand(new Vector3(gx, padY, -4370f + 24.0f), Vector3.back, Vector3.right, -1);
            foreach (float gx in new[] { 1012f, 1070f, 1128f, 1186f })
                TryAddGrandstand(new Vector3(gx, padY, -4370f + 24.0f), Vector3.back, Vector3.right, -1);

            // 2c. Continuous Outer Wrap-Around Sectors (side = -1: East Turns 1-3, SE Sweeps, Southern Curves, West Back-Straight, Final Turn)
            for (float s = 0f; s < track.Distance; s += 2.5f)
            {
                Vector3 pt = track.AtWrapped(s, out Vector3 right);
                if (pt.x >= 140f && pt.x <= 1255f && pt.z > -4415f) continue;
                if (IsInNorthComplex(pt)) continue;
                int segIdx = Mathf.Clamp(Mathf.FloorToInt(s / stepDs), 0, steps - 1);
                if (!outerActive[segIdx]) continue;
                Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;
                Vector3 pos = pt - right * 24.0f;
                int before = grandstandsPlaced;
                TryAddGrandstand(pos, right, fwd, -1);
                if (grandstandsPlaced > before) s += 36f;
            }

            // 2d. Infield Hairpin/Esses Viewing Sectors (side = +1)
            for (float s = 0f; s < track.Distance; s += 2.5f)
            {
                Vector3 pt = track.AtWrapped(s, out Vector3 right);
                if (pt.z > -4450f) continue;
                int segIdx = Mathf.Clamp(Mathf.FloorToInt(s / stepDs), 0, steps - 1);
                if (!infieldActive[segIdx]) continue;
                Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;
                Vector3 pos = pt + right * 24.0f;
                int before = grandstandsPlaced;
                TryAddGrandstand(pos, -right, fwd, 1);
                if (grandstandsPlaced > before) s += 36f;
            }

            // 2e. Concourse Stadium Floodlights (offset 33.4f), Flagpoles, Banner Totems, Benches, Bins & Perimeter Trees (offset 40.5f)
            var treeRand = new System.Random(5050);
            for (int i = 0; i < placedGrandstands.Count; i++)
            {
                var gs = placedGrandstands[i];
                // Stadium floodlights at offset = 33.4f (9.4m behind grandstand center at 24.0f)
                foreach (float along in new[] { -15f, 15f })
                {
                    Vector3 lp = gs.center + gs.outDir * 9.4f + gs.fwd * along;
                    lp.y = padY;
                    guard.TryPlace("Street_Lamp", concourseFurniture, lp, -gs.outDir, .9f, CircuitRouteClearance);
                }

                // Architectural bay West_Flagpole / West_Banner_Totem pairs & Bench + Street_Bin
                Vector3 polePos = gs.center + gs.outDir * 8.4f - gs.fwd * 23.5f; polePos.y = padY;
                Vector3 totemPos = gs.center + gs.outDir * 8.4f + gs.fwd * 23.5f; totemPos.y = padY;
                guard.TryPlace("West_Flagpole", concourseFurniture, polePos, -gs.outDir, .8f, CircuitRouteClearance);
                guard.TryPlace("West_Banner_Totem", concourseFurniture, totemPos, -gs.outDir, .8f, CircuitRouteClearance);

                Vector3 benchPos = gs.center + gs.outDir * 8.4f; benchPos.y = padY;
                Vector3 binPos = gs.center + gs.outDir * 8.4f + gs.fwd * 3.2f; binPos.y = padY;
                guard.TryPlace("Bench", concourseFurniture, benchPos, gs.outDir, .8f, CircuitRouteClearance);
                guard.TryPlace("Street_Bin", concourseFurniture, binPos, gs.outDir, .7f, CircuitRouteClearance);

                // Perimeter Palm / Pine trees at offset = 40.5f (16.5m behind grandstand center at 24.0f)
                foreach (float along in new[] { -18f, 0f, 18f })
                {
                    Vector3 tp = gs.center + gs.outDir * 16.5f + gs.fwd * along;
                    Vector2 tp2 = new Vector2(tp.x, tp.z);
                    if (!guard.CanPlaceTree(tp2, 2.0f, CircuitRouteClearance)) continue;
                    tp.y = SampleTerrainY(terrain, tp.x, tp.z) - .18f;
                    string treeKey = (i + (int)Mathf.Abs(along)) % 3 == 0 ? "Palm" : "Pine";
                    float sc = .85f + (float)treeRand.NextDouble() * .30f;
                    Vector3 tfwd = Quaternion.Euler(0f, (float)treeRand.NextDouble() * 360f, 0f) * Vector3.forward;
                    Place(treeKey, concourseFurniture, tp, tfwd, sc);
                    guard.RegisterExisting(treeKey, tp, tfwd, sc);
                }
            }

            // 3. Motorsport Resort & Residential District
            Transform resort = Group("Khu đô thị và nghỉ dưỡng Trường đua", parent);
            Transform resortParks = Group("Công viên Khu đô thị Trường đua", resort);
            Transform resortLamps = Group("Đèn và cây Khu đô thị Trường đua", resort);
            float resortRoadY = ResortReferenceY(resortNorth, access, y);
            float resortPlinthY = resortRoadY + PlinthLift;
            float resortSkirtY = resortRoadY - 1.15f;

            float ResortRouteClearance(Route r)
            {
                if (r.Kind == Surface.Track) return 16.0f;
                if (IsBoulevard(r.Kind)) return r.Half + SidewalkWidth + 3.0f; // 22.55f
                if (r.Kind == Surface.Pit) return r.Half + 2.5f;
                return r.Half + 5.0f;
            }

            int resortLandmarks = 0, resortShops = 0, resortResidences = 0;
            bool TryPlaceResort(string key, Transform target, float x, float z, Vector3 facing, float yPos, string label = null)
            {
                if (guard.TryPlace(key, target, new Vector3(x, yPos, z), facing, 1.6f, ResortRouteClearance, customName: label) == null)
                    return false;
                if (ResidenceSet.Contains(key) || key == "Townhouse_Teal" || key == "Townhouse_Peach")
                    resortResidences++;
                else if (CommercialShopSet.Contains(key))
                    resortShops++;
                else if (Specs.ContainsKey(key) && !key.StartsWith("Park_", StringComparison.Ordinal))
                    resortLandmarks++;
                return true;
            }

            // 3a. Circuit Resort Loop Interior (x in [-476..206], z in [-4086..-3966]; CircuitResortParking strictly clear!)
            PlinthBox(apron, -476f, -192f, -4086f, -3966f, resortPlinthY, resortSkirtY);
            PlinthBox(apron, -180f, -90f, -4086f, -4030f, resortPlinthY, resortSkirtY);
            PlinthBox(apron, -78f, 206f, -4086f, -3966f, resortPlinthY, resortSkirtY);

            // West Commercial Hub facing Đại lộ Khu đô thị Trường đua (z = -3940, North frontage)
            TryPlaceResort("Aurora_Shopping_Mall", resort, -230f, -3966f - Specs["Aurora_Shopping_Mall"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Bay_Convention_Center", resort, -290f, -3966f - Specs["Bay_Convention_Center"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Office_Headquarters", resort, -345f, -3966f - Specs["Office_Headquarters"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Coastal_Apartment_Tower", resort, -388f, -3966f - Specs["Coastal_Apartment_Tower"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Waterfront_Hotel", resort, -425f, -3966f - Specs["Waterfront_Hotel"].FrontPlinth, Vector3.forward, resortPlinthY);

            // Specialty Shops & Courtyard Buildings inside West Loop Block
            TryPlaceResort("Shop_EV_Showroom", resort, -456f, -4010f, Vector3.left, resortPlinthY);
            TryPlaceResort("Shop_Sport_Moto", resort, -456f, -4038f, Vector3.left, resortPlinthY);
            TryPlaceResort("Shop_Seafood_Bistro", resort, -418f, -4076f, Vector3.back, resortPlinthY);
            TryPlaceResort("Bay_Cafe", resort, -388f, -4076f, Vector3.back, resortPlinthY);
            TryPlaceResort("Shop_Electronics", resort, -356f, -4076f, Vector3.back, resortPlinthY);
            TryPlaceResort("Shop_Convenience", resort, -326f, -4076f, Vector3.back, resortPlinthY);
            TryPlaceResort("Residence_Corner_Midrise", resort, -286f, -4072f, Vector3.back, resortPlinthY);
            TryPlaceResort("Residence_Modern_Loft", resort, -248f, -4074f, Vector3.back, resortPlinthY);
            TryPlaceResort("Residence_Limestone_Villa", resort, -214f, -4074f, Vector3.back, resortPlinthY);
            TryPlaceResort("Park_Fountain", resortParks, -328f, -4032f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Pergola", resortParks, -356f, -4032f, Vector3.forward, resortPlinthY);

            // Central Resort Pocket Park south of CircuitResortParking ([-180..-90] x [-4086..-4030])
            TryPlaceResort("Park_Fountain", resortParks, -135f, -4052f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Pergola", resortParks, -158f, -4052f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Pergola", resortParks, -112f, -4052f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Playground", resortParks, -135f, -4074f, Vector3.forward, resortPlinthY);
            guard.TryPlace("Park_Flowerbed", resortParks, new Vector3(-114f, resortPlinthY, -4074f), Vector3.forward, 1.0f, ResortRouteClearance);
            guard.TryPlace("Park_Flowerbed", resortParks, new Vector3(-156f, resortPlinthY, -4074f), Vector3.forward, 1.0f, ResortRouteClearance);

            // East Loop Hospitality & Residential Block (x in [-78..206])
            TryPlaceResort("Waterfront_Hotel", resort, -54f, -3966f - Specs["Waterfront_Hotel"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Coastal_Apartment_Tower", resort, -14f, -3966f - Specs["Coastal_Apartment_Tower"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Shop_Gelato_Tea", resort, 20f, -3966f - Specs["Shop_Gelato_Tea"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Shop_Bakery", resort, 46f, -3966f - Specs["Shop_Bakery"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Residence_Corner_Midrise", resort, 82f, -3966f - Specs["Residence_Corner_Midrise"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Waterfront_Hotel", resort, 126f, -3966f - Specs["Waterfront_Hotel"].FrontPlinth, Vector3.forward, resortPlinthY);
            TryPlaceResort("Coastal_Apartment_Tower", resort, 174f, -3966f - Specs["Coastal_Apartment_Tower"].FrontPlinth, Vector3.forward, resortPlinthY);

            string[] resortResPool =
            {
                "Residence_Corner_Midrise", "Residence_Modern_Loft", "Residence_Limestone_Villa",
                "Residence_Terracotta_Row", "Townhouse_Teal", "Townhouse_Peach"
            };
            for (int idx = 0; idx < 10; idx++)
            {
                float rx = -58f + idx * 27f;
                string rKey = resortResPool[idx % resortResPool.Length];
                TryPlaceResort(rKey, resort, rx, -4076f, Vector3.back, resortPlinthY, $"Biệt thự Đông Trường đua {idx + 1:D2}");
            }
            TryPlaceResort("Park_Fountain", resortParks, 56f, -4026f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Playground", resortParks, 96f, -4026f, Vector3.forward, resortPlinthY);

            // 3b. North of Đại lộ Khu đô thị Trường đua (z in [-3914..-3862], x in [-480..210])
            PlinthBox(apron, -480f, 210f, -3914f, -3862f, resortPlinthY, resortSkirtY);
            TryPlaceResort("Office_Headquarters", resort, -410f, -3898f, Vector3.back, resortPlinthY);
            TryPlaceResort("Coastal_Apartment_Tower", resort, -358f, -3898f, Vector3.back, resortPlinthY);
            TryPlaceResort("Waterfront_Hotel", resort, -314f, -3902f, Vector3.back, resortPlinthY);
            TryPlaceResort("Shop_Electronics", resort, -274f, -3902f, Vector3.back, resortPlinthY);
            TryPlaceResort("Shop_Convenience", resort, -238f, -3902f, Vector3.back, resortPlinthY);
            TryPlaceResort("Shop_Bakery", resort, -206f, -3902f, Vector3.back, resortPlinthY);
            for (int idx = 0; idx < 12; idx++)
            {
                float rx = -168f + idx * 31f;
                string rKey = resortResPool[(idx + 1) % resortResPool.Length];
                TryPlaceResort(rKey, resort, rx, -3898f, Vector3.back, resortPlinthY, $"Nhà phố Bắc Trường đua {idx + 1:D2}");
            }

            // 3c. East Flank of Đường Đông Khu đô thị Trường đua (x in [262..348], z in [-4090..-3945])
            PlinthBox(apron, 262f, 348f, -4090f, -3945f, resortPlinthY, resortSkirtY);
            TryPlaceResort("Waterfront_Hotel", resort, 276f, -3968f, Vector3.left, resortPlinthY);
            TryPlaceResort("Coastal_Apartment_Tower", resort, 278f, -4004f, Vector3.left, resortPlinthY);
            TryPlaceResort("Residence_Corner_Midrise", resort, 278f, -4042f, Vector3.left, resortPlinthY);
            TryPlaceResort("Residence_Modern_Loft", resort, 278f, -4074f, Vector3.left, resortPlinthY);

            // 3d. North of Paddock (x in [295..1020], z in [-4285..-4135])
            // West-of-access pocket (x in [295..398], z in [-4275..-4220], strictly SW of 02 · Đường vào trường đua)
            PlinthBox(apron, 295f, 398f, -4275f, -4220f, resortPlinthY, resortSkirtY);
            TryPlaceResort("Shop_Sport_Moto", resort, 322f, -4256f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Bay_Cafe", resort, 354f, -4256f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Residence_Limestone_Villa", resort, 380f, -4258f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Pergola", resortParks, 336f, -4230f, Vector3.forward, resortPlinthY);

            // Main North-of-Paddock Quarter (x in [525..1015], z in [-4275..-4140])
            PlinthBox(apron, 525f, 1015f, -4275f, -4140f, resortPlinthY, resortSkirtY);
            TryPlaceResort("Office_Headquarters", resort, 558f, -4165f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Waterfront_Hotel", resort, 608f, -4162f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Coastal_Apartment_Tower", resort, 654f, -4164f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Shop_EV_Showroom", resort, 698f, -4162f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Shop_Sport_Moto", resort, 736f, -4162f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Shop_Seafood_Bistro", resort, 772f, -4162f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Bay_Cafe", resort, 804f, -4162f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Shop_Gelato_Tea", resort, 834f, -4162f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Shop_Bakery", resort, 864f, -4162f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Shop_Convenience", resort, 896f, -4162f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Residence_Corner_Midrise", resort, 944f, -4164f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Residence_Modern_Loft", resort, 988f, -4164f, Vector3.forward, resortPlinthY);

            // Central Paddock Resort Park (z = -4212)
            TryPlaceResort("Park_Fountain", resortParks, 760f, -4212f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Playground", resortParks, 720f, -4212f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Pergola", resortParks, 800f, -4212f, Vector3.forward, resortPlinthY);
            TryPlaceResort("Park_Fountain", resortParks, 600f, -4212f, Vector3.forward, resortPlinthY);

            // South row of North-of-Paddock Quarter (z = -4256)
            for (int idx = 0; idx < 15; idx++)
            {
                float rx = 550f + idx * 31f;
                string rKey = resortResPool[(idx + 2) % resortResPool.Length];
                TryPlaceResort(rKey, resort, rx, -4256f, Vector3.forward, resortPlinthY, $"Biệt thự Paddock {idx + 1:D2}");
            }

            // 3e. South of 02 · Đường vào trường đua (x in [-460..180], z in [-4255..-4175])
            PlinthBox(apron, -460f, 180f, -4255f, -4175f, resortPlinthY, resortSkirtY);
            for (int idx = 0; idx < 18; idx++)
            {
                float rx = -440f + idx * 34f;
                string rKey = resortResPool[idx % resortResPool.Length];
                TryPlaceResort(rKey, resort, rx, -4190f, Vector3.forward, resortPlinthY, $"Nhà đại lộ Trường đua B{idx + 1:D2}");
                if (idx % 5 == 2)
                {
                    string pk = idx == 2 ? "Park_Fountain" : idx == 7 ? "Park_Playground" : "Park_Pergola";
                    TryPlaceResort(pk, resortParks, rx, -4235f, Vector3.forward, resortPlinthY);
                }
                else
                {
                    string rKey2 = resortResPool[(idx + 3) % resortResPool.Length];
                    TryPlaceResort(rKey2, resort, rx, -4240f, Vector3.back, resortPlinthY, $"Nhà đại lộ Trường đua N{idx + 1:D2}");
                }
            }

            // Resort Street Lamps & Shade Trees / Palms
            for (float lx = -480f; lx <= 210f; lx += 45f)
            {
                guard.TryPlace("Street_Lamp", resortLamps, new Vector3(lx, resortPlinthY, -3965f), Vector3.forward, 1.0f, ResortRouteClearance);
                guard.TryPlace("Street_Lamp", resortLamps, new Vector3(lx, resortPlinthY, -3916f), Vector3.back, 1.0f, ResortRouteClearance);
                guard.TryPlace("Palm", resortLamps, new Vector3(lx + 18f, resortPlinthY, -3964f), Vector3.forward, 1.3f, ResortRouteClearance, .94f);
            }
            for (float tx = -440f; tx <= 1000f; tx += 46f)
            {
                foreach (float tz in new[] { -4182f, -4214f, -4248f, -4270f })
                {
                    Vector2 tp = new Vector2(tx, tz);
                    if (!guard.CanPlaceTree(tp, 2.0f, ResortRouteClearance)) continue;
                    float ty = SampleTerrainY(terrain, tx, tz) - .14f;
                    string tk = ((int)Mathf.Abs(tx + tz)) % 3 == 0 ? "Palm" : "Park_Shade_Tree";
                    Vector3 tfwd = Quaternion.Euler(0f, (float)treeRand.NextDouble() * 360f, 0f) * Vector3.forward;
                    Place(tk, resortLamps, new Vector3(tx, ty, tz), tfwd, .92f);
                    guard.RegisterExisting(tk, new Vector3(tx, ty, tz), tfwd, .92f);
                }
            }

            apron.Save("Sân pit và khán đài trường đua", Baked + "/PitApron.asset", parent,
                AssetDatabase.LoadAssetAtPath<Material>(IslandMaterials + "/TownPaving.mat"), true);
            lines.Save("Vạch phân ô pit", Baked + "/PitPaint.asset", parent,
                AssetDatabase.LoadAssetAtPath<Material>(IslandMaterials + "/WhitePaint.mat"), false);
            report.AppendLine($"Circuit complex: start gantry, {grandstandsPlaced} wrap-around grandstands, control tower, 4 pit garages, " +
                $"resort district ({resortLandmarks} landmarks, {resortShops} shops, {resortResidences} residences).");
        }

        private static float ResortReferenceY(Route resortNorth, Route access, float fallback)
        {
            if (resortNorth != null) return resortNorth.At(resortNorth.Distance * .5f, out _).y;
            if (access != null) return access.At(access.Distance * .5f, out _).y;
            return fallback;
        }

        private static void OrientedPlinthBox(Geometry g, OverlookFrame frame,
            float alongMin, float alongMax, float outMin, float outMax, float topY, float botY,
            bool innerWall = true, bool outerWall = true, bool backWall = true, bool frontWall = true)
        {
            Vector3 t00 = frame.ToWorld(alongMin, outMin, topY);
            Vector3 t10 = frame.ToWorld(alongMax, outMin, topY);
            Vector3 t11 = frame.ToWorld(alongMax, outMax, topY);
            Vector3 t01 = frame.ToWorld(alongMin, outMax, topY);
            g.Quad(t00, t10, t11, t01);
            if (botY >= topY - .001f) return;
            Vector3 b00 = frame.ToWorld(alongMin, outMin, botY);
            Vector3 b10 = frame.ToWorld(alongMax, outMin, botY);
            Vector3 b11 = frame.ToWorld(alongMax, outMax, botY);
            Vector3 b01 = frame.ToWorld(alongMin, outMax, botY);
            if (innerWall) g.Quad(b00, b10, t10, t00);
            if (outerWall) g.Quad(b11, b01, t01, t11);
            if (backWall) g.Quad(b01, b00, t00, t01);
            if (frontWall) g.Quad(b10, b11, t11, t10);
        }

        private static float SampleTerrainY(Terrain ground, float x, float z)
        {
            return ground.SampleHeight(new Vector3(x, 0f, z)) + ground.transform.position.y;
        }

        private static float DistancePointToSegment2D(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            float t = lenSq > 1e-4f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
            return Vector2.Distance(p, a + ab * t);
        }

        private static (float x0, float x1, float z0, float z1) GetRouteBounds(Route route)
        {
            if (RouteBoundsCache.TryGetValue(route, out var cached)) return cached;
            Vector3[] pts = route.Positions;
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int i = 0; i < pts.Length; i++)
            {
                if (pts[i].x < x0) x0 = pts[i].x;
                if (pts[i].x > x1) x1 = pts[i].x;
                if (pts[i].z < z0) z0 = pts[i].z;
                if (pts[i].z > z1) z1 = pts[i].z;
            }
            cached = (x0, x1, z0, z1);
            RouteBoundsCache[route] = cached;
            return cached;
        }

        private static bool IsClearOfAllRoutes(Vector2 p, List<Route> routes, Func<Route, float> minCenterDist, Route skipRoute = null)
        {
            for (int r = 0; r < routes.Count; r++)
            {
                Route route = routes[r];
                if (route == skipRoute) continue;
                float minD = minCenterDist(route);
                if (IsBoulevard(route.Kind)) minD = Mathf.Max(minD, route.Half + SidewalkWidth + 4.5f);
                var b = GetRouteBounds(route);
                if (p.x < b.x0 - minD || p.x > b.x1 + minD || p.y < b.z0 - minD || p.y > b.z1 + minD) continue;
                Vector3[] pts = route.Positions;
                for (int i = 1; i < pts.Length; i++)
                {
                    float d = DistancePointToSegment2D(p, new Vector2(pts[i - 1].x, pts[i - 1].z),
                        new Vector2(pts[i].x, pts[i].z));
                    if (d < minD) return false;
                }
            }
            return true;
        }

        private static bool IsClearOfOutdoorProps(Vector2 p, float selfRadius)
        {
            int cx = Mathf.FloorToInt(p.x / OutdoorGridCell);
            int cz = Mathf.FloorToInt(p.y / OutdoorGridCell);
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!OutdoorPropGrid.TryGetValue(new Vector2Int(cx + dx, cz + dz), out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    float minD = selfRadius + list[i].radius;
                    if ((list[i].pos - p).sqrMagnitude < minD * minD) return false;
                }
            }
            return true;
        }

        private static void RecordOutdoorProp(Vector2 p, float radius)
        {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / OutdoorGridCell), Mathf.FloorToInt(p.y / OutdoorGridCell));
            if (!OutdoorPropGrid.TryGetValue(cell, out var list))
                OutdoorPropGrid[cell] = list = new List<(Vector2, float)>();
            list.Add((p, radius));
        }

        internal static Geometry BuildOverlookPad(Route dirt, OverlookFrame overlook)
        {
            var pad = new Geometry();
            float padY = overlook.PadY;
            float skirtY = padY - 12.5f;
            float terraceOutMin = dirt.Half + 7.20f; // 12.40m from centerline
            float terraceOutMax = dirt.Half + 26.20f; // 31.40m from centerline
            OrientedPlinthBox(pad, overlook, -18f, 21f, terraceOutMin, terraceOutMax, padY, skirtY);

            // Smooth level drive-in apron connecting the widened dirt road edge seamlessly to the flat Overlook terrace.
            const float apronStartOffset = 4f;
            const float apronEndOffset = 21f;
            const float taperEndOffset = 27f;
            const int apronSteps = 10;
            Vector3 prevIn = Vector3.zero, prevOut = Vector3.zero;
            for (int i = 0; i <= apronSteps; i++)
            {
                float along = Mathf.Lerp(apronStartOffset, apronEndOffset, (float)i / apronSteps);
                float s = Mathf.Clamp(overlook.Station + along, 0f, dirt.Distance);
                Vector3 roadPt = dirt.At(s, out Vector3 r);
                Vector3 pIn = roadPt + r * (DirtHalfAt(dirt, s) - .08f) + Vector3.up * .012f;
                Vector3 pOut = overlook.ToWorld(along, terraceOutMin + .05f, padY);
                if (i > 0)
                {
                    pad.Quad(prevIn, pIn, pOut, prevOut);
                    Vector3 prevInBot = new Vector3(prevIn.x, prevIn.y - 6f, prevIn.z);
                    Vector3 pInBot = new Vector3(pIn.x, pIn.y - 6f, pIn.z);
                    pad.Quad(prevInBot, pInBot, pIn, prevIn);
                }
                if (i == 0)
                {
                    Vector3 inBot = new Vector3(pIn.x, skirtY, pIn.z);
                    Vector3 outBot = new Vector3(pOut.x, skirtY, pOut.z);
                    pad.Quad(outBot, inBot, pIn, pOut);
                }
                prevIn = pIn;
                prevOut = pOut;
            }
            // Flared uphill exit taper from along=+21m..+27m hugging the shoulder cleanly.
            {
                float sEnd = Mathf.Clamp(overlook.Station + taperEndOffset, 0f, dirt.Distance);
                Vector3 endPt = dirt.At(sEnd, out Vector3 er);
                Vector3 taperIn = endPt + er * (DirtHalfAt(dirt, sEnd) - .08f) + Vector3.up * .012f;
                Vector3 taperOut = endPt + er * (DirtHalfAt(dirt, sEnd) + 1.80f) - Vector3.up * .06f;
                pad.Quad(prevIn, taperIn, taperOut, prevOut);
                Vector3 prevOutBot = new Vector3(prevOut.x, skirtY, prevOut.z);
                Vector3 taperOutBot = new Vector3(taperOut.x, skirtY, taperOut.z);
                Vector3 taperInBot = new Vector3(taperIn.x, skirtY, taperIn.z);
                pad.Quad(prevOutBot, taperOutBot, taperOut, prevOut);
                pad.Quad(taperInBot, taperOutBot, taperOut, taperIn);
            }
            return pad;
        }

        private static void PlaceMountain(Transform parent, Terrain ground, Roadbed bed, Route trunk, Route dirt,
            List<Route> allRoutes, OverlookFrame overlook, Vector3 camPos, Vector3 camTarget, StringBuilder report)
        {
            Transform overlookGroup = Group("Trạm dừng chân Đèo Rừng Thông", parent);
            Transform floraGroup = Group("Rừng thông và đá sườn đèo", parent);
            var pad = BuildOverlookPad(dirt, overlook);
            var random = new System.Random(841);

            // 1. Scenic summit turnout and rest stop.
            float padY = overlook.PadY;
            pad.Save("Sân dừng chân Đèo Rừng Thông", Baked + "/MountainOverlookPad.asset", overlookGroup,
                BuildMountainStoneWallMaterial(), true);

            // Place Mountain_Overlook_Lodge & Mountain_Viewing_Deck + planters/seating/lamps/bollards/NPC_Lan with >= 1.2m clear gap!
            Vector3 toRoad = -overlook.Right;
            Place("Mountain_Overlook_Lodge", overlookGroup,
                overlook.ToWorld(-7.0f, dirt.Half + 19.4f, padY), toRoad);
            Place("Mountain_Viewing_Deck", overlookGroup,
                overlook.ToWorld(12.5f, dirt.Half + 21.8f, padY), toRoad);

            Place("Park_Flowerbed", overlookGroup, overlook.ToWorld(-11.0f, dirt.Half + 10.6f, padY), toRoad);
            Place("Park_Flowerbed", overlookGroup, overlook.ToWorld(12.5f, dirt.Half + 15.4f, padY), toRoad);
            Place("Park_Flowerbed", overlookGroup, overlook.ToWorld(18.6f, dirt.Half + 13.9f, padY), -overlook.Forward);
            Place("Bench", overlookGroup, overlook.ToWorld(-4.5f, dirt.Half + 10.6f, padY), toRoad);
            Place("Bench", overlookGroup, overlook.ToWorld(6.5f, dirt.Half + 15.4f, padY), toRoad);
            Place("Street_Lamp", overlookGroup, overlook.ToWorld(-16.8f, dirt.Half + 10.6f, padY), toRoad);
            Place("Street_Lamp", overlookGroup, overlook.ToWorld(1.0f, dirt.Half + 10.6f, padY), toRoad);
            Place("Street_Lamp", overlookGroup, overlook.ToWorld(19.8f, dirt.Half + 8.2f, padY), -overlook.Forward);
            Place("Street_Lamp", overlookGroup, overlook.ToWorld(3.7f, dirt.Half + 24.8f, padY), toRoad);
            Place("Street_Bin", overlookGroup, overlook.ToWorld(-1.6f, dirt.Half + 10.6f, padY), toRoad);
            for (float ba = -17.0f; ba <= 1.2f; ba += 3.0f)
                Place("Bollard", overlookGroup, overlook.ToWorld(ba, dirt.Half + 7.65f, padY), toRoad);
            Place("NPC_Lan", overlookGroup, overlook.ToWorld(3.7f, dirt.Half + 15.4f, padY), toRoad);

            // 2. Fast whole-island route-clearance & camera-sightline safety helpers for dense mountain forest & rock outcrops.
            Vector2 camXZ = new Vector2(camPos.x, camPos.z);
            Vector2 targetXZ = new Vector2(camTarget.x, camTarget.z);

            // 2b. Place the start and finish arches clear of the driving surface and register them before planting.
            Transform rallyGroup = Group("Cổng Rally Đèo đất", parent);
            int archesPlaced = 0;

            float SignedDirtTurn(float s)
            {
                dirt.At(Mathf.Max(0f, s - 14f), out Vector3 rA);
                dirt.At(Mathf.Min(dirt.Distance, s + 14f), out Vector3 rB);
                return Vector3.SignedAngle(rA, rB, Vector3.up);
            }

            void TryPlaceRallyArch(float targetStation, float searchHalfSpan)
            {
                float bestS = -1f;
                float bestScore = float.MaxValue;
                float bestY = 0f;
                for (float ds = -searchHalfSpan; ds <= searchHalfSpan; ds += 2f)
                {
                    float s = Mathf.Clamp(targetStation + ds, 60f, dirt.Distance - 60f);
                    if (Mathf.Abs(s - overlook.Station) < 50f) continue;
                    Vector3 c = dirt.At(s, out Vector3 r);
                    float turnAbs = Mathf.Abs(SignedDirtTurn(s));
                    if (turnAbs > 3.5f) continue;

                    Vector3 pL = c - r * 7.975f;
                    Vector3 pR = c + r * 7.975f;
                    var pL2 = new Vector2(pL.x, pL.z);
                    var pR2 = new Vector2(pR.x, pR.z);
                    if (!IsClearOfAllRoutes(pL2, allRoutes, rt => rt == dirt ? rt.Half + 2.10f : rt.Half + 6.5f)) continue;
                    if (!IsClearOfAllRoutes(pR2, allRoutes, rt => rt == dirt ? rt.Half + 2.10f : rt.Half + 6.5f)) continue;
                    if (!IsClearOfOutdoorProps(pL2, 3.8f) || !IsClearOfOutdoorProps(pR2, 3.8f)) continue;
                    if (DistancePointToSegment2D(pL2, camXZ, targetXZ) < 10f || DistancePointToSegment2D(pR2, camXZ, targetXZ) < 10f) continue;

                    float minGround = float.MaxValue;
                    float maxGround = float.MinValue;
                    foreach (float lat in new[] { -8.55f, -7.975f, -7.40f, 7.40f, 7.975f, 8.55f })
                    {
                        Vector3 sp = c + r * lat;
                        float gy = SampleTerrainY(ground, sp.x, sp.z);
                        if (gy < minGround) minGround = gy;
                        if (gy > maxGround) maxGround = gy;
                    }
                    float drop = c.y - minGround;
                    if (drop > 0.52f || maxGround - minGround > 0.55f) continue;

                    float score = turnAbs * 0.4f + Mathf.Abs(ds) * 0.04f + (maxGround - minGround) * 3.0f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestS = s;
                        bestY = Mathf.Min(c.y - 0.28f, minGround - 0.08f);
                    }
                }
                if (bestS < 0f) return;

                Vector3 center = dirt.At(bestS, out Vector3 right);
                Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;
                var arch = Place("Rally_Start_Arch", rallyGroup, new Vector3(center.x, bestY, center.z), -fwd);
                AuroraDirtPassBake.WidenArch(arch.transform);
                Vector3 leftPillar = center - right * 9.97f;
                Vector3 rightPillar = center + right * 9.97f;
                RecordOutdoorProp(new Vector2(leftPillar.x, leftPillar.z), 3.8f);
                RecordOutdoorProp(new Vector2(rightPillar.x, rightPillar.z), 3.8f);
                archesPlaced++;
            }

            // Primary Start Arch ~34m ahead of SpawnZone.Pass (-758, 3820) + Finish Arch ~115m before North exit
            float passStartStation = dirt.FindExactStation(Point(-758f, 3820f));
            TryPlaceRallyArch(passStartStation + 34f, 18f);
            TryPlaceRallyArch(dirt.Distance - 115f, 24f);

            bool IsClearForProp(Vector2 p, float extraPad, float camSightPad, float selfRadius)
            {
                if (Coast(p) < .065f) return false;
                if (!IsClearOfAllRoutes(p, allRoutes, r =>
                {
                    if (r == dirt || r.Kind == Surface.Dirt) return AuroraGameModeController.DirtRaceHalfWidth + Mathf.Max(5.8f, extraPad);
                    if (r.Kind == Surface.CoastalRing) return r.Half + Mathf.Max(6.5f, extraPad);
                    if (r == trunk || r.Kind == Surface.Highway) return r.Half + Mathf.Max(7.5f, extraPad + 1.5f);
                    return r.Half + Mathf.Max(5.8f, extraPad);
                }))
                    return false;
                overlook.ToLocal(p, out float along, out float outR);
                if (along > -24f && along < 30f && outR > -(dirt.Half + 3.5f) && outR < dirt.Half + 33f)
                    return false;
                if ((p - camXZ).sqrMagnitude < 17f * 17f) return false;
                if (DistancePointToSegment2D(p, camXZ, targetXZ) < camSightPad) return false;
                if (!IsClearOfOutdoorProps(p, selfRadius)) return false;
                return true;
            }

            int pinesPlanted = 0, shadePlanted = 0, rocksPlaced = 0;

            bool TryPlantMountainTree(float x, float z, bool shade, float scale)
            {
                var p2 = new Vector2(x, z);
                float treeRadius = shade ? .75f * scale : .65f * scale;
                if (!IsClearForProp(p2, 5.8f, 11.5f, treeRadius + 1.1f)) return false;
                float cy = SampleTerrainY(ground, x, z);
                if (cy < 45f) return false;
                float minY = cy;
                minY = Mathf.Min(minY, SampleTerrainY(ground, x + 1.0f, z));
                minY = Mathf.Min(minY, SampleTerrainY(ground, x - 1.0f, z));
                minY = Mathf.Min(minY, SampleTerrainY(ground, x, z + 1.0f));
                minY = Mathf.Min(minY, SampleTerrainY(ground, x, z - 1.0f));
                float y = Mathf.Min(cy - .10f, minY - .18f);
                float yaw = (float)random.NextDouble() * 360f;
                Place(shade ? "Park_Shade_Tree" : "Pine", floraGroup, new Vector3(x, y, z),
                    Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, scale: scale);
                RecordOutdoorProp(p2, treeRadius + 1.1f);
                if (shade) shadePlanted++; else pinesPlanted++;
                return true;
            }

            bool TryPlaceMountainRock(float x, float z, float scale)
            {
                var p2 = new Vector2(x, z);
                float rockRadius = 5.8f * scale;
                if (!IsClearForProp(p2, 7.8f + Mathf.Max(0f, scale - 1f) * 3.5f, 9.5f, rockRadius)) return false;
                float cy = SampleTerrainY(ground, x, z);
                if (cy < 55f) return false;
                float r = 4.2f * scale;
                float minY = cy;
                for (int a = 0; a < 8; a++)
                {
                    float ang = a * Mathf.PI * .25f;
                    minY = Mathf.Min(minY, SampleTerrainY(ground, x + Mathf.Cos(ang) * r, z + Mathf.Sin(ang) * r));
                }
                if (cy - minY > 3.6f) return false;
                float y = Mathf.Min(cy - .65f, minY - .35f);
                float yaw = (float)random.NextDouble() * 360f;
                Place("Mountain_Rock_Cluster", floraGroup, new Vector3(x, y, z),
                    Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, scale: scale);
                RecordOutdoorProp(p2, rockRadius);
                rocksPlaced++;
                return true;
            }

            // 3. Dense scenic framing pine forest backdrop + dramatic granite outcrops behind & flanking the Summit Overlook!
            float[] backdropOffsets = { 33.8f, 38.8f, 44.5f, 52.0f, 64.0f };
            for (int row = 0; row < backdropOffsets.Length; row++)
            for (int col = 0; col < 20; col++)
            {
                float along = -95f + col * 10.0f + ((float)random.NextDouble() - .5f) * 5.2f;
                float outDist = dirt.Half + backdropOffsets[row] + ((float)random.NextDouble() - .5f) * 2.8f;
                Vector3 wp = overlook.ToWorld(along, outDist, 0f);
                bool shade = (row <= 1 && col % 6 == 2);
                float sc = shade ? .86f + (float)random.NextDouble() * .32f : .88f + (float)random.NextDouble() * .68f;
                TryPlantMountainTree(wp.x, wp.z, shade, sc);
            }
            for (int i = 0; i < 36; i++)
            {
                float along = -130f + i * 7.4f + ((float)random.NextDouble() - .5f) * 4f;
                float side = (i % 2 == 0) ? 1f : -1f;
                float outDist = side > 0f
                    ? (along > -26f && along < 32f ? dirt.Half + 34.5f + (float)random.NextDouble() * 14f : dirt.Half + 6.5f + (float)random.NextDouble() * 24f)
                    : -(dirt.Half + 8.0f + (float)random.NextDouble() * 30f);
                Vector3 wp = overlook.ToWorld(along, outDist, 0f);
                bool shade = i % 7 == 0;
                TryPlantMountainTree(wp.x, wp.z, shade, shade ? .85f + (float)random.NextDouble() * .32f : .84f + (float)random.NextDouble() * .56f);
            }
            foreach (var rockSpec in new[]
            {
                (-25.5f, dirt.Half + 13.5f, .94f), (-27.5f, dirt.Half + 22.0f, 1.08f),
                (-34f, dirt.Half + 11.5f, .96f), (-42f, dirt.Half + 22.0f, 1.15f),
                (34f, dirt.Half + 12.5f, .98f), (44f, dirt.Half + 20.0f, 1.16f),
                (-14f, dirt.Half + 34.5f, 1.14f), (4f, dirt.Half + 36.0f, 1.10f), (20f, dirt.Half + 34.5f, 1.08f),
                (-56f, -(dirt.Half + 10.0f), .92f), (26f, -(dirt.Half + 10.5f), .90f),
            })
            {
                Vector3 rp = overlook.ToWorld(rockSpec.Item1, rockSpec.Item2, 0f);
                TryPlaceMountainRock(rp.x, rp.z, rockSpec.Item3);
            }

            // 4. Pass Corridor Multi-Scale Pine & Shade-Tree Groves + Cut-Bank Rock Outcrops along the dirt pass
            int corridorIdx = 0;
            for (float station = 44f; station < dirt.Distance - 44f; station += 25f, corridorIdx++)
            {
                Vector3 center = dirt.At(station, out Vector3 right);
                Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;

                // Plant organic 3-tree grove alternating sides of the pass
                foreach (float side in new[] { -1f, 1f })
                {
                    if ((corridorIdx + (side > 0f ? 1 : 0)) % 5 == 0) continue; // natural scenic forest windows
                    float baseLat = dirt.Half + 6.4f + (float)random.NextDouble() * 28f;
                    int clusterSize = 1 + random.Next(3); // 1..3 trees
                    for (int c = 0; c < clusterSize && (pinesPlanted + shadePlanted) < 920; c++)
                    {
                        float dAlong = ((float)random.NextDouble() - .5f) * 16f;
                        float dLat = baseLat + (float)random.NextDouble() * 14f;
                        Vector3 tp = center + fwd * dAlong + right * (side * dLat);
                        bool shade = random.NextDouble() < .14f && shadePlanted < 130;
                        float sc = shade ? .82f + (float)random.NextDouble() * .34f : .72f + (float)random.NextDouble() * .68f;
                        TryPlantMountainTree(tp.x, tp.z, shade, sc);
                    }
                }

                // Cut-bank granite rock clusters along pass embankments
                if (corridorIdx % 3 == 0 && rocksPlaced < 92)
                {
                    float rSide = (corridorIdx % 6 == 0) ? 1f : -1f;
                    float rLat = dirt.Half + 8.6f + (float)random.NextDouble() * 18f;
                    Vector3 rp = center + right * (rSide * rLat);
                    TryPlaceMountainRock(rp.x, rp.z, .70f + (float)random.NextDouble() * .55f);
                }
            }

            // 5. Mountain Massif Clustered Pine & Broadleaf Groves + Alpine Ridge Rock Outcrops (bringing total to ~1,630 trees & ~136 rocks!)
            const int targetPines = 1430;
            const int targetShade = 200;
            for (int attempt = 0; attempt < 6000 && (pinesPlanted < targetPines || shadePlanted < targetShade); attempt++)
            {
                float gx = -2680f + (float)random.NextDouble() * 4750f;
                float gz = 2900f + (float)random.NextDouble() * 3420f;
                if (bed.HeightAt(Point(gx, gz)) < 92f) continue;
                float groveNoise = Mathf.PerlinNoise(gx / 280f + 13f, gz / 280f + 29f);
                if (groveNoise < .38f) continue;

                int countInGrove = 2 + random.Next(4);
                for (int k = 0; k < countInGrove && (pinesPlanted < targetPines || shadePlanted < targetShade); k++)
                {
                    float tx = gx + ((float)random.NextDouble() - .5f) * 34f;
                    float tz = gz + ((float)random.NextDouble() - .5f) * 34f;
                    bool wantShade = shadePlanted < targetShade && (pinesPlanted >= targetPines || random.NextDouble() < .13f);
                    float sc = wantShade ? .82f + (float)random.NextDouble() * .38f : .72f + (float)random.NextDouble() * .74f;
                    TryPlantMountainTree(tx, tz, wantShade, sc);
                }
            }

            const int targetRocks = 136;
            for (int attempt = 0; attempt < 1800 && rocksPlaced < targetRocks; attempt++)
            {
                float rx = -2500f + (float)random.NextDouble() * 4200f;
                float rz = 3200f + (float)random.NextDouble() * 2900f;
                if (bed.HeightAt(Point(rx, rz)) < 120f) continue;
                TryPlaceMountainRock(rx, rz, .82f + (float)random.NextDouble() * .68f);
            }

            report.AppendLine($"Mountain pass forest: {pinesPlanted} Pine + {shadePlanted} Park_Shade_Tree ({pinesPlanted + shadePlanted} total trees), " +
                $"{rocksPlaced} Mountain_Rock_Cluster outcrops, {archesPlaced} Rally_Start_Arch, " +
                "Summit Overlook Turnout with Mountain_Overlook_Lodge & Mountain_Viewing_Deck.");
        }

        private static void PlaceCoastalRingScenery(Transform parent, Terrain terrain, Route ring, List<Route> allRoutes, StringBuilder report)
        {
            if (ring == null) return;
            var random = new System.Random(8080);

            bool ClearOfTownAndPaddock(Vector2 p)
            {
                // Keep strictly clear of Paddock, Circuit, and Motorsport Resort Loop
                if (p.x >= -620f && p.x <= 2040f && p.y >= -6140f && p.y <= -3840f) return false;
                // Keep strictly clear of Expanded West District
                if (p.x >= -3560f && p.x <= -2300f && p.y >= -420f && p.y <= 450f) return false;
                // Keep strictly clear of Town buildings/courtyards and Harbour Quay plaza corridor
                if (p.x >= 1220f && p.x <= 3530f && p.y >= -1060f && p.y <= 700f) return false;
                if (p.x >= 3530f && p.x <= 4660f && p.y >= -285f && p.y <= -155f) return false;
                return true;
            }

            float MinJunctionDist(float station)
            {
                float best = float.MaxValue;
                foreach (float j in ring.Junctions)
                {
                    float d = Mathf.Abs(station - j);
                    best = Mathf.Min(best, Mathf.Min(d, ring.Distance - d));
                }
                return best;
            }

            int lamps = 0, palms = 0, pines = 0, shadeTrees = 0;

            for (float s = 18f; s < ring.Distance - 18f; s += 52f)
            {
                Vector3 center = ring.At(s, out Vector3 right);
                float jDist = MinJunctionDist(s);
                bool nearJunction = jDist >= 26f && jDist <= 220f;
                bool easternBayfront = center.x > 3530f && center.z >= -950f && center.z <= 650f && jDist >= 26f;
                if (!nearJunction && !easternBayfront) continue;

                // Outside PublicSidewalk (ring.Half + SidewalkWidth) with >= route.Half + SidewalkWidth + 4.5f clearance from all other routes!
                Vector3 lp = center - right * (ring.Half + SidewalkWidth + 0.75f);
                var lp2 = new Vector2(lp.x, lp.z);
                if (!ClearOfTownAndPaddock(lp2) || !IsClearOfAllRoutes(lp2, allRoutes, r => r.Half + (IsBoulevard(r.Kind) ? SidewalkWidth + 4.5f : 5.0f), skipRoute: ring)) continue;
                if (!IsClearOfOutdoorProps(lp2, 1.8f)) continue;
                float ly = SampleTerrainY(terrain, lp.x, lp.z);
                if (ly <= Sea + 1.5f || ly - center.y < -1.2f || ly - center.y > .9f) continue;

                Place("Street_Lamp", parent, new Vector3(lp.x, ly - .04f, lp.z), right);
                RecordOutdoorProp(lp2, 1.8f);
                lamps++;
            }

            for (float s = 22f; s < ring.Distance - 22f; s += 45f)
            {
                if (MinJunctionDist(s) < 28f) continue;
                Vector3 center = ring.At(s, out Vector3 right);
                Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;

                foreach (float side in new[] { -1f, 1f })
                {
                    // Bayfront promenade (eastern coast z in [-950..650]) gets rhythmic palm clusters too
                    int count = (center.x > 3530f && center.z >= -950f && center.z <= 650f) ? 2 : (1 + random.Next(3));
                    for (int k = 0; k < count; k++)
                    {
                        float dAlong = ((float)random.NextDouble() - .5f) * 20f;
                        float dLat = ring.Half + SidewalkWidth + 5.5f + (float)random.NextDouble() * 20.5f;
                        Vector3 tp = center + fwd * dAlong + right * (side * dLat);
                        var tp2 = new Vector2(tp.x, tp.z);
                        if (!ClearOfTownAndPaddock(tp2)) continue;
                        if (!IsClearOfAllRoutes(tp2, allRoutes, r => r.Half + (IsBoulevard(r.Kind) ? SidewalkWidth + 4.5f : 8.5f))) continue;
                        if (!IsClearOfOutdoorProps(tp2, 1.8f)) continue;

                        float cy = SampleTerrainY(terrain, tp.x, tp.z);
                        if (cy <= Sea + 1.8f) continue;
                        float hMin = cy, hMax = cy;
                        foreach (Vector2 d in new[] { new Vector2(3f, 0f), new Vector2(-3f, 0f), new Vector2(0f, 3f), new Vector2(0f, -3f) })
                        {
                            float hs = SampleTerrainY(terrain, tp.x + d.x, tp.z + d.y);
                            hMin = Mathf.Min(hMin, hs);
                            hMax = Mathf.Max(hMax, hs);
                        }
                        if (hMax - hMin >= 4.5f) continue;

                        string assetKey;
                        float scale;
                        if (tp.z < 2400f)
                        {
                            assetKey = "Palm";
                            scale = .82f + (float)random.NextDouble() * .34f;
                            palms++;
                        }
                        else if (random.NextDouble() < .20f)
                        {
                            assetKey = "Park_Shade_Tree";
                            scale = .84f + (float)random.NextDouble() * .32f;
                            shadeTrees++;
                        }
                        else
                        {
                            assetKey = "Pine";
                            scale = .78f + (float)random.NextDouble() * .56f;
                            pines++;
                        }
                        float yaw = (float)random.NextDouble() * 360f;
                        Place(assetKey, parent, new Vector3(tp.x, Mathf.Min(cy - .08f, hMin - .12f), tp.z),
                            Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, scale: scale);
                        RecordOutdoorProp(tp2, 1.8f);
                    }
                }
            }

            report.AppendLine($"Coastal ring scenery: {lamps} Street_Lamp, {palms} Palm, {pines} Pine, {shadeTrees} Park_Shade_Tree.");
        }

        private static void SetLighting()
        {
            var sun = new GameObject("Nắng ven biển").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(53f, -39f, 0f);
            sun.color = Hex("FFF0D7");
            sun.intensity = 1.24f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = .68f;
            sun.shadowBias = .038f;
            RenderSettings.sun = sun;
            var sky = new Material(Shader.Find("Skybox/Procedural")) { name = "Trời ven biển" };
            sky.SetFloat("_AtmosphereThickness", .83f);
            sky.SetFloat("_Exposure", 1.18f);
            sky.SetColor("_SkyTint", Hex("ACC0CC"));
            AssetDatabase.CreateAsset(sky, IslandMaterials + "/Sky.mat");
            RenderSettings.skybox = sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Hex("C4D2DC");
            RenderSettings.ambientEquatorColor = Hex("87908A");
            RenderSettings.ambientGroundColor = Hex("655D4D");
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = Hex("AFC3CF");
            RenderSettings.fogDensity = .000019f;
        }

        private static void Validate(Terrain terrain, List<Route> routes, Strands meshes, StringBuilder report)
        {
            float total = 0f, minimumClearance = float.PositiveInfinity, worstGrade = 0f;
            int blocked = 0, samples = 0;
            foreach (Route route in routes)
            {
                total += route.Distance;
                if (!route.Walkway) report.AppendLine($"{route.Name} — {route.Distance / 1000f:F2} km");
                for (int i = 1; i < route.Positions.Length; i++)
                {
                    float slope = Mathf.Abs(route.Positions[i].y - route.Positions[i - 1].y) /
                                  Mathf.Max(.001f, route.Stations[i] - route.Stations[i - 1]);
                    worstGrade = Mathf.Max(worstGrade, slope);
                }
                for (float station = 1f; station < route.Distance; station += 13f)
                {
                    Vector3 p = route.At(station, out _);
                    float clearance = p.y - terrain.SampleHeight(p) - terrain.transform.position.y;
                    minimumClearance = Mathf.Min(minimumClearance, clearance);
                    if (clearance < .012f)
                    {
                        if (blocked < 10) report.AppendLine($"Terrain interference: {route.Name} at {station:F0} m, {p}.");
                        blocked++;
                    }
                    samples++;
                }
            }
            report.AppendLine($"Total road network: {total / 1000f:F2} km across {routes.Count} route segments.");
            report.AppendLine($"Marked crossings: {meshes.Crosswalks}. Stop lines: {meshes.StopLines}.");
            report.AppendLine($"Highest grade: {100f * worstGrade:F2}%. Minimum road-to-terrain gap: {minimumClearance:F3} m.");
            report.AppendLine($"Terrain checks along road centres: {samples - blocked}/{samples} clear.");
            if (blocked != 0 || worstGrade > .107f) throw new InvalidOperationException(report.ToString());
        }

        private struct PropAuditItem
        {
            internal GameObject Go;
            internal string Key;
            internal Vector3 Pos;
            internal Vector2 Center, AxisU, AxisV;
            internal float HalfU, HalfV;
            internal float MinX, MaxX, MinZ, MaxZ, MinY, MaxY;
            internal bool IsCapsule;
        }

        private static bool IsCapsulePropKey(string key) =>
            key == "Palm" || key == "Pine" || key == "Park_Shade_Tree" ||
            key == "NPC_Duy" || key == "NPC_Lan" || key == "NPC_Khoa";

        private static void CollectPrefabInstances(Transform root, List<GameObject> output)
        {
            if (root == null) return;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (PrefabUtility.IsAnyPrefabInstanceRoot(child.gameObject))
                    output.Add(child.gameObject);
                else
                    CollectPrefabInstances(child, output);
            }
        }

        private static float DistanceSegmentToLocalBox2D(Vector2 a, Vector2 b, float halfU, float halfV)
        {
            // Liang-Barsky slab intersection test: if segment intersects [-halfU, halfU] x [-halfV, halfV], distance = 0.
            float t0 = 0f, t1 = 1f;
            Vector2 d = b - a;
            bool Clip(float p, float q)
            {
                if (Mathf.Abs(p) < 1e-7f) return q >= 0f;
                float r = q / p;
                if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
                else { if (r < t0) return false; if (r < t1) t1 = r; }
                return true;
            }
            if (Clip(-d.x, a.x + halfU) && Clip(d.x, halfU - a.x) &&
                Clip(-d.y, a.y + halfV) && Clip(d.y, halfV - a.y) && t0 <= t1)
                return 0f;

            float PointToBoxSq(Vector2 pt)
            {
                float dx = pt.x < -halfU ? -halfU - pt.x : (pt.x > halfU ? pt.x - halfU : 0f);
                float dy = pt.y < -halfV ? -halfV - pt.y : (pt.y > halfV ? pt.y - halfV : 0f);
                return dx * dx + dy * dy;
            }

            float bestSq = Mathf.Min(PointToBoxSq(a), PointToBoxSq(b));
            float segLenSq = d.sqrMagnitude;
            void CheckCorner(float cx, float cy)
            {
                float t = segLenSq > 1e-6f ? Mathf.Clamp01(((cx - a.x) * d.x + (cy - a.y) * d.y) / segLenSq) : 0f;
                float ex = cx - (a.x + d.x * t);
                float ey = cy - (a.y + d.y * t);
                float sq = ex * ex + ey * ey;
                if (sq < bestSq) bestSq = sq;
            }
            CheckCorner(-halfU, -halfV);
            CheckCorner(halfU, -halfV);
            CheckCorner(halfU, halfV);
            CheckCorner(-halfU, halfV);
            return Mathf.Sqrt(bestSq);
        }

        private static float DistanceSegmentToObb2D(Vector2 a, Vector2 b, in PropAuditItem item)
        {
            if (item.IsCapsule)
                return Mathf.Max(0f, DistancePointToSegment2D(item.Center, a, b) - item.HalfU);
            Vector2 da = a - item.Center;
            Vector2 db = b - item.Center;
            var aL = new Vector2(Vector2.Dot(da, item.AxisU), Vector2.Dot(da, item.AxisV));
            var bL = new Vector2(Vector2.Dot(db, item.AxisU), Vector2.Dot(db, item.AxisV));
            return DistanceSegmentToLocalBox2D(aL, bL, item.HalfU, item.HalfV);
        }

        private static bool ObbOverlapsRect(in PropAuditItem item, Rect2D rect, float shrink)
        {
            var rItem = new PropAuditItem
            {
                Center = new Vector2(rect.CenterX, rect.CenterZ),
                AxisU = Vector2.right,
                AxisV = Vector2.up,
                HalfU = Mathf.Max(0f, rect.Width * .5f - shrink),
                HalfV = Mathf.Max(0f, rect.Depth * .5f - shrink),
                IsCapsule = false,
            };
            return ObbOverlaps(item, rItem, 0f);
        }

        private static bool ObbOverlaps(in PropAuditItem a, in PropAuditItem b, float shrink)
        {
            if (a.IsCapsule && b.IsCapsule)
            {
                float rSum = a.HalfU + b.HalfU - shrink;
                return rSum > 0f && (b.Center - a.Center).sqrMagnitude < rSum * rSum;
            }
            Vector2 d = b.Center - a.Center;
            if (!OverlapOnAxis(a, b, d, a.AxisU, shrink)) return false;
            if (!OverlapOnAxis(a, b, d, a.AxisV, shrink)) return false;
            if (!b.IsCapsule)
            {
                if (!OverlapOnAxis(a, b, d, b.AxisU, shrink)) return false;
                if (!OverlapOnAxis(a, b, d, b.AxisV, shrink)) return false;
            }
            if (a.IsCapsule || b.IsCapsule)
            {
                if (d.sqrMagnitude > 1e-6f && !OverlapOnAxis(a, b, d, d.normalized, shrink))
                    return false;
            }
            return true;
        }

        private static bool OverlapOnAxis(in PropAuditItem a, in PropAuditItem b, Vector2 d, Vector2 axis, float shrink)
        {
            float dist = Mathf.Abs(Vector2.Dot(d, axis));
            float rA = a.IsCapsule
                ? a.HalfU
                : Mathf.Abs(Vector2.Dot(a.AxisU, axis)) * a.HalfU + Mathf.Abs(Vector2.Dot(a.AxisV, axis)) * a.HalfV;
            float rB = b.IsCapsule
                ? b.HalfU
                : Mathf.Abs(Vector2.Dot(b.AxisU, axis)) * b.HalfU + Mathf.Abs(Vector2.Dot(b.AxisV, axis)) * b.HalfV;
            return dist < rA + rB - shrink;
        }

        private static void AuditAllPropsAndColliders(List<Route> routes, Transform[] propRoots,
            Transform harbour, Transform roads, StringBuilder report)
        {
            Physics.SyncTransforms();

            var missingColliders = new List<string>();
            var roadIntrusions = new List<string>();
            var overlapViolations = new List<string>();

            // Verify the driving shoulder and circuit fence have active MeshColliders.
            if (roads != null)
            {
                foreach (string requiredRoadMesh in new[] { "Lề sỏi và đất", "Lưới và trụ chắn mảnh vỡ trường đua" })
                {
                    Transform t = roads.Find(requiredRoadMesh);
                    if (t == null)
                    {
                        missingColliders.Add($"Missing road mesh '{requiredRoadMesh}'.");
                        continue;
                    }
                    var sections = t.GetComponentsInChildren<MeshFilter>();
                    if (sections.Length == 0)
                        missingColliders.Add($"Road mesh '{requiredRoadMesh}' has 0 MeshFilters.");
                    foreach (var section in sections)
                    {
                        var mc = section.GetComponent<MeshCollider>();
                        if (mc == null || !mc.enabled || section.sharedMesh == null || mc.sharedMesh != section.sharedMesh)
                            missingColliders.Add($"Road section '{section.name}' missing matching MeshCollider.");
                    }
                }
            }

            // Verify harbour craft (Ferry, FishingBoat, Helicopter) have BoxCollider + kinematic Rigidbody.
            int harbourChecked = 0;
            if (harbour != null)
            {
                for (int i = 0; i < harbour.childCount; i++)
                {
                    GameObject craft = harbour.GetChild(i).gameObject;
                    harbourChecked++;
                    BoxCollider box = craft.GetComponent<BoxCollider>();
                    Rigidbody rb = craft.GetComponent<Rigidbody>();
                    if (box == null || !box.enabled || box.size.x <= .2f || box.size.y <= .2f || box.size.z <= .2f)
                        missingColliders.Add($"Harbour craft '{craft.name}' missing valid enabled BoxCollider.");
                    if (rb == null || !rb.isKinematic || rb.useGravity || rb.interpolation != RigidbodyInterpolation.Interpolate)
                        missingColliders.Add($"Harbour craft '{craft.name}' missing kinematic interpolated Rigidbody.");
                }
            }

            // Collect ALL placed prefab instances across city, motorsport, forest, coastalScenery.
            var instances = new List<GameObject>(4096);
            for (int r = 0; r < propRoots.Length; r++)
                CollectPrefabInstances(propRoots[r], instances);

            var meshVertCache = new Dictionary<Mesh, Vector3[]>(64);
            var items = new List<PropAuditItem>(instances.Count);

            for (int i = 0; i < instances.Count; i++)
            {
                GameObject go = instances[i];
                Object src = PrefabUtility.GetCorrespondingObjectFromSource(go);
                string key = src != null ? src.name : go.name;

                // Check 1: >= 1 enabled solid Collider on every placed prefab instance.
                Collider[] cols = go.GetComponentsInChildren<Collider>(true);
                int activeCount = 0;
                CapsuleCollider capsule = null;
                for (int c = 0; c < cols.Length; c++)
                {
                    Collider col = cols[c];
                    if (!col.enabled || !col.gameObject.activeInHierarchy) continue;
                    if (col is MeshCollider mc && mc.sharedMesh == null) continue;
                    activeCount++;
                    if (col is CapsuleCollider cc && capsule == null) capsule = cc;
                }
                if (activeCount == 0)
                {
                    missingColliders.Add($"{key} @ {go.transform.position:F1} has 0 enabled colliders.");
                    continue;
                }

                bool isCap = IsCapsulePropKey(key) && capsule != null;
                if (isCap)
                {
                    Bounds cb = capsule.bounds;
                    if (cb.size.y <= cb.size.x * 1.5f)
                        missingColliders.Add($"{key} @ {go.transform.position:F1} CapsuleCollider is not vertical (bounds {cb.size:F2}).");
                    float rad = Mathf.Max(cb.extents.x, cb.extents.z);
                    items.Add(new PropAuditItem
                    {
                        Go = go,
                        Key = key,
                        Pos = go.transform.position,
                        Center = new Vector2(cb.center.x, cb.center.z),
                        AxisU = Vector2.right,
                        AxisV = Vector2.up,
                        HalfU = rad,
                        HalfV = rad,
                        MinX = cb.min.x,
                        MaxX = cb.max.x,
                        MinZ = cb.min.z,
                        MaxZ = cb.max.z,
                        MinY = cb.min.y,
                        MaxY = cb.max.y,
                        IsCapsule = true,
                    });
                    continue;
                }

                // Ground-level XZ OBB from all mesh vertices below baseY + 2.4f (ignores overhead arms/awnings/canopies).
                // For Rally_Start_Arch, split left & right pillars into separate OBBs so both pillars are rigorously
                // audited for road clearance and prop overlap while leaving the open carriageway tunnel unobstructed.
                Transform tr = go.transform;
                float baseY = tr.position.y;
                float cutY = baseY + 2.4f;
                Vector2 axisU = new Vector2(tr.right.x, tr.right.z);
                if (axisU.sqrMagnitude < 1e-4f) axisU = Vector2.right; else axisU.Normalize();
                Vector2 axisV = new Vector2(-axisU.y, axisU.x);

                MeshFilter[] filters = go.GetComponentsInChildren<MeshFilter>(true);
                int[] sidePasses = key == "Rally_Start_Arch" ? new[] { -1, 1 } : new[] { 0 };
                foreach (int sideFilter in sidePasses)
                {
                    float minU = float.MaxValue, maxU = float.MinValue;
                    float minV = float.MaxValue, maxV = float.MinValue;
                    float minX = float.MaxValue, maxX = float.MinValue;
                    float minZ = float.MaxValue, maxZ = float.MinValue;
                    float minY = float.MaxValue, maxY = float.MinValue;
                    bool anyGroundVert = false;

                    for (int pass = 0; pass < 2 && !anyGroundVert; pass++)
                    {
                        bool filterY = pass == 0;
                        for (int f = 0; f < filters.Length; f++)
                        {
                            Mesh mesh = filters[f].sharedMesh;
                            if (mesh == null) continue;
                            if (!meshVertCache.TryGetValue(mesh, out Vector3[] verts))
                                meshVertCache[mesh] = verts = mesh.vertices;
                            Matrix4x4 m = filters[f].transform.localToWorldMatrix;
                            for (int v = 0; v < verts.Length; v++)
                            {
                                Vector3 lv = verts[v];
                                float wy = m.m10 * lv.x + m.m11 * lv.y + m.m12 * lv.z + m.m13;
                                if (filterY && wy > cutY) continue;
                                float wx = m.m00 * lv.x + m.m01 * lv.y + m.m02 * lv.z + m.m03;
                                float wz = m.m20 * lv.x + m.m21 * lv.y + m.m22 * lv.z + m.m23;
                                if (sideFilter != 0)
                                {
                                    Vector3 rel = tr.InverseTransformPoint(new Vector3(wx, wy, wz));
                                    if (sideFilter < 0 && rel.x >= 0f) continue;
                                    if (sideFilter > 0 && rel.x <= 0f) continue;
                                }
                                anyGroundVert = true;
                                if (wx < minX) minX = wx; if (wx > maxX) maxX = wx;
                                if (wz < minZ) minZ = wz; if (wz > maxZ) maxZ = wz;
                                if (wy < minY) minY = wy; if (wy > maxY) maxY = wy;
                                float pu = wx * axisU.x + wz * axisU.y;
                                float pv = wx * axisV.x + wz * axisV.y;
                                if (pu < minU) minU = pu; if (pu > maxU) maxU = pu;
                                if (pv < minV) minV = pv; if (pv > maxV) maxV = pv;
                            }
                        }
                    }
                    if (!anyGroundVert)
                    {
                        missingColliders.Add($"{key} @ {tr.position:F1} has no readable mesh geometry.");
                        continue;
                    }
                    float cU = (minU + maxU) * .5f;
                    float cV = (minV + maxV) * .5f;
                    items.Add(new PropAuditItem
                    {
                        Go = go,
                        Key = sideFilter == 0 ? key : $"{key}[{(sideFilter < 0 ? "L" : "R")}]",
                        Pos = tr.position,
                        Center = axisU * cU + axisV * cV,
                        AxisU = axisU,
                        AxisV = axisV,
                        HalfU = Mathf.Max(.05f, (maxU - minU) * .5f),
                        HalfV = Mathf.Max(.05f, (maxV - minV) * .5f),
                        MinX = minX,
                        MaxX = maxX,
                        MinZ = minZ,
                        MaxZ = maxZ,
                        MinY = minY,
                        MaxY = maxY,
                        IsCapsule = false,
                    });
                }
            }

            // Prebuild the 30 town intersection carriageway squares.
            var intersectionBoxes = new List<Rect2D>(StreetsX.Length * StreetsZ.Length);
            for (int ix = 0; ix < StreetsX.Length; ix++)
            for (int iz = 0; iz < StreetsZ.Length; iz++)
            {
                float hx = HalfWidth(NorthSouth(ix));
                float hz = HalfWidth(EastWest(iz));
                intersectionBoxes.Add(new Rect2D(StreetsX[ix] - hx, StreetsX[ix] + hx, StreetsZ[iz] - hz, StreetsZ[iz] + hz));
            }

            // Check 2: ZERO trees, props, rocks, buildings, or amenities overlap ANY Route carriageway or CivicLot asphalt drive/bay.
            for (int i = 0; i < items.Count; i++)
            {
                PropAuditItem item = items[i];
                if (item.Key != "Race_Start_Gantry")
                {
                    float diag = Mathf.Sqrt(item.HalfU * item.HalfU + item.HalfV * item.HalfV);
                    bool hitRoad = false;
                    for (int r = 0; r < routes.Count && !hitRoad; r++)
                    {
                        Route route = routes[r];
                        float pad = route.Half + diag;
                        var b = GetRouteBounds(route);
                        if (item.Center.x < b.x0 - pad || item.Center.x > b.x1 + pad ||
                            item.Center.y < b.z0 - pad || item.Center.y > b.z1 + pad)
                            continue;
                        Vector3[] pts = route.Positions;
                        for (int s = 1; s < pts.Length; s++)
                        {
                            float edgeDist = DistanceSegmentToObb2D(
                                new Vector2(pts[s - 1].x, pts[s - 1].z),
                                new Vector2(pts[s].x, pts[s].z), item);
                            if (edgeDist < route.Half - .03f)
                            {
                                roadIntrusions.Add($"{item.Key} @ {item.Pos:F1} overlaps route '{route.Name}' (edgeDist={edgeDist:F2}m < routeHalf={route.Half:F2}m).");
                                hitRoad = true;
                                break;
                            }
                        }
                    }
                    if (!hitRoad)
                    {
                        for (int k = 0; k < intersectionBoxes.Count; k++)
                        {
                            if (ObbOverlapsRect(item, intersectionBoxes[k], .03f))
                            {
                                roadIntrusions.Add($"{item.Key} @ {item.Pos:F1} overlaps town intersection #{k}.");
                                break;
                            }
                        }
                    }
                }

                for (int z = 0; z < CivicAsphaltZones.Count; z++)
                {
                    var zone = CivicAsphaltZones[z];
                    if (zone.skipModel != null && item.Key == zone.skipModel) continue;
                    if (ObbOverlapsRect(item, zone.rect, .03f))
                    {
                        roadIntrusions.Add($"{item.Key} @ {item.Pos:F1} overlaps asphalt zone '{zone.label}'.");
                        break;
                    }
                }
            }

            // Check 3: ZERO object-to-object ground-level XZ clipping (spatial hash cell = 20f).
            const float cellSize = 20f;
            var grid = new Dictionary<Vector2Int, List<int>>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                PropAuditItem it = items[i];
                int x0 = Mathf.FloorToInt(it.MinX / cellSize), x1 = Mathf.FloorToInt(it.MaxX / cellSize);
                int z0 = Mathf.FloorToInt(it.MinZ / cellSize), z1 = Mathf.FloorToInt(it.MaxZ / cellSize);
                for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                {
                    var cell = new Vector2Int(cx, cz);
                    if (!grid.TryGetValue(cell, out List<int> list))
                        grid[cell] = list = new List<int>(8);
                    list.Add(i);
                }
            }

            var testedPairs = new HashSet<long>();
            foreach (List<int> bucket in grid.Values)
            {
                int n = bucket.Count;
                for (int bi = 0; bi < n; bi++)
                for (int bj = bi + 1; bj < n; bj++)
                {
                    int ia = bucket[bi], ib = bucket[bj];
                    if (ia > ib) { int tmp = ia; ia = ib; ib = tmp; }
                    long pairKey = ((long)ia << 32) | (uint)ib;
                    if (!testedPairs.Add(pairKey)) continue;

                    PropAuditItem a = items[ia], b = items[ib];
                    if (ReferenceEquals(a.Go, b.Go)) continue;
                    if (a.MaxY < b.MinY + .05f || b.MaxY < a.MinY + .05f) continue;
                    if (a.MaxX <= b.MinX + .04f || b.MaxX <= a.MinX + .04f ||
                        a.MaxZ <= b.MinZ + .04f || b.MaxZ <= a.MinZ + .04f) continue;
                    if (ObbOverlaps(a, b, .04f))
                    {
                        float d = Vector2.Distance(a.Center, b.Center);
                        overlapViolations.Add($"{a.Key} @ {a.Pos:F1} <-> {b.Key} @ {b.Pos:F1} (centerDist={d:F2}m)");
                    }
                }
            }

            if (missingColliders.Count > 0 || roadIntrusions.Count > 0 || overlapViolations.Count > 0)
            {
                var err = new StringBuilder();
                err.AppendLine($"AuditAllPropsAndColliders FAILED: missingColliders={missingColliders.Count}, roadIntrusions={roadIntrusions.Count}, groundOverlaps={overlapViolations.Count} (scanned {items.Count} placed prefabs + {harbourChecked} harbour craft).");
                void Dump(string title, List<string> list)
                {
                    if (list.Count == 0) return;
                    err.AppendLine($"--- {title} ({list.Count}) ---");
                    int lim = Mathf.Min(list.Count, 40);
                    for (int k = 0; k < lim; k++) err.AppendLine("  " + list[k]);
                    if (list.Count > lim) err.AppendLine($"  ... and {list.Count - lim} more.");
                }
                Dump("Missing/Invalid Colliders", missingColliders);
                Dump("Road / Asphalt Driveway Intrusions", roadIntrusions);
                Dump("Ground-Level XZ Clipping Pairs", overlapViolations);
                throw new InvalidOperationException(err.ToString());
            }

            report.AppendLine($"AuditAllPropsAndColliders: PASS — {items.Count}/{items.Count} placed prefabs + {harbourChecked}/{harbourChecked} harbour craft + Shoulders & CircuitFence have solid colliders; 0 road/driveway intrusions; 0 ground-level overlaps.");
        }
    }
}
