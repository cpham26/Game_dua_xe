// Install only in Assets/Editor of an isolated AuroraFullAudit.fixture project.
// RunBatch never opens or saves a scene, and saves only the existing Terrain.asset.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraRoadbedTerrainRepair
    {
        private const string TerrainPath = "Assets/05_DiaHinh/Baked/Terrain.asset";
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";
        private const string Marker = "AuroraFullAudit.fixture";
        private const string ReportName = "AuroraRoadbedTerrainRepair.txt";

        private readonly struct SampleChange
        {
            internal readonly int X, Z;
            internal readonly float NormalizedHeight;

            internal SampleChange(int x, int z, float normalizedHeight)
            {
                X = x;
                Z = z;
                NormalizedHeight = normalizedHeight;
            }
        }

        public static void RunBatch()
        {
            var report = new StringBuilder();
            string fixture = null;
            int exitCode = 1;
            try
            {
                fixture = RequireFixture(out string source);
                Repair(fixture, source, report);
                report.Insert(0, "Outcome: PASS\n");
                exitCode = 0;
            }
            catch (Exception error)
            {
                report.Insert(0, "Outcome: FAIL\n");
                report.AppendLine(error.ToString());
                Debug.LogException(error);
            }
            // Never create a report in an unverified project, including the source.
            if (fixture != null)
                File.WriteAllText(Path.Combine(fixture, ReportName), report.ToString());
            Debug.Log(report.ToString());
            EditorApplication.Exit(exitCode);
        }

        internal static string RequireFixture(out string source)
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Terrain repair requires an isolated batch-mode fixture.");
            string fixture = FullPath(Path.Combine(Application.dataPath, ".."));
            string marker = Path.Combine(fixture, Marker);
            if (!File.Exists(marker))
                throw new InvalidOperationException("Missing isolated fixture marker: " + Marker);
            string markedSource = File.ReadAllText(marker).Trim();
            if (!Path.IsPathRooted(markedSource))
                throw new InvalidOperationException("The fixture marker must contain its absolute source project path.");
            source = FullPath(markedSource);
            if (SamePath(fixture, source) || fixture.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Refusing to repair terrain in or beneath the source project.");
            if (!Directory.Exists(Path.Combine(source, "ProjectSettings")) ||
                !File.Exists(Path.Combine(source, TerrainPath)) ||
                !Directory.Exists(Path.Combine(fixture, "ProjectSettings")) ||
                !File.Exists(Path.Combine(fixture, TerrainPath)))
                throw new InvalidOperationException("Expected existing source and fixture Unity projects with Terrain.asset.");
            // A linked fixture asset could otherwise write through to the original.
            RejectLinkedPath(Path.Combine(fixture, TerrainPath));
            return fixture;
        }

        internal static void Repair(string fixture, string source, StringBuilder report, bool includePassJunctions = false)
        {
            string fixtureTerrain = Path.Combine(fixture, TerrainPath);
            string sourceTerrain = Path.Combine(source, TerrainPath);
            string scene = Path.Combine(fixture, ScenePath);
            string sourceHash = Hash(sourceTerrain);
            string beforeHash = Hash(fixtureTerrain);
            string sceneHash = Hash(scene);
            var data = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainPath);
            if (data == null || AssetDatabase.GetAssetPath(data) != TerrainPath)
                throw new InvalidOperationException("Could not load the existing terrain asset.");
            if (Mathf.Abs(data.size.x - Width) > .001f || Mathf.Abs(data.size.y - Height) > .001f ||
                Mathf.Abs(data.size.z - Length) > .001f || data.heightmapResolution < 2)
                throw new InvalidOperationException("Terrain dimensions differ from the authored Aurora coordinate system.");
            if (EditorUtility.IsDirty(data))
                throw new InvalidOperationException("Terrain is already dirty; refusing to mix pending edits with this repair.");

            int resolution = data.heightmapResolution;
            float dx = data.size.x / (resolution - 1);
            float dz = data.size.z / (resolution - 1);
            var origin = new Vector3(-Width * .5f, Floor, -Length * .5f);
            float quantum = data.size.y / 65535f;
            float matchTolerance = Mathf.Max(.0001f, quantum * 1.5f);
            float materialDelta = Mathf.Max(.001f, quantum * 2f);
            List<Route> routes = Routes();
            List<Route> legacyRoutes = Routes(levelPassJunctions: false);
            var fixedBed = new Roadbed(routes);
            var legacyBed = new LegacyRoadbed(legacyRoutes);
            bool[,] candidates = CandidateSamples(routes, origin, dx, dz, resolution);
            if (includePassJunctions)
                IncludeChangedRouteSamples(candidates, legacyRoutes, routes, origin, dx, dz, resolution);
            float[,] before = data.GetHeights(0, 0, resolution, resolution);
            var changes = new List<SampleChange>();
            int considered = 0, equivalent = 0, alreadyFixed = 0, preserved = 0;
            float maxDelta = 0f;

            for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++)
            {
                if (!candidates[z, x]) continue;
                considered++;
                var point = new Vector2(origin.x + x * dx, origin.z + z * dz);
                float legacy = legacyBed.HeightAt(point);
                float corrected = fixedBed.HeightAt(point);
                float saved = origin.y + before[z, x] * data.size.y;
                if (!Finite(saved) || !Finite(legacy) || !Finite(corrected))
                    throw new InvalidOperationException("Non-finite terrain value at " + point);
                if (Mathf.Abs(corrected - legacy) <= materialDelta)
                {
                    equivalent++;
                    continue;
                }
                if (Mathf.Abs(saved - corrected) <= matchTolerance)
                {
                    alreadyFixed++;
                    continue;
                }
                if (Mathf.Abs(saved - legacy) > matchTolerance)
                {
                    preserved++;
                    continue;
                }
                float normalized = Mathf.Clamp01((corrected - origin.y) / data.size.y);
                if (Mathf.Abs(normalized - before[z, x]) * data.size.y <= quantum * .5f)
                {
                    equivalent++;
                    continue;
                }
                changes.Add(new SampleChange(x, z, normalized));
                maxDelta = Mathf.Max(maxDelta, Mathf.Abs(normalized - before[z, x]) * data.size.y);
                if (changes.Count <= 16)
                    report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "CHANGE: sample ({0},{1}); world XZ ({2:F5},{3:F5}); saved {4:F6}; legacy {5:F6}; fixed {6:F6}",
                        x, z, point.x, point.y, saved, legacy, corrected));
            }

            report.AppendLine("Asset: " + TerrainPath);
            report.AppendLine("Coordinate origin: authored (-Width/2, Floor, -Length/2); no scene opened or saved.");
            report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "Resolution: {0}; 16-bit quantum: {1:F6} m; legacy match tolerance: {2:F6} m; material delta threshold: {3:F6} m.",
                resolution, quantum, matchTolerance, materialDelta));
            report.AppendLine($"Candidate samples near sidewalk-bearing roads{(includePassJunctions ? " and changed pass/trunk profiles" : "")}: {considered}; equivalent: {equivalent}; already fixed: {alreadyFixed}; preserved non-legacy/custom samples: {preserved}.");

            if (changes.Count != 0)
            {
                // Changes are ordered by row, then column. Write only their contiguous
                // runs; never round-trip untouched samples through SetHeights.
                for (int first = 0; first < changes.Count;)
                {
                    int last = first + 1;
                    while (last < changes.Count && changes[last].Z == changes[first].Z &&
                        changes[last].X == changes[last - 1].X + 1) last++;
                    var row = new float[1, last - first];
                    for (int i = first; i < last; i++) row[0, i - first] = changes[i].NormalizedHeight;
                    data.SetHeightsDelayLOD(changes[first].X, changes[first].Z, row);
                    first = last;
                }
                data.SyncHeightmap();
                VerifyOnlyPlannedSamples(data, before, changes, matchTolerance);
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
                report.AppendLine("Result: repaired eligible legacy samples in the existing terrain asset.");
            }
            else
                report.AppendLine("Result: NO CHANGES. Samples are already fixed, equivalent, or preserved because their saved heights do not match legacy; terrain was not saved.");

            if (Hash(sourceTerrain) != sourceHash)
                throw new InvalidOperationException("Source terrain changed while the fixture repair was running.");
            if (Hash(scene) != sceneHash)
                throw new InvalidOperationException("Fixture scene changed while the terrain repair was running.");
            report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "Changed: {0}; skipped: {1}; maximum saved-height delta: {2:F6} m.",
                changes.Count, considered - changes.Count, maxDelta));
            report.AppendLine("Source terrain SHA256 (unchanged): " + sourceHash);
            report.AppendLine("Fixture scene SHA256 (unchanged): " + sceneHash);
            report.AppendLine("Fixture terrain SHA256 before: " + beforeHash);
            string afterHash = Hash(fixtureTerrain);
            report.AppendLine("Fixture terrain SHA256 after: " + afterHash);
            report.AppendLine("SOURCE_ASSET|" + TerrainPath + "|" + sourceHash);
            if (!includePassJunctions)
            {
                bool changed = afterHash != beforeHash;
                report.AppendLine("ChangedAssets: " + (changed ? 1 : 0));
                if (changed) report.AppendLine("CHANGED_ASSET|" + TerrainPath + "|" + beforeHash + "|" + afterHash);
            }
        }

        private static bool[,] CandidateSamples(List<Route> routes, Vector3 origin, float dx, float dz, int resolution)
        {
            var candidates = new bool[resolution, resolution];
            foreach (Route route in routes)
            {
                // Walkway means a drivable town street with sidewalks.
                if (!route.Walkway) continue;
                float radius = route.Half + 63f;
                for (int i = 1; i < route.Positions.Length; i++)
                {
                    Vector3 a = route.Positions[i - 1], b = route.Positions[i];
                    int x0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.x, b.x) - radius - origin.x) / dx), 0, resolution - 1);
                    int x1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.x, b.x) + radius - origin.x) / dx), 0, resolution - 1);
                    int z0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.z, b.z) - radius - origin.z) / dz), 0, resolution - 1);
                    int z1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.z, b.z) + radius - origin.z) / dz), 0, resolution - 1);
                    for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++) candidates[z, x] = true;
                }
            }
            return candidates;
        }

        private static void VerifyOnlyPlannedSamples(TerrainData data, float[,] before,
            List<SampleChange> changes, float tolerance)
        {
            int resolution = data.heightmapResolution;
            float[,] after = data.GetHeights(0, 0, resolution, resolution);
            int next = 0;
            for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++)
            {
                if (next < changes.Count && changes[next].X == x && changes[next].Z == z)
                {
                    if (Mathf.Abs(after[z, x] - changes[next].NormalizedHeight) * data.size.y > tolerance)
                        throw new InvalidOperationException($"Terrain read-back failed at changed sample ({x},{z}).");
                    next++;
                }
                else if (after[z, x] != before[z, x])
                    throw new InvalidOperationException($"An unplanned terrain sample changed at ({x},{z}).");
            }
            if (next != changes.Count) throw new InvalidOperationException("Not all planned samples were verified.");
        }

        private static void IncludeChangedRouteSamples(bool[,] candidates, List<Route> before, List<Route> after,
            Vector3 origin, float dx, float dz, int resolution)
        {
            if (before.Count != after.Count) throw new InvalidOperationException("Route topology changed.");
            for (int r = 0; r < before.Count; r++)
            {
                Route oldRoute = before[r], newRoute = after[r];
                if (oldRoute.Name != newRoute.Name || oldRoute.Positions.Length != newRoute.Positions.Length)
                    throw new InvalidOperationException("Route topology changed: " + oldRoute.Name);
                float radius = oldRoute.Half + (oldRoute.Kind == Surface.Dirt ? 42f : 63f);
                for (int i = 1; i < oldRoute.Positions.Length; i++)
                {
                    if (Mathf.Abs(oldRoute.Positions[i - 1].y - newRoute.Positions[i - 1].y) < .0001f &&
                        Mathf.Abs(oldRoute.Positions[i].y - newRoute.Positions[i].y) < .0001f) continue;
                    Vector3 a = oldRoute.Positions[i - 1], b = oldRoute.Positions[i];
                    int x0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.x, b.x) - radius - origin.x) / dx), 0, resolution - 1);
                    int x1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.x, b.x) + radius - origin.x) / dx), 0, resolution - 1);
                    int z0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.z, b.z) - radius - origin.z) / dz), 0, resolution - 1);
                    int z1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.z, b.z) + radius - origin.z) / dz), 0, resolution - 1);
                    for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++) candidates[z, x] = true;
                }
            }
        }

        private static string FullPath(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static void RejectLinkedPath(string path)
        {
            for (string current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Linked fixture paths are not allowed: " + current);
        }

        private static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        // Standalone copy of the pre-fix Roadbed. Preserve its candidate lookup and
        // height calculation verbatim so only the Walkway radius differs from production.
        private sealed class LegacyRoadbed
        {
            private const float Cell = 112f;
            private readonly Dictionary<Vector2Int, List<Segment>> cells = new Dictionary<Vector2Int, List<Segment>>();

            private struct Segment
            {
                internal Vector3 A, B;
                internal float Half;
                internal Surface Kind;
            }

            internal LegacyRoadbed(IEnumerable<Route> routes)
            {
                foreach (Route route in routes)
                for (int i = 1; i < route.Positions.Length; i++)
                {
                    Vector3 a = route.Positions[i - 1], b = route.Positions[i];
                    float radius = route.Half + (route.Kind == Surface.Dirt ? 42f : route.Walkway ? 34f : 63f);
                    var segment = new Segment { A = a, B = b, Half = route.Half, Kind = route.Kind };
                    for (int z = Index(Mathf.Min(a.z, b.z) - radius); z <= Index(Mathf.Max(a.z, b.z) + radius); z++)
                    for (int x = Index(Mathf.Min(a.x, b.x) - radius); x <= Index(Mathf.Max(a.x, b.x) + radius); x++)
                    {
                        var key = new Vector2Int(x, z);
                        if (!cells.TryGetValue(key, out List<Segment> list))
                            cells[key] = list = new List<Segment>();
                        list.Add(segment);
                    }
                }
            }

            private static int Index(float value) => Mathf.FloorToInt(value / Cell);

            internal float HeightAt(Vector2 p)
            {
                float height = NaturalHeight(p);
                if (!cells.TryGetValue(new Vector2Int(Index(p.x), Index(p.y)), out List<Segment> candidates)) return height;
                float nearest = float.MaxValue, road = 0f, half = 0f;
                Surface kind = Surface.Highway;
                for (int i = 0; i < candidates.Count; i++)
                {
                    Segment segment = candidates[i];
                    var a = new Vector2(segment.A.x, segment.A.z);
                    var length = new Vector2(segment.B.x, segment.B.z) - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, length) / Mathf.Max(.001f, length.sqrMagnitude));
                    float squared = (p - (a + length * t)).sqrMagnitude;
                    if (squared >= nearest) continue;
                    nearest = squared;
                    road = Mathf.Lerp(segment.A.y, segment.B.y, t);
                    half = segment.Half;
                    kind = segment.Kind;
                }
                float fromCenter = Mathf.Sqrt(nearest);
                if (kind == Surface.Dirt)
                {
                    float cut = Mathf.Max(0f, height - road);
                    float cutBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.15f, 10f, cut));
                    float inner = half + Mathf.Lerp(4.5f, 19.0f, cutBlend);
                    float outer = half + Mathf.Lerp(24f, 38f, cutBlend);
                    float drop = Mathf.Lerp(.28f, .36f, cutBlend);
                    float dirtWeight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(inner, outer, fromCenter));
                    return Mathf.Lerp(height, road - drop, dirtWeight);
                }
                float weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(half + 23f, half + 60f, fromCenter));
                return Mathf.Lerp(height, road - .44f, weight);
            }
        }
    }
}
#endif
