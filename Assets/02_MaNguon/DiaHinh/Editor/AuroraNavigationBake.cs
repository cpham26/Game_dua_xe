using System;
using System.Collections.Generic;
using System.IO;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraNavigationBake
    {
        internal const string Output = "Assets/09_HinhAnh/Resources/AuroraMap";
        private const int MapWidth = 2048;
        private const int MapHeight = 3072;

        private static readonly Color32 PlazaStone = new Color32(0x9E, 0x9A, 0x8C, 255);
        private static readonly Color32 ParkTurf = new Color32(0x54, 0x85, 0x4E, 255);
        private static readonly Color32 ParkingFill = new Color32(0x47, 0x50, 0x58, 255);
        private static readonly Color32 ParkingTrim = new Color32(0x6A, 0x76, 0x82, 255);
        private static readonly Color32 RoofOutline = new Color32(0x2C, 0x33, 0x39, 255);
        private static readonly Color32 LandmarkRoof = new Color32(0xD8, 0x9A, 0x62, 255);
        private static readonly Color32 GrandstandRoof = new Color32(0xC6, 0xD5, 0xE3, 255);
        private static readonly Color32 GrandstandStripe = new Color32(0xD9, 0x4B, 0x43, 255);
        private static readonly Color32 CommercialRoof = new Color32(0xC9, 0xB2, 0x93, 255);
        private static readonly Color32 ResidenceRoof = new Color32(0xC4, 0xB3, 0xA5, 255);

        private enum BuildingKind
        {
            Landmark,
            GrandstandOrPit,
            Commercial,
            Residence
        }

        private readonly struct Obb2D
        {
            internal readonly Vector2 Center;
            internal readonly Vector2 AxisU;
            internal readonly Vector2 AxisV;
            internal readonly float HalfU;
            internal readonly float HalfV;

            internal Obb2D(Vector2 center, Vector2 axisU, Vector2 axisV, float halfU, float halfV)
            {
                Center = center;
                AxisU = axisU;
                AxisV = axisV;
                HalfU = halfU;
                HalfV = halfV;
            }
        }

        private readonly struct BuildingEntry
        {
            internal readonly Transform Root;
            internal readonly BoxCollider ExplicitBox;
            internal readonly BuildingKind Kind;
            internal readonly bool IsWestStadium;

            internal BuildingEntry(Transform root, BoxCollider explicitBox, BuildingKind kind, bool isWestStadium)
            {
                Root = root;
                ExplicitBox = explicitBox;
                Kind = kind;
                IsWestStadium = isWestStadium;
            }
        }

        public static void RunBatch()
        {
            try
            {
                Build(Routes());
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        [MenuItem("Tools/Aurora Island/Bake 2D navigation")]
        private static void BuildFromMenu() => Build(Routes());

        internal static void ConfigureAirportPhoto() => ConfigureTexture("Airport", 512, true);

        internal static void Build(List<Route> roads)
        {
            Directory.CreateDirectory(Output);
            var nodes = new List<Vector2>();
            var nodeIds = new Dictionary<Vector2Int, int>();
            var edges = new HashSet<(int a, int b)>();
            var samples = new Dictionary<Route, SortedSet<float>>();
            foreach (Route road in roads) samples.Add(road, new SortedSet<float>(road.Stations));
            foreach (Route road in roads)
            foreach (var connection in road.Connections)
            {
                samples[road].Add(connection.station);
                samples[connection.other].Add(connection.otherStation);
            }

            Rect bounds = AuroraNavigationMap.AtlasBounds;
            var pixels = new Color32[MapWidth * MapHeight];
            for (int y = 0; y < MapHeight; y++)
            for (int x = 0; x < MapWidth; x++)
                pixels[y * MapWidth + x] = LandColor(new Vector2(
                    bounds.xMin + (x + .5f) * bounds.width / MapWidth,
                    bounds.yMin + (y + .5f) * bounds.height / MapHeight));

            var segments = new List<(Vector2 a, Vector2 b, Surface kind)>();
            foreach (Route road in roads)
            {
                Vector2 first = Flat(road.Positions[0]);
                Vector2 last = Flat(road.Positions[road.Positions.Length - 1]);
                Vector2 previous = RoadEnd(road, first);
                foreach (float station in samples[road])
                {
                    Vector2 point = Flat(road.At(station, out _));
                    AddSegment(previous, point, road.Kind);
                    previous = point;
                }
                AddSegment(previous, RoadEnd(road, last), road.Kind);
                foreach (var connection in road.Connections)
                    AddSegment(Flat(road.At(connection.station, out _)),
                        Flat(connection.other.At(connection.otherStation, out _)), road.Kind);
            }

            Route airportAccess = roads.Find(road => road.Name == AirportRoadName);
            if (airportAccess != null)
            {
                Vector2 curb = new Vector2(AirportX + 396f, AirportZ);
                Vector2 parking = new Vector2(AirportX + 426f, AirportZ);
                AddSegment(Flat(airportAccess.Positions[airportAccess.Positions.Length - 1]), parking, Surface.District);
                AddSegment(parking, curb, Surface.District);
                foreach (int side in new[] { -1, 1 })
                {
                    AddSegment(parking, parking + Vector2.up * (90f * side), Surface.District);
                    AddSegment(curb, curb + Vector2.up * (92f * side), Surface.District);
                }
                PaintPolyline(pixels, bounds, new Vector2(AirportX, AirportZ - 1100f),
                    new Vector2(AirportX, AirportZ + 1100f), 45f, new Color32(147, 169, 181, 255));
                PaintPolyline(pixels, bounds, new Vector2(AirportX + 150f, AirportZ - 1030f),
                    new Vector2(AirportX + 150f, AirportZ + 1030f), 23f, new Color32(96, 121, 132, 255));
                foreach (float offset in new[] { -900f, -300f, 300f, 900f })
                    PaintPolyline(pixels, bounds, new Vector2(AirportX, AirportZ + offset),
                        new Vector2(AirportX + 150f, AirportZ + offset), 23f, new Color32(96, 121, 132, 255));
                PaintPolyline(pixels, bounds, new Vector2(AirportX + 257f, AirportZ - 155f),
                    new Vector2(AirportX + 257f, AirportZ + 155f), 148f, new Color32(71, 97, 107, 255));
            }

            Scene activeScene = SceneManager.GetActiveScene();
            bool hasScene = activeScene.IsValid() && activeScene.isLoaded && activeScene.rootCount > 0;
            var plazaMeshes = new List<(Mesh mesh, Matrix4x4 matrix)>();
            var parkMeshes = new List<(Mesh mesh, Matrix4x4 matrix)>();
            var parkingMeshes = new List<(Mesh mesh, Matrix4x4 matrix)>();
            var buildings = new List<BuildingEntry>();

            if (hasScene)
            {
                CollectSceneFeatures(activeScene, plazaMeshes, parkMeshes, parkingMeshes, buildings);

                foreach (var item in plazaMeshes)
                    RasterizeMeshXZ(pixels, bounds, item.mesh, item.matrix, PlazaStone);

                foreach (var item in parkMeshes)
                    RasterizeMeshXZ(pixels, bounds, item.mesh, item.matrix, ParkTurf);

                if (parkingMeshes.Count > 0)
                    RasterizeParkingLots(pixels, bounds, parkingMeshes);
            }

            // Road hierarchy + crisp Circuit track outline drawn after terrain/plazas/parks/parking.
            foreach (var segment in segments)
                PaintPolyline(pixels, bounds, segment.a, segment.b, Stroke(segment.kind) + 11f, new Color32(11, 27, 35, 255));
            foreach (var segment in segments)
                PaintPolyline(pixels, bounds, segment.a, segment.b, Stroke(segment.kind), RoadColor(segment.kind));

            if (hasScene && buildings.Count > 0)
            {
                Route trackRoute = roads.Find(road => road.Kind == Surface.Track);
                RasterizeBuildings(pixels, bounds, buildings, trackRoute);
            }

            using (var writer = new BinaryWriter(File.Create(Output + "/Roads.bytes")))
            {
                writer.Write(AuroraNavigationMap.GraphVersion);
                writer.Write(nodes.Count);
                foreach (Vector2 node in nodes)
                {
                    writer.Write(node.x);
                    writer.Write(node.y);
                }
                writer.Write(edges.Count);
                foreach (var edge in edges)
                {
                    writer.Write(edge.a);
                    writer.Write(edge.b);
                }
            }

            var atlas = new Texture2D(MapWidth, MapHeight, TextureFormat.RGB24, false);
            atlas.SetPixels32(pixels);
            atlas.Apply(false);
            File.WriteAllBytes(Output + "/Atlas.png", atlas.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(atlas);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigureTexture("Atlas", 4096, false);
            foreach (string name in new[] { "Overview", "Town", "Pass", "Circuit", "Harbour", "Stadium", "Airport" })
                ConfigureTexture(name, 512, true);
            Debug.Log($"Aurora 2D navigation ({MapWidth}x{MapHeight}): {nodes.Count} nodes, {edges.Count} road segments, {buildings.Count} buildings baked.");

            int Node(Vector2 position)
            {
                var key = new Vector2Int(Mathf.RoundToInt(position.x * 20f), Mathf.RoundToInt(position.y * 20f));
                if (nodeIds.TryGetValue(key, out int existing)) return existing;
                int id = nodes.Count;
                nodes.Add(position);
                nodeIds.Add(key, id);
                return id;
            }

            void AddSegment(Vector2 a, Vector2 b, Surface kind)
            {
                if ((b - a).sqrMagnitude <= .0001f) return;
                int ai = Node(a), bi = Node(b);
                if (ai == bi || !edges.Add((Mathf.Min(ai, bi), Mathf.Max(ai, bi)))) return;
                segments.Add((a, b, kind));
            }
        }

        private static void CollectSceneFeatures(Scene scene,
            List<(Mesh mesh, Matrix4x4 matrix)> plazas,
            List<(Mesh mesh, Matrix4x4 matrix)> parks,
            List<(Mesh mesh, Matrix4x4 matrix)> parkings,
            List<BuildingEntry> buildings)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                Traverse(root.transform, inAirport: root.name == "Sân bay Aurora");

            void Traverse(Transform t, bool inAirport)
            {
                if (!t.gameObject.activeInHierarchy) return;
                string name = t.name;
                string prefabKey = GetPrefabAssetKey(t.gameObject);
                bool airportRoot = inAirport || name == "Sân bay Aurora";

                if (airportRoot)
                {
                    if (name == "Terminal main" || name == "Tower base" ||
                        name == "Fire and rescue" || name == "Cargo")
                    {
                        BoxCollider box = t.GetComponent<BoxCollider>();
                        if (box != null) buildings.Add(new BuildingEntry(t, box, BuildingKind.Landmark, false));
                        return;
                    }
                    if (name == "AA_Hangar" || prefabKey == "AA_Hangar")
                    {
                        buildings.Add(new BuildingEntry(t, null, BuildingKind.Landmark, false));
                        return;
                    }
                }
                else if (!string.IsNullOrEmpty(prefabKey) &&
                         TryClassifyBuildingPrefab(prefabKey, out BuildingKind kind, out bool isWestStadium))
                {
                    buildings.Add(new BuildingEntry(t, null, kind, isWestStadium));
                    return;
                }

                MeshFilter mf = t.GetComponent<MeshFilter>();
                MeshRenderer mr = t.GetComponent<MeshRenderer>();
                MeshCollider mc = t.GetComponent<MeshCollider>();

                if (airportRoot && mc != null && mc.sharedMesh != null &&
                    (name.StartsWith("Apron continuous", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith("Hangar continuous", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith("Landside continuous", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith("ServicePavement continuous", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith("PublicAccess continuous", StringComparison.OrdinalIgnoreCase)))
                {
                    plazas.Add((mc.sharedMesh, t.localToWorldMatrix));
                }
                else if (mf != null && mf.sharedMesh != null && mr != null && mr.enabled)
                {
                    string meshName = mf.sharedMesh.name;
                    string assetPath = AssetDatabase.GetAssetPath(mf.sharedMesh);
                    if (IsParkingSurface(name, meshName, assetPath))
                        parkings.Add((mf.sharedMesh, t.localToWorldMatrix));
                    else if (IsParkTurfSurface(name, meshName, assetPath, mr))
                        parks.Add((mf.sharedMesh, t.localToWorldMatrix));
                    else if (IsPlazaSurface(name, meshName, assetPath))
                        plazas.Add((mf.sharedMesh, t.localToWorldMatrix));
                }

                for (int i = 0; i < t.childCount; i++)
                    Traverse(t.GetChild(i), airportRoot);
            }
        }

        private static string GetPrefabAssetKey(GameObject go)
        {
            UnityEngine.Object src = PrefabUtility.GetCorrespondingObjectFromSource(go);
            if (src == null) return string.Empty;
            string assetPath = AssetDatabase.GetAssetPath(src);
            if (!string.IsNullOrEmpty(assetPath))
                return Path.GetFileNameWithoutExtension(assetPath);
            return src.name;
        }

        private static bool IsParkingSurface(string objName, string meshName, string assetPath)
        {
            string file = string.IsNullOrEmpty(assetPath) ? string.Empty : Path.GetFileNameWithoutExtension(assetPath);
            if (ContainsAny(objName, "Paint", "Accessible", "Piers", "Railings", "Security", "Vạch", "Ô đỗ", "Hàng rào", "Chân tường") ||
                ContainsAny(file, "Paint", "Accessible", "Piers", "Railings", "Security"))
                return false;
            return ContainsAny(objName, "WestParking", "WestNorthMallParking", "CircuitResortParking", "Mặt bãi đỗ") ||
                   ContainsAny(file, "WestParking", "WestNorthMallParking", "CircuitResortParking",
                       "AirportPublicParkingSurface", "TownFacilityParkingSurface", "CivicDrives") ||
                   ContainsAny(meshName, "WestParking", "WestNorthMallParking", "CircuitResortParking");
        }

        private static bool IsParkTurfSurface(string objName, string meshName, string assetPath, MeshRenderer mr)
        {
            string file = string.IsNullOrEmpty(assetPath) ? string.Empty : Path.GetFileNameWithoutExtension(assetPath);
            if (ContainsAny(objName, "dải phân cách", "Median", "Bó vỉa", "Vỉa hè")) return false;
            if (ContainsAny(file, "CivicGardens", "ParkTurf", "ParkLawn")) return true;
            if (ContainsAny(objName, "Thảm cỏ khu công cộng", "Thảm cỏ công viên", "ParkTurf", "ParkLawn")) return true;
            foreach (Material mat in mr.sharedMaterials)
            {
                if (mat != null && (mat.name.Contains("ParkGrass", StringComparison.OrdinalIgnoreCase) ||
                                    mat.name.Contains("ParkTurf", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
            return false;
        }

        private static bool IsPlazaSurface(string objName, string meshName, string assetPath)
        {
            string file = string.IsNullOrEmpty(assetPath) ? string.Empty : Path.GetFileNameWithoutExtension(assetPath);
            if (ContainsAny(objName, "Paint", "Vạch", "Mặt nhựa", "Vỉa hè", "Bó vỉa", "Lề sỏi", "dải phân cách")) return false;
            return ContainsAny(file, "PitApron", "WestPromenade", "WestPlatforms", "MountainOverlookPad", "TownPlots",
                       "CircuitConcourse", "CircuitResortPlaza", "WestPlaza") ||
                   ContainsAny(objName, "PitApron", "WestPromenade", "WestPlatforms", "Sân pit và khán đài",
                       "Quảng trường", "Bệ sân vận động", "Sân dừng chân Đèo Rừng Thông", "Lối vào và sân đỗ ven phố",
                       "CircuitConcourse", "Concourse", "Harbour Quay") ||
                   ContainsAny(meshName, "PitApron", "WestPromenade", "WestPlatforms", "MountainOverlookPad", "TownPlots");
        }

        private static bool TryClassifyBuildingPrefab(string prefabKey, out BuildingKind kind, out bool isWestStadium)
        {
            isWestStadium = false;
            kind = BuildingKind.Landmark;

            if (string.IsNullOrEmpty(prefabKey)) return false;
            if (prefabKey == "Palm" || prefabKey == "Pine" || prefabKey == "Park_Shade_Tree" ||
                prefabKey == "Mountain_Rock_Cluster" || prefabKey == "Street_Lamp" || prefabKey == "Bench" ||
                prefabKey == "Street_Bin" || prefabKey == "Bollard" || prefabKey == "Traffic_Signal" ||
                prefabKey == "Bus_Shelter" || prefabKey == "West_Flagpole" || prefabKey == "West_Banner_Totem" ||
                prefabKey == "Race_Barrier" || prefabKey == "Race_Start_Gantry" ||
                prefabKey == "Aurora_Airport" || prefabKey == "AA_Airliner" || prefabKey == "AA_Runway" ||
                prefabKey == "AA_Apron" || prefabKey == "AA_Service" || prefabKey == "AA_Facilities" ||
                prefabKey == "AA_Terminal" || prefabKey == "AA_Tower" ||
                prefabKey.StartsWith("Rally_", StringComparison.Ordinal) ||
                prefabKey.StartsWith("NPC_", StringComparison.Ordinal) ||
                prefabKey.StartsWith("Park_", StringComparison.Ordinal))
                return false;

            if (prefabKey == "West_Stadium")
            {
                isWestStadium = true;
                kind = BuildingKind.Landmark;
                return true;
            }

            if (prefabKey == "Race_Grandstand" || prefabKey == "Pit_Garage" ||
                ContainsAny(prefabKey, "Grandstand", "Pit_Garage", "PitGarage"))
            {
                kind = BuildingKind.GrandstandOrPit;
                return true;
            }

            if (prefabKey == "Aurora_Shopping_Mall" || prefabKey == "Bay_Convention_Center" ||
                prefabKey == "Office_Headquarters" || prefabKey == "Harbour_Terminal" ||
                prefabKey == "Race_Control_Tower" || prefabKey == "West_Sports_Arena" ||
                prefabKey == "West_Aquatic_Centre" || prefabKey == "Island_School" ||
                prefabKey == "Island_Hospital" || prefabKey == "Fire_Station" ||
                prefabKey == "Bay_Library" || prefabKey == "Mountain_Overlook_Lodge" ||
                prefabKey == "Mountain_Viewing_Deck" ||
                ContainsAny(prefabKey, "Stadium", "Arena", "Aquatic", "Shopping_Mall", "Convention",
                    "Office", "Terminal", "Control_Tower", "School", "Hospital", "Fire_Station",
                    "Library", "Lodge", "Viewing_Deck", "Museum", "Paddock_Club", "Clubhouse", "Civic"))
            {
                kind = BuildingKind.Landmark;
                return true;
            }

            if (prefabKey == "Waterfront_Hotel" || prefabKey == "Bay_Cafe" || prefabKey == "Harbour_Market" ||
                prefabKey.StartsWith("Shop_", StringComparison.Ordinal) ||
                ContainsAny(prefabKey, "Hotel", "Resort", "Cafe", "Market", "Restaurant", "Showroom", "Boutique"))
            {
                kind = BuildingKind.Commercial;
                return true;
            }

            if (prefabKey == "Coastal_Apartment_Tower" || prefabKey == "Townhouse_Teal" ||
                prefabKey == "Townhouse_Peach" || prefabKey.StartsWith("Residence_", StringComparison.Ordinal) ||
                ContainsAny(prefabKey, "Villa", "Apartment", "Townhouse", "Residence"))
            {
                kind = BuildingKind.Residence;
                return true;
            }

            return false;
        }

        private static bool ContainsAny(string text, params string[] terms)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < terms.Length; i++)
                if (text.IndexOf(terms[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static void RasterizeMeshXZ(Color32[] pixels, Rect bounds, Mesh mesh, Matrix4x4 l2w, Color32 color)
        {
            if (mesh == null || !mesh.isReadable || mesh.vertexCount == 0) return;
            Vector3[] localVerts = mesh.vertices;
            var worldVerts = new Vector3[localVerts.Length];
            for (int i = 0; i < localVerts.Length; i++)
                worldVerts[i] = l2w.MultiplyPoint3x4(localVerts[i]);

            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                int[] tris = mesh.GetTriangles(sub);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = worldVerts[tris[i]];
                    Vector3 b = worldVerts[tris[i + 1]];
                    Vector3 c = worldVerts[tris[i + 2]];
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    if (Mathf.Abs(n.y) <= .45f * n.magnitude || n.sqrMagnitude < 1e-6f) continue;
                    RasterizeTrianglePixels(pixels, bounds, new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z), color);
                }
            }
        }

        private static void RasterizeTrianglePixels(Color32[] pixels, Rect bounds, Vector2 a, Vector2 b, Vector2 c, Color32 color)
        {
            Vector2 pa = WorldToPixel(a, bounds), pb = WorldToPixel(b, bounds), pc = WorldToPixel(c, bounds);
            float area = (pb.x - pa.x) * (pc.y - pa.y) - (pb.y - pa.y) * (pc.x - pa.x);
            if (Mathf.Abs(area) < 1e-5f) return;
            if (area < 0f) { (pb, pc) = (pc, pb); area = -area; }
            float invArea = 1f / area;

            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, Mathf.Min(pb.x, pc.x))));
            int maxX = Mathf.Min(MapWidth - 1, Mathf.CeilToInt(Mathf.Max(pa.x, Mathf.Max(pb.x, pc.x))));
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, Mathf.Min(pb.y, pc.y))));
            int maxY = Mathf.Min(MapHeight - 1, Mathf.CeilToInt(Mathf.Max(pa.y, Mathf.Max(pb.y, pc.y))));

            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float px = x + .5f, py = y + .5f;
                float w0 = ((pb.x - px) * (pc.y - py) - (pb.y - py) * (pc.x - px)) * invArea;
                float w1 = ((pc.x - px) * (pa.y - py) - (pc.y - py) * (pa.x - px)) * invArea;
                float w2 = 1f - w0 - w1;
                if (w0 >= -0.002f && w1 >= -0.002f && w2 >= -0.002f)
                    pixels[y * MapWidth + x] = color;
            }
        }

        private static void RasterizeParkingLots(Color32[] pixels, Rect bounds, List<(Mesh mesh, Matrix4x4 matrix)> parkings)
        {
            var mask = new byte[MapWidth * MapHeight];
            foreach (var item in parkings)
            {
                Mesh mesh = item.mesh;
                if (mesh == null || !mesh.isReadable || mesh.vertexCount == 0) continue;
                Vector3[] localVerts = mesh.vertices;
                var worldVerts = new Vector3[localVerts.Length];
                for (int i = 0; i < localVerts.Length; i++)
                    worldVerts[i] = item.matrix.MultiplyPoint3x4(localVerts[i]);

                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    int[] tris = mesh.GetTriangles(sub);
                    for (int i = 0; i < tris.Length; i += 3)
                    {
                        Vector3 a = worldVerts[tris[i]];
                        Vector3 b = worldVerts[tris[i + 1]];
                        Vector3 c = worldVerts[tris[i + 2]];
                        Vector3 n = Vector3.Cross(b - a, c - a);
                        if (Mathf.Abs(n.y) <= .45f * n.magnitude || n.sqrMagnitude < 1e-6f) continue;

                        Vector2 pa = WorldToPixel(new Vector2(a.x, a.z), bounds);
                        Vector2 pb = WorldToPixel(new Vector2(b.x, b.z), bounds);
                        Vector2 pc = WorldToPixel(new Vector2(c.x, c.z), bounds);
                        float area = (pb.x - pa.x) * (pc.y - pa.y) - (pb.y - pa.y) * (pc.x - pa.x);
                        if (Mathf.Abs(area) < 1e-5f) continue;
                        if (area < 0f) { (pb, pc) = (pc, pb); area = -area; }
                        float invArea = 1f / area;

                        int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, Mathf.Min(pb.x, pc.x))));
                        int maxX = Mathf.Min(MapWidth - 1, Mathf.CeilToInt(Mathf.Max(pa.x, Mathf.Max(pb.x, pc.x))));
                        int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, Mathf.Min(pb.y, pc.y))));
                        int maxY = Mathf.Min(MapHeight - 1, Mathf.CeilToInt(Mathf.Max(pa.y, Mathf.Max(pb.y, pc.y))));

                        for (int y = minY; y <= maxY; y++)
                        for (int x = minX; x <= maxX; x++)
                        {
                            float px = x + .5f, py = y + .5f;
                            float w0 = ((pb.x - px) * (pc.y - py) - (pb.y - py) * (pc.x - px)) * invArea;
                            float w1 = ((pc.x - px) * (pa.y - py) - (pc.y - py) * (pa.x - px)) * invArea;
                            float w2 = 1f - w0 - w1;
                            if (w0 >= -0.002f && w1 >= -0.002f && w2 >= -0.002f)
                                mask[y * MapWidth + x] = 1;
                        }
                    }
                }
            }

            for (int y = 0; y < MapHeight; y++)
            for (int x = 0; x < MapWidth; x++)
            {
                int idx = y * MapWidth + x;
                if (mask[idx] != 0)
                {
                    pixels[idx] = ParkingFill;
                }
                else if ((x > 0 && mask[idx - 1] != 0) || (x + 1 < MapWidth && mask[idx + 1] != 0) ||
                         (y > 0 && mask[idx - MapWidth] != 0) || (y + 1 < MapHeight && mask[idx + MapWidth] != 0))
                {
                    pixels[idx] = ParkingTrim;
                }
            }
        }

        private static void RasterizeBuildings(Color32[] pixels, Rect bounds, List<BuildingEntry> buildings, Route trackRoute)
        {
            var points = new List<Vector2>(256);
            foreach (BuildingEntry entry in buildings)
            {
                if (!TryComputeBuildingObb(entry, points, out Obb2D obb)) continue;
                Color32 roofColor = entry.Kind switch
                {
                    BuildingKind.Landmark => LandmarkRoof,
                    BuildingKind.GrandstandOrPit => GrandstandRoof,
                    BuildingKind.Commercial => CommercialRoof,
                    _ => ResidenceRoof,
                };

                bool hasStripe = entry.Kind == BuildingKind.GrandstandOrPit && trackRoute != null;
                bool stripeAlongU = false;
                float stripeSign = 1f;
                if (hasStripe)
                {
                    Vector3 nearest = trackRoute.At(trackRoute.FindExactStation(obb.Center), out _);
                    Vector2 toTrack = new Vector2(nearest.x - obb.Center.x, nearest.z - obb.Center.y);
                    float dotU = Vector2.Dot(toTrack, obb.AxisU);
                    float dotV = Vector2.Dot(toTrack, obb.AxisV);
                    stripeAlongU = Mathf.Abs(dotU) >= Mathf.Abs(dotV);
                    stripeSign = (stripeAlongU ? dotU : dotV) >= 0f ? 1f : -1f;
                }

                PaintBuildingObb(pixels, bounds, obb, roofColor, hasStripe, stripeAlongU, stripeSign);

                if (entry.IsWestStadium)
                    PaintStadiumPitchOval(pixels, bounds, obb, ParkTurf);
            }
        }

        private static bool TryComputeBuildingObb(BuildingEntry entry, List<Vector2> pts, out Obb2D obb)
        {
            pts.Clear();
            if (entry.ExplicitBox != null)
            {
                BoxCollider b = entry.ExplicitBox;
                Matrix4x4 l2w = b.transform.localToWorldMatrix;
                AddLocalBoxCorners(pts, l2w, new Bounds(b.center, b.size));
            }
            else
            {
                foreach (MeshFilter mf in entry.Root.GetComponentsInChildren<MeshFilter>(false))
                {
                    if (mf.name.StartsWith("LOD1", StringComparison.Ordinal) ||
                        mf.name.StartsWith("LOD2", StringComparison.Ordinal))
                        continue;
                    MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null || !mr.enabled) continue;
                    Mesh mesh = mf.sharedMesh;
                    if (mesh == null) continue;
                    Matrix4x4 l2w = mf.transform.localToWorldMatrix;
                    if (mesh.isReadable && mesh.vertexCount > 0)
                    {
                        Vector3[] verts = mesh.vertices;
                        for (int i = 0; i < verts.Length; i++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[i]);
                            pts.Add(new Vector2(wp.x, wp.z));
                        }
                    }
                    else
                    {
                        AddLocalBoxCorners(pts, l2w, mesh.bounds);
                    }
                }

                if (pts.Count == 0)
                {
                    Renderer[] renderers = entry.Root.GetComponentsInChildren<Renderer>(false);
                    if (renderers.Length > 0)
                    {
                        Bounds combined = renderers[0].bounds;
                        for (int i = 1; i < renderers.Length; i++)
                            if (renderers[i].enabled) combined.Encapsulate(renderers[i].bounds);
                        pts.Add(new Vector2(combined.min.x, combined.min.z));
                        pts.Add(new Vector2(combined.max.x, combined.min.z));
                        pts.Add(new Vector2(combined.max.x, combined.max.z));
                        pts.Add(new Vector2(combined.min.x, combined.max.z));
                    }
                }
            }

            if (pts.Count == 0)
            {
                obb = default;
                return false;
            }
            obb = ComputeMinimumAreaObb2D(pts);
            return obb.HalfU > .01f && obb.HalfV > .01f;
        }

        private static void AddLocalBoxCorners(List<Vector2> pts, Matrix4x4 l2w, Bounds b)
        {
            Vector3 c = b.center, e = b.extents;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 wp = l2w.MultiplyPoint3x4(c + new Vector3(e.x * sx, e.y * sy, e.z * sz));
                pts.Add(new Vector2(wp.x, wp.z));
            }
        }

        private static Obb2D ComputeMinimumAreaObb2D(List<Vector2> pts)
        {
            List<Vector2> hull = ConvexHull2D(pts);
            if (hull.Count < 3)
            {
                float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                foreach (Vector2 p in pts)
                {
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                }
                return new Obb2D(new Vector2((minX + maxX) * .5f, (minY + maxY) * .5f),
                    Vector2.right, Vector2.up, Mathf.Max(.2f, (maxX - minX) * .5f), Mathf.Max(.2f, (maxY - minY) * .5f));
            }

            float bestArea = float.MaxValue;
            Vector2 bestU = Vector2.right, bestV = Vector2.up;
            float bestMinU = 0f, bestMaxU = 0f, bestMinV = 0f, bestMaxV = 0f;

            for (int i = 0; i < hull.Count; i++)
            {
                Vector2 edge = hull[(i + 1) % hull.Count] - hull[i];
                if (edge.sqrMagnitude < 1e-8f) continue;
                Vector2 u = edge.normalized;
                Vector2 v = new Vector2(-u.y, u.x);

                float minU = float.MaxValue, maxU = float.MinValue;
                float minV = float.MaxValue, maxV = float.MinValue;
                for (int j = 0; j < hull.Count; j++)
                {
                    float pu = Vector2.Dot(hull[j], u);
                    float pv = Vector2.Dot(hull[j], v);
                    if (pu < minU) minU = pu;
                    if (pu > maxU) maxU = pu;
                    if (pv < minV) minV = pv;
                    if (pv > maxV) maxV = pv;
                }
                float area = (maxU - minU) * (maxV - minV);
                if (area < bestArea)
                {
                    bestArea = area;
                    bestU = u;
                    bestV = v;
                    bestMinU = minU;
                    bestMaxU = maxU;
                    bestMinV = minV;
                    bestMaxV = maxV;
                }
            }

            Vector2 center = bestU * ((bestMinU + bestMaxU) * .5f) + bestV * ((bestMinV + bestMaxV) * .5f);
            return new Obb2D(center, bestU, bestV, (bestMaxU - bestMinU) * .5f, (bestMaxV - bestMinV) * .5f);
        }

        private static List<Vector2> ConvexHull2D(List<Vector2> pts)
        {
            var sorted = new List<Vector2>(pts);
            sorted.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));

            var hull = new List<Vector2>(32);
            for (int i = 0; i < sorted.Count; i++)
            {
                Vector2 p = sorted[i];
                if (hull.Count > 0 && (hull[hull.Count - 1] - p).sqrMagnitude < 1e-6f) continue;
                while (hull.Count >= 2 && Cross2D(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0f)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }

            int lowerCount = hull.Count + 1;
            for (int i = sorted.Count - 2; i >= 0; i--)
            {
                Vector2 p = sorted[i];
                if ((hull[hull.Count - 1] - p).sqrMagnitude < 1e-6f) continue;
                while (hull.Count >= lowerCount && Cross2D(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0f)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }

            if (hull.Count > 1) hull.RemoveAt(hull.Count - 1);
            return hull;
        }

        private static float Cross2D(Vector2 a, Vector2 b, Vector2 c) =>
            (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        private static void PaintBuildingObb(Color32[] pixels, Rect bounds, Obb2D obb, Color32 roofColor,
            bool hasStripe, bool stripeAlongU, float stripeSign)
        {
            float pxPerMeterX = MapWidth / bounds.width;
            float pxPerMeterY = MapHeight / bounds.height;
            Vector2 pCenter = WorldToPixel(obb.Center, bounds);

            Vector2 uVec = new Vector2(obb.AxisU.x * pxPerMeterX, obb.AxisU.y * pxPerMeterY);
            Vector2 vVec = new Vector2(obb.AxisV.x * pxPerMeterX, obb.AxisV.y * pxPerMeterY);
            Vector2 uDir = uVec.normalized;
            Vector2 vDir = vVec.normalized;
            float halfUPx = Mathf.Max(1.6f, obb.HalfU * uVec.magnitude);
            float halfVPx = Mathf.Max(1.6f, obb.HalfV * vVec.magnitude);

            float extentX = Mathf.Abs(uDir.x) * (halfUPx + 1.2f) + Mathf.Abs(vDir.x) * (halfVPx + 1.2f);
            float extentY = Mathf.Abs(uDir.y) * (halfUPx + 1.2f) + Mathf.Abs(vDir.y) * (halfVPx + 1.2f);
            int minX = Mathf.Max(0, Mathf.FloorToInt(pCenter.x - extentX));
            int maxX = Mathf.Min(MapWidth - 1, Mathf.CeilToInt(pCenter.x + extentX));
            int minY = Mathf.Max(0, Mathf.FloorToInt(pCenter.y - extentY));
            int maxY = Mathf.Min(MapHeight - 1, Mathf.CeilToInt(pCenter.y + extentY));

            float stripeEdgeHalf = stripeAlongU ? halfUPx : halfVPx;
            float stripeThickness = Mathf.Clamp(stripeEdgeHalf * .42f, .9f, 1.35f);

            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                Vector2 d = new Vector2(x + .5f, y + .5f) - pCenter;
                float su = Vector2.Dot(d, uDir);
                float sv = Vector2.Dot(d, vDir);
                float outside = Mathf.Max(Mathf.Abs(su) - halfUPx, Mathf.Abs(sv) - halfVPx);
                if (outside > 1.0f) continue;
                if (outside > 0f)
                {
                    pixels[y * MapWidth + x] = RoofOutline;
                    continue;
                }

                if (hasStripe)
                {
                    float signedAlongTrackAxis = stripeAlongU ? su * stripeSign : sv * stripeSign;
                    if (signedAlongTrackAxis >= stripeEdgeHalf - stripeThickness)
                    {
                        pixels[y * MapWidth + x] = GrandstandStripe;
                        continue;
                    }
                }
                pixels[y * MapWidth + x] = roofColor;
            }
        }

        private static void PaintStadiumPitchOval(Color32[] pixels, Rect bounds, Obb2D obb, Color32 pitchColor)
        {
            float pxPerMeterX = MapWidth / bounds.width;
            float pxPerMeterY = MapHeight / bounds.height;
            Vector2 pCenter = WorldToPixel(obb.Center, bounds);

            Vector2 uVec = new Vector2(obb.AxisU.x * pxPerMeterX, obb.AxisU.y * pxPerMeterY);
            Vector2 vVec = new Vector2(obb.AxisV.x * pxPerMeterX, obb.AxisV.y * pxPerMeterY);
            Vector2 uDir = uVec.normalized;
            Vector2 vDir = vVec.normalized;
            float rx = Mathf.Max(2.2f, obb.HalfU * uVec.magnitude * .58f);
            float ry = Mathf.Max(1.8f, obb.HalfV * vVec.magnitude * .54f);

            float extentX = Mathf.Abs(uDir.x) * (rx + 1f) + Mathf.Abs(vDir.x) * (ry + 1f);
            float extentY = Mathf.Abs(uDir.y) * (rx + 1f) + Mathf.Abs(vDir.y) * (ry + 1f);
            int minX = Mathf.Max(0, Mathf.FloorToInt(pCenter.x - extentX));
            int maxX = Mathf.Min(MapWidth - 1, Mathf.CeilToInt(pCenter.x + extentX));
            int minY = Mathf.Max(0, Mathf.FloorToInt(pCenter.y - extentY));
            int maxY = Mathf.Min(MapHeight - 1, Mathf.CeilToInt(pCenter.y + extentY));

            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                Vector2 d = new Vector2(x + .5f, y + .5f) - pCenter;
                float u = Vector2.Dot(d, uDir) / rx;
                float v = Vector2.Dot(d, vDir) / ry;
                float r2 = u * u + v * v;
                if (r2 <= 1.0f)
                    pixels[y * MapWidth + x] = pitchColor;
                else if (r2 <= 1.18f)
                    pixels[y * MapWidth + x] = RoofOutline;
            }
        }

        private static Vector2 WorldToPixel(Vector2 point, Rect bounds) =>
            new Vector2((point.x - bounds.xMin) * MapWidth / bounds.width,
                (point.y - bounds.yMin) * MapHeight / bounds.height);

        private static Vector2 Flat(Vector3 p) => new Vector2(p.x, p.z);

        private static Vector2 RoadEnd(Route road, Vector2 point)
        {
            // The road meshes stop at curb lines. Join their centerlines inside each paved intersection.
            if (road.Walkway)
                return Mathf.Abs(road.Positions[0].x - road.Positions[1].x) > .1f
                    ? new Vector2(Nearest(StreetsX, point.x), point.y)
                    : new Vector2(point.x, Nearest(StreetsZ, point.y));
            if (Mathf.Abs(point.y - StreetsZ[2]) < .1f &&
                (Mathf.Abs(point.x - StreetsX[0]) < HalfWidth(NorthSouth(0)) + 2f ||
                 Mathf.Abs(point.x - StreetsX[5]) < HalfWidth(NorthSouth(5)) + 2f))
                return new Vector2(Nearest(StreetsX, point.x), StreetsZ[2]);
            return point;
        }

        private static float Nearest(float[] values, float position)
        {
            float best = values[0];
            foreach (float value in values)
                if (Mathf.Abs(position - value) < Mathf.Abs(position - best)) best = value;
            return best;
        }

        private static Color32 LandColor(Vector2 p)
        {
            float shore = Coast(p);
            if (shore < 0f)
            {
                if (shore > -.003f) return new Color32(67, 114, 120, 255);
                if (shore > -.030f) return new Color32(29, 69, 82, 255);
                if (shore > -.080f) return new Color32(23, 54, 69, 255);
                return new Color32(16, 38, 53, 255);
            }
            if (shore < .008f) return new Color32(83, 121, 118, 255);
            if (AirportClearing(p) && Mathf.Abs(p.y - AirportZ) <= 1195f)
                return new Color32(54, 77, 72, 255);

            if (p.x > -3330f && p.x < -2515f && p.y > -225f && p.y < 292f)
            {
                Vector2 stadium = p - WestStadium;
                float bowl = new Vector2(stadium.x / 105f, stadium.y / 81f).sqrMagnitude;
                if (bowl < 1f)
                    return bowl < .38f ? new Color32(69, 109, 90, 255) : new Color32(136, 167, 168, 255);
                if (Mathf.Abs(p.y - 144f) < 41f &&
                    (Mathf.Abs(p.x + 3076f) < 55f || Mathf.Abs(p.x + 2722f) < 53f))
                    return new Color32(105, 136, 145, 255);
                if (Mathf.Abs(p.y - WestHomesZ) is > 20f and < 43f && p.x is > -3050f and < -2770f)
                    return Mathf.Repeat(p.x + 3039f, 39f) < 15f ? new Color32(109, 117, 119, 255) : new Color32(54, 77, 76, 255);
                return p.y > 52f ? new Color32(48, 75, 80, 255) : new Color32(44, 70, 68, 255);
            }

            if (p.x > StreetsX[0] - 130f && p.x < StreetsX[5] + 145f &&
                p.y > StreetsZ[0] - 125f && p.y < StreetsZ[4] + 130f)
            {
                float fromX = Mathf.Abs(p.x - Nearest(StreetsX, p.x));
                float fromZ = Mathf.Abs(p.y - Nearest(StreetsZ, p.y));
                if (fromX > 34f && fromZ > 34f)
                {
                    bool park = (p.x > 2015f && p.x < 2300f && p.y > -450f && p.y < -244f) ||
                        (p.x > 3120f && p.y > 150f && p.y < 370f);
                    if (park) return new Color32(44, 83, 74, 255);
                    return new Color32(66, 83, 89, 255);
                }
                return new Color32(48, 64, 74, 255);
            }

            float elevation = NaturalHeight(p);
            float level = Mathf.Floor(elevation / 65f) / 7f;
            Color32 land = Color.Lerp(new Color32(34, 63, 62, 255), new Color32(94, 122, 108, 255), level);
            if (elevation > 67f && Mathf.Repeat(elevation, 65f) < 2.8f)
                return Color.Lerp((Color)land, new Color32(125, 155, 134, 255), .22f);
            return land;
        }

        private static float Stroke(Surface kind)
        {
            if (IsBoulevard(kind)) return 29f;
            return kind switch
            {
                Surface.Pit => 10f,
                Surface.Track => 26f,
                Surface.Dirt => 22f,
                _ => 29f,
            };
        }

        private static Color32 RoadColor(Surface kind)
        {
            if (IsBoulevard(kind)) return new Color32(186, 211, 211, 255);
            return kind switch
            {
                Surface.Pit => new Color32(135, 159, 166, 255),
                Surface.Dirt => new Color32(195, 152, 117, 255),
                Surface.Track => new Color32(163, 162, 197, 255),
                _ => new Color32(186, 211, 211, 255),
            };
        }

        private static void PaintPolyline(Color32[] pixels, Rect bounds, Vector2 a, Vector2 b, float width, Color32 color)
        {
            Vector2 start = WorldToPixel(a, bounds), end = WorldToPixel(b, bounds);
            Vector2 direction = end - start;
            float radius = width * .5f * MapWidth / bounds.width;
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.x, end.x) - radius - 1f));
            int maxX = Mathf.Min(MapWidth - 1, Mathf.CeilToInt(Mathf.Max(start.x, end.x) + radius));
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.y, end.y) - radius - 1f));
            int maxY = Mathf.Min(MapHeight - 1, Mathf.CeilToInt(Mathf.Max(start.y, end.y) + radius));
            float inverseLength = 1f / direction.sqrMagnitude;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                Vector2 offset = new Vector2(x + .5f, y + .5f) - start;
                float t = Mathf.Clamp01(Vector2.Dot(offset, direction) * inverseLength);
                float coverage = Mathf.Clamp01(radius + .45f - (offset - t * direction).magnitude);
                if (coverage > 0f) pixels[y * MapWidth + x] = Color32.Lerp(pixels[y * MapWidth + x], color, coverage);
            }
        }

        private static void ConfigureTexture(string name, int size, bool compress)
        {
            if (AssetImporter.GetAtPath(Output + "/" + name + ".png") is not TextureImporter importer) return;
            importer.maxTextureSize = size;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.textureCompression = compress ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
    }
}
