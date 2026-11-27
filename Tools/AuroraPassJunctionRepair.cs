// Fixture-only companion to AuroraRoadbedTerrainRepair.cs. Preserve existing
// mesh assets/fileIDs and modify only vertices that match the legacy generator.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using static TeslaRoadster.EditorTools.AuroraIslandRoadMesh;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraPassJunctionRepair
    {
        private const string Baked = "Assets/05_DiaHinh/Baked/";
        private const string TerrainPath = Baked + "Terrain.asset";
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";

        private readonly struct PositionKey : IEquatable<PositionKey>
        {
            private readonly int x, y, z;
            internal PositionKey(Vector3 p)
            {
                x = Mathf.RoundToInt(p.x * 1000f);
                y = Mathf.RoundToInt(p.y * 1000f);
                z = Mathf.RoundToInt(p.z * 1000f);
            }
            public bool Equals(PositionKey other) => x == other.x && y == other.y && z == other.z;
            public override bool Equals(object obj) => obj is PositionKey other && Equals(other);
            public override int GetHashCode() => (x * 397 ^ y) * 397 ^ z;
        }

        private readonly struct VertexPatch
        {
            internal readonly Vector3 Before, After, OldNormal, NewNormal;
            internal readonly Vector4 OldTangent, NewTangent;
            internal VertexPatch(Vector3 before, Vector3 after, Vector3 oldNormal, Vector3 newNormal,
                Vector4 oldTangent, Vector4 newTangent)
            {
                Before = before; After = after; OldNormal = oldNormal; NewNormal = newNormal;
                OldTangent = oldTangent; NewTangent = newTangent;
            }
        }

        public static void RunBatch()
        {
            string fixture = null;
            var report = new StringBuilder();
            int exitCode = 1;
            try
            {
                fixture = AuroraRoadbedTerrainRepair.RequireFixture(out string source);
                string sceneHash = Hash(Path.Combine(fixture, ScenePath));
                string terrainHash = Hash(Path.Combine(fixture, TerrainPath));
                List<Route> oldRoutes = Routes(levelPassJunctions: false);
                List<Route> newRoutes = Routes();
                ValidatePlans(oldRoutes, newRoutes, report);
                var oldStrands = Build(oldRoutes);
                var newStrands = Build(newRoutes);
                var changedAssets = new SortedDictionary<string, string>(StringComparer.Ordinal);
                var sourceHashes = new Dictionary<string, string>(StringComparer.Ordinal);
                var assets = new[] {
                    ("Asphalt", "Asphalt"), ("AirportAccess", "AirportAccess"), ("Dirt", "Dirt"),
                    ("Concrete", "Sidewalk"), ("Gravel", "Shoulders"), ("White", "WhitePaint"),
                    ("Yellow", "YellowPaint"), ("Red", "RaceRed"), ("Dark", "DarkPaint"),
                    ("CircuitRunoff", "CircuitRunoff"), ("CircuitWall", "CircuitWall"),
                    ("CircuitWallAccent", "CircuitWallAccent"), ("CircuitFence", "CircuitFence"),
                    ("HighwayGuardrail", "HighwayGuardrail"), ("HighwayGuardrailCollision", "HighwayGuardrailCollision") };
                foreach (var asset in assets)
                {
                    var field = typeof(Strands).GetField(asset.Item1, BindingFlags.Instance | BindingFlags.NonPublic);
                    if (field == null) throw new InvalidOperationException("Missing geometry field " + asset.Item1);
                    var before = (Geometry)field.GetValue(oldStrands);
                    var after = (Geometry)field.GetValue(newStrands);
                    bool rendered = asset.Item1 != "HighwayGuardrailCollision";
                    var patches = BuildPatches(before, after, rendered);
                    if (patches.Count == 0) continue;
                    string path = Baked + asset.Item2 + "Mesh.asset";
                    string fullPath = Path.Combine(fixture, path);
                    // Require an existing normal asset, never create/relink anything.
                    if (!File.Exists(fullPath) || (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Missing or linked existing mesh asset: " + path);
                    string beforeHash = Hash(fullPath);
                    sourceHashes[path] = Hash(Path.Combine(source, path));
                    Mesh[] meshes = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().ToArray();
                    if (meshes.Length == 0) throw new InvalidOperationException("No mesh subassets in " + path);
                    int changedVertices = 0, changedNormals = 0, changedTangents = 0, changedMeshes = 0;
                    foreach (Mesh mesh in meshes)
                    {
                        if (EditorUtility.IsDirty(mesh)) throw new InvalidOperationException("Already-dirty mesh: " + mesh.name);
                        if (PatchMesh(mesh, patches, out int positions, out int normals, out int tangents))
                        {
                            changedMeshes++;
                            changedVertices += positions;
                            changedNormals += normals;
                            changedTangents += tangents;
                        }
                    }
                    report.AppendLine($"MESH: {path}; changed submeshes {changedMeshes}; vertices {changedVertices}; normals {changedNormals}; tangents {changedTangents}.");
                    if (Hash(fullPath) != beforeHash) changedAssets.Add(path, beforeHash);
                }

                AuroraRoadbedTerrainRepair.Repair(fixture, source, report, includePassJunctions: true);
                if (Hash(Path.Combine(fixture, ScenePath)) != sceneHash)
                    throw new InvalidOperationException("The saved island scene changed.");
                foreach (var sourceHash in sourceHashes)
                    if (Hash(Path.Combine(source, sourceHash.Key)) != sourceHash.Value)
                        throw new InvalidOperationException("Source mesh changed during fixture repair: " + sourceHash.Key);
                bool terrainChanged = Hash(Path.Combine(fixture, TerrainPath)) != terrainHash;
                report.AppendLine("ChangedAssets: " + (changedAssets.Count + (terrainChanged ? 1 : 0)));
                foreach (var asset in changedAssets)
                {
                    report.AppendLine("CHANGED_ASSET|" + asset.Key + "|" + asset.Value + "|" + Hash(Path.Combine(fixture, asset.Key)));
                    report.AppendLine("SOURCE_ASSET|" + asset.Key + "|" + sourceHashes[asset.Key]);
                }
                if (terrainChanged)
                    report.AppendLine("CHANGED_ASSET|" + TerrainPath + "|" + terrainHash + "|" + Hash(Path.Combine(fixture, TerrainPath)));
                if (changedAssets.Count == 0 && !terrainChanged)
                    report.AppendLine("Result: NO CHANGES. No legacy-matching mesh/terrain updates were needed; verify with the physical Map audit.");
                report.AppendLine("Scene SHA256 (unchanged): " + sceneHash);
                report.AppendLine("All source mesh hashes remained unchanged. No scene, asset GUID or mesh fileID was rebuilt/replaced.");
                report.Insert(0, "Outcome: PASS\n");
                exitCode = 0;
            }
            catch (Exception error)
            {
                report.Insert(0, "Outcome: FAIL\n");
                report.AppendLine(error.ToString());
                Debug.LogException(error);
            }
            if (fixture != null)
                File.WriteAllText(Path.Combine(fixture, "AuroraPassJunctionRepair.txt"), report.ToString());
            Debug.Log(report.ToString());
            EditorApplication.Exit(exitCode);
        }

        private static Strands Build(List<Route> routes)
        {
            var strands = new Strands();
            foreach (Route route in routes) { strands.SurfaceGeometry(route); strands.Mark(route); }
            strands.TownIntersections();
            return strands;
        }

        private static void ValidatePlans(List<Route> oldRoutes, List<Route> newRoutes, StringBuilder report)
        {
            Route oldTrunk = oldRoutes[0], trunk = newRoutes[0], dirt = newRoutes[3];
            foreach (Route route in newRoutes)
            {
                float limit = route.Kind == Surface.Dirt ? .1051f : .0831f;
                for (int i = 1; i < route.Positions.Length; i++)
                    if (Mathf.Abs(route.Positions[i].y - route.Positions[i - 1].y) >
                        limit * (route.Stations[i] - route.Stations[i - 1]))
                        throw new InvalidOperationException("Repair exceeds the road grade limit: " + route.Name);
            }
            if (Mathf.Abs(trunk.Positions[0].y - oldTrunk.Positions[0].y) > .001f ||
                Mathf.Abs(trunk.Positions[trunk.Positions.Length - 1].y - oldTrunk.Positions[oldTrunk.Positions.Length - 1].y) > .001f)
                throw new InvalidOperationException("Repair moved a coastal trunk endpoint.");
            int joins = 0;
            foreach (var connection in trunk.Connections)
            {
                if (!ReferenceEquals(connection.other, dirt))
                {
                    if (Mathf.Abs(trunk.At(connection.station, out _).y - oldTrunk.At(connection.station, out _).y) > .001f)
                        throw new InvalidOperationException("Repair moved an unrelated trunk junction.");
                    continue;
                }
                float level = trunk.At(connection.station, out _).y;
                float passLevel = dirt.At(connection.otherStation, out _).y;
                if (Mathf.Abs(passLevel - level - .026f) > .001f)
                    throw new InvalidOperationException("Repaired pass/trunk endpoint elevations disagree.");
                foreach (float offset in new[] { -6f, 0f, 6f })
                    if (Mathf.Abs(trunk.At(connection.station + offset, out _).y - level) > .001f ||
                        Mathf.Abs(dirt.At(connection.otherStation + offset, out _).y - passLevel) > .001f)
                        throw new InvalidOperationException("Repaired junction footprint is not level.");
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "JUNCTION: trunk station {0:F5}; world XZ {1}; trunk height {2:F6}; pass height {3:F6}.",
                    connection.station, new Vector2(trunk.At(connection.station, out _).x, trunk.At(connection.station, out _).z), level, passLevel));
                joins++;
            }
            if (joins != 2) throw new InvalidOperationException("Expected both trunk/pass junctions.");
        }

        private static List<T> Values<T>(Geometry geometry, string field)
        {
            var info = typeof(Geometry).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            if (info == null) throw new InvalidOperationException("Missing geometry data " + field);
            return (List<T>)info.GetValue(geometry);
        }

        private static Dictionary<PositionKey, List<VertexPatch>> BuildPatches(Geometry before, Geometry after, bool rendered)
        {
            List<Vector3> oldVertices = Values<Vector3>(before, "vertices");
            List<Vector3> newVertices = Values<Vector3>(after, "vertices");
            List<int> oldTriangles = Values<int>(before, "triangles");
            List<int> newTriangles = Values<int>(after, "triangles");
            if (oldVertices.Count != newVertices.Count || !oldTriangles.SequenceEqual(newTriangles))
                throw new InvalidOperationException("Geometry topology changed; a surgical vertex repair is not possible.");
            var result = new Dictionary<PositionKey, List<VertexPatch>>();
            bool positionsDiffer = false;
            for (int i = 0; i < oldVertices.Count; i++)
                if ((oldVertices[i] - newVertices[i]).sqrMagnitude > 1e-10f) { positionsDiffer = true; break; }
            if (!positionsDiffer) return result;

            Mesh oldMesh = null, newMesh = null;
            try
            {
                Vector3[] oldNormals = null, newNormals = null;
                Vector4[] oldTangents = null, newTangents = null;
                if (rendered)
                {
                    // Calculate the generator's global normals before matching tiled
                    // subassets, retaining smooth shading across their shared edges.
                    oldMesh = TemporaryMesh(before);
                    newMesh = TemporaryMesh(after);
                    oldNormals = oldMesh.normals; newNormals = newMesh.normals;
                    oldTangents = oldMesh.tangents; newTangents = newMesh.tangents;
                }
                for (int i = 0; i < oldVertices.Count; i++)
                {
                    Vector3 oldNormal = rendered ? oldNormals[i] : Vector3.zero;
                    Vector3 newNormal = rendered ? newNormals[i] : Vector3.zero;
                    Vector4 oldTangent = rendered ? oldTangents[i] : Vector4.zero;
                    Vector4 newTangent = rendered ? newTangents[i] : Vector4.zero;
                    if ((oldVertices[i] - newVertices[i]).sqrMagnitude <= 1e-10f &&
                        (oldNormal - newNormal).sqrMagnitude <= 1e-10f &&
                        (oldTangent - newTangent).sqrMagnitude <= 1e-10f) continue;
                    var key = new PositionKey(oldVertices[i]);
                    if (!result.TryGetValue(key, out List<VertexPatch> list))
                        result.Add(key, list = new List<VertexPatch>());
                    list.Add(new VertexPatch(oldVertices[i], newVertices[i], oldNormal, newNormal, oldTangent, newTangent));
                }
            }
            finally
            {
                if (oldMesh != null) Object.DestroyImmediate(oldMesh);
                if (newMesh != null) Object.DestroyImmediate(newMesh);
            }
            return result;
        }

        private static Mesh TemporaryMesh(Geometry geometry)
        {
            List<Vector3> vertices = Values<Vector3>(geometry, "vertices");
            var mesh = new Mesh { indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(Values<int>(geometry, "triangles"), 0);
            mesh.SetUVs(0, Values<Vector2>(geometry, "uv"));
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static bool PatchMesh(Mesh mesh, Dictionary<PositionKey, List<VertexPatch>> patches,
            out int positions, out int normalChanges, out int tangentChanges)
        {
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            bool hasNormals = normals.Length == vertices.Length;
            bool hasTangents = tangents.Length == vertices.Length;
            positions = normalChanges = tangentChanges = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!patches.TryGetValue(new PositionKey(vertices[i]), out List<VertexPatch> candidates)) continue;
                int best = -1;
                float bestNormal = float.PositiveInfinity;
                for (int c = 0; c < candidates.Count; c++)
                {
                    if ((vertices[i] - candidates[c].Before).sqrMagnitude > .002f * .002f) continue;
                    float distance = hasNormals ? (normals[i] - candidates[c].OldNormal).sqrMagnitude : 0f;
                    if (best < 0 || distance < bestNormal) { best = c; bestNormal = distance; }
                }
                if (best < 0) continue; // Preserve positions that no longer match legacy.
                VertexPatch patch = candidates[best];
                foreach (VertexPatch candidate in candidates)
                    if ((candidate.After - patch.After).sqrMagnitude > .002f * .002f &&
                        (!hasNormals || (candidate.OldNormal - patch.OldNormal).sqrMagnitude < 1e-8f))
                        throw new InvalidOperationException("Ambiguous legacy vertex in " + mesh.name + " at " + vertices[i]);
                if ((vertices[i] - patch.After).sqrMagnitude > 1e-10f)
                {
                    vertices[i] = patch.After;
                    positions++;
                }
                // Preserve custom normals/tangents; update only generator matches.
                if (hasNormals && bestNormal < 1e-8f && (normals[i] - patch.NewNormal).sqrMagnitude > 1e-10f)
                {
                    normals[i] = patch.NewNormal;
                    normalChanges++;
                }
                if (hasTangents && (tangents[i] - patch.OldTangent).sqrMagnitude < 1e-8f &&
                    (tangents[i] - patch.NewTangent).sqrMagnitude > 1e-10f)
                {
                    tangents[i] = patch.NewTangent;
                    tangentChanges++;
                }
            }
            if (positions == 0 && normalChanges == 0 && tangentChanges == 0) return false;
            if (positions > 0) mesh.vertices = vertices;
            if (normalChanges > 0) mesh.normals = normals;
            if (tangentChanges > 0) mesh.tangents = tangents;
            if (positions > 0) mesh.RecalculateBounds();
            Vector3[] verified = mesh.vertices;
            if (verified.Length != vertices.Length) throw new InvalidOperationException("Mesh vertex count changed.");
            for (int i = 0; i < vertices.Length; i++)
                if (verified[i] != vertices[i]) throw new InvalidOperationException("Mesh read-back differs in " + mesh.name);
            EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssetIfDirty(mesh);
            return true;
        }

        private static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
    }
}
#endif
