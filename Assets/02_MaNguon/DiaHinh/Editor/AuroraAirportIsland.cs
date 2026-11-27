using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using static TeslaRoadster.EditorTools.AuroraIslandRoadMesh;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraAirportIsland
    {
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";
        private const string Baked = "Assets/05_DiaHinh/Baked/";
        private const string AirportPrefab = AuroraAirportImporter.Folder + "/Prefabs/Aurora_Airport.prefab";
        private const string AirportName = "Sân bay Aurora";

        [MenuItem("Aurora/Airport/Place airport into Aurora Island")]
        public static void ApplyFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Apply(null);
        }

        public static void RunBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                int option = Array.IndexOf(args, "-auroraAirportIslandOutput");
                if (option < 0 || option + 1 >= args.Length)
                    throw new ArgumentException("Missing -auroraAirportIslandOutput");
                Apply(args[option + 1]);
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static void Apply(string output)
        {
            Scene scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject[] roots = scene.GetRootGameObjects();
            GameObject airport = roots.FirstOrDefault(root => root.name == AirportName);
            Terrain terrain = roots.Select(root => root.GetComponent<Terrain>()).FirstOrDefault(item => item != null);
            if (terrain == null) throw new InvalidOperationException("Aurora Island terrain was not found.");

            List<Route> routes = Routes();
            Route access = routes.Single(route => route.Name == AirportRoadName);
            Transform roads = roots.Single(root => root.name == "Mạng đường").transform;
            var report = new StringBuilder("Sân bay Aurora · kiểm tra tích hợp trong bản đồ\n");
            if (airport == null)
            {
                GradeSite(terrain, routes, access);
                Strands tracks = BuildRoadStrands(routes);
                UpdateRoads(roads, tracks);
                AuroraIslandAuthoring.BakeAirportGuardrails(tracks, roads);
                airport = PlaceAirport(scene, terrain, access, report);
            }

            AuroraIslandAuthoring.ConfigureTerrainSurface(terrain);
            AuroraRoadSurfaceBake.UnifyMaterials(roads, airport.transform);
            AuroraRoadSurfaceBake.RaiseVerges(terrain, roads, airport.transform, routes);
            AuroraRoadPaintBake.Fit(roads, terrain, airport.transform);
            ValidateIsland(airport.transform, terrain, access, report);
            ValidatePublicSidewalks(roads, access, report);
            AuroraNavigationBake.Build(routes);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Failed to save AuroraIsland.");
            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(output))
            {
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                airport = scene.GetRootGameObjects().Single(root => root.name == AirportName);
                Directory.CreateDirectory(output);
                CaptureViews(airport.transform, output);
                File.Copy(Path.Combine(output, "03-Nha-ga-va-bai-xe.png"), AuroraNavigationBake.Output + "/Airport.png", true);
                AssetDatabase.ImportAsset(AuroraNavigationBake.Output + "/Airport.png", ImportAssetOptions.ForceSynchronousImport);
                AuroraNavigationBake.ConfigureAirportPhoto();
                File.WriteAllText(Path.Combine(output, "Airport-Island-Validation.txt"), report.ToString());
                AssetDatabase.SaveAssets();
            }
            Debug.Log(report.ToString());
        }

        internal static GameObject PlaceAirport(Scene scene, Terrain terrain, Route access, StringBuilder report)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AirportPrefab);
            if (!prefab) throw new InvalidOperationException("Build the Aurora airport kit before baking the island.");
            var airport = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            airport.name = AirportName;
            var axes = airport.GetComponentsInChildren<Transform>(true);
            if (!axes.Any(item => item.name == "AA_Facilities"))
                throw new InvalidOperationException("Rebuild the prepared airport assets to add the facilities.");
            Vector3 origin = axes.Single(item => item.name == "AA_Runway_Origin").position;
            Vector3 east = axes.Single(item => item.name == "AA_Runway_AxisX").position - origin;
            float yaw = Vector3.SignedAngle(east, Vector3.right, Vector3.up);
            airport.transform.SetPositionAndRotation(new Vector3(AirportX, AirportLevel, AirportZ), Quaternion.AngleAxis(yaw, Vector3.up));

            int removed = ClearScenery(scene, access);
            int parked = PlaceParkingVehicles(airport.transform);
            int planted = PlantPublicVerge(airport.transform, terrain, access);
            report.AppendLine($"Runway origin {AirportX:F0}, {AirportLevel:F1}, {AirportZ:F0}; airport access {access.Distance:F0} m.");
            report.AppendLine($"Cleared {removed} old props; public zone has {parked} parked vehicles and {planted} trees.");
            return airport;
        }

        private static void GradeSite(Terrain terrain, List<Route> routes, Route access)
        {
            TerrainData data = terrain.terrainData;
            int resolution = data.heightmapResolution;
            float dx = data.size.x / (resolution - 1);
            float dz = data.size.z / (resolution - 1);
            Vector3 origin = terrain.transform.position;
            int x0 = Mathf.FloorToInt((AirportX - 310f - origin.x) / dx);
            int x1 = Mathf.CeilToInt((AirportRingJunction.x + 100f - origin.x) / dx);
            int z0 = Mathf.FloorToInt((AirportZ - 1400f - origin.z) / dz);
            int z1 = Mathf.CeilToInt((AirportZ + 1400f - origin.z) / dz);
            float[,] heights = data.GetHeights(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            var roadbed = new Roadbed(routes);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(origin.x + x * dx, origin.z + z * dz);
                if (AirportGroundWeight(p) <= 0f && AccessDistanceSq(p, access) > 68f * 68f) continue;
                heights[z - z0, x - x0] = Mathf.Clamp01((roadbed.HeightAt(p) - origin.y) / data.size.y);
            }
            data.SetHeights(x0, z0, heights);
            terrain.Flush();
            EditorUtility.SetDirty(data);
        }

        private static float AccessDistanceSq(Vector2 p, Route access)
        {
            Vector3 nearest = access.At(access.FindExactStation(p), out _);
            return (p - new Vector2(nearest.x, nearest.z)).sqrMagnitude;
        }

        private static int ClearScenery(Scene scene, Route access)
        {
            int removed = 0;
            foreach (GameObject scenery in scene.GetRootGameObjects())
            {
                if (scenery.name != "Rặng cây và mỏm đá các miền đảo" && scenery.name != "Cảnh quan vành đai ven biển") continue;
                Transform[] props = scenery.GetComponentsInChildren<Transform>(true)
                    .Where(item => PrefabUtility.GetOutermostPrefabInstanceRoot(item.gameObject) == item.gameObject).ToArray();
                foreach (Transform prop in props)
                {
                    var point = new Vector2(prop.position.x, prop.position.z);
                    if (!AirportClearing(point, 12f) && AccessDistanceSq(point, access) >= 26f * 26f) continue;
                    Object.DestroyImmediate(prop.gameObject);
                    removed++;
                }
            }
            return removed;
        }

        private static int PlaceParkingVehicles(Transform airport)
        {
            string[] names = { "Sedan", "Suv", "Taxi" };
            GameObject[] models = names.Select(name => AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/03_Xe/Resources/AuroraTraffic/" + name + ".fbx")).Where(model => model != null).ToArray();
            if (models.Length == 0) return 0;
            Transform parking = new GameObject("Xe đỗ khu nhà ga").transform;
            parking.SetParent(airport, false);
            int placed = 0;
            foreach (int side in new[] { -1, 1 })
            foreach (int row in new[] { 22, 47, 72, 97 })
            foreach (float x in new[] { 473f, 501f, 537f })
            {
                if ((row + (int)x + side) % 5 == 0) continue;
                var car = new GameObject("Xe đỗ " + (placed + 1));
                car.transform.SetParent(parking, false);
                car.transform.SetPositionAndRotation(new Vector3(AirportX + x, AirportLevel, AirportZ + side * row),
                    Quaternion.Euler(0f, side > 0 ? 0f : 180f, 0f));
                PrefabUtility.InstantiatePrefab(models[placed % models.Length], car.transform);
                Renderer[] renderers = car.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0) { Object.DestroyImmediate(car); continue; }
                Bounds bounds = renderers[0].bounds;
                foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
                if (bounds.size.y > bounds.size.z * .8f || bounds.size.z < 2.5f)
                    throw new InvalidOperationException("A parked vehicle did not import upright: " + models[placed % models.Length].name);
                Vector3 lift = Vector3.up * (AirportLevel + .03f - bounds.min.y);
                car.transform.position += lift;
                var box = car.AddComponent<BoxCollider>();
                box.center = car.transform.InverseTransformPoint(bounds.center + lift);
                box.size = bounds.size * .92f;
                car.isStatic = true;
                placed++;
            }
            return placed;
        }

        private static int PlantPublicVerge(Transform airport, Terrain terrain, Route access)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/05_DiaHinh/Art/Park_Shade_Tree.fbx");
            if (!model) return 0;
            Transform garden = new GameObject("Cây khu nhà ga và đường dẫn").transform;
            garden.SetParent(airport, false);
            int placed = 0;
            foreach (int side in new[] { -1, 1 })
            {
                foreach (float z in new[] { 29f, 103f })
                    Plant(new Vector3(AirportX + 446f, AirportLevel + .30f, AirportZ + side * z), .42f);
                for (float beforeEnd = 32f; beforeEnd < 625f; beforeEnd += 24f)
                {
                    float station = access.Distance - beforeEnd - (side > 0 ? 8f : 0f);
                    Vector3 p = access.At(station, out Vector3 right);
                    p += right * (side * (access.Half + SidewalkWidth + 5f + 6f * Mathf.PerlinNoise(station * .018f, side + 2f)));
                    p.y = terrain.SampleHeight(p) + terrain.transform.position.y - .05f;
                    Plant(p, .75f + .18f * Mathf.PerlinNoise(station * .035f, 5f));
                }
            }
            return placed;

            void Plant(Vector3 point, float scale)
            {
                var anchor = new GameObject("Cây " + (placed + 1));
                anchor.transform.SetParent(garden, false);
                anchor.transform.position = point;
                anchor.transform.rotation = Quaternion.Euler(0f, placed * 43f, 0f);
                anchor.transform.localScale = Vector3.one * scale;
                PrefabUtility.InstantiatePrefab(model, anchor.transform);
                anchor.isStatic = true;
                var trunk = anchor.AddComponent<CapsuleCollider>();
                trunk.radius = .28f;
                trunk.height = 3.8f;
                trunk.center = Vector3.up * 1.9f;
                placed++;
            }
        }

        private static Strands BuildRoadStrands(List<Route> routes)
        {
            var tracks = new Strands();
            foreach (Route route in routes)
            {
                tracks.SurfaceGeometry(route);
                tracks.Mark(route);
            }
            tracks.TownIntersections();
            return tracks;
        }

        private static void UpdateRoads(Transform roads, Strands tracks)
        {
            string scratch = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "AirportRoadBakeScratch"));
            if (string.IsNullOrEmpty(scratch)) throw new InvalidOperationException("Could not create temporary road meshes.");
            try
            {
                Replace(tracks.Asphalt, "Mặt nhựa và nút giao", "Asphalt", true);
                Replace(tracks.Gravel, "Lề sỏi và đất", "Shoulders", true);
                Replace(tracks.White, "Vạch trắng · phân làn, mép và vạch dừng", "WhitePaint", false);
                Replace(tracks.Yellow, "Vạch vàng · tim đường hai chiều", "YellowPaint", false);
                Replace(tracks.Red, "Gờ cua đỏ trường đua", "RaceRed", false);
                Replace(tracks.HighwayGuardrail, "Hộ lan thép hai bên tuyến đường", "HighwayGuardrail", false, optional: true);
                Replace(tracks.HighwayGuardrailCollision, AuroraIslandAuthoring.HighwayGuardrailCollisionName, "HighwayGuardrailCollision", true, optional: true);
                tracks.AirportAccess.Save(AirportRoadName, Baked + "AirportAccessMesh.asset", roads,
                    roads.Find("Mặt nhựa và nút giao").GetComponent<MeshRenderer>().sharedMaterial, true);
            }
            finally
            {
                AssetDatabase.DeleteAsset(scratch);
            }

            void Replace(Geometry geometry, string name, string id, bool solid, bool optional = false)
            {
                Transform old = roads.Find(name);
                if (!old)
                {
                    if (optional) return;
                    throw new InvalidOperationException("Could not find road mesh " + name);
                }
                var existing = old.GetComponentsInChildren<MeshFilter>(true).ToDictionary(filter => filter.name);
                var renderer = old.GetComponent<MeshRenderer>();
                Material material = renderer ? renderer.sharedMaterial : null;
                string assetPath = Baked + id + "Mesh.asset";
                GameObject generated = geometry.Save(name, scratch + "/" + id + ".asset", null, material, false);
                if (generated == null)
                {
                    if (optional)
                    {
                        foreach (MeshFilter obsolete in existing.Values)
                            if (obsolete.sharedMesh) Object.DestroyImmediate(obsolete.sharedMesh, true);
                        Object.DestroyImmediate(old.gameObject);
                        return;
                    }
                    throw new InvalidOperationException("Generated empty road mesh for " + name);
                }
                TileRoadDetails(generated, id);
                foreach (MeshFilter fresh in generated.GetComponentsInChildren<MeshFilter>())
                {
                    if (existing.Remove(fresh.name, out MeshFilter target))
                    {
                        Mesh mesh = target.sharedMesh;
                        string assetName = mesh.name;
                        EditorUtility.CopySerialized(fresh.sharedMesh, mesh);
                        mesh.name = assetName;
                        EditorUtility.SetDirty(mesh);
                    }
                    else
                    {
                        var section = new GameObject(fresh.name);
                        section.transform.SetParent(old, false);
                        section.isStatic = true;
                        section.layer = fresh.gameObject.layer;
                        if (material) section.AddComponent<MeshRenderer>().sharedMaterial = material;
                        target = section.AddComponent<MeshFilter>();
                        Mesh mesh = Object.Instantiate(fresh.sharedMesh);
                        mesh.name = fresh.sharedMesh.name;
                        AssetDatabase.AddObjectToAsset(mesh, assetPath);
                        target.sharedMesh = mesh;
                    }
                    if (!solid) continue;
                    var collider = target.GetComponent<MeshCollider>();
                    if (!collider) collider = target.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = null;
                    collider.sharedMesh = target.sharedMesh;
                }
                foreach (MeshFilter obsolete in existing.Values)
                {
                    if (obsolete.transform == old) throw new InvalidOperationException("Missing primary road section " + name);
                    Mesh mesh = obsolete.sharedMesh;
                    Object.DestroyImmediate(obsolete.gameObject);
                    Object.DestroyImmediate(mesh, true);
                }
                Object.DestroyImmediate(generated);
            }
        }

        private static void ValidatePublicSidewalks(Transform roads, Route access, StringBuilder report)
        {
            if (roads.Find(AuroraIslandAuthoring.AirportGuardrailName) ||
                roads.Find(AuroraIslandAuthoring.AirportGuardrailCollisionName))
                throw new InvalidOperationException("Unexpected steel guardrails found on airport access road.");
            Transform sidewalks = roads.Find("Vỉa hè đường công cộng");
            if (!sidewalks) throw new InvalidOperationException("Missing public roadside sidewalks.");
            int checks = 0;
            float offset = access.Half + SidewalkWidth * .5f;
            for (float s = 46f; s < access.Distance - 28f; s += 8f)
            {
                Vector3 center = access.At(s, out Vector3 right);
                foreach (int side in new[] { -1, 1 })
                {
                    Vector3 probe = center + right * (side * offset);
                    bool found = false;
                    foreach (RaycastHit hit in Physics.RaycastAll(probe + Vector3.up * 1.0f, Vector3.down, 1.6f,
                        ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (hit.collider.transform.IsChildOf(sidewalks) &&
                            Mathf.Abs(hit.point.y - (probe.y + .13f)) < .15f)
                        {
                            found = true;
                            break;
                        }
                    }
                    if (!found)
                        throw new InvalidOperationException($"Missing or misplaced airport PublicSidewalk at station {s:F1}, side {side}.");
                    checks++;
                }
            }
            report.AppendLine($"PASS · {checks} PublicSidewalk probes outside the 8-lane airport access road (0 guardrails).");
        }

        private static void ValidateIsland(Transform airport, Terrain terrain, Route access, StringBuilder report)
        {
            Physics.SyncTransforms();
            int pavement = 0, road = 0, platform = 0;
            for (int station = -1095; station <= 1095; station += 30)
            foreach (float offset in new[] { -18f, 0f, 18f })
                Pavement(AirportX + offset, AirportZ + station);
            foreach (float along in new[] { -1012f, -900f, -300f, 0f, 300f, 900f, 1012f })
                Pavement(AirportX + 150f, AirportZ + along);
            foreach (float x in new[] { 395f, 403f, 415f, 426f, 454f, 485f, 550f, 599f, 601f, 607f })
                Pavement(AirportX + x, AirportZ);
            foreach (int side in new[] { -1, 1 })
            {
                Pavement(AirportX + 426f, AirportZ + side * 72);
                Pavement(AirportX + 523f, AirportZ + side * 54);
                foreach (float z in new[] { 32f, 75f })
                foreach (float x in new[] { 405f, 413f, 417f })
                    Pavement(AirportX + x, AirportZ + side * z, .12f);
                foreach (float x in new[] { 435f, 501f, 566f })
                    Pavement(AirportX + x, AirportZ + side * 10f, .12f);
                foreach (float x in new[] { -120f, -40f, 70f, 520f, 620f })
                foreach (float z in new[] { 450f, 900f, 1175f })
                {
                    float y = terrain.SampleHeight(new Vector3(AirportX + x, 0f, AirportZ + side * z)) + terrain.transform.position.y;
                    if (Mathf.Abs(y - (AirportLevel - .25f)) > .38f)
                        throw new InvalidOperationException($"Airfield grading error at {x}, {side * z}: {y:F2}.");
                    platform++;
                }
            }
            for (float x = 570f; x <= 610f; x += .5f)
            foreach (float z in new[] { -5f, -2.5f, 0f, 2.5f, 5f })
            {
                var lane = new Vector3(AirportX + x, AirportLevel + .85f, AirportZ + z);
                if (Physics.CheckBox(lane, new Vector3(.28f, .70f, .25f), Quaternion.identity,
                        ~0, QueryTriggerInteraction.Ignore))
                    throw new InvalidOperationException($"The airport entrance sign or its base blocks a lane at {lane}.");
            }
            for (float s = 0f; s <= access.Distance; s += 5f)
            {
                Vector3 center = access.At(s, out Vector3 right);
                Vector3 forward = Vector3.Cross(right, Vector3.up);
                foreach (int side in new[] { -1, 1 })
                for (int laneIdx = 0; laneIdx < BoulevardLanesPerDirection; laneIdx++)
                {
                    Vector3 p = center + right * (side * BoulevardLaneCenter(laneIdx));
                    if (Physics.CheckBox(p + Vector3.up * .82f, new Vector3(1.10f, .43f, .9f),
                        Quaternion.LookRotation(forward), ~0, QueryTriggerInteraction.Ignore))
                        throw new InvalidOperationException($"An obstacle blocks access lane {side * (laneIdx + 1)} at station {s:F1}.");
                    if (!Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 2.3f, ~0, QueryTriggerInteraction.Ignore) ||
                        !(hit.collider is MeshCollider) || Mathf.Abs(hit.point.y - p.y) > .20f)
                        throw new InvalidOperationException($"No usable asphalt at access road station {s:F1}, lane {side * (laneIdx + 1)}: {hit.collider}.");
                    road++;
                }
            }
            report.AppendLine($"PASS · {pavement} runway, taxiway and landside collision probes.");
            report.AppendLine($"PASS · {road} wheel-height probes along all 8 access road lanes, through the coastal junction and PublicAccess transition.");
            report.AppendLine($"PASS · {platform} grade probes around the site.");
            report.AppendLine("PASS · All four shuttle shelters have solid sidewalks and both lanes are clear by the sign.");
            report.AppendLine("PASS · Airport prefab, parked aircraft and public road connected to AuroraIsland.");

            void Pavement(float x, float z, float lift = 0f)
            {
                float level = AirportLevel + lift;
                Vector3 p = new Vector3(x, level + 1f, z);
                if (!Physics.Raycast(p, Vector3.down, out RaycastHit hit, 1.18f, ~0, QueryTriggerInteraction.Ignore) ||
                    !(hit.collider is MeshCollider) || !hit.collider.transform.IsChildOf(airport) || Mathf.Abs(hit.point.y - level) > .08f)
                    throw new InvalidOperationException("Airport pavement is obstructed or unsupported at " + p);
                pavement++;
            }
        }

        private static void CaptureViews(Transform airport, string output)
        {
            Light sun = RenderSettings.sun;
            Quaternion orientation = sun ? sun.transform.rotation : Quaternion.identity;
            float shadowDistance = QualitySettings.shadowDistance;
            var host = new GameObject("Airport photo camera");
            Camera camera = host.AddComponent<Camera>();
            camera.nearClipPlane = 1.1f;
            camera.farClipPlane = 11800f;
            camera.fieldOfView = 50f;
            camera.clearFlags = CameraClearFlags.Skybox;
            var target = RenderTexture.GetTemporary(1800, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(1800, 1080, TextureFormat.RGB24, false);
            try
            {
                QualitySettings.shadowDistance = 550f;
                if (sun) sun.transform.rotation = Quaternion.Euler(48f, 3f, 0f);
                Shot("01-Toan-canh-san-bay.png", new Vector3(1740f, 1360f, 1570f), new Vector3(310f, 8f, -20f));
                Shot("02-San-do-va-may-bay.png", new Vector3(88f, 70f, -232f), new Vector3(294f, 9f, 18f));
                if (sun) sun.transform.rotation = Quaternion.Euler(46f, -112f, 0f);
                Shot("03-Nha-ga-va-bai-xe.png", new Vector3(617f, 46f, 120f), new Vector3(399f, 8f, 10f));
                Shot("04-Duong-bang.png", new Vector3(-72f, 19f, -1148f), new Vector3(26f, 1.7f, -680f));
                Shot("05-Duong-vao-san-bay.png", new Vector3(684f, 9f, 14f), new Vector3(448f, 4f, 0f), checkRoad: true);
                Shot("06-Khu-cuu-ho-va-hau-can.png", new Vector3(422f, 66f, -423f), new Vector3(263f, 7f, -170f));
            }
            finally
            {
                if (sun) sun.transform.rotation = orientation;
                QualitySettings.shadowDistance = shadowDistance;
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(host);
            }

            void Shot(string name, Vector3 localCamera, Vector3 localTarget, bool checkRoad = false)
            {
                camera.transform.position = airport.position + localCamera;
                camera.transform.LookAt(airport.position + localTarget);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0f, 0f, image.width, image.height), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(output, name), image.EncodeToPNG());
                if (checkRoad && SurfaceBrightness(640f, HalfWidth(Surface.District) + SidewalkWidth + 2.5f) - SurfaceBrightness(640f, 3.125f) < .12f)
                    throw new InvalidOperationException("The photographed airport access surface does not contrast with its grass verge.");
            }

            float SurfaceBrightness(float x, float z)
            {
                Vector3 position = airport.position + new Vector3(x, 4f, z);
                if (!Physics.Raycast(position, Vector3.down, out RaycastHit surface, 8f, ~0, QueryTriggerInteraction.Ignore))
                    throw new InvalidOperationException("Missing surface for airport access rendering check.");
                Vector3 pixel = camera.WorldToScreenPoint(surface.point);
                return image.GetPixel(Mathf.Clamp(Mathf.RoundToInt(pixel.x), 0, image.width - 1),
                    Mathf.Clamp(Mathf.RoundToInt(pixel.y), 0, image.height - 1)).grayscale;
            }
        }
    }
}
