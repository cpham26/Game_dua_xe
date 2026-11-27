using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraRoadPaintBake
    {
        private const float PaintClearance = .030f;
        private const float RefitBelow = .018f;

        internal static void Fit(Transform roads, Terrain terrain, Transform airport)
        {
            var pavement = new HashSet<Collider>();
            foreach (string name in new[] { "Mặt nhựa và nút giao", AirportRoadName, "Vùng thoát hiểm nhựa trường đua" })
            {
                Transform surface = roads.Find(name);
                if (surface) pavement.UnionWith(surface.GetComponentsInChildren<MeshCollider>());
            }
            Transform frontage = airport.Find("PublicAccess continuous pavement collision");
            if (frontage) pavement.UnionWith(frontage.GetComponents<MeshCollider>());

            Physics.SyncTransforms();
            var hits = new RaycastHit[32];
            var lowered = new Dictionary<Vector2Int, float>();
            TerrainData data = terrain.terrainData;
            Vector3 origin = terrain.transform.position;
            Vector3 spacing = data.heightmapScale;
            int resolution = data.heightmapResolution;

            foreach (MeshFilter filter in roads.GetComponentsInChildren<MeshFilter>())
                if (filter.name.StartsWith("Vạch trắng", StringComparison.Ordinal) ||
                    filter.name.StartsWith("Vạch vàng", StringComparison.Ordinal))
                    FitMesh(filter, PavementHeight, ClearCoveredEdge);

            if (lowered.Count == 0) return;
            int x0 = lowered.Keys.Min(p => p.x), x1 = lowered.Keys.Max(p => p.x);
            int z0 = lowered.Keys.Min(p => p.y), z1 = lowered.Keys.Max(p => p.y);
            float[,] heights = data.GetHeights(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            foreach (var point in lowered)
            {
                int x = point.Key.x - x0, z = point.Key.y - z0;
                heights[z, x] = Mathf.Max(0f, heights[z, x] - point.Value / data.size.y);
            }
            data.SetHeights(x0, z0, heights);
            terrain.Flush();
            EditorUtility.SetDirty(data);

            float PavementHeight(Vector3 point)
            {
                float height = float.NegativeInfinity;
                int count = Physics.RaycastNonAlloc(point + Vector3.up * .30f, Vector3.down, hits, .60f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                    if (pavement.Contains(hits[i].collider)) height = Mathf.Max(height, hits[i].point.y);
                return height;
            }

            void ClearCoveredEdge(Vector3 point, float road)
            {
                if (road <= Sea + 2f) return;
                Vector3 local = point - origin;
                int x = Mathf.FloorToInt(local.x / spacing.x), z = Mathf.FloorToInt(local.z / spacing.z);
                if (x < 0 || z < 0 || x >= resolution - 1 || z >= resolution - 1) return;
                float excess = terrain.SampleHeight(point) + origin.y - road;
                if (excess <= 0f) return;
                // Lower the four corners that interpolate this covered edge, once per grid point.
                for (int dz = 0; dz < 2; dz++)
                for (int dx = 0; dx < 2; dx++)
                {
                    var key = new Vector2Int(x + dx, z + dz);
                    lowered.TryGetValue(key, out float previous);
                    lowered[key] = Mathf.Max(previous, excess + .055f);
                }
            }
        }

        private static void FitMesh(MeshFilter filter, Func<Vector3, float> pavementHeight, Action<Vector3, float> clearEdge)
        {
            Mesh mesh = filter.sharedMesh;
            var vertices = new List<Vector3>(mesh.vertices);
            var normals = new List<Vector3>(mesh.normals);
            var uv = new List<Vector2>(mesh.uv);
            int[] source = mesh.triangles;
            var indices = new List<int>(source.Length);
            bool changed = false;
            for (int i = 0; i < source.Length; i += 3)
            {
                int a = source[i], b = source[i + 1], c = source[i + 2];
                Vector3 up = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (up.y > .90f * up.magnitude && NeedsFit(vertices[a], vertices[b], vertices[c]))
                {
                    changed = true;
                    AddTriangle(a, b, c, 0);
                    continue;
                }
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
            if (!changed) return;
            if (vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            EditorUtility.SetDirty(mesh);

            bool NeedsFit(Vector3 a, Vector3 b, Vector3 c)
            {
                bool needsFit = false;
                Probe(a);
                Probe(b);
                Probe(c);
                Probe((a + b + c) / 3f);
                Probe(a * .70f + b * .17f + c * .13f);
                Probe(a * .13f + b * .17f + c * .70f);
                return needsFit;

                void Probe(Vector3 local)
                {
                    Vector3 world = filter.transform.TransformPoint(local);
                    float road = pavementHeight(world);
                    if (!float.IsFinite(road)) return;
                    clearEdge(world, road);
                    needsFit |= world.y < road + RefitBelow;
                }
            }

            void AddTriangle(int a, int b, int c, int depth)
            {
                Vector3 p = vertices[a], q = vertices[b], r = vertices[c];
                if (depth < 4 && Mathf.Max((p - q).sqrMagnitude, (q - r).sqrMagnitude, (r - p).sqrMagnitude) > .75f * .75f)
                {
                    int ab = Midpoint(a, b), bc = Midpoint(b, c), ca = Midpoint(c, a);
                    AddTriangle(a, ab, ca, depth + 1);
                    AddTriangle(ab, b, bc, depth + 1);
                    AddTriangle(ca, bc, c, depth + 1);
                    AddTriangle(ab, bc, ca, depth + 1);
                    return;
                }
                Vector3 v0 = Lift(p), v1 = Lift(q), v2 = Lift(r);
                // At a pavement seam the higher surface can start inside this triangle.
                float bias = Mathf.Max(0f, Deficit((v0 + v1 + v2) / 3f),
                    Deficit(v0 * .70f + v1 * .17f + v2 * .13f),
                    Deficit(v0 * .13f + v1 * .17f + v2 * .70f));
                indices.Add(Vertex(v0 + Vector3.up * bias, normals[a], uv[a]));
                indices.Add(Vertex(v1 + Vector3.up * bias, normals[b], uv[b]));
                indices.Add(Vertex(v2 + Vector3.up * bias, normals[c], uv[c]));
            }

            float Deficit(Vector3 point) => Lift(point).y - point.y;

            Vector3 Lift(Vector3 vertex)
            {
                Vector3 world = filter.transform.TransformPoint(vertex);
                float height = pavementHeight(world) + PaintClearance;
                if (world.y >= height) return vertex;
                world.y = height;
                return filter.transform.InverseTransformPoint(world);
            }

            int Midpoint(int a, int b) => Vertex((vertices[a] + vertices[b]) * .5f,
                (normals[a] + normals[b]).normalized, (uv[a] + uv[b]) * .5f);

            int Vertex(Vector3 vertex, Vector3 normal, Vector2 texture)
            {
                int index = vertices.Count;
                vertices.Add(vertex);
                normals.Add(normal);
                uv.Add(texture);
                return index;
            }
        }
    }
}
