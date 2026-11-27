using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    public static partial class AuroraIslandAuthoring
    {
        private const string OpenIslandSceneryRootName = "Rặng cây và mỏm đá các miền đảo";

        private readonly struct ScenicGroveSite
        {
            internal readonly string Name;
            internal readonly Vector2 Center;
            internal readonly bool Highland, Coastal;

            internal ScenicGroveSite(string name, float x, float z, bool highland, bool coastal)
            {
                Name = name;
                Center = new Vector2(x, z);
                Highland = highland;
                Coastal = coastal;
            }
        }

        private readonly struct ScenicPlacement
        {
            internal readonly Vector2 Position;
            internal readonly float RoutePad;
            internal readonly string Asset;

            internal ScenicPlacement(Vector2 position, float routePad, string asset)
            {
                Position = position;
                RoutePad = routePad;
                Asset = asset;
            }
        }

        private static readonly ScenicGroveSite[] OpenIslandGroveSites =
        {
            new ScenicGroveSite("Chân đồi thông phía tây", -2460f, 2630f, true, false),
            new ScenicGroveSite("Đồng cỏ ven vịnh tây", -3370f, 1500f, false, true),
            new ScenicGroveSite("Mũi cỏ phía tây nam", -3130f, -2450f, false, true),
            new ScenicGroveSite("Thảo nguyên phía nam", 770f, -2650f, false, false),
            new ScenicGroveSite("Vườn dừa hậu vịnh", 2800f, -2250f, false, true),
            new ScenicGroveSite("Đồi ven biển phía đông", 4120f, 1550f, false, true),
        };
        private static readonly Vector2[] ScenicTreeGroundOffsets =
        {
            new Vector2(2.5f, 0f), new Vector2(-2.5f, 0f),
            new Vector2(0f, 2.5f), new Vector2(0f, -2.5f),
        };

        private static void PlaceOpenIslandScenery(Transform parent, Terrain terrain, List<Route> routes,
            Vector3 quayViewAnchor, StringBuilder report)
        {
            // These small planted pockets fill otherwise bare interior and coastal hinterland without
            // turning the island into a continuous forest or adding any new runtime systems.
            const uint seed = 0x4155524Fu;
            const int clustersPerSite = 3;
            const int treesPerCluster = 6;
            const float siteRadius = 58f;
            var random = new System.Random(unchecked((int)seed));
            var accepted = new List<ScenicPlacement>(OpenIslandGroveSites.Length * 20 + 10);
            int pines = 0, palms = 0, shadeTrees = 0, outcrops = 0;
            int activeGroves = 0;

            bool IsInDevelopedExclusion(Vector2 p)
            {
                // Existing town, circuit + resort loop, expanded west district, and quay programs own these footprints.
                if (p.x >= -620f && p.x <= 2040f && p.y >= -6140f && p.y <= -3840f) return true;
                if (p.x >= 1220f && p.x <= 3530f && p.y >= -1060f && p.y <= 700f) return true;
                if (p.x >= 3530f && p.x <= 4660f && p.y >= -285f && p.y <= -155f) return true;
                if (p.x >= -3560f && p.x <= -2300f && p.y >= -480f && p.y <= 490f) return true;
                return WestDistrictWeight(p) > .015f;
            }

            bool IsClearOfHeroSightlines(Vector2 p)
            {
                // Protect the authored Town, dirt-pass, and Circuit starting views, plus the summit
                // turnout's established scenic camera. These are deliberately wider than a prop.
                Vector2 townSpawn = new Vector2(2595f, -215.15f);
                Vector2 passSpawn = new Vector2(-758f, 3820f);
                Vector2 circuitSpawn = new Vector2(651f, -4372f);
                Vector2 townEnd = townSpawn + Vector2.right * 1000f;
                Vector2 passEnd = passSpawn + new Vector2(694f, 280f).normalized * 1150f;
                Vector2 circuitEnd = circuitSpawn + Vector2.right * 850f;
                if (DistancePointToSegment2D(p, townSpawn, townEnd) < 115f) return false;
                if (DistancePointToSegment2D(p, passSpawn, passEnd) < 90f) return false;
                if (DistancePointToSegment2D(p, circuitSpawn, circuitEnd) < 100f) return false;
                if ((p - new Vector2(quayViewAnchor.x, quayViewAnchor.z)).sqrMagnitude < 175f * 175f) return false;
                return true;
            }

            Route passRoute = routes.Find(r => r.Kind == Surface.Dirt);
            Vector2 overlookCamera = Vector2.zero, overlookTarget = Vector2.zero;
            bool hasOverlookCamera = passRoute != null;
            if (hasOverlookCamera)
            {
                var overlook = new OverlookFrame(passRoute);
                Vector3 camera = overlook.ToWorld(-44f, -26f, overlook.Origin.y + 17.5f);
                Vector3 target = overlook.ToWorld(2f, 14f, overlook.PadY + 2.5f);
                overlookCamera = new Vector2(camera.x, camera.z);
                overlookTarget = new Vector2(target.x, target.z);
            }

            bool IsClearOfAllSightlines(Vector2 p)
            {
                if (!IsClearOfHeroSightlines(p)) return false;
                return !hasOverlookCamera || DistancePointToSegment2D(p, overlookCamera, overlookTarget) >= 24f;
            }

            bool IsClearForScenicProp(Vector2 p, float routeExtra, float selfRadius)
            {
                if (p.x < -Width * .5f + 30f || p.x > Width * .5f - 30f ||
                    p.y < -Length * .5f + 30f || p.y > Length * .5f - 30f) return false;
                if (Coast(p) < .085f || IsInDevelopedExclusion(p) || !IsClearOfAllSightlines(p)) return false;
                if (!IsClearOfAllRoutes(p, routes, r => r.Half + routeExtra)) return false;
                if (!IsClearOfOutdoorProps(p, selfRadius)) return false;
                return true;
            }

            bool HasGentleTreeGround(Vector2 p, out float centerY, out float lowY)
            {
                centerY = SampleTerrainY(terrain, p.x, p.y);
                lowY = centerY;
                float highY = centerY;
                foreach (Vector2 offset in ScenicTreeGroundOffsets)
                {
                    float y = SampleTerrainY(terrain, p.x + offset.x, p.y + offset.y);
                    lowY = Mathf.Min(lowY, y);
                    highY = Mathf.Max(highY, y);
                }
                return centerY > Sea + 2.5f && highY - lowY < 5.2f;
            }

            foreach (ScenicGroveSite site in OpenIslandGroveSites)
            {
                int siteTrees = 0;
                for (int cluster = 0; cluster < clustersPerSite; cluster++)
                {
                    float bearing = (float)random.NextDouble() * Mathf.PI * 2f;
                    float distance = 16f + (float)random.NextDouble() * 27f;
                    Vector2 clusterCenter = site.Center + new Vector2(Mathf.Cos(bearing), Mathf.Sin(bearing)) * distance;
                    int placedInCluster = 0;

                    // A few compact groups read as deliberate groves at driving distance while the
                    // remainder of each terrain region stays open. Bounded attempts keep bake time fixed.
                    for (int attempt = 0; attempt < 38 && placedInCluster < treesPerCluster; attempt++)
                    {
                        float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                        float radius = Mathf.Sqrt((float)random.NextDouble()) * 13f;
                        Vector2 p = clusterCenter + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                        if ((p - site.Center).sqrMagnitude > siteRadius * siteRadius) continue;

                        float scale = site.Highland
                            ? .78f + (float)random.NextDouble() * .48f
                            : .80f + (float)random.NextDouble() * .40f;
                        float propRadius = 2.55f * scale;
                        if (!IsClearForScenicProp(p, 18f + propRadius, propRadius)) continue;
                        if (!HasGentleTreeGround(p, out float centerY, out float lowY)) continue;

                        string key = SelectScenicTree(site, random);
                        float yaw = (float)random.NextDouble() * 360f;
                        Place(key, parent, new Vector3(p.x, Mathf.Min(centerY - .10f, lowY - .16f), p.y),
                            Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, scale: scale);
                        RecordOutdoorProp(p, propRadius);
                        accepted.Add(new ScenicPlacement(p, 18f + propRadius, key));
                        if (key == "Pine") pines++;
                        else if (key == "Palm") palms++;
                        else shadeTrees++;
                        siteTrees++;
                        placedInCluster++;
                    }
                }
                if (siteTrees < treesPerCluster)
                    Debug.LogWarning($"Aurora scenery pocket '{site.Name}' placed only {siteTrees} trees; terrain/clearance filters rejected the remaining candidates.");
                if (siteTrees > 0) activeGroves++;
            }

            // A restrained set of natural granite markers gives the western foothill grove a
            // recognizable landmark silhouette without adding structures, paths, or lighting.
            Vector2 rockSite = new Vector2(-2460f, 2630f);
            for (int attempt = 0; attempt < 160 && outcrops < 8; attempt++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                float radius = 18f + (float)random.NextDouble() * 42f;
                Vector2 p = rockSite + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                float scale = .78f + (float)random.NextDouble() * .36f;
                float rockRadius = 5.8f * scale;
                if (!IsClearForScenicProp(p, 22f + rockRadius, rockRadius)) continue;

                float centerY = SampleTerrainY(terrain, p.x, p.y);
                if (centerY < 55f) continue;
                float sampleRadius = 4.2f * scale;
                float lowY = centerY, highY = centerY;
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.PI * .25f;
                    float y = SampleTerrainY(terrain, p.x + Mathf.Cos(a) * sampleRadius,
                        p.y + Mathf.Sin(a) * sampleRadius);
                    lowY = Mathf.Min(lowY, y);
                    highY = Mathf.Max(highY, y);
                }
                if (highY - lowY > 3.4f) continue;

                float yaw = (float)random.NextDouble() * 360f;
                Place("Mountain_Rock_Cluster", parent, new Vector3(p.x, lowY - .35f, p.y),
                    Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, scale: scale);
                RecordOutdoorProp(p, rockRadius);
                accepted.Add(new ScenicPlacement(p, 22f + rockRadius, "Mountain_Rock_Cluster"));
                outcrops++;
            }

            ValidateOpenIslandScenery(accepted, routes, IsClearOfAllSightlines, IsInDevelopedExclusion, report);
            report.AppendLine($"Open-island scenery: {activeGroves}/{OpenIslandGroveSites.Length} deterministic grove pockets; " +
                $"{pines} Pine, {palms} Palm, {shadeTrees} Park_Shade_Tree, {outcrops} granite landmark outcrops; " +
                "all new props checked against route corridors, developed footprints, existing props, spawn approaches and hero sightlines.");
        }

        [MenuItem("Tools/Aurora Island/Apply Open-Island Scenery Upgrade")]
        private static void ApplyOpenIslandSceneryFromMenu() => ApplyOpenIslandSceneryToSavedScene();

        public static void ApplyOpenIslandSceneryBatch()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Run the additive island-scenery update in a batch project copy.");
            try
            {
                ApplyOpenIslandSceneryToSavedScene();
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static void ApplyOpenIslandSceneryToSavedScene()
        {
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (GameObject.Find(OpenIslandSceneryRootName) != null)
                throw new InvalidOperationException("The open-island scenery upgrade is already present in AuroraIsland.");

            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length != 1 || terrains[0] == null)
                throw new InvalidOperationException("Expected one authored Aurora Island terrain in the saved scene.");

            Models.Clear();
            RouteBoundsCache.Clear();
            OutdoorPropGrid.Clear();
            SeedExistingOutdoorProps(scene);

            List<Route> routes = Routes();
            Route harbourRoute = routes.Find(route => route.Name.StartsWith("06 · Đường xuống bến ven vịnh", StringComparison.Ordinal));
            if (harbourRoute == null)
                throw new InvalidOperationException("Missing harbour route for existing-scene scenery placement.");

            Vector3 quayAnchor = harbourRoute.At(harbourRoute.Distance, out _);
            var report = new StringBuilder();
            Transform scenery = Group(OpenIslandSceneryRootName);
            PlaceOpenIslandScenery(scenery, terrains[0], routes, quayAnchor, report);
            AuditAllPropsAndColliders(routes, new[] { scenery }, null, null, report);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("AuroraIsland scene was not saved after the scenery upgrade.");
            AssetDatabase.SaveAssets();

            string reportDirectory = "Library/AuroraIslandBuild";
            Directory.CreateDirectory(reportDirectory);
            File.WriteAllText(reportDirectory + "/Scenery-Upgrade-Report.txt", report.ToString());
            Debug.Log(report);
        }

        private static void SeedExistingOutdoorProps(Scene scene)
        {
            int seeded = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(child.gameObject)) continue;
                GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject) as GameObject;
                if (source == null) continue;

                string key = source.name;
                float scale = Mathf.Max(child.lossyScale.x, child.lossyScale.y, child.lossyScale.z);
                float radius;
                switch (key)
                {
                    case "Palm": radius = .65f * scale + 1.1f; break;
                    case "Pine": radius = .65f * scale + 1.1f; break;
                    case "Park_Shade_Tree": radius = .75f * scale + 1.1f; break;
                    case "Mountain_Rock_Cluster": radius = 5.8f * scale; break;
                    default: continue;
                }

                Vector3 position = child.position;
                RecordOutdoorProp(new Vector2(position.x, position.z), radius);
                seeded++;
            }
            Debug.Log($"Seeded open-island scenery clearance against {seeded} existing tree/rock props.");
        }

        private static string SelectScenicTree(ScenicGroveSite site, System.Random random)
        {
            double choice = random.NextDouble();
            if (site.Highland) return choice < .76 ? "Pine" : "Park_Shade_Tree";
            if (site.Coastal)
            {
                if (choice < .48) return "Palm";
                return choice < .76 ? "Park_Shade_Tree" : "Pine";
            }
            if (choice < .38) return "Palm";
            return choice < .72 ? "Park_Shade_Tree" : "Pine";
        }

        private static void ValidateOpenIslandScenery(List<ScenicPlacement> placements, List<Route> routes,
            Func<Vector2, bool> clearOfSightlines, Func<Vector2, bool> clearOfDevelopedFootprints, StringBuilder report)
        {
            int invalid = 0;
            for (int i = 0; i < placements.Count; i++)
            {
                ScenicPlacement placement = placements[i];
                Vector2 p = placement.Position;
                bool clear = Coast(p) >= .085f && !clearOfDevelopedFootprints(p) && clearOfSightlines(p) &&
                    IsClearOfAllRoutes(p, routes, r => r.Half + placement.RoutePad);
                if (!clear)
                {
                    invalid++;
                    if (invalid <= 8)
                        report.AppendLine($"Scenery clearance failure: {placement.Asset} @ ({p.x:F1}, {p.y:F1}).");
                }
            }
            if (invalid != 0)
                throw new InvalidOperationException($"Open-island scenery clearance validation found {invalid} invalid placements.");
            report.AppendLine($"Open-island scenery clearance validation: PASS — {placements.Count} new props clear of all route corridors and protected sightlines.");
        }
    }
}
