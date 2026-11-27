using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using static TeslaRoadster.EditorTools.AuroraIslandRoadMesh;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraDirtPassBake
    {
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";
        private const string Baked = "Assets/05_DiaHinh/Baked/";
        private const string VergeName = "Lề đất đèo Rừng Thông";
        private const string FenceName = "Hàng rào gỗ ngoài đường đua đèo";

        [MenuItem("Aurora/Island/Update dirt pass and outer fence")]
        public static void ApplyFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Apply();
        }

        public static void RunBatch()
        {
            try { Apply(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        private static void Apply()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject[] roots = scene.GetRootGameObjects();
            Transform roads = roots.Single(item => item.name == "Mạng đường").transform;
            Transform mountain = roots.Single(item => item.name == "Đèo đất và sườn núi").transform;
            Terrain terrain = roots.Select(item => item.GetComponent<Terrain>()).First(item => item != null);
            Route dirt = Routes().Single(item => item.Kind == Surface.Dirt);
            var geometry = new Strands();
            geometry.SurfaceGeometry(dirt);

            Transform oldVerge = roads.Find("Lề sỏi và đất");
            if (roads.Find(VergeName) == null) RemoveOldVerge(oldVerge, dirt);
            Replace(roads.Find("Mặt đèo đất nện"), geometry.Dirt);
            Install(roads, VergeName, "DirtVergeMesh", geometry.DirtVerge, oldVerge.GetComponent<MeshRenderer>().sharedMaterial);
            Install(roads, FenceName, "DirtBoundaryMesh", geometry.DirtBoundary, BoundaryMaterial());
            Transform lookout = mountain.Find("Trạm dừng chân Đèo Rừng Thông/Sân dừng chân Đèo Rừng Thông");
            Replace(lookout, AuroraIslandAuthoring.BuildOverlookPad(dirt, new AuroraIslandAuthoring.OverlookFrame(dirt)));

            Regrade(terrain, dirt);
            AdjustScenery(terrain, mountain, dirt);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Cannot save the dirt pass scene.");
            AssetDatabase.SaveAssets();
        }

        internal static Material BoundaryMaterial()
        {
            const string path = "Assets/07_VatLieu/AuroraIsland/DirtPassTimber.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Standard")) { name = "DirtPassTimber", color = new Color(.39f, .28f, .19f) };
            material.SetFloat("_Glossiness", .18f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        internal static void WidenArch(Transform arch)
        {
            Vector3 scale = arch.localScale;
            scale.x *= 1.25f;
            arch.localScale = scale;
        }

        private static void Regrade(Terrain terrain, Route dirt)
        {
            TerrainData data = terrain.terrainData;
            Vector3 origin = terrain.transform.position;
            float dx = data.size.x / (data.heightmapResolution - 1);
            float dz = data.size.z / (data.heightmapResolution - 1);
            int x0 = Mathf.FloorToInt((dirt.Positions.Min(p => p.x) - 68f - origin.x) / dx);
            int x1 = Mathf.CeilToInt((dirt.Positions.Max(p => p.x) + 68f - origin.x) / dx);
            int z0 = Mathf.FloorToInt((dirt.Positions.Min(p => p.z) - 68f - origin.z) / dz);
            int z1 = Mathf.CeilToInt((dirt.Positions.Max(p => p.z) + 68f - origin.z) / dz);
            float[,] heights = data.GetHeights(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            var overlook = new AuroraIslandAuthoring.OverlookFrame(dirt);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                Vector2 point = Point(origin.x + dx * x, origin.z + dz * z);
                float station = dirt.FindExactStation(point);
                float fromJunction = Mathf.Min(station, dirt.Distance - station);
                if (fromJunction < 55f) continue;
                Vector3 center = dirt.At(station, out _);
                float offset = (point - Point(center.x, center.z)).magnitude;
                float half = DirtHalfAt(dirt, station);
                if (offset >= half + 42f) continue;
                float weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(55f, 112f, fromJunction)) *
                    (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(half + 31f, half + 42f, offset)));
                float grade = Roadbed.GradeBase(NaturalHeight(point), offset, center.y, half, Surface.Dirt);
                float saved = origin.y + heights[z - z0, x - x0] * data.size.y;
                if (Mathf.Abs(station - overlook.Station) < 45f)
                {
                    overlook.ToLocal(point, out _, out float lateral);
                    if (lateral > 24f) grade = Mathf.Min(grade, saved);
                }
                heights[z - z0, x - x0] = Mathf.Clamp01((Mathf.Lerp(saved, grade, weight) - origin.y) / data.size.y);
            }
            data.SetHeights(x0, z0, heights);
            terrain.Flush();
            EditorUtility.SetDirty(data);
        }

        private static void RemoveOldVerge(Transform group, Route dirt)
        {
            foreach (MeshFilter filter in group.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                Bounds bounds = filter.GetComponent<Renderer>().bounds;
                if (!dirt.Positions.Any(p => bounds.SqrDistance(p) <= 18f * 18f)) continue;
                Vector3[] vertices = mesh.vertices;
                int[] indices = mesh.triangles;
                var kept = new List<int>(indices.Length);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    Vector3 p = filter.transform.TransformPoint((vertices[indices[i]] + vertices[indices[i + 1]] + vertices[indices[i + 2]]) / 3f);
                    float station = dirt.FindExactStation(Point(p.x, p.z));
                    Vector3 center = dirt.At(station, out _);
                    if (station > 52f && station < dirt.Distance - 52f && Mathf.Abs(p.y - center.y) < 1.65f &&
                        (Point(p.x, p.z) - Point(center.x, center.z)).sqrMagnitude < 11.6f * 11.6f)
                        continue;
                    kept.Add(indices[i]); kept.Add(indices[i + 1]); kept.Add(indices[i + 2]);
                }
                if (kept.Count == 0)
                {
                    filter.gameObject.SetActive(false);
                    continue;
                }
                if (kept.Count == indices.Length) continue;
                mesh.SetTriangles(kept, 0, true);
                EditorUtility.SetDirty(mesh);
                RefreshCollider(filter.transform, mesh);
            }
        }

        private static void AdjustScenery(Terrain terrain, Transform mountain, Route dirt)
        {
            foreach (Transform prop in mountain.GetComponentsInChildren<Transform>(true))
            {
                if (prop.name == "Rally_Start_Arch" && Mathf.Abs(prop.localScale.x) < 1.24f) WidenArch(prop);
                if (PrefabUtility.GetOutermostPrefabInstanceRoot(prop.gameObject) != prop.gameObject ||
                    !prop.IsChildOf(mountain.Find("Rừng thông và đá sườn đèo"))) continue;
                var p = prop.position;
                float station = dirt.FindExactStation(Point(p.x, p.z));
                if (station < 110f || station > dirt.Distance - 110f) continue;
                Vector3 center = dirt.At(station, out Vector3 right);
                float side = Vector3.Dot(p - center, right);
                float clearance = DirtHalfAt(dirt, station) + 5.5f;
                if (Mathf.Abs(side) > clearance) continue;
                p += right * (Mathf.Sign(side) * (clearance + 1.2f) - side);
                p.y = terrain.SampleHeight(p) + terrain.transform.position.y - .12f;
                prop.position = p;
            }
        }

        private static void Install(Transform roads, string name, string id, Geometry geometry, Material material)
        {
            Transform existing = roads.Find(name);
            if (existing != null) { Replace(existing, geometry); return; }
            geometry.Save(name, Baked + id + ".asset", roads, material, true);
        }

        private static void Replace(Transform item, Geometry geometry)
        {
            var filter = item.GetComponent<MeshFilter>();
            Mesh mesh = filter.sharedMesh;
            Mesh updated = geometry.CreateMesh(mesh.name, true);
            EditorUtility.CopySerialized(updated, mesh);
            Object.DestroyImmediate(updated);
            EditorUtility.SetDirty(mesh);
            RefreshCollider(item, mesh);
        }

        private static void RefreshCollider(Transform item, Mesh mesh)
        {
            if (item.TryGetComponent(out MeshCollider collider))
            {
                collider.sharedMesh = null;
                collider.sharedMesh = mesh;
            }
        }
    }
}
