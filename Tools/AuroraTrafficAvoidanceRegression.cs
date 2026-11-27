// Copied into an isolated Unity fixture by Run-AuroraTrafficAvoidanceRegression.ps1.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Globalization;
using System.Text.RegularExpressions;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.EditorTools
{
    [InitializeOnLoad]
    public static class AuroraTrafficAvoidanceRegression
    {
        private static readonly Stack<IEnumerator> Routines = new Stack<IEnumerator>();
        private static readonly List<string> Checks = new List<string>();
        private static readonly List<string> Errors = new List<string>();
        private static bool failed, finished, exitRequested;

        static AuroraTrafficAvoidanceRegression()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Tools/Validation/Run Aurora Traffic Avoidance Regression")]
        public static void RunBatch()
        {
            Checks.Clear();
            Errors.Clear();
            failed = finished = exitRequested = false;
            try
            {
                EditorSceneManager.OpenScene(Path.Combine(Application.dataPath, "01_Canh/MainScene.unity"), OpenSceneMode.Single);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error)
            {
                WriteReport("FAILED", "Could not start Play Mode: " + error);
                EditorApplication.Exit(1);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                Application.logMessageReceived += OnLogMessage;
                Routines.Clear();
                Routines.Push(RunRegression());
                EditorApplication.update -= Advance;
                EditorApplication.update += Advance;
            }
            else if (state == PlayModeStateChange.EnteredEditMode && exitRequested)
            {
                Application.logMessageReceived -= OnLogMessage;
                EditorApplication.update -= Advance;
                EditorApplication.delayCall += FinishAfterCleanup;
            }
        }

        private static void OnLogMessage(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (stack != null && stack.Contains("UnityEditor.Search.SearchDatabase")) return;
            Errors.Add(type + ": " + message);
        }

        private static void Advance()
        {
            if (finished || Routines.Count == 0) return;
            try
            {
                while (Routines.Count > 0)
                {
                    IEnumerator current = Routines.Peek();
                    if (!current.MoveNext()) { Routines.Pop(); continue; }
                    if (current.Current is IEnumerator nested) { Routines.Push(nested); continue; }
                    return;
                }
            }
            catch (Exception error)
            {
                Check(false, "Unhandled regression exception: " + error);
            }

            foreach (string error in Errors) Check(false, "Unity runtime error: " + error);
            finished = exitRequested = true;
            EditorApplication.isPlaying = false;
        }

        private static IEnumerator RunRegression()
        {
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == "AuroraIsland" &&
                UnityEngine.Object.FindAnyObjectByType<AuroraStreetTraffic>() != null &&
                UnityEngine.Object.FindAnyObjectByType<RoadsterIslandDrive>() != null,
                120f, "MainScene reaches the populated island traffic scene");

            AuroraStreetTraffic traffic = UnityEngine.Object.FindAnyObjectByType<AuroraStreetTraffic>();
            if (traffic == null) yield break;
            object actorsValue = GetMember(traffic, "actors");
            if (!(actorsValue is IEnumerable actorsEnumerable))
            {
                Check(false, "Live persistent NPC actor collection is available");
                yield break;
            }

            var actors = new List<object>();
            int walkers = 0, vehicles = 0;
            var pedestrianModels = new HashSet<string>(StringComparer.Ordinal);
            foreach (object actor in actorsEnumerable)
            {
                if (actor == null) continue;
                actors.Add(actor);
                object lane = GetMember(actor, "lane");
                bool walking = ReadBool(lane, "walking");
                Transform root = GetMember(actor, "root") as Transform;
                if (walking)
                {
                    walkers++;
                    if (root != null)
                    {
                        foreach (string model in new[] { "NPC_Duy", "NPC_Lan", "NPC_Khoa" })
                            if (root.name.StartsWith(model, StringComparison.Ordinal)) pedestrianModels.Add(model);
                    }
                }
                else vehicles++;
            }

            Check(actors.Count > 0 && walkers > 0 && vehicles > 0,
                $"Everyday traffic preserves continuous pedestrian and road-vehicle populations (walkers={walkers}, vehicles={vehicles})");
            Check(vehicles >= 350 && walkers >= 150,
                $"Expanded 8-lane vehicle and pedestrian populations are active (vehicles={vehicles}, walkers={walkers})");
            Check(pedestrianModels.SetEquals(new[] { "NPC_Duy", "NPC_Lan", "NPC_Khoa" }),
                "All three shipped pedestrian NPCs run on persistent island routes");

            TestSweptFootprintAvoidance();
            TestSchoolAndLibraryScenery(traffic, actors);
            yield return TestRoadVehicleAndPedestrianObstacles(traffic, actors, walking: false);
            yield return TestRoadVehicleAndPedestrianObstacles(traffic, actors, walking: true);
            TestHarbourCraftHasAvoidance();
        }

        private static void TestSweptFootprintAvoidance()
        {
            Type avoidance = typeof(AuroraStreetTraffic).Assembly.GetType("TeslaRoadster.UI.AuroraTrafficAvoidance");
            MethodInfo gap = FindMethod(avoidance, "FootprintGap", 9);
            if (gap == null)
            {
                Check(false, "Swept relative-footprint avoidance helper exists");
                return;
            }

            float crossing = Convert.ToSingle(gap.Invoke(null, new object[]
            {
                Vector3.zero, new Vector3(0f, 0f, 10f), .55f, .45f,
                new Vector3(5f, 0f, 5f), Vector3.left, .25f, .25f, new Vector3(-10f, 0f, 0f)
            }));
            float clear = Convert.ToSingle(gap.Invoke(null, new object[]
            {
                Vector3.zero, new Vector3(0f, 0f, 10f), .55f, .45f,
                new Vector3(8f, 0f, 5f), Vector3.left, .25f, .25f, Vector3.zero
            }));
            float walkOff = Convert.ToSingle(gap.Invoke(null, new object[]
            {
                Vector3.zero, new Vector3(0f, 0f, 10f), .55f, .45f,
                new Vector3(5f, 0f, 5f), Vector3.right, .25f, .25f, new Vector3(5f, 0f, 0f)
            }));
            Check(crossing >= 0f && crossing < 10f,
                "Continuous relative sweep detects a pedestrian crossing an NPC route before the paths intersect");
            Check(float.IsPositiveInfinity(clear), "Swept route remains clear of a stationary off-route object");
            Check(float.IsPositiveInfinity(walkOff), "A pedestrian moving away from a crossing route does not create a false blockage");
        }

        private static void TestSchoolAndLibraryScenery(AuroraStreetTraffic traffic, List<object> actors)
        {
            var lanes = new HashSet<object>();
            var profiles = new Dictionary<string, object>(StringComparer.Ordinal);
            object widest = null;
            float halfWidth = 0f;
            foreach (object actor in actors)
            {
                object lane = GetMember(actor, "lane");
                if (!ReadBool(lane, "walking")) continue;
                string label = Convert.ToString(GetMember(lane, "label"));
                if (label.Contains("Cổng Trường") || label.Contains("Thư viện & Plaza")) lanes.Add(lane);
                float width = Convert.ToSingle(GetMember(actor, "halfWidth"));
                if (widest == null || width > halfWidth) { widest = actor; halfWidth = width; }
                Transform root = GetMember(actor, "root") as Transform;
                foreach (string model in new[] { "NPC_Duy", "NPC_Lan", "NPC_Khoa" })
                    if (root != null && root.name.StartsWith(model, StringComparison.Ordinal) &&
                        (!profiles.TryGetValue(model, out object previous) ||
                         width > Convert.ToSingle(GetMember(previous, "halfWidth")))) profiles[model] = actor;
            }
            Check(lanes.Count == 2 && widest != null && profiles.Count == 3,
                "Both migrated school/library loops and all three live pedestrian probe profiles are available");
            if (lanes.Count != 2 || widest == null || profiles.Count != 3) return;

            MethodInfo query = FindMethod(typeof(AuroraStreetTraffic), "StaticObstacleGap", 1);
            if (query == null) { Check(false, "School/library native scenery query is available"); return; }
            float savedTimeScale = Time.timeScale;
            int samples = 0, blocked = 0;
            var scenery = new HashSet<string>();
            try
            {
                Time.timeScale = 0f;
                Physics.SyncTransforms();
                foreach (KeyValuePair<string, object> profile in profiles)
                {
                    object actor = profile.Value;
                    object savedLane = GetMember(actor, "lane"), savedDistance = GetMember(actor, "distance");
                    object savedPosition = GetMember(actor, "position"), savedForward = GetMember(actor, "forward");
                    try
                    {
                        Checks.Add($"DETAIL: Native walking profile: {profile.Key}, half-width={Convert.ToSingle(GetMember(actor, "halfWidth")):F4} m, probe center={GetMember(actor, "probeCenter")}, half-extents={GetMember(actor, "probeHalfExtents")}.");
                        foreach (object lane in lanes)
                        {
                            SetMember(actor, "lane", lane);
                            var path = (AuroraStreetTraffic.Lane)lane;
                            double length = path.Length;
                            if (length <= 0d) throw new InvalidOperationException("Unmeasured school/library route.");
                            int laneBlocked = 0;
                            bool previousBlocked = false;
                            foreach (AuroraStreetTraffic.Gate gate in path.gates)
                            foreach (int point in new[] { gate.entryPoint, gate.exitPoint })
                            {
                                double station = path.stations[point];
                                SetMember(actor, "distance", station);
                                SetMember(actor, "position", path.At(station, out Vector3 forward));
                                SetMember(actor, "forward", forward);
                                float gap = Convert.ToSingle(query.Invoke(traffic, new[] { actor }));
                                Checks.Add($"DETAIL: Native walking crossing endpoint: {profile.Key}, {path.label}, point={point}, position={path.points[point]}, gap={gap:F3} m.");
                            }
                            for (double station = 0d; station < length; station += .5d)
                            {
                                Vector3 position = path.At(station, out Vector3 forward);
                                SetMember(actor, "distance", station);
                                SetMember(actor, "position", position);
                                SetMember(actor, "forward", forward);
                                float gap = Convert.ToSingle(query.Invoke(traffic, new[] { actor }));
                                samples++;
                                if (float.IsNaN(gap) || gap < .5f)
                                {
                                    blocked++;
                                    laneBlocked++;
                                    if (!previousBlocked) Checks.Add($"DETAIL: Native walking scenery blockage: {profile.Key}, {GetMember(lane, "label")}, station={station:F2}, gap={gap:F3} m, position={position}.");
                                    foreach (string obstacle in WalkingSceneryAt(traffic, actor, path, station)) scenery.Add(obstacle);
                                    previousBlocked = true;
                                }
                                else previousBlocked = false;
                            }
                            Checks.Add($"DETAIL: Native walking scenery route: {profile.Key}, {GetMember(lane, "label")}, length={length:F3} m, blocked={laneBlocked}.");
                        }
                        foreach (AuroraStreetTraffic.Lane path in ReadSerializedWalkingControls())
                        {
                            SetMember(actor, "lane", path);
                            int controlBlocked = 0;
                            for (double station = 0d; station < path.Length; station += .5d)
                            {
                                SetMember(actor, "distance", station);
                                SetMember(actor, "position", path.At(station, out Vector3 forward));
                                SetMember(actor, "forward", forward);
                                float gap = Convert.ToSingle(query.Invoke(traffic, new[] { actor }));
                                if (float.IsNaN(gap) || gap < .5f) controlBlocked++;
                            }
                            Checks.Add($"DETAIL: Original serialized scenery control: {profile.Key}, {path.label}, blocked={controlBlocked} (diagnostic only; counterflow movement is tested independently).");
                        }
                    }
                    finally
                    {
                        SetMember(actor, "lane", savedLane);
                        SetMember(actor, "distance", savedDistance);
                        SetMember(actor, "position", savedPosition);
                        SetMember(actor, "forward", savedForward);
                    }
                }
                foreach (string obstacle in scenery) Checks.Add("DETAIL: Walking scenery collider: " + obstacle);
                Check(samples > 100 && blocked == 0,
                    $"Migrated school/library loops clear the real scene's solid scenery with all three imported pedestrian profiles (widest half-width={halfWidth:F4} m, native samples={samples}, blocked={blocked})");
            }
            finally
            {
                Time.timeScale = savedTimeScale;
            }
        }

        private static IEnumerable<AuroraStreetTraffic.Lane> ReadSerializedWalkingControls()
        {
            string scene = File.ReadAllText(Path.Combine(Application.dataPath, "01_Canh/AuroraIsland.unity"));
            int start = scene.IndexOf("  lanes:", StringComparison.Ordinal);
            int end = scene.IndexOf("  vehicles:", start, StringComparison.Ordinal);
            foreach (string block in scene.Substring(start, end - start).Split(new[] { "  - label: " }, StringSplitOptions.None))
            {
                if (!Regex.IsMatch(block, @"^    walking: 1\r?$", RegexOptions.Multiline)) continue;
                string label = Regex.Unescape(block.Substring(0, block.IndexOf('\n')).Trim().Trim('"'));
                if (!label.Contains("Cổng Trường") && !label.Contains("Thư viện & Plaza")) continue;
                var points = new List<Vector3>();
                foreach (Match point in Regex.Matches(block, @"\{x: ([-+0-9.Ee]+), y: ([-+0-9.Ee]+), z: ([-+0-9.Ee]+)\}"))
                    points.Add(new Vector3(float.Parse(point.Groups[1].Value, CultureInfo.InvariantCulture),
                        float.Parse(point.Groups[2].Value, CultureInfo.InvariantCulture),
                        float.Parse(point.Groups[3].Value, CultureInfo.InvariantCulture)));
                var lane = new AuroraStreetTraffic.Lane { label = label, walking = true, points = points.ToArray() };
                lane.Measure();
                yield return lane;
            }
        }

        private static IEnumerable<string> WalkingSceneryAt(AuroraStreetTraffic traffic, object actor,
            AuroraStreetTraffic.Lane lane, double station)
        {
            Vector3 start = lane.At(station, out Vector3 forward);
            Vector3 direction = lane.At(station + 2d, out _) - start;
            Quaternion rotation = Quaternion.LookRotation(direction.sqrMagnitude > .0001f ? direction : forward);
            Vector3 halfExtents = (Vector3)GetMember(actor, "probeHalfExtents");
            Vector3 center = start + rotation * (Vector3)GetMember(actor, "probeCenter");
            Transform owner = GetMember(actor, "root") as Transform;
            Type avoidance = typeof(AuroraStreetTraffic).Assembly.GetType("TeslaRoadster.UI.AuroraTrafficAvoidance", true);
            MethodInfo isObstacle = FindMethod(avoidance, "IsObstacle", 5);
            var candidates = new HashSet<Collider>(Physics.OverlapBox(center, halfExtents, rotation, ~0, QueryTriggerInteraction.Ignore));
            foreach (RaycastHit hit in Physics.BoxCastAll(center, halfExtents, direction.normalized, rotation,
                Mathf.Min(.9f, direction.magnitude), ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y > .65f && hit.point.y < center.y - halfExtents.y + .20f) continue;
                candidates.Add(hit.collider);
            }
            foreach (Collider collider in candidates)
            {
                if (!(bool)isObstacle.Invoke(null, new object[] { collider, owner, GetMember(traffic, "actorBodies"), GetMember(traffic, "playerBody"), false })) continue;
                string path = collider.name;
                for (Transform parent = collider.transform.parent; parent != null; parent = parent.parent) path = parent.name + "/" + path;
                yield return path + $"; bounds center={collider.bounds.center:F3}, extents={collider.bounds.extents:F3}";
            }
        }

        private static IEnumerator TestRoadVehicleAndPedestrianObstacles(AuroraStreetTraffic traffic,
            List<object> actors, bool walking)
        {
            MethodInfo query = FindMethod(typeof(AuroraStreetTraffic), "StaticObstacleGap", 1);
            Check(query != null, (walking ? "Pedestrian" : "Vehicle") + " static-route obstacle query exists");
            if (query == null) yield break;

            object selected = null;
            float originalGap = float.PositiveInfinity;
            foreach (object candidate in actors)
            {
                if (ReadBool(GetMember(candidate, "lane"), "walking") != walking) continue;
                float gap = Convert.ToSingle(query.Invoke(traffic, new[] { candidate }));
                // Select a real route segment with ample clear space so nearby authored props
                // cannot mask whether the controlled obstacle is seen by the cast.
                if (float.IsPositiveInfinity(gap) || gap > 20f)
                {
                    selected = candidate;
                    originalGap = gap;
                    break;
                }
            }

            if (selected == null)
            {
                Check(false, (walking ? "Pedestrian" : "Vehicle") + " sample has a clear real route corridor for controlled obstacle testing");
                yield break;
            }

            float oldScale = Time.timeScale;
            GameObject barrier = null;
            try
            {
                Time.timeScale = 0f;
                object lane = GetMember(selected, "lane");
                double distance = Convert.ToDouble(GetMember(selected, "distance"));
                Vector3 position = (Vector3)Invoke(FindMethod(lane.GetType(), "At", 2), lane,
                    distance + (walking ? 2.8f : 7.5f), Vector3.forward);
                Vector3 direction = ((Vector3)Invoke(FindMethod(lane.GetType(), "At", 2), lane,
                    distance + (walking ? 3.8f : 8.5f), Vector3.forward)) - position;
                direction.y = 0f;
                if (direction.sqrMagnitude < .001f) direction = Vector3.forward;

                barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
                barrier.name = walking ? "Regression Pedestrian Avoidance Barrier" : "Regression Vehicle Avoidance Barrier";
                barrier.transform.SetPositionAndRotation(position + Vector3.up * 1.2f, Quaternion.LookRotation(direction));
                barrier.transform.localScale = new Vector3(5f, 2.6f, 2f);
                Physics.SyncTransforms();

                float blockedGap = Convert.ToSingle(query.Invoke(traffic, new[] { selected }));
                Check(blockedGap >= 0f && blockedGap < originalGap && blockedGap < (walking ? 5f : 12f),
                    (walking ? "Pedestrian" : "Vehicle") + " follows its route but predicts and brakes before a controlled solid obstacle " +
                    $"(before={(float.IsPositiveInfinity(originalGap) ? "clear" : originalGap.ToString("F2"))}m, after={blockedGap:F2}m)");
            }
            finally
            {
                if (barrier != null) UnityEngine.Object.Destroy(barrier);
                Physics.SyncTransforms();
                Time.timeScale = oldScale;
            }
            yield return null;
        }

        private static void TestHarbourCraftHasAvoidance()
        {
            AuroraHarbourService[] craft = UnityEngine.Object.FindObjectsByType<AuroraHarbourService>();
            int configured = 0;
            foreach (AuroraHarbourService service in craft)
            {
                bool ready = GetMember(service, "avoidance") != null &&
                    GetMember(service, "bodyCollider") is BoxCollider collider && collider.enabled &&
                    GetMember(service, "body") is Rigidbody body && body.isKinematic && !body.useGravity;
                if (ready) configured++;
            }
            Check(craft.Length >= 2 && configured == craft.Length,
                $"Every persistent harbour/ferry/aircraft actor owns a solid obstacle probe ({configured}/{craft.Length})");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float seconds, string label)
        {
            double deadline = EditorApplication.timeSinceStartup + seconds;
            while (!condition() && EditorApplication.timeSinceStartup < deadline) yield return null;
            Check(condition(), label);
        }

        private static void Check(bool condition, string message)
        {
            Checks.Add((condition ? "PASS: " : "FAIL: ") + message);
            if (!condition) failed = true;
        }

        private static void FinishAfterCleanup()
        {
            WriteReport(failed ? "FAILED" : "PASS", null);
            EditorApplication.Exit(failed ? 1 : 0);
        }

        private static void WriteReport(string outcome, string startupError)
        {
            string report = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "AuroraTrafficAvoidanceRegression.txt");
            var lines = new List<string> { "Outcome: " + outcome };
            if (startupError != null) lines.Add(startupError);
            lines.AddRange(Checks);
            File.WriteAllLines(report, lines.ToArray());
        }

        private static MethodInfo FindMethod(Type type, string name, int count)
        {
            if (type == null) return null;
            for (Type current = type; current != null; current = current.BaseType)
            foreach (MethodInfo method in current.GetMethods(BindingFlags.Instance | BindingFlags.Static |
                         BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (method.Name == name && method.GetParameters().Length == count) return method;
            return null;
        }

        private static object Invoke(MethodInfo method, object target, params object[] args) => method?.Invoke(target, args);

        private static object GetMember(object target, string name)
        {
            if (target == null) return null;
            for (Type current = target.GetType(); current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(target);
                PropertyInfo property = current.GetProperty(name, BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (property != null) return property.GetValue(target);
            }
            return null;
        }

        private static bool ReadBool(object target, string name) => Convert.ToBoolean(GetMember(target, name));

        private static void SetMember(object target, string name, object value) =>
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);
    }
}
