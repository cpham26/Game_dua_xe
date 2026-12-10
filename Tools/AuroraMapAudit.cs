// Installed only in an isolated fixture by Run-AuroraFullAudit.ps1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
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

        public static void RunExportBatch()
        {
            Lines.Clear();
            failures = 0;
            try
            {
                string marker = Path.Combine(AuroraWindowsExporter.ProjectRoot, "AuroraFullAudit.fixture");
                if (!File.Exists(marker)) throw new InvalidOperationException("Run the export audit only in a disposable fixture.");

                bool rejectsAssets = false;
                try { AuroraWindowsExporter.CreateOutputDirectory(Application.dataPath); }
                catch (InvalidOperationException) { rejectsAssets = true; }
                Check(rejectsAssets, "The exporter rejects an output path inside Assets");

                string probe = Path.Combine(AuroraWindowsExporter.DefaultOutputParent, "FolderAllocationProbe");
                string first = AuroraWindowsExporter.CreateOutputDirectory(probe);
                string second = AuroraWindowsExporter.CreateOutputDirectory(probe);
                Check(first != second && Directory.Exists(first) && Directory.Exists(second),
                    "Multiple exports keep separate output directories");

                BuildReport report = AuroraWindowsExporter.Build(AuroraWindowsExporter.DefaultOutputParent, out string folder);
                Check(report.summary.result == BuildResult.Succeeded && report.summary.totalErrors == 0,
                    "Release export: " + report.summary.result + "; errors: " + report.summary.totalErrors);
                Lines.Add("Build warnings: " + report.summary.totalWarnings);
                Check((report.summary.options & BuildOptions.Development) == 0, "The exporter produces a release player");
                string executable = Path.Combine(folder, AuroraWindowsExporter.ExecutableName);
                string data = Path.Combine(folder, Path.GetFileNameWithoutExtension(executable) + "_Data");
                Check(File.Exists(executable) && File.Exists(Path.Combine(folder, "UnityPlayer.dll")) && Directory.Exists(data),
                    "The executable, UnityPlayer.dll, and game data are packaged together");
                Texture2D artwork = AssetDatabase.LoadAssetAtPath<Texture2D>(AuroraWindowsExporter.IconPath);
                Texture2D[] windowsIcons = PlayerSettings.GetIcons(NamedBuildTarget.Standalone, IconKind.Application);
                Check(artwork != null && artwork.width == artwork.height && windowsIcons.Length > 0 &&
                    windowsIcons.All(icon => icon == artwork), "The exporter assigns the square Aurora artwork to every Windows application icon size");
                Lines.Add("Executable: " + executable);
            }
            catch (Exception error)
            {
                Check(false, "Windows export exception: " + error);
            }
            Lines.Insert(0, "Outcome: " + (failures == 0 ? "PASS" : "FAIL"));
            File.WriteAllLines("AuroraExportAudit.txt", Lines);
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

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
                AuditBoulevards(scene);
                AuditRoadPaint(scene);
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
                        Check(terrain.drawHeightmap && terrain.drawInstanced && terrain.materialTemplate != null &&
                            terrain.materialTemplate.enableInstancing,
                            "Terrain and its material declare the instanced renderer before building a player");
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
            float[] boulevardLanes = Enumerable.Range(0, BoulevardLanesPerDirection)
                .SelectMany(lane => new[] { -BoulevardLaneCenter(lane), BoulevardLaneCenter(lane) }).ToArray();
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
                float[] laneOffsets = IsBoulevard(route.Kind) ? boulevardLanes : new[] { -route.Half * .5f, 0f, route.Half * .5f };
                for (float station = .35f; station < route.Distance - .25f; station += SampleStep(route, station))
                {
                    Vector3 center = route.At(station, out Vector3 right);
                    for (int lane = 0; lane < laneOffsets.Length; lane++)
                    {
                        Vector3 point = center + right * laneOffsets[lane];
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

        private static void AuditBoulevards(Scene scene)
        {
            Transform trees = scene.GetRootGameObjects().Single(root => root.name == "Cây trên dải phân cách").transform;
            Check(trees.childCount > 500, $"Median trees placed: {trees.childCount}");
            int medians = 0, sidewalks = 0, holes = 0;
            int walkwayRoutes = 0, walkwayTipChecks = 0, walkwayTipFailures = 0;
            List<Route> allRoutes = Routes();
            foreach (Route route in allRoutes)
            {
                if (route.Kind == Surface.Dirt || route.Kind == Surface.Track || route.Kind == Surface.Pit) continue;
                var medianSpans = MedianSpans(route).ToList();
                foreach (var span in medianSpans)
                for (float s = span.Start + 5f; s < span.End - 4f; s += 45f)
                {
                    Vector3 p = route.At(s, out _);
                    medians++;
                    if (!HasSurface(p, "Thảm cỏ dải phân cách")) holes++;
                }

                if (route.Walkway && route.Distance > 28f)
                {
                    walkwayRoutes++;
                    if (medianSpans.Count == 0 || medianSpans[0].Start > 5.2f || medianSpans[medianSpans.Count - 1].End < route.Distance - 5.2f)
                    {
                        walkwayTipFailures++;
                        Detail(walkwayTipFailures, $"Walkway median span does not reach crosswalks: {route.Name}, spans={medianSpans.Count}");
                    }
                    foreach (var span in medianSpans)
                    {
                        walkwayTipChecks += 2;
                        if (!HasSurface(route.At(span.Start + 0.8f, out _), "Thảm cỏ dải phân cách"))
                        {
                            walkwayTipFailures++;
                            Detail(walkwayTipFailures, $"Walkway median start tip missing surface: {route.Name}, s={span.Start + 0.8f:F2}");
                        }
                        if (!HasSurface(route.At(span.End - 0.8f, out _), "Thảm cỏ dải phân cách"))
                        {
                            walkwayTipFailures++;
                            Detail(walkwayTipFailures, $"Walkway median end tip missing surface: {route.Name}, s={span.End - 0.8f:F2}");
                        }
                    }
                }

                for (float s = 40f; s < route.Distance - 39f; s += 29f)
                {
                    if (route.Junctions.Any(junction => RouteStationDistance(route, s, junction) < 55f)) continue;
                    // City blocks contain driveway and civic-lot curb ramps at their midpoints.
                    if (route.Walkway && Mathf.Abs(s - route.Distance * .5f) < 45f) continue;
                    Vector3 p = route.At(s, out Vector3 right);
                    bool behindRail = false;
                    float inner = behindRail ? route.Half + 1.55f : route.Half;
                    string name = route.Walkway ? "Bó vỉa và vỉa hè" : "Vỉa hè đường công cộng";
                    foreach (float side in new[] { -1f, 1f })
                    foreach (float across in new[] { .30f, SidewalkWidth - .30f })
                    {
                        sidewalks++;
                        if (HasSurface(p + right * (side * (inner + across)), name)) continue;
                        holes++;
                        Detail(holes, $"Sidewalk support: {route.Name}, station {s:F1}, side {side}, offset {across:F1}");
                    }
                }
            }
            Check(holes == 0, $"Median and sidewalk surfaces: {medians} median and {sidewalks} sidewalk samples, {holes} missing.");
            Check(walkwayRoutes > 0 && walkwayTipFailures == 0,
                $"Walkway crosswalk-adjacent medians: {walkwayRoutes} routes, {walkwayTipChecks} tip surface checks, {walkwayTipFailures} failures.");

            var corners = new[]
            {
                (name: "WestStadiumNW", x: -3150f, z: 250f, dx1: 1f, dz1: 0f, dx2: 0f, dz2: -1f),
                (name: "WestStadiumNE", x: -2440f, z: 250f, dx1: -1f, dz1: 0f, dx2: 0f, dz2: -1f),
                (name: "WestHomesSE", x: -2660f, z: -170f, dx1: -1f, dz1: 0f, dx2: 0f, dz2: 1f),
                (name: "WestHomesSW", x: -3320f, z: -170f, dx1: 1f, dz1: 0f, dx2: 0f, dz2: 1f),
                (name: "CircuitResortNW", x: -505f, z: -3940f, dx1: 1f, dz1: 0f, dx2: 0f, dz2: -1f),
                (name: "CircuitResortNE", x: 235f, z: -3940f, dx1: -1f, dz1: 0f, dx2: 0f, dz2: -1f),
            };
            int cornerChecks = 0, cornerFailures = 0;
            foreach (var c in corners)
            {
                float y = SampleRouteLevel(allRoutes, c.x, c.z);
                float swMid = HalfWidth(Surface.District) + SidewalkWidth * .5f;
                Vector3[] cornerProbes =
                {
                    new Vector3(c.x + (c.dx1 + c.dx2) * 18.94f, y, c.z + (c.dz1 + c.dz2) * 18.94f),
                    new Vector3(c.x + c.dx1 * 23.0f + c.dx2 * swMid, y, c.z + c.dz1 * 23.0f + c.dz2 * swMid),
                    new Vector3(c.x + c.dx2 * 23.0f + c.dx1 * swMid, y, c.z + c.dz2 * 23.0f + c.dz1 * swMid),
                };
                foreach (Vector3 probe in cornerProbes)
                {
                    cornerChecks++;
                    if (HasSurface(probe, "Vỉa hè đường công cộng")) continue;
                    cornerFailures++;
                    Detail(cornerFailures, $"Corner sidewalk discontinuity at {c.name} ({c.x}, {c.z}) probe {probe:F2}");
                }
            }
            Check(cornerFailures == 0,
                $"Non-town curved corner sidewalks: {cornerChecks} checks across {corners.Length} corners, {cornerFailures} missing.");

            var driveways = new[]
            {
                (label: "WestParking", routeName: "Đường trước sân vận động", x: -2609f, z: 250f, side: 1f, paintArrowZ: 211f),
                (label: "WestNorthMallParking", routeName: "Đường trước sân vận động", x: -2795f, z: 250f, side: -1f, paintArrowZ: 284f),
                (label: "CircuitResortParking", routeName: "Đại lộ Khu đô thị Trường đua", x: -135f, z: -3940f, side: 1f, paintArrowZ: -3974f),
            };
            int drivewayChecks = 0, drivewayFailures = 0;
            foreach (var d in driveways)
            {
                Route r = allRoutes.Find(rt => rt.Name == d.routeName);
                float y = r != null ? r.At(r.FindExactStation(Point(d.x, d.z)), out _).y : SampleRouteLevel(allRoutes, d.x, d.z);
                float swMidZ = d.z - d.side * (HalfWidth(Surface.District) + SidewalkWidth * .5f);
                foreach (float dx in new[] { -6.2f, 0f, 6.2f })
                {
                    drivewayChecks++;
                    var pt = new Vector3(d.x + dx, y, swMidZ);
                    if (!TryHitSurface(pt, "Vỉa hè đường công cộng", out float hitY))
                    {
                        drivewayFailures++;
                        Detail(drivewayFailures, $"Driveway sidewalk discontinuity: {d.label} at {pt:F2}");
                    }
                    else if (Mathf.Abs(dx) < .1f && hitY > y + .05f)
                    {
                        drivewayFailures++;
                        Detail(drivewayFailures, $"Driveway opening not flush: {d.label} hitY={hitY:F3}, roadY={y:F3}");
                    }
                }
            }
            Check(drivewayFailures == 0,
                $"District parking driveway openings: {drivewayChecks} sidewalk continuity checks, {drivewayFailures} failures.");

            int guardrailCount = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                {
                    string objectName = item.name;
                    MeshFilter filter = item.GetComponent<MeshFilter>();
                    MeshCollider meshCollider = item.GetComponent<MeshCollider>();
                    string meshName = filter != null && filter.sharedMesh != null ? filter.sharedMesh.name
                        : (meshCollider != null && meshCollider.sharedMesh != null ? meshCollider.sharedMesh.name : string.Empty);
                    bool isGuardrail =
                        objectName == "Hộ lan thép hai bên tuyến đường" ||
                        objectName == "Va chạm hộ lan đường nhựa" ||
                        objectName == "Hộ lan đường vào sân bay" ||
                        objectName == "Va chạm hộ lan đường vào sân bay" ||
                        objectName.IndexOf("HighwayGuardrail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        objectName.IndexOf("AirportGuardrail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        meshName.IndexOf("HighwayGuardrail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        meshName.IndexOf("AirportGuardrail", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isGuardrail)
                    {
                        guardrailCount++;
                        Detail(guardrailCount, "Unexpected guardrail object/collider on sidewalk-equipped road: " + PathOf(item));
                    }
                }
            }
            Check(guardrailCount == 0, $"Zero HighwayGuardrail/AirportGuardrail objects or colliders exist on sidewalk-equipped roads (found {guardrailCount})");

            bool HasSurface(Vector3 point, string group) => TryHitSurface(point, group, out _);

            bool TryHitSurface(Vector3 point, string group, out float hitY)
            {
                hitY = 0f;
                foreach (RaycastHit hit in Physics.RaycastAll(point + Vector3.up * .65f, Vector3.down, 1.25f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    for (Transform item = hit.collider.transform; item != null; item = item.parent)
                        if (item.name == group)
                        {
                            hitY = hit.point.y;
                            return true;
                        }
                return false;
            }

            static float RouteStationDistance(Route route, float a, float b)
            {
                if (!route.Closed) return Mathf.Abs(a - b);
                float d = Mathf.Abs(route.WrapStation(a) - route.WrapStation(b));
                return Mathf.Min(d, route.Distance - d);
            }

            static float SampleRouteLevel(List<Route> routes, float x, float z)
            {
                Vector2 target = Point(x, z);
                float bestDist = float.MaxValue;
                float bestY = Town;
                foreach (Route route in routes)
                {
                    if (route.Kind != Surface.District && route.Kind != Surface.Highway) continue;
                    Vector3 p = route.At(route.FindExactStation(target), out _);
                    float d = (new Vector2(p.x, p.z) - target).sqrMagnitude;
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestY = p.y;
                    }
                }
                return bestY;
            }
        }

        private static void AuditRoadPaint(Scene scene)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            var roadPaint = roots.Single(root => root.name == "Mạng đường").GetComponentsInChildren<MeshFilter>()
                .Where(filter => filter.name.StartsWith("Vạch trắng", StringComparison.Ordinal) ||
                    filter.name.StartsWith("Vạch vàng", StringComparison.Ordinal));
            var airportPaint = roots.Single(root => root.name == "Sân bay Aurora").GetComponentsInChildren<MeshFilter>()
                .Where(filter => filter.name == "Airport_Parking_and_Service_Markings").ToArray();
            var districtParkingPaint = roots
                .SelectMany(root => root.GetComponentsInChildren<MeshFilter>())
                .Where(filter => filter.sharedMesh != null &&
                    (AssetDatabase.GetAssetPath(filter.sharedMesh).EndsWith("/WestParkingPaint.asset", StringComparison.OrdinalIgnoreCase) ||
                     AssetDatabase.GetAssetPath(filter.sharedMesh).EndsWith("/CircuitResortParkingPaint.asset", StringComparison.OrdinalIgnoreCase)))
                .Distinct()
                .ToArray();
            Check(airportPaint.Length == 1 && airportPaint[0].GetComponent<MeshRenderer>()?.enabled == true,
                "Airport frontage marking renderer exists and is enabled");
            if (airportPaint.Length == 1)
            {
                var frontage = new List<Vector2>();
                foreach (float x in new[] { 445f, 510f, 563f })
                {
                    frontage.Add(Point(AirportX + x, AirportZ - 6.65f));
                    frontage.Add(Point(AirportX + x, AirportZ + 6.65f));
                }
                frontage.Add(Point(AirportX + 510.5f, AirportZ));
                Check(frontage.All(point => HasPaintAt(airportPaint[0], point)),
                    "Airport frontage has both edge lines and a center divider");
            }
            var drivewayArrows = new[]
            {
                (label: "WestParking", point: Point(-2609f, 211f)),
                (label: "WestNorthMallParking", point: Point(-2795f, 284f)),
                (label: "CircuitResortParking", point: Point(-135f, -3974f)),
            };
            foreach (var arrow in drivewayArrows)
            {
                bool hasArrow = districtParkingPaint.Any(paint =>
                    HasPaintAt(paint, arrow.point + new Vector2(3f, 0f)) &&
                    HasPaintAt(paint, arrow.point + new Vector2(-3f, 0f)));
                Check(hasArrow, $"{arrow.label} driveway entry/exit paint arrows are present");
            }
            var hits = new RaycastHit[64];
            int samples = 0, buried = 0;
            foreach (MeshFilter filter in roadPaint.Concat(airportPaint).Concat(districtParkingPaint))
            {
                Vector3[] vertices = filter.sharedMesh.vertices.Select(filter.transform.TransformPoint).ToArray();
                int[] indices = filter.sharedMesh.triangles;
                for (int i = 0; i < indices.Length; i += 3)
                {
                    Vector3 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
                    Vector3 normal = Vector3.Cross(b - a, c - a);
                    if (normal.y <= .90f * normal.magnitude || normal.y < .00001f) continue;
                    // Sample across each stripe. A junction can cover only one end of a painted segment.
                    Probe((a + b + c) / 3f, filter);
                    Probe(a * .70f + b * .17f + c * .13f, filter);
                    Probe(a * .13f + b * .17f + c * .70f, filter);
                }
            }
            Check(samples > 0 && buried == 0, $"Road paint visibility: {samples} samples, {buried} covered by terrain or mesh.");

            void Probe(Vector3 point, MeshFilter paint)
            {
                samples++;
                int count = Physics.RaycastNonAlloc(point + Vector3.up * 1.3f, Vector3.down, hits, 2.5f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = hits[i];
                    if (hit.point.y < point.y + .009f || !(hit.collider is TerrainCollider || hit.collider is MeshCollider)) continue;
                    buried++;
                    Detail(buried, $"Covered road paint: {PathOf(paint.transform)} at {point}, paintY={point.y:F3}, surfaceY={hit.point.y:F3}, rise={hit.point.y - point.y:F3} m, under {hit.collider.name}");
                    break;
                }
            }
        }

        private static bool HasPaintAt(MeshFilter filter, Vector2 point)
        {
            Vector3[] vertices = filter.sharedMesh.vertices.Select(filter.transform.TransformPoint).ToArray();
            int[] triangles = filter.sharedMesh.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                Vector2 u = Point(b.x - a.x, b.z - a.z), v = Point(c.x - a.x, c.z - a.z);
                float det = u.x * v.y - u.y * v.x;
                if (Mathf.Abs(det) < .00001f) continue;
                Vector2 p = point - Point(a.x, a.z);
                float s = (p.x * v.y - p.y * v.x) / det;
                float t = (u.x * p.y - u.y * p.x) / det;
                if (s >= -.0001f && t >= -.0001f && s + t <= 1.0001f) return true;
            }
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
                Shot("08-Coastal-Boulevard", routes.Find(route => route.Kind == Surface.CoastalRing), .10f);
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
