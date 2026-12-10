using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    internal static partial class AuroraTownTrafficAuthoring
    {
        private const string NetworkName = "Bến xe và các tuyến buýt Đảo Aurora";
        private const string Kit = "Assets/05_DiaHinh/Art/";
        private const string ApronPath = "Assets/05_DiaHinh/Baked/TransitDepotApron.asset";
        private const float PlatformWidth = 3.25f;
        private const float PlatformLength = 11f;
        private const float PlatformOffset = .64f;
        private static Material SurfaceMaterial(string name) =>
            AssetDatabase.LoadAssetAtPath<Material>(AuroraEnvironmentArt.Materials + "/" + name + ".mat");

        internal static void InstallTransit(Scene scene, List<Route> routes)
        {
            var roots = scene.GetRootGameObjects();
            var traffic = roots.SelectMany(r => r.GetComponentsInChildren<AuroraStreetTraffic>()).Single();
            var old = roots.SingleOrDefault(r => r.name == NetworkName);
            if (old) Object.DestroyImmediate(old);
            var network = new GameObject(NetworkName).transform;
            SceneManager.MoveGameObjectToScene(network.gameObject, scene);
            var vehicleAccess = new TransitVehicleAccess(scene);
            var transforms = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>()).ToArray();
            var legacy = transforms.Where(t => t.name == "Bus_Shelter" && PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject))
                .OrderBy(t => t.GetSiblingIndex()).ToArray();
            var panels = transforms.Where(t => t.name == "ShelterSolar" && t.parent && t.parent.name == "Mái trạm xe buýt").ToList();
            var roofs = new Transform[legacy.Length];
            for (int i = 0; i < legacy.Length && panels.Count > 0; i++)
            {
                roofs[i] = panels.OrderBy(p => (p.position - legacy[i].position).sqrMagnitude).First();
                panels.Remove(roofs[i]);
            }
            var terrain = transforms.Select(t => t.GetComponent<Terrain>()).First(t => t);
            var city = routes[2];
            Vector3 depot = ChooseDepot(terrain, city);
            var depotVisual = Model("IslandFurnishings/TransitDepot", network, depot, Quaternion.identity, true);
            depotVisual.name = "Nhà ga ngoài phố ven vịnh";
            MakeApron(network, city, depot);
            var service = Enumerable.Range(1, 3).Select(i => ServiceRoute(i, routes, depot)).ToArray();
            var visits = service.Select(_ => new List<(float, AuroraBusStop)>()).ToArray();
            foreach (var l in service) l.Measure();
            Physics.SyncTransforms();
            int used = 0;
            var reservedSites = new List<Vector3>();
            for (int i = 0; i < 3; i++)
            {
                Vector3 center = depot + new Vector3(0, 0, 13 - i * 14);
                var station = Stop(network, "Bến trung chuyển · A0" + (i + 1), i + 1, center + new Vector3(1, .16f, -3.45f), Vector3.right, true);
                visits[i].Add((Project(service[i], center, Vector3.right, out _), station));
            }
            void Site(string name, int line, Vector3 hint, Vector3 direction, Vector2? urbanFrontage = null)
            {
                var lane = service[line - 1];
                float s = Project(lane, hint, direction, out var miss);
                if (miss > 28) throw new InvalidDataException("Stop is off route: " + name + " " + miss);
                // Look along the frontage for an open strip, clear of doorways, other props and crossings.
                int searchSteps = urbanFrontage.HasValue ? Mathf.CeilToInt((urbanFrontage.Value.y - urbanFrontage.Value.x) / 2f) : 71;
                foreach (float platformLength in new[] { PlatformLength, 8.6f })
                for (int k = 0; k < searchSteps; k++)
                {
                    float ds = (k + 1) / 2 * 4f * (k % 2 == 0 ? -1 : 1);
                    float st = Mathf.Repeat(s + ds, lane.Length);
                    Vector3 bus = lane.At(st, out var along);
                    if (urbanFrontage is Vector2 frontage && (bus.x < frontage.x || bus.x > frontage.y)) continue;
                    along = Vector3.ProjectOnPlane(along, Vector3.up).normalized;
                    if (Vector3.Dot(along, direction) < .88f || lane.gates.Any(g =>
                        Vector3.Distance(bus, lane.points[g.entryPoint]) < 32 || Vector3.Distance(bus, lane.points[g.exitPoint]) < 32)) continue;
                    Vector3 right = Vector3.Cross(Vector3.up, along);
                    Vector3 platform = bus + right * 4.15f;
                    float ground = terrain.SampleHeight(platform) + terrain.transform.position.y;
                    if (ground > bus.y + .23f) continue;
                    platform.y = bus.y + .18f;
                    var heading = Quaternion.LookRotation(along);
                    if (reservedSites.Any(p => (p - platform).sqrMagnitude < 22f * 22f)) continue;
                    if (vehicleAccess.OverlapsPlatform(platform, heading, platformLength)) continue;
                    if (Blocked(platform + right * 1.3f, heading, new Vector3(1.55f, .9f, platformLength * .5f - .1f))) continue;
                    if (urbanFrontage.HasValue && Blocked(platform + right * 8.3f, heading, new Vector3(6.8f, 1.3f, 3.2f), true)) continue;
                    var stop = Stop(network, name, line, platform, along, false);
                    reservedSites.Add(platform);
                    var front = Quaternion.LookRotation(-right);
                    Vector3 pos = platform + right * 1.0f + along * 1.4f;
                    Block(stop.transform, "Sân chờ", new Vector3(PlatformOffset, -.33f, 0), new Vector3(PlatformWidth, .66f, platformLength),
                        SurfaceMaterial("AR_pavement_151056a"));
                    var paint = SurfaceMaterial("AR_YellowPaint_2de1fc0");
                    Block(stop.transform, "Dải an toàn", new Vector3(-.79f, .006f, 0), new Vector3(.12f, .012f, platformLength - .4f), paint, false);
                    Transform shelter;
                    if (used < legacy.Length)
                    {
                        shelter = legacy[used];
                        var source = PrefabUtility.GetCorrespondingObjectFromSource(shelter.gameObject);
                        shelter.SetPositionAndRotation(pos, front * source.transform.localRotation);
                    }
                    else shelter = Model("Bus_Shelter", stop.transform, pos, front, true);
                    float top = shelter.GetComponentsInChildren<Renderer>().Max(r => r.bounds.max.y);
                    Vector3 panelPos = new Vector3(pos.x, top, pos.z);
                    if (used < legacy.Length && roofs[used]) roofs[used].SetPositionAndRotation(panelPos, front);
                    else Model("IslandFurnishings/ShelterSolar", stop.transform, panelPos, front, false);
                    used++;
                    var codes = new List<string>();
                    for (int i = 0; i < service.Length; i++)
                    {
                        float at = Project(service[i], bus, along, out float off);
                        if (off < 1.6f)
                        {
                            visits[i].Add((at + .90f, stop));
                            codes.Add("A0" + (i + 1));
                        }
                    }
                    stop.servedLines = string.Join(" · ", codes);
                    Sign(stop.transform, stop.servedLines + "\n" + name);
                    Physics.SyncTransforms();
                    return;
                }
                Debug.Log("TRANSIT frontage reserved, omitted " + name);
            }
            for (int block = 0; block < 5; block++)
            {
                string[] names = { "Cửa ngõ thành phố", "Công viên Trung tâm", "Phố thương mại", "Quảng trường", "Phố cảng" };
                float x = StreetsX[block] + 64f;
                var frontage = new Vector2(StreetsX[block] - 80f, StreetsX[block + 1] + 80f);
                Site(names[block] + " · Đông", 1, new Vector3(x, Town, -210 - OuterLaneCenter), Vector3.right, frontage);
                Site(names[block] + " · Tây", 1, new Vector3(StreetsX[block + 1] - 66, Town, -210 + OuterLaneCenter), Vector3.left, frontage);
            }
            void OnRoad(string name, int line, Route road, float station, int dir)
            {
                Vector3 center = road.At(station, out var right);
                Site(name, line, center + right * (OuterLaneCenter * dir), Vector3.Cross(right, Vector3.up).normalized * dir);
            }
            var ring = routes.Find(r => r.Kind == Surface.CoastalRing);
            var west = routes.Find(r => r.Name == "Đường ngang Tây Vịnh");
            var airport = routes.Find(r => r.Name == AirportRoadName);
            OnRoad("Bến phà Aurora", 1, routes[5], routes[5].Distance - 58, 1);
            OnRoad("Vịnh Đông Bắc", 2, ring, ring.FindStation(Point(4400, 3100)), 1);
            OnRoad("Bãi biển phía Bắc", 2, ring, ring.FindStation(Point(1074, 6393)), 1);
            OnRoad("Mũi Tây Bắc", 2, ring, ring.FindStation(Point(-3206, 5116)), 1);
            OnRoad("Cửa ngõ Tây Vịnh", 2, west, west.FindStation(Point(-3770, 0)), 1);
            OnRoad("Khu thể thao Tây Vịnh", 2, west, west.FindStation(Point(-3000, 0)), 1);
            OnRoad("Nhà vườn Tây Vịnh", 2, west, west.FindStation(Point(-2570, 0)), 1);
            OnRoad("Đại lộ sân bay", 3, airport, airport.Distance * .44f, 1);
            OnRoad("Cửa ngõ nhà ga hàng không", 3, airport, airport.Distance - 90, 1);
            OnRoad("Bờ biển Đông Nam", 3, ring, ring.FindStation(Point(2913, -4648)), -1);
            OnRoad("Bãi biển phía Nam", 3, ring, ring.FindStation(Point(0, -7398)), -1);
            OnRoad("Lối vào trường đua", 3, routes[0], routes[0].FindStation(Point(-880, -4150)) + 75, 1);
            if (used < legacy.Length || visits.Any(v => v.Count < 4)) throw new InvalidDataException("Insufficient accessible stops: " + used);
            VerifyTransitAccess(network, vehicleAccess);
            for (int i = 0; i < service.Length; i++) BakeStops(service[i], visits[i]);
            var regular = traffic.BakedLanes.Where(l => l.serviceLine == 0).ToList();
            foreach (var l in regular)
            {
                if (l.walking) continue;
                l.gates = l.gates.Where(g => !g.busStop).ToArray();
                int pos = l.label.LastIndexOf("Làn ", StringComparison.Ordinal);
                l.laneFromMedian = pos >= 0 && char.IsDigit(l.label[pos + 4]) ? l.label[pos + 4] - '0' :
                    l.label.Contains("Buýt") ? 4 : l.label.StartsWith("Liên vùng Bắc") ? 1 : l.label.StartsWith("Liên vùng Nam") ? 2 : 0;
            }
            regular.AddRange(service);
            traffic.SetBakedLanes(regular.ToArray());
            EditorUtility.SetDirty(traffic);
            Debug.Log($"TRANSIT: {used} roadside stops + 3 depot platforms, {string.Join("/", visits.Select(v => v.Count))} calls; depot {depot}");
        }

        private static bool Blocked(Vector3 p, Quaternion rotation, Vector3 extent, bool buildingsOnly = false)
        {
            var colliders = Physics.OverlapBox(p + Vector3.up * (extent.y + .25f), extent, rotation, ~0, QueryTriggerInteraction.Ignore);
            foreach (var c in colliders)
            {
                if (c is TerrainCollider) continue;
                var root = PrefabUtility.GetNearestPrefabInstanceRoot(c.gameObject);
                if (root && (root.name == "Bus_Shelter" || root.name == "ShelterSolar")) continue;
                if (buildingsOnly && (!root || !root.GetComponentsInChildren<Renderer>().Any(r => r.bounds.size.y > 2.9f &&
                    Mathf.Max(r.bounds.size.x, r.bounds.size.z) > 5f) || root.name.Contains("Tree") || root.name == "Palm")) continue;
                return true;
            }
            return false;
        }

        private static AuroraBusStop Stop(Transform parent, string label, int line, Vector3 p, Vector3 dir, bool depot)
        {
            var obj = new GameObject(label);
            obj.transform.SetParent(parent, false); obj.transform.SetPositionAndRotation(p, Quaternion.LookRotation(dir));
            var stop = obj.AddComponent<AuroraBusStop>();
            stop.stopName = label; stop.depot = depot; stop.firstLine = line;
            return stop;
        }
        private static Transform Model(string key, Transform parent, Vector3 p, Quaternion yaw, bool solid)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + key + ".fbx");
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            instance.transform.SetPositionAndRotation(p, yaw * model.transform.localRotation);
            if (solid)
                foreach (var f in instance.GetComponentsInChildren<MeshFilter>()) f.gameObject.AddComponent<MeshCollider>().sharedMesh = f.sharedMesh;
            return instance.transform;
        }
        private static GameObject Block(Transform parent, string name, Vector3 p, Vector3 size, Material material, bool solid = true)
        {
            var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obj.name = name; obj.transform.SetParent(parent, false); obj.transform.localPosition = p; obj.transform.localScale = size;
            obj.GetComponent<Renderer>().sharedMaterial = material;
            if (!solid) Object.DestroyImmediate(obj.GetComponent<Collider>());
            return obj;
        }
        private static void Sign(Transform root, string name)
        {
            var metal = SurfaceMaterial("AR_hardware_608cb27");
            Block(root, "Cột biển", new Vector3(.95f, 1.45f, -3.5f), new Vector3(.10f, 2.9f, .10f), metal);
            Block(root, "Biển tuyến", new Vector3(.93f, 2.58f, -3.5f), new Vector3(.11f, .68f, 2.55f), SurfaceMaterial("AR_navy_57c5f2e"));
            var t = new GameObject("Tên điểm dừng").AddComponent<TextMesh>();
            t.transform.SetParent(root, false); t.transform.localPosition = new Vector3(.865f, 2.58f, -3.5f);
            t.transform.localRotation = Quaternion.Euler(0, 90, 0); t.anchor = TextAnchor.MiddleCenter; t.alignment = TextAlignment.Center;
            t.fontSize = 48; t.characterSize = .047f; t.text = name; t.color = Color.white;
            var renderer = t.GetComponent<Renderer>(); renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Vector3 label = renderer.localBounds.size;
            t.transform.localScale = Vector3.one * Mathf.Min(2.38f / Mathf.Max(.01f, label.x), .59f / Mathf.Max(.01f, label.y));
        }
        private static Vector3 ChooseDepot(Terrain terrain, Route city)
        {
            float best = float.MaxValue; Vector3 site = default;
            for (float x = 1180; x <= 1510; x += 30)
            {
                float road = city.At(city.FindStation(Point(x, -210)), out _).y, highest = road;
                if (Blocked(new Vector3(x, road, -268), Quaternion.identity, new Vector3(83, 4, 32))) continue;
                for (float dx = -95; dx <= 95; dx += 5)
                    for (float z = -298; z <= -228; z += 5)
                        highest = Mathf.Max(highest, terrain.SampleHeight(new Vector3(x + dx, 0, z)) + terrain.transform.position.y);
                if (highest - road < best) { best = highest - road; site = new Vector3(x, highest + .23f, -258); }
            }
            if (best > 3.6f) throw new InvalidDataException("No level depot parcel, fill height " + best);
            return site;
        }
        private static void MakeApron(Transform parent, Route city, Vector3 depot)
        {
            var verts = new List<Vector3>(); var tris = new List<int>();
            const int cols = 44, rows = 32;
            for (int j = 0; j <= rows; j++) for (int i = 0; i <= cols; i++)
            {
                float x = -110 + i * 5f;
                float entrance = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(64, 81, Mathf.Abs(x)));
                float edge = -210 - Mathf.Lerp(19.85f, 14.8f, entrance);
                Vector3 p = new Vector3(depot.x + x, 0, Mathf.Lerp(edge, -302, j / (float)rows));
                p.y = ApronHeight(p, city, depot) + .002f;
                verts.Add(p - depot);
                if (i == cols || j == rows) continue;
                int k = j * (cols + 1) + i;
                tris.AddRange(new[] { k, k + 1, k + cols + 1, k + 1, k + cols + 2, k + cols + 1 });
            }
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(ApronPath);
            if (!mesh) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh, ApronPath); } else mesh.Clear();
            mesh.name = "Transit depot pavement"; mesh.SetVertices(verts); mesh.SetTriangles(tris, 0);
            mesh.SetUVs(0, verts.Select(v => new Vector2(v.x, v.z) * .35f).ToList()); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            var o = new GameObject("Sân đỗ xe buýt"); o.transform.SetParent(parent, false); o.transform.position = depot;
            o.AddComponent<MeshFilter>().sharedMesh = mesh; o.AddComponent<MeshRenderer>().sharedMaterial = SurfaceMaterial("AR_Asphalt_b226dc5");
            o.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        public static void InstallBusNetworkBatch()
        {
            try
            {
                var scene = EditorSceneManager.OpenScene("Assets/01_Canh/AuroraIsland.unity");
                InstallTransit(scene, Routes());
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save bus network.");
                AssetDatabase.SaveAssets();
                EditorApplication.Exit(0);
            }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        internal static void VerifyTransitAccess(Scene scene)
        {
            var network = scene.GetRootGameObjects().Single(root => root.name == NetworkName).transform;
            VerifyTransitAccess(network, new TransitVehicleAccess(scene));
        }

        private static void VerifyTransitAccess(Transform network, TransitVehicleAccess access)
        {
            foreach (var stop in network.GetComponentsInChildren<AuroraBusStop>())
            {
                if (stop.depot) continue;
                float length = stop.transform.Find("Sân chờ").localScale.z;
                if (access.OverlapsPlatform(stop.transform.position, stop.transform.rotation, length))
                    throw new InvalidDataException("Bus platform obstructs vehicle access: " + stop.stopName);
            }
        }

        private sealed class TransitVehicleAccess
        {
            private readonly List<(Vector3 a, Vector3 b, Vector3 c, Bounds bounds)> triangles = new();
            private static readonly HashSet<string> AccessMeshes = new()
            {
                "AsphaltMesh", "AirportAccessMesh", "CivicDrives", "TownFacilityParkingSurface",
                "WestParking", "CircuitResortParkingSurface", "AirportPublicParkingSurface"
            };

            internal TransitVehicleAccess(Scene scene)
            {
                // Some painted driveways are part of a separate mesh with no collider.
                foreach (var filter in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MeshFilter>()))
                {
                    var mesh = filter.sharedMesh;
                    if (!mesh || !AccessMeshes.Contains(Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(mesh)))) continue;
                    var vertices = mesh.vertices;
                    var indices = mesh.triangles;
                    var matrix = filter.transform.localToWorldMatrix;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        Vector3 a = matrix.MultiplyPoint3x4(vertices[indices[i]]);
                        Vector3 b = matrix.MultiplyPoint3x4(vertices[indices[i + 1]]);
                        Vector3 c = matrix.MultiplyPoint3x4(vertices[indices[i + 2]]);
                        if (Mathf.Abs(Vector3.Cross(b - a, c - a).y) < .001f) continue;
                        var bounds = new Bounds(a, Vector3.zero);
                        bounds.Encapsulate(b);
                        bounds.Encapsulate(c);
                        triangles.Add((a, b, c, bounds));
                    }
                }
            }

            internal bool OverlapsPlatform(Vector3 position, Quaternion heading, float length)
            {
                Vector3 center = position + heading * new Vector3(PlatformOffset, 0f, 0f);
                var half = new Vector2(PlatformWidth * .5f + .35f, length * .5f + 1.25f);
                Vector3 right = heading * Vector3.right;
                Vector3 forward = heading * Vector3.forward;
                var search = new Bounds(center, new Vector3(
                    2f * (Mathf.Abs(right.x) * half.x + Mathf.Abs(forward.x) * half.y),
                    3f,
                    2f * (Mathf.Abs(right.z) * half.x + Mathf.Abs(forward.z) * half.y)));
                Vector2 Local(Vector3 p) => new(Vector3.Dot(p - center, right), Vector3.Dot(p - center, forward));
                foreach (var triangle in triangles)
                {
                    if (!search.Intersects(triangle.bounds)) continue;
                    Vector2 a = Local(triangle.a), b = Local(triangle.b), c = Local(triangle.c);
                    if (!Separated(Vector2.right, a, b, c, half) && !Separated(Vector2.up, a, b, c, half) &&
                        !Separated(Vector2.Perpendicular(b - a), a, b, c, half) &&
                        !Separated(Vector2.Perpendicular(c - b), a, b, c, half) &&
                        !Separated(Vector2.Perpendicular(a - c), a, b, c, half))
                        return true;
                }
                return false;
            }

            private static bool Separated(Vector2 axis, Vector2 a, Vector2 b, Vector2 c, Vector2 half)
            {
                float reach = Mathf.Abs(axis.x) * half.x + Mathf.Abs(axis.y) * half.y;
                float pa = Vector2.Dot(axis, a), pb = Vector2.Dot(axis, b), pc = Vector2.Dot(axis, c);
                return Mathf.Min(pa, Mathf.Min(pb, pc)) > reach || Mathf.Max(pa, Mathf.Max(pb, pc)) < -reach;
            }
        }
    }
}
