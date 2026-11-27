// Installed only in an isolated fixture by Run-AuroraFullAudit.ps1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraMapAudit
    {
        private static readonly List<string> Lines = new List<string>();
        private static int failures;

        public static void RunBuildBatch()
        {
            Lines.Clear();
            failures = 0;
            try
            {
                string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
                Check(scenes.Length == 2 && scenes.All(File.Exists), "Both enabled game scenes are present");
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    target = BuildTarget.StandaloneWindows64,
                    locationPathName = "AuditBuild/Aurora.exe",
                    options = BuildOptions.Development
                });
                Check(report.summary.result == BuildResult.Succeeded && report.summary.totalErrors == 0,
                    "Windows player build: " + report.summary.result + "; errors: " + report.summary.totalErrors);
                Lines.Add("Build warnings: " + report.summary.totalWarnings);
                foreach (string warning in report.steps.SelectMany(step => step.messages)
                    .Where(message => message.type == LogType.Warning).Select(message => message.content).Distinct())
                    Lines.Add("WARNING: " + warning);
            }
            catch (Exception error)
            {
                Check(false, "Unhandled player build exception: " + error);
            }
            Lines.Insert(0, "Outcome: " + (failures == 0 ? "PASS" : "FAIL"));
            File.WriteAllLines("AuroraBuildAudit.txt", Lines);
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        public static void RunBatch()
        {
            Lines.Clear();
            failures = 0;
            try
            {
                Scene scene = EditorSceneManager.OpenScene("Assets/01_Canh/AuroraIsland.unity", OpenSceneMode.Single);
                Physics.SyncTransforms();
                AuditScene(scene);
                Type roadbedRegression = typeof(AuroraMapAudit).Assembly.GetType(
                    "TeslaRoadster.EditorTools.AuroraRoadbedCoverageRegression", true);
                Lines.Add((string)roadbedRegression.GetMethod("Run").Invoke(null, null));
                Type junctionRegression = typeof(AuroraMapAudit).Assembly.GetType(
                    "TeslaRoadster.EditorTools.AuroraPassJunctionRegression", true);
                Lines.Add((string)junctionRegression.GetMethod("Run").Invoke(null, null));
                AuditRoads();
                CaptureRoadViews();
            }
            catch (Exception error)
            {
                Check(false, "Unhandled map audit exception: " + error);
            }
            Lines.Insert(0, "Outcome: " + (failures == 0 ? "PASS" : "FAIL"));
            string report = Path.GetFullPath("AuroraMapAudit.txt");
            File.WriteAllLines(report, Lines);
            Debug.Log("Map audit report: " + report);
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        private static void AuditScene(Scene scene)
        {
            int objects = 0, missingScripts = 0, invalidTransforms = 0;
            int invalidMeshes = 0, missingMaterials = 0, emptyMeshColliders = 0;
            int terrains = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                {
                    objects++;
                    missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject);
                    if (!Finite(item.position) || !Finite(item.lossyScale)) invalidTransforms++;
                    MeshFilter filter = item.GetComponent<MeshFilter>();
                    if (filter != null && (filter.sharedMesh == null || filter.sharedMesh.vertexCount == 0))
                    {
                        invalidMeshes++;
                        Detail(invalidMeshes, "Empty visual mesh: " + PathOf(item));
                    }
                    Renderer renderer = item.GetComponent<Renderer>();
                    if (renderer != null && renderer.enabled && item.gameObject.activeInHierarchy)
                    {
                        foreach (Material material in renderer.sharedMaterials)
                            if (material == null || material.shader == null)
                            {
                                missingMaterials++;
                                Detail(missingMaterials, "Missing material/shader: " + PathOf(item));
                            }
                    }
                    MeshCollider collider = item.GetComponent<MeshCollider>();
                    if (collider != null && collider.enabled && item.gameObject.activeInHierarchy && collider.sharedMesh == null)
                    {
                        emptyMeshColliders++;
                        Detail(emptyMeshColliders, "Empty mesh collider: " + PathOf(item));
                    }
                    Terrain terrain = item.GetComponent<Terrain>();
                    if (terrain != null && terrain.enabled && terrain.terrainData != null)
                    {
                        terrains++;
                        TerrainCollider terrainCollider = terrain.GetComponent<TerrainCollider>();
                        Check(terrainCollider != null && terrainCollider.enabled && terrainCollider.terrainData == terrain.terrainData,
                            "Terrain has an enabled collider matching its height data");
                    }
                }
            }
            Check(objects > 100 && terrains > 0, "Loaded authored island with terrain (" + objects + " objects)");
            Check(missingScripts == 0, "Missing script components: " + missingScripts);
            Check(invalidTransforms == 0, "Non-finite transforms: " + invalidTransforms);
            Check(invalidMeshes == 0, "Missing/empty visual meshes: " + invalidMeshes);
            Check(missingMaterials == 0, "Missing renderer materials/shaders: " + missingMaterials);
            Check(emptyMeshColliders == 0, "Enabled mesh colliders without meshes: " + emptyMeshColliders);
        }

        private static void AuditRoads()
        {
            List<Route> routes = Routes();
            var hits = new RaycastHit[64];
            var overlaps = new Collider[64];
            int samples = 0, noSurface = 0, obstructed = 0, terrainInterference = 0, raisedRoads = 0;
            int openLoops = 0, invalidGrades = 0;
            float worstGrade = 0f;
            Terrain[] terrains = Terrain.activeTerrains;
            foreach (Route route in routes)
            {
                // Walkway marks streets with sidewalks; those are still drivable roads.
                if (route.Closed && Vector3.Distance(route.Positions[0], route.Positions[route.Positions.Length - 1]) > .05f)
                {
                    openLoops++;
                    Detail(openLoops, "Unclosed road loop: " + route.Name);
                }
                for (int i = 1; i < route.Positions.Length; i++)
                {
                    float grade = Mathf.Abs(route.Positions[i].y - route.Positions[i - 1].y) /
                        Mathf.Max(.001f, route.Stations[i] - route.Stations[i - 1]);
                    worstGrade = Mathf.Max(grade, worstGrade);
                    if (!Finite(route.Positions[i]) || grade > .108f) invalidGrades++;
                }
                for (float station = .35f; station < route.Distance - .25f; station += SampleStep(route, station))
                {
                    Vector3 center = route.At(station, out Vector3 right);
                    for (int lane = -1; lane <= 1; lane++)
                    {
                        Vector3 point = center + right * (lane * route.Half * .5f);
                        samples++;
                        int count = Physics.RaycastNonAlloc(point + Vector3.up * 2f, Vector3.down, hits, 4f,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        bool supported = false;
                        float raisedBy = 0f;
                        for (int i = 0; i < count; i++)
                        {
                            if (!IsRoadSurface(hits[i].collider)) continue;
                            if (Mathf.Abs(hits[i].point.y - point.y) < .35f) supported = true;
                            if (hits[i].point.y > point.y + .35f)
                                raisedBy = Mathf.Max(raisedBy, hits[i].point.y - point.y);
                        }
                        if (raisedBy > 0f)
                        {
                            raisedRoads++;
                            Detail(raisedRoads, $"Raised overlapping road: {route.Name}, station {station:F1}, lane {lane}, {point}, delta {raisedBy:F3}");
                        }
                        if (!supported)
                        {
                            noSurface++;
                            Detail(noSurface, $"Missing road support: {route.Name}, station {station:F1}, lane {lane}, {point}");
                        }
                        foreach (Terrain terrain in terrains)
                        {
                            Vector3 local = point - terrain.transform.position;
                            Vector3 size = terrain.terrainData.size;
                            if (local.x < 0f || local.z < 0f || local.x > size.x || local.z > size.z) continue;
                            float height = terrain.SampleHeight(point) + terrain.transform.position.y;
                            if (height > point.y + .04f)
                            {
                                terrainInterference++;
                                Detail(terrainInterference, $"Terrain above road: {route.Name}, station {station:F1}, lane {lane}, gap {point.y - height:F3}");
                            }
                        }
                        int obstacles = Physics.OverlapCapsuleNonAlloc(point + Vector3.up * .8f,
                            point + Vector3.up * 1.15f, .38f, overlaps,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        for (int i = 0; i < obstacles; i++)
                        {
                            Collider obstacle = overlaps[i];
                            if (IsRoadSurface(obstacle) || obstacle is TerrainCollider || obstacle.attachedRigidbody != null) continue;
                            obstructed++;
                            Detail(obstructed, $"Road obstacle: {route.Name}, station {station:F1}, lane {lane}, {PathOf(obstacle.transform)}");
                            break;
                        }
                    }
                }
            }
            Lines.Add("Road routes: " + routes.Count + "; physical lane samples: " + samples);
            Check(openLoops == 0, "Unclosed road loops: " + openLoops);
            Check(invalidGrades == 0, $"Invalid road samples/grades: {invalidGrades}; maximum grade {worstGrade:P2}");
            Check(noSurface == 0, "Road samples without authored collision support: " + noSurface);
            Check(raisedRoads == 0, "Raised road surfaces crossing driving lanes: " + raisedRoads);
            Check(terrainInterference == 0, "Terrain protrusions above road lanes: " + terrainInterference);
            Check(obstructed == 0, "Static obstacles intersecting driving lanes: " + obstructed);
        }

        private static bool IsRoadSurface(Collider collider)
        {
            for (Transform item = collider.transform; item != null; item = item.parent)
                if (item.name == "Mặt nhựa và nút giao" || item.name == "Mặt đèo đất nện" ||
                    item.name == AirportRoadName || item.name == "Vùng thoát hiểm nhựa trường đua") return true;
            return false;
        }

        private static float SampleStep(Route route, float station)
        {
            foreach (float junction in route.Junctions)
                if (Mathf.Abs(station - junction) < 25f) return 1f;
            return 7f;
        }

        private static void CaptureRoadViews()
        {
            string directory = Path.GetFullPath("MapAuditViews");
            Directory.CreateDirectory(directory);
            List<Route> routes = Routes();
            var host = new GameObject("Isolated audit camera") { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = host.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 64f;
            camera.nearClipPlane = .15f;
            camera.farClipPlane = 6000f;
            camera.clearFlags = CameraClearFlags.Skybox;
            RenderTexture target = RenderTexture.GetTemporary(1280, 720, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Texture2D image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                Shot("01-Town", routes.Find(route => route.Name == "Đường phố Đông–Tây 3.3"), .5f);
                Shot("02-MountainPass", routes.Find(route => route.Kind == Surface.Dirt), .42f);
                Shot("03-CircuitPit", routes.Find(route => route.Kind == Surface.Pit), .45f);
                Shot("04-CoastalJunction", routes.Find(route => route.Name == AirportRoadName), .01f);
                Shot("05-AirportArrival", routes.Find(route => route.Name == AirportRoadName), .98f);
                Route trunk = routes[0];
                Shot("06-PassSouthJunction", trunk, trunk.FindExactStation(Point(-1080f, 3770f)) / trunk.Distance);
                Shot("07-PassNorthJunction", trunk, trunk.FindExactStation(Point(-1900f, 5350f)) / trunk.Distance);
                Lines.Add("Rendered map views: " + directory);
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(host);
            }

            void Shot(string name, Route route, float fraction)
            {
                if (route == null) throw new InvalidOperationException("Missing camera route for " + name);
                Vector3 point = route.At(route.Distance * fraction, out Vector3 right);
                Vector3 direction = Vector3.Cross(right, Vector3.up).normalized;
                camera.transform.position = point - direction * 32f + right * 14f + Vector3.up * 19f;
                camera.transform.LookAt(point + direction * 30f + Vector3.up * 1f);
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), image.EncodeToPNG());
            }
        }

        private static bool Finite(Vector3 point) =>
            !float.IsNaN(point.x) && !float.IsInfinity(point.x) &&
            !float.IsNaN(point.y) && !float.IsInfinity(point.y) &&
            !float.IsNaN(point.z) && !float.IsInfinity(point.z);

        private static string PathOf(Transform item) => item.parent == null ? item.name : PathOf(item.parent) + "/" + item.name;
        private static void Detail(int count, string message) { if (count <= 16) Lines.Add("DETAIL: " + message); }
        private static void Check(bool passed, string message)
        {
            Lines.Add((passed ? "PASS: " : "FAIL: ") + message);
            if (!passed) failures++;
        }
    }
}
