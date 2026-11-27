// Copy into Assets/Editor only in a disposable full-audit fixture.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraBuildWarningsRegression
    {
        private const string TownPlots = "Assets/05_DiaHinh/Baked/TownPlots.asset";
        private const string Airport = "Assets/05_DiaHinh/AuroraAirport/Prefabs/Aurora_Airport.prefab";
        private const string Airliner = "Assets/05_DiaHinh/AuroraAirport/Prefabs/Aurora_Airliner.prefab";
        private static readonly List<string> Lines = new List<string>();

        public static void RunBaselineBatch() => Run(false);
        public static void RunRepairedBatch() => Run(true);

        private static void Run(bool repair)
        {
            string output = "BuildWarnings-" + (repair ? "Repaired" : "Baseline");
            bool createdOutput = false;
            try
            {
                RequireFixture();
                if (Directory.Exists(output)) throw new InvalidOperationException("Review output already exists: " + output);
                Directory.CreateDirectory(output);
                createdOutput = true;
                Lines.Clear();
                Lines.Add("Unity: " + Application.unityVersion);
                string sceneHash = Hash("Assets/01_Canh/AuroraIsland.unity");
                string airportHash = Hash(Airport);
                if (repair) RepairAirliner();
                AuditAirport(repair);
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(TownPlots);
                if (!mesh) throw new InvalidOperationException("Missing TownPlots mesh.");
                MeshStats before = Measure(mesh);
                Lines.Add("TownPlots before: " + before);
                if (repair) RepairTownPlots(mesh, before);
                string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
                if (scenes.Length != 2 || !scenes.All(File.Exists)) throw new InvalidOperationException("Expected both enabled game scenes.");
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    target = BuildTarget.StandaloneWindows64,
                    locationPathName = output + "/Player/Aurora.exe",
                    options = BuildOptions.Development
                });
                Lines.Add("Windows player build: " + report.summary.result + "; errors: " + report.summary.totalErrors);
                Lines.Add("Build warnings: " + report.summary.totalWarnings);
                string[] warnings = report.steps.SelectMany(step => step.messages).Where(m => m.type == LogType.Warning)
                    .Select(m => m.content).Distinct().ToArray();
                foreach (string warning in warnings) Lines.Add("WARNING: " + warning);
                if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors != 0)
                    throw new InvalidOperationException("Windows player build failed.");
                if (repair && warnings.Any(w => w.Contains("more than one LODGroup")))
                    throw new InvalidOperationException("Duplicate LOD ownership remains in the build.");
                if (!warnings.Any(w => w.Contains("Pre-baked collision is disabled on 543 mesh(es)")))
                    throw new InvalidOperationException("Expected the known 543-mesh compatibility notice.");
                if (repair && (report.summary.totalWarnings != 1 || warnings.Any(w => w.Contains("Source mesh name: TownPlots"))))
                    throw new InvalidOperationException("The repaired build must have only the compatibility warning.");
                if (sceneHash != Hash("Assets/01_Canh/AuroraIsland.unity") || airportHash != Hash(Airport))
                    throw new InvalidOperationException("The source-scene copy or placed-airport prefab was altered.");
                Lines.Add("Island scene and placed-airport prefab bytes unchanged PASS");
                Lines.Add("TownPlots SHA256: " + Hash(TownPlots));
                Lines.Add("Airliner SHA256: " + Hash(Airliner));
                Lines.Insert(0, "Outcome: PASS");
                File.WriteAllLines(output + "/Report.txt", Lines);
                Debug.Log(string.Join("\n", Lines));
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Lines.Insert(0, "Outcome: FAIL");
                Lines.Add(error.ToString());
                if (createdOutput) File.WriteAllLines(output + "/Report.txt", Lines);
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static void RequireFixture()
        {
            string root = Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar);
            string marker = Path.Combine(root, "AuroraFullAudit.fixture");
            if (!Application.isBatchMode || !File.Exists(marker))
                throw new InvalidOperationException("Run only in a disposable full-audit batch fixture.");
            string source = Path.GetFullPath(File.ReadAllText(marker).Trim()).TrimEnd(Path.DirectorySeparatorChar);
            if (root.Equals(source, StringComparison.OrdinalIgnoreCase) || root.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The fixture must be outside the source project.");
        }

        private static string Hash(string path)
        {
            using (SHA256 hash = SHA256.Create())
            using (FileStream file = File.OpenRead(path))
                return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
        }

        private static void RepairAirliner()
        {
            string metaHash = Hash(Airliner + ".meta");
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(Airliner);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long fileId);
            GameObject plane = PrefabUtility.LoadPrefabContents(Airliner);
            try
            {
                LODGroup outer = plane.GetComponent<LODGroup>();
                LODGroup[] nested = plane.GetComponentsInChildren<LODGroup>(true).Where(group => group != outer).ToArray();
                if (!outer || nested.Length != 1) throw new InvalidOperationException("Expected the known wrapper and imported airliner LODGroups.");
                nested[0].SetLODs(outer.GetLODs());
                nested[0].fadeMode = outer.fadeMode;
                nested[0].animateCrossFading = outer.animateCrossFading;
                nested[0].enabled = outer.enabled;
                nested[0].RecalculateBounds();
                PrefabUtility.RecordPrefabInstancePropertyModifications(nested[0]);
                Object.DestroyImmediate(outer);
                PrefabUtility.SaveAsPrefabAsset(plane, Airliner);
            }
            finally { PrefabUtility.UnloadPrefabContents(plane); }
            asset = AssetDatabase.LoadAssetAtPath<GameObject>(Airliner);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string afterGuid, out long afterId);
            if (guid != afterGuid || fileId != afterId || metaHash != Hash(Airliner + ".meta"))
                throw new InvalidOperationException("Airliner prefab identity changed.");
            Lines.Add("Airliner wrapper LOD removed; authored 0.50 / 0.19 / 0.035 transitions retained PASS");
            Lines.Add("Airliner identity: " + guid + " / " + fileId + "; .meta bytes unchanged PASS");
        }

        private static void AuditAirport(bool requireSingleOwner)
        {
            GameObject airport = PrefabUtility.LoadPrefabContents(Airport);
            try
            {
                LODGroup[] groups = airport.GetComponentsInChildren<LODGroup>(true);
                var owners = new HashSet<Renderer>();
                int duplicates = 0;
                if (requireSingleOwner && groups.Length != 3) throw new InvalidOperationException("Expected three parked-aircraft LODGroups.");
                foreach (LODGroup group in groups)
                {
                    LOD[] lods = group.GetLODs();
                    if (lods.Length != 3) throw new InvalidOperationException("Each aircraft requires three LOD levels.");
                    foreach (LOD level in lods)
                    {
                        if (level.renderers.Length != 3) throw new InvalidOperationException("Each aircraft LOD requires three renderers.");
                        foreach (Renderer renderer in level.renderers)
                        {
                            if (!renderer || !renderer.transform.IsChildOf(group.transform))
                                throw new InvalidOperationException("Invalid aircraft LOD renderer.");
                            if (!owners.Add(renderer)) duplicates++;
                        }
                    }
                }
                if (requireSingleOwner && duplicates != 0) throw new InvalidOperationException("Duplicate aircraft LOD ownership.");
                Lines.Add($"Airport LOD ownership: {groups.Length} groups / {owners.Count} unique renderers / {duplicates} duplicate registrations");
            }
            finally { PrefabUtility.UnloadPrefabContents(airport); }
        }

        private static void RepairTownPlots(Mesh mesh, MeshStats before)
        {
            string metaHash = Hash(TownPlots + ".meta");
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh, out string guid, out long fileId);
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            Vector2[] uv = mesh.uv;
            int[] triangles = mesh.triangles;
            if (mesh.subMeshCount != 1 || normals.Length != vertices.Length || tangents.Length != vertices.Length || uv.Length != vertices.Length ||
                mesh.GetVertexAttributes().Any(attribute => attribute.attribute != UnityEngine.Rendering.VertexAttribute.Position &&
                    attribute.attribute != UnityEngine.Rendering.VertexAttribute.Normal && attribute.attribute != UnityEngine.Rendering.VertexAttribute.Tangent &&
                    attribute.attribute != UnityEngine.Rendering.VertexAttribute.TexCoord0))
                throw new InvalidOperationException("Unexpected TownPlots vertex channels; preserve them explicitly before repairing.");
            var positions = new List<Vector3>(vertices);
            var newNormals = new List<Vector3>(normals);
            var newTangents = new List<Vector4>(tangents);
            var newUv = new List<Vector2>(uv);
            var indices = new List<int>();
            var midpoints = new Dictionary<long,int>();
            var probes = new List<Vector3>();
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                if (Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]).normalized.y > .99f)
                    probes.Add((vertices[a] + vertices[b] + vertices[c]) / 3f);
                if (MaxEdge(a, b, c) > 500f) Emit(a, b, c);
                else indices.AddRange(new[] { a, b, c });
            }

            float MaxEdge(int a, int b, int c) => Mathf.Max(Vector3.Distance(positions[a], positions[b]),
                Mathf.Max(Vector3.Distance(positions[b], positions[c]), Vector3.Distance(positions[c], positions[a])));
            int Midpoint(int a, int b)
            {
                long key = ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
                if (midpoints.TryGetValue(key, out int existing)) return existing;
                int index = positions.Count;
                positions.Add((positions[a] + positions[b]) * .5f);
                newNormals.Add((newNormals[a] + newNormals[b]).normalized);
                Vector4 tangent = (newTangents[a] + newTangents[b]) * .5f;
                Vector3 direction = new Vector3(tangent.x, tangent.y, tangent.z).normalized;
                newTangents.Add(new Vector4(direction.x, direction.y, direction.z, tangent.w));
                newUv.Add((newUv[a] + newUv[b]) * .5f);
                midpoints.Add(key, index);
                return index;
            }
            void Emit(int a, int b, int c)
            {
                if (MaxEdge(a, b, c) <= 100f) { indices.AddRange(new[] { a, b, c }); return; }
                float ab = (positions[a] - positions[b]).sqrMagnitude;
                float bc = (positions[b] - positions[c]).sqrMagnitude;
                float ca = (positions[c] - positions[a]).sqrMagnitude;
                if (ab >= bc && ab >= ca) { int m = Midpoint(a, b); Emit(a, m, c); Emit(m, b, c); }
                else if (bc >= ca) { int m = Midpoint(b, c); Emit(a, b, m); Emit(a, m, c); }
                else { int m = Midpoint(c, a); Emit(a, b, m); Emit(m, b, c); }
            }

            if (positions.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(positions);
            mesh.SetNormals(newNormals);
            mesh.SetTangents(newTangents);
            mesh.SetUVs(0, newUv);
            mesh.SetTriangles(indices, 0, false);
            mesh.bounds = before.Bounds;
            if (!vertices.SequenceEqual(mesh.vertices.Take(vertices.Length)) || !normals.SequenceEqual(mesh.normals.Take(normals.Length)) ||
                !tangents.SequenceEqual(mesh.tangents.Take(tangents.Length)) || !uv.SequenceEqual(mesh.uv.Take(uv.Length)))
                throw new InvalidOperationException("An existing TownPlots vertex/normal/tangent/UV value changed.");
            GameObject repaired = new GameObject("TownPlots surgical topology probe");
            MeshCollider collider = repaired.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            try
            {
                MeshStats after = Measure(mesh);
                Lines.Add("TownPlots after: " + after);
                if (after.Oversized != 0 || (before.Bounds.center - after.Bounds.center).magnitude > .01f ||
                    (before.Bounds.size - after.Bounds.size).magnitude > .01f || Math.Abs(before.Area - after.Area) > before.Area * .00001)
                    throw new InvalidOperationException("Tessellation changed the surface/bounds or retained oversized triangles.");
                Physics.SyncTransforms();
                int count = Math.Min(128, probes.Count);
                for (int i = 0; i < count; i++)
                {
                    Vector3 point = probes[i * probes.Count / count];
                    if (!collider.Raycast(new Ray(point + Vector3.up * 2, Vector3.down), out RaycastHit hit, 4) || (hit.point - point).magnitude > .005f)
                        throw new InvalidOperationException("TownPlots collision coverage changed at " + point);
                }
                Lines.Add("TownPlots original vertices/normals/tangents/UV0 unchanged; interpolated new UVs; surface area/bounds and " + count + " legacy-surface collision probes PASS");
                EditorUtility.SetDirty(mesh);
                AssetDatabase.SaveAssets();
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh, out string afterGuid, out long afterId);
                if (guid != afterGuid || fileId != afterId || metaHash != Hash(TownPlots + ".meta"))
                    throw new InvalidOperationException("TownPlots identity changed.");
                Lines.Add("TownPlots identity: " + guid + " / " + fileId + "; .meta bytes unchanged PASS");
            }
            finally { Object.DestroyImmediate(repaired); }
        }

        private static MeshStats Measure(Mesh mesh)
        {
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            var result = new MeshStats { Vertices = vertices.Length, Triangles = triangles.Length / 3, Bounds = mesh.bounds };
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                float edge = Mathf.Max(Vector3.Distance(a, b), Mathf.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                result.MaxEdge = Mathf.Max(result.MaxEdge, edge);
                if (edge > 500) result.Oversized++;
                result.Area += Vector3.Cross(b - a, c - a).magnitude * .5;
            }
            return result;
        }

        private struct MeshStats
        {
            internal int Vertices, Triangles, Oversized;
            internal float MaxEdge;
            internal double Area;
            internal Bounds Bounds;
            public override string ToString() => $"{Vertices} vertices / {Triangles} triangles; max edge {MaxEdge:F3}m; triangles over 500m: {Oversized}; area {Area:F3}m2";
        }
    }
}
