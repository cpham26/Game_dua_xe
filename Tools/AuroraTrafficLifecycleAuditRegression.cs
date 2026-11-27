// Copy into Assets/Editor in an isolated fixture, then invoke RunBatch.
// This file has no automatic startup hook and never opens or saves a scene.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraTrafficLifecycleAuditRegression
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public | BindingFlags.NonPublic;
        // Native imported renderer bounds reach .5724 m; every passing fixture
        // uses this wider body, and TestShippedWalkerWidths guards that coverage.
        private const float WalkerHalfWidth = .60f;
        private const float SchoolLibrarySeparation = 1.45f;
        private static readonly List<string> Results = new List<string>();
        private static int failures;

        public static void RunBatch()
        {
            bool passed = RunChecks();
            string report = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                "AuroraTrafficLifecycleAuditRegression.txt");
            File.WriteAllLines(report, Results);
            EditorApplication.Exit(passed ? 0 : 1);
        }

        public static bool RunChecks()
        {
            Results.Clear();
            failures = 0;
            Run("Rear lateral crossing and departing overlap", TestRearCrossing);
            Run("Terrain filtering is opt-in for harbour probes", TestTerrainFilter);
            Run("Signal reconfiguration and missing lenses", TestSignalReconfiguration);
            Run("Harbour route initialization and reconfiguration", TestHarbourLifecycle);
            Run("Unique traffic priorities and detached player", TestTrafficLifecycle);
            Run("Destroyed visual wheel", TestDestroyedWheel);
            Run("Shared NPC indicator material ownership and teardown/reset", TestNpcIndicatorMaterialLifecycle);
            Run("Measured shipped walker bodies fit the tested passing width", TestShippedWalkerWidths);
            Run("Cached highway alignment uses road mesh only and preserves stations", TestHighwayGroundAlignment);
            Run("Serialized northern traffic follows the repaired shipped asphalt", TestShippedHighwayGround);
            Run("Red-light queues, parallel green lanes and a blocked junction exit", TestSignalQueue);
            Run("Dynamic multi-lane overtaking around a blocked lane", TestMultiLaneOvertaking);
            Run("Progressive braking, body heading and front-wheel steering on bends", TestTurn);
            RunWalkingChecks();
            Results.Insert(0, failures == 0 ? "Outcome: PASS" : "Outcome: FAILED");
            foreach (string result in Results) Debug.Log(result);
            return failures == 0;
        }

        // May also be called from another audit's numerical/runtime harness.
        public static bool RunWalkingChecks()
        {
            int before = failures;
            Run("Full shipped walking-loop migration, gates, sidewalks and population", TestWalkingWinding);
            Run("30-second head-on reproduction and sustained progress after winding repair", TestWalkingProgress);
            Run("30-second school/library sidewalk passing and sustained progress", TestSchoolLibraryProgress);
            Run("School/library lateral probe envelope and comfort clearance", TestSchoolLibraryFootprintClearance);
            Run("30-second school out-and-back stubs and persistent full-population circulation", TestSchoolCirculation);
            Run("Future walking authoring agrees with runtime winding", TestWalkingAuthoring);
            return failures == before;
        }

        private static void Run(string label, Action test)
        {
            try { test(); Results.Add("PASS: " + label); }
            catch (Exception error)
            {
                failures++;
                Results.Add("FAIL: " + label + ": " + error);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static Type RuntimeType(string name) => typeof(AuroraStreetTraffic).Assembly.GetType(
            "TeslaRoadster.UI." + name, true);
        private static object Read(object target, string name) => target.GetType().GetField(name, Members).GetValue(target);
        private static void Write(object target, string name, object value) => target.GetType().GetField(name, Members).SetValue(target, value);
        private static object Call(object target, string name, params object[] args) =>
            target.GetType().GetMethod(name, Members).Invoke(target, args);

        private static void TestRearCrossing()
        {
            MethodInfo sweep = RuntimeType("AuroraTrafficAvoidance").GetMethod("FootprintGap", Members);
            float crossing = (float)sweep.Invoke(null, new object[]
            {
                Vector3.zero, Vector3.forward * 10f, 2f, .5f,
                new Vector3(3f, 0f, -.25f), Vector3.left, .5f, .5f, Vector3.left * 10f
            });
            Require(Mathf.Abs(crossing - 2f) < .001f,
                "An initially lateral obstacle crosses the rear footprint at 2 m; it must not be ignored for starting behind.");
            float departing = (float)sweep.Invoke(null, new object[]
            {
                Vector3.zero, Vector3.forward * 10f, 2f, .5f,
                new Vector3(0f, 0f, -.25f), Vector3.forward, .5f, .5f, Vector3.zero
            });
            Require(float.IsPositiveInfinity(departing), "An existing overlap behind the actor must still permit escape.");
        }

        private static void TestTerrainFilter()
        {
            var owner = new GameObject("Traffic audit probe owner");
            var terrain = new GameObject("Traffic audit terrain");
            try
            {
                TerrainCollider collider = terrain.AddComponent<TerrainCollider>();
                MethodInfo filter = RuntimeType("AuroraTrafficAvoidance").GetMethod("IsObstacle", Members);
                Require(!(bool)filter.Invoke(null, new object[] { collider, owner.transform, null, null, false }),
                    "Street probes must continue to exclude their supporting terrain.");
                Require((bool)filter.Invoke(null, new object[] { collider, owner.transform, null, null, true }),
                    "Harbour probes must treat terrain as solid ground.");
            }
            finally { Object.DestroyImmediate(owner); Object.DestroyImmediate(terrain); }
        }

        private static void TestSignalReconfiguration()
        {
            var root = new GameObject("Traffic audit signals");
            var materials = new Material[4];
            try
            {
                Shader shader = Shader.Find("Hidden/InternalErrorShader") ?? Shader.Find("Standard");
                Require(shader != null, "A built-in shader is required for the signal material test.");
                for (int i = 0; i < materials.Length; i++) materials[i] = new Material(shader);
                var first = new GameObject("First signal");
                var second = new GameObject("Second signal");
                first.transform.SetParent(root.transform);
                second.transform.SetParent(root.transform);
                Renderer a = first.AddComponent<MeshRenderer>(), b = second.AddComponent<MeshRenderer>();
                a.sharedMaterials = new[] { materials[3], materials[3], materials[3] };
                b.sharedMaterials = new[] { materials[3], materials[3], materials[3] };
                var signal = root.AddComponent<AuroraTrafficSignal>();
                var colours = new[] { materials[0], materials[1], materials[2] };
                signal.Configure(a, new[] { 0, 1, 2 }, colours, materials[3], true, 0f);
                signal.Apply(0f);
                signal.Configure(b, new[] { 0, 1, 2 }, colours, materials[3], true, 0f);
                signal.Apply(0f);
                Require(b.sharedMaterials[2] == materials[2], "Reconfiguring at the same colour must initialize the new renderer.");
                signal.Apply(26f);
                Require(b.sharedMaterials[0] == materials[0] && a.sharedMaterials[2] == materials[2],
                    "Changing the second renderer must preserve the first renderer's materials.");
                signal.Configure(b, new[] { -1, 1, 99 }, new[] { materials[0] }, materials[3], true, 0f);
                signal.Apply(0f);
                signal.Configure(null, null, null, null, true, 0f);
                signal.Apply(0f);
            }
            finally
            {
                Object.DestroyImmediate(root);
                foreach (Material material in materials) if (material != null) Object.DestroyImmediate(material);
            }
        }

        private static void TestHarbourLifecycle()
        {
            var root = new GameObject("Traffic audit harbour service");
            try
            {
                root.AddComponent<BoxCollider>();
                var body = root.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                var service = root.AddComponent<AuroraHarbourService>();
                Call(service, "Awake");
                Require(Read(service, "metres") == null, "Awake before Configure must leave an unconfigured service idle.");
                Call(service, "Update");
                service.Configure(new[] { Vector3.zero, Vector3.zero }, 2f, 0f, null, null);
                Require(Read(service, "metres") == null, "A zero-length route must remain idle.");
                Require(float.IsPositiveInfinity((float)Call(service, "StaticObstacleGap")),
                    "An unmeasured route must not run an obstacle probe.");
                Call(service, "Update");
                Vector3 berth = new Vector3(0f, 30000f, 0f);
                service.Configure(new[] { berth, berth + Vector3.forward * 20f, berth }, 2f, 3f, null, null);
                Require(((float[])Read(service, "metres")).Length == 3 &&
                    Mathf.Abs(((float[])Read(service, "metres"))[2] - 40f) < .001f,
                    "Configure after Awake must build the new route's station table.");
                Write(service, "station", 12f);
                Write(service, "speed", 2f);
                Write(service, "cachedObstacleGap", .1f);
                berth += Vector3.right * 50f;
                service.Configure(new[] { berth, berth + Vector3.forward * 10f, berth + Vector3.right * 10f, berth },
                    3f, 7f, null, null);
                Require(((float[])Read(service, "metres")).Length == 4 &&
                    (float)Read(service, "station") == 0f && (float)Read(service, "speed") == 0f &&
                    (float)Read(service, "waiting") == 7f && float.IsPositiveInfinity((float)Read(service, "cachedObstacleGap")),
                    "Reconfiguration must reset stations, speed, dwell and obstacle cache together.");
                Require(root.transform.position == berth && body.position == berth,
                    "Berth placement must synchronize the transform and kinematic body.");
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void TestTrafficLifecycle()
        {
            int initialOwners = SnapshotIndicatorOwners().Count;
            Type visualType = RuntimeType("AuroraTravellerVisuals");
            Results.Add("DETAIL: Population fixture initial indicator owners=" + initialOwners + ".");
            Require(initialOwners == 0 && ReadStatic(visualType, "sharedBrakeMaterial") == null &&
                ReadStatic(visualType, "sharedSignalMaterial") == null,
                "The isolated population fixture must start without prior indicator owners or materials.");
            var root = new GameObject("Traffic audit population");
            GameObject model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var detachedPlayer = new GameObject("Traffic audit detached player body");
            try
            {
                var traffic = root.AddComponent<AuroraStreetTraffic>();
                for (int mode = 0; mode < 2; mode++)
                {
                    AuroraStreetTraffic.Lane a = TestLane(mode == 0), b = TestLane(mode == 0);
                    Call(traffic, "Spawn", a, model, 10d, 0);
                    Call(traffic, "Spawn", a, model, 30d, 1);
                    Call(traffic, "Spawn", b, model, 50d, 0);
                }
                var actors = (IList)Read(traffic, "actors");
                var priorities = new HashSet<int>();
                foreach (object actor in actors)
                    Require(priorities.Add((int)Read(actor, "priority")), "Every actor must have a distinct tie-break priority across lanes.");
                Write(traffic, "playerBody", detachedPlayer.AddComponent<Rigidbody>());
                object walker = actors[0];
                Write(walker, "nextObstacleCheck", float.PositiveInfinity);
                Call(traffic, "Advance", walker, .02f);
                Call(traffic, "HasExitSpace", walker, new AuroraStreetTraffic.Gate { entryPoint = 0, exitPoint = 1 });
                traffic.SetPlayer(null);
            }
            finally
            {
                try { DestroyTrafficFixture(root); }
                finally { Object.DestroyImmediate(model); Object.DestroyImmediate(detachedPlayer); }
            }
        }

        private static AuroraStreetTraffic.Lane TestLane(bool walking)
        {
            var lane = new AuroraStreetTraffic.Lane
            {
                label = "Audit lane", walking = walking, speed = 0f,
                points = new[] { new Vector3(0f, 30000f, 0f), new Vector3(0f, 30000f, 100f),
                    new Vector3(100f, 30000f, 100f), new Vector3(100f, 30000f, 0f) }
            };
            lane.Measure();
            return lane;
        }

        private static void TestDestroyedWheel()
        {
            var root = new GameObject("Traffic audit traveller");
            try
            {
                var wheel = new GameObject("Wheel_Audit");
                wheel.transform.SetParent(root.transform);
                object visuals = Activator.CreateInstance(RuntimeType("AuroraTravellerVisuals"), Members, null,
                    new object[] { root.transform, root.transform, false }, null);
                Object.DestroyImmediate(wheel);
                Call(visuals, "Step", 1f, 1f, .02f, 0f);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void TestNpcIndicatorMaterialLifecycle()
        {
            Type visualType = RuntimeType("AuroraTravellerVisuals");
            HashSet<object> baselineOwners = SnapshotIndicatorOwners();
            var baselineNames = new List<string>();
            foreach (object owner in baselineOwners)
            {
                var modelRoot = (Transform)Read(owner, "modelRoot");
                baselineNames.Add(modelRoot != null ? modelRoot.name : "<destroyed model>");
            }
            Results.Add("DETAIL: Indicator lifecycle fixture baseline owners=" + baselineOwners.Count +
                "; models=[" + string.Join(", ", baselineNames) + "].");
            Require(baselineOwners.Count == 0 && ReadStatic(visualType, "sharedBrakeMaterial") == null &&
                ReadStatic(visualType, "sharedSignalMaterial") == null,
                "The isolated indicator lifecycle fixture must start without prior owners or materials; earlier fixture leaks must not be reset away.");
            GameObject model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            model.name = "Sedan";
            GameObject firstHost = null, secondHost = null, recreatedHost = null, preResetHost = null, postResetHost = null;
            Mesh borrowedCube = null;
            try
            {
                (GameObject host, object visual, MeshRenderer brake, MeshRenderer signal) CreateOwner(string name)
                {
                    var owner = new GameObject(name);
                    try
                    {
                        var traffic = owner.AddComponent<AuroraStreetTraffic>();
                        Call(traffic, "Spawn", TestLane(false), model, 10d, 0);
                        object actor = ((IList)Read(traffic, "actors"))[0];
                        object visuals = Read(actor, "visuals");
                        Transform root = (Transform)Read(actor, "root");
                        MeshRenderer brakeRenderer = Array.Find(root.GetComponentsInChildren<MeshRenderer>(),
                            renderer => renderer.name == "BrakeLight_L");
                        MeshRenderer signalRenderer = Array.Find(root.GetComponentsInChildren<MeshRenderer>(),
                            renderer => renderer.name == "TurnSignal_L");
                        Require(visuals != null && brakeRenderer != null && signalRenderer != null,
                            "Each traffic owner must create its production vehicle indicator renderers.");
                        return (owner, visuals, brakeRenderer, signalRenderer);
                    }
                    catch
                    {
                        DestroyTrafficFixture(owner);
                        throw;
                    }
                }

                var first = CreateOwner("Traffic indicator owner A");
                firstHost = first.host;
                Material firstBrake = first.brake.sharedMaterial;
                Material firstSignal = first.signal.sharedMaterial;
                borrowedCube = first.brake.GetComponent<MeshFilter>().sharedMesh;
                Require(firstBrake != null && firstSignal != null && borrowedCube != null,
                    "Indicator materials and the borrowed built-in cube must initialize.");

                var second = CreateOwner("Traffic indicator owner B");
                secondHost = second.host;
                Require(second.brake.sharedMaterial == firstBrake && second.signal.sharedMaterial == firstSignal,
                    "Independent traffic owners must share the same two native indicator materials.");
                Require(second.brake.GetComponent<MeshFilter>().sharedMesh == borrowedCube,
                    "Indicator geometry must use the shared borrowed built-in cube mesh.");

                DestroyTrafficFixture(firstHost);
                firstHost = null;
                Require(firstBrake != null && firstSignal != null &&
                    second.brake.sharedMaterial == firstBrake && second.signal.sharedMaterial == firstSignal,
                    "Destroying one traffic owner must not release materials still used by another owner.");

                DestroyTrafficFixture(secondHost);
                secondHost = null;
                Require(ReadStatic(visualType, "sharedBrakeMaterial") == null &&
                    ReadStatic(visualType, "sharedSignalMaterial") == null,
                    "The final traffic owner must clear the static references to both native materials.");
                if (!Application.isPlaying)
                    Require(firstBrake == null && firstSignal == null,
                        "The final edit-mode owner must immediately destroy both native materials.");
                Require(borrowedCube != null, "Releasing indicator materials must never destroy the borrowed cube mesh.");

                var recreated = CreateOwner("Traffic indicator recreated owner");
                recreatedHost = recreated.host;
                Material recreatedBrake = recreated.brake.sharedMaterial;
                Material recreatedSignal = recreated.signal.sharedMaterial;
                Require(recreatedBrake != null && recreatedSignal != null &&
                    !ReferenceEquals(recreatedBrake, firstBrake) && !ReferenceEquals(recreatedSignal, firstSignal),
                    "Creating traffic after last-owner teardown must allocate a fresh material generation.");

                var preReset = CreateOwner("Traffic indicator pre-reset owner");
                preResetHost = preReset.host;
                Material preResetBrake = preReset.brake.sharedMaterial;
                Material preResetSignal = preReset.signal.sharedMaterial;
                var survivingBrakeRight = (MeshRenderer)Read(recreated.visual, "brakeRight");
                var survivingSignalRight = (MeshRenderer)Read(recreated.visual, "signalRight");
                Call(recreated.visual, "UpdateIndicators", true, -1, true, .10f);
                Require(recreated.brake.enabled && survivingBrakeRight.enabled &&
                    recreated.signal.enabled && !survivingSignalRight.enabled,
                    "The reset-surviving owner must start with both brake lights and its left signal lit.");
                MethodInfo reset = visualType.GetMethod("ResetStatics", Members);
                Require(reset != null, "The indicator subsystem reset hook must be available for lifecycle testing.");
                reset.Invoke(null, null);
                Require(ReadStatic(visualType, "sharedBrakeMaterial") == null &&
                    ReadStatic(visualType, "sharedSignalMaterial") == null,
                    "Subsystem reset must drop references to the prior native material generation.");
                Require(!recreated.brake.enabled && !survivingBrakeRight.enabled &&
                    !recreated.signal.enabled && !survivingSignalRight.enabled &&
                    recreated.brake.sharedMaterial == null && survivingBrakeRight.sharedMaterial == null &&
                    recreated.signal.sharedMaterial == null && survivingSignalRight.sharedMaterial == null,
                    "Subsystem reset must disable surviving indicators and detach every prior-generation material.");
                if (!Application.isPlaying)
                    Require(preResetBrake == null && preResetSignal == null,
                        "Subsystem reset must destroy the old native materials in edit mode.");
                Require(borrowedCube != null, "Subsystem reset must not destroy the borrowed built-in cube mesh.");

                var postReset = CreateOwner("Traffic indicator post-reset owner");
                postResetHost = postReset.host;
                Material postResetBrake = postReset.brake.sharedMaterial;
                Material postResetSignal = postReset.signal.sharedMaterial;
                Require(postResetBrake != null && postResetSignal != null &&
                    !ReferenceEquals(postResetBrake, preResetBrake) && !ReferenceEquals(postResetSignal, preResetSignal),
                    "A post-reset traffic owner must create a fresh material generation.");

                Call(recreated.visual, "UpdateIndicators", true, -1, true, .10f);
                Require(recreated.brake.sharedMaterial == postResetBrake && survivingBrakeRight.sharedMaterial == postResetBrake &&
                    recreated.signal.sharedMaterial == postResetSignal && survivingSignalRight.sharedMaterial == postResetSignal &&
                    recreated.brake.enabled && survivingBrakeRight.enabled &&
                    recreated.signal.enabled && !survivingSignalRight.enabled,
                    "Updating a surviving owner with unchanged lit inputs must rebind all materials and restore its lights.");
                Call(recreated.visual, "UpdateIndicators", false, 1, true, .10f);
                Require(!recreated.brake.enabled && !survivingBrakeRight.enabled &&
                    !recreated.signal.enabled && survivingSignalRight.enabled,
                    "Brake and turn state transitions must still work after a surviving owner rebinds.");
                Call(recreated.visual, "UpdateIndicators", false, 1, false, .10f);
                Require(!recreated.brake.enabled && !survivingBrakeRight.enabled &&
                    !recreated.signal.enabled && !survivingSignalRight.enabled,
                    "Hiding rebound indicators must disable every renderer without releasing shared ownership.");

                DestroyTrafficFixture(preResetHost);
                preResetHost = null;
                Require(ReferenceEquals(ReadStatic(visualType, "sharedBrakeMaterial"), postResetBrake) &&
                    ReferenceEquals(ReadStatic(visualType, "sharedSignalMaterial"), postResetSignal) &&
                    postResetBrake != null && postResetSignal != null,
                    "Tearing down a pre-reset traffic owner must not release assets owned by the new generation.");

                DestroyTrafficFixture(postResetHost);
                postResetHost = null;
                Require(ReferenceEquals(ReadStatic(visualType, "sharedBrakeMaterial"), postResetBrake) &&
                    ReferenceEquals(ReadStatic(visualType, "sharedSignalMaterial"), postResetSignal) &&
                    postResetBrake != null && postResetSignal != null,
                    "The rebound surviving owner must retain shared materials after the newly created owner exits.");
                DestroyTrafficFixture(recreatedHost);
                recreatedHost = null;
                Require(ReadStatic(visualType, "sharedBrakeMaterial") == null &&
                    ReadStatic(visualType, "sharedSignalMaterial") == null,
                    "The recreated generation must also release both materials after its last owner exits.");
                if (!Application.isPlaying)
                    Require(postResetBrake == null && postResetSignal == null,
                        "The final rebound edit-mode owner must immediately destroy both native materials.");
                Require(borrowedCube != null, "No owner teardown or subsystem reset may destroy the borrowed cube mesh.");
            }
            finally
            {
                try
                {
                    foreach (GameObject host in new[] { firstHost, secondHost, recreatedHost, preResetHost, postResetHost })
                    {
                        try { DestroyTrafficFixture(host); }
                        catch (Exception cleanup) { failures++; Results.Add("FAIL: Indicator fixture cleanup: " + cleanup); }
                    }
                }
                finally { Object.DestroyImmediate(model); }
            }
        }

        private static object ReadStatic(Type type, string name) => type.GetField(name, Members).GetValue(null);

        private static HashSet<object> SnapshotIndicatorOwners()
        {
            var owners = new HashSet<object>();
            foreach (object owner in (IEnumerable)ReadStatic(RuntimeType("AuroraTravellerVisuals"), "IndicatorOwners"))
                owners.Add(owner);
            return owners;
        }

        private static void DestroyTrafficFixture(GameObject host)
        {
            if (host == null) return;
            var traffic = host.GetComponent<AuroraStreetTraffic>();
            if (traffic == null) { Object.DestroyImmediate(host); return; }

            string name = host.name;
            bool active = host.activeInHierarchy, awakened = traffic.didAwake;
            bool explicitEditTeardown = !Application.isPlaying && !awakened;
            var actors = (IList)Read(traffic, "actors");
            HashSet<object> before = SnapshotIndicatorOwners();
            var expected = new HashSet<object>(before);
            foreach (object actor in actors) expected.Remove(Read(actor, "visuals"));
            try
            {
                // These Edit Mode fixtures call Spawn reflectively without awakening the runtime
                // MonoBehaviour. Exercise its real teardown callback explicitly only in that case;
                // awakened components must still receive OnDestroy from Unity itself.
                if (explicitEditTeardown) Call(traffic, "OnDestroy");
            }
            finally { Object.DestroyImmediate(host); }

            HashSet<object> after = SnapshotIndicatorOwners();
            if (before.Count != expected.Count || !after.SetEquals(expected))
                Results.Add("DETAIL: Traffic teardown '" + name + "': active=" + active + ", didAwake=" + awakened +
                    ", callback=" + (explicitEditTeardown ? "explicit Edit Mode OnDestroy" : "Unity OnDestroy") +
                    ", owners=" + before.Count + " -> " + after.Count + ", expected=" + expected.Count + ".");
            Require(actors.Count == 0, "Traffic teardown must clear its actor list: " + name);
            Require(after.SetEquals(expected),
                "Traffic teardown must remove exactly its registered indicator owners and preserve all other owners: " + name);
        }

        private static void AlignHighwayGround(AuroraStreetTraffic.Lane[] lanes, MeshCollider[] surfaces) =>
            typeof(AuroraStreetTraffic).GetMethod("AlignHighwayGround", Members).Invoke(null, new object[] { lanes, surfaces });

        private static void TestShippedWalkerWidths()
        {
            var root = new GameObject("Traffic audit measured NPC widths");
            try
            {
                float maximum = 0f;
                foreach (string name in new[] { "NPC_Duy", "NPC_Lan", "NPC_Khoa" })
                {
                    GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/04_NhanVat/" + name + ".fbx");
                    Require(model != null, "Measure each shipped pedestrian asset used by Spawn: " + name);
                    GameObject copy = Object.Instantiate(model, root.transform, false);
                    Renderer[] renderers = copy.GetComponentsInChildren<Renderer>();
                    Require(renderers.Length > 0, "Each pedestrian needs visible renderer bounds.");
                    Bounds bounds = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
                    maximum = Mathf.Max(maximum, Mathf.Clamp(bounds.extents.x, .22f, 1.35f));
                    Object.DestroyImmediate(copy);
                }
                Results.Add(string.Format(CultureInfo.InvariantCulture,
                    "DETAIL: Shipped renderer/body maximum half-width={0:F4} m; sustained passing tests use {1:F3} m.",
                    maximum, WalkerHalfWidth));
                Require(maximum <= WalkerHalfWidth,
                    "The collision/probe width used by production Spawn must fit the conservative passing fixtures.");
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void TestHighwayGroundAlignment()
        {
            var root = new GameObject("Traffic audit road grade");
            Mesh road = null, prop = null;
            try
            {
                const float y = 30000f;
                road = new Mesh { name = "AsphaltMesh" };
                road.vertices = new[] { new Vector3(-10f, y, -10f), new Vector3(10f, y, -10f),
                    new Vector3(10f, y + 2.4f, 110f), new Vector3(-10f, y + 2.4f, 110f) };
                road.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                road.RecalculateBounds();
                MeshCollider surface = root.AddComponent<MeshCollider>();
                surface.sharedMesh = road;
                var roof = new GameObject("Traffic audit nearby prop");
                roof.transform.SetParent(root.transform);
                prop = Object.Instantiate(road);
                prop.name = "A nearby prop must not become a traffic surface";
                MeshCollider untrusted = roof.AddComponent<MeshCollider>();
                untrusted.sharedMesh = prop;
                roof.transform.position = Vector3.up;
                var lane = new AuroraStreetTraffic.Lane
                {
                    label = "Audit stale highway", highway = true,
                    points = new[] { new Vector3(-2f, y + 4f, 0f), new Vector3(-2f, y + 4f, 100f),
                        new Vector3(2f, y + 4f, 100f), new Vector3(2f, y + 4f, 0f) }
                };
                var walking = CopyLane(lane); walking.walking = true;
                var unsupported = CopyLane(lane);
                for (int i = 0; i < unsupported.points.Length; i++) unsupported.points[i].x += 1000f;
                lane.Measure(); walking.Measure(); unsupported.Measure();
                float originalLength = lane.Length;
                var originalPoints = (Vector3[])lane.points.Clone();
                var stations = lane.stations;
                Physics.SyncTransforms();
                AlignHighwayGround(new[] { lane, walking, unsupported }, new[] { untrusted, surface });
                Require(lane.roadHeights != null && walking.roadHeights == null && unsupported.roadHeights == null,
                    "Only a supported stale highway may receive a height cache.");
                for (int i = 0; i < lane.points.Length; i++)
                    Require(lane.points[i] == originalPoints[i], "Height alignment must preserve serialized route waypoints.");
                Require(lane.stations == stations && lane.Length == originalLength,
                    "Cached heights must preserve station/gate distances and lap length.");
                for (double station = 10d; station < 90d; station += 5d)
                {
                    Vector3 at = lane.At(station, out Vector3 tangent);
                    float expected = y + (at.z + 10f) * .02f;
                    Require(Mathf.Abs(at.y - expected) < .006f && tangent.y > .01f && tangent.y < .03f,
                        "Cached samples must follow the road plane and grade, excluding the nearer prop above it.");
                }
                float[] cache = lane.roadHeights;
                AlignHighwayGround(new[] { lane }, Array.Empty<MeshCollider>());
                Require(lane.roadHeights == cache, "Repeated initialization must retain the existing cache without more casts.");
                lane.Measure();
                Require(lane.roadHeights == null, "Explicit route remeasurement must invalidate the surface cache.");
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (road != null) Object.DestroyImmediate(road);
                if (prop != null) Object.DestroyImmediate(prop);
            }
        }

        private static void TestShippedHighwayGround()
        {
            AuroraStreetTraffic.Lane[] lanes = ReadShippedLanes(false);
            var lane = Array.Find(lanes, candidate => candidate.label.Contains("Liên vùng Bắc"));
            Require(lane != null && lane.highway, "The shipped northern regional traffic lane must be audited.");
            var root = new GameObject("Traffic audit shipped asphalt grade");
            try
            {
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/05_DiaHinh/Baked/AsphaltMesh.asset");
                Require(mesh != null && mesh.name == "AsphaltMesh", "Use the shipped asphalt mesh, including the repaired pass junctions.");
                MeshCollider surface = root.AddComponent<MeshCollider>();
                surface.sharedMesh = mesh;
                lane.Measure();
                var original = CopyLane(lane); original.Measure();
                Physics.SyncTransforms();
                AlignHighwayGround(new[] { lane }, new[] { surface });
                float worstBefore = 0f, worstAfter = 0f;
                int samples = 0;
                foreach (Vector3 junction in new[] { new Vector3(-1080f, 0f, 3770f), new Vector3(-1900f, 0f, 5350f) })
                {
                    for (double station = 0d; station < lane.Length; station += 2d)
                    {
                        Vector3 point = original.At(station, out _);
                        Vector3 offset = point - junction; offset.y = 0f;
                        if (offset.sqrMagnitude > 70f * 70f) continue;
                        Require(surface.Raycast(new Ray(point + Vector3.up * 8f, Vector3.down), out RaycastHit hit, 16f),
                            "The audited regional traffic track must remain on the shipped asphalt at both pass junctions.");
                        worstBefore = Mathf.Max(worstBefore, Mathf.Abs(point.y - hit.point.y));
                        worstAfter = Mathf.Max(worstAfter, Mathf.Abs(lane.At(station, out _).y - hit.point.y));
                        samples++;
                    }
                }
                Results.Add(string.Format(CultureInfo.InvariantCulture,
                    "DETAIL: Shipped northern traffic at both repaired pass junctions: samples={0}, " +
                    "maximum road-height error before={1:F3} m, cached={2:F3} m.", samples, worstBefore, worstAfter));
                Require(samples > 80 && worstAfter < .08f,
                    "The actor path must stay within 8 cm of the repaired asphalt at both formerly stale junctions.");
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static AuroraStreetTraffic.Lane[] ReadShippedWalkingLanes() => ReadShippedLanes(true);

        private static AuroraStreetTraffic.Lane[] ReadShippedLanes(bool walkingOnly)
        {
            string scene = File.ReadAllText(Path.Combine(Application.dataPath, "01_Canh/AuroraIsland.unity"));
            int start = scene.IndexOf("  lanes:", StringComparison.Ordinal);
            int end = start < 0 ? -1 : scene.IndexOf("  vehicles:", start, StringComparison.Ordinal);
            Require(start >= 0 && end > start, "The shipped scene must contain the serialized traffic lanes.");
            var lanes = new List<AuroraStreetTraffic.Lane>();
            string[] blocks = scene.Substring(start, end - start).Split(new[] { "  - label: " }, StringSplitOptions.None);
            foreach (string block in blocks)
            {
                bool walking = Regex.IsMatch(block, @"^    walking: 1\r?$", RegexOptions.Multiline);
                if (walkingOnly && !walking) continue;
                if (block.IndexOf("    points:", StringComparison.Ordinal) < 0) continue;
                var points = new List<Vector3>();
                foreach (Match point in Regex.Matches(block, @"\{x: ([-+0-9.Ee]+), y: ([-+0-9.Ee]+), z: ([-+0-9.Ee]+)\}"))
                    points.Add(new Vector3(ParseFloat(point.Groups[1].Value), ParseFloat(point.Groups[2].Value),
                        ParseFloat(point.Groups[3].Value)));
                var gates = new List<AuroraStreetTraffic.Gate>();
                foreach (Match gate in Regex.Matches(block,
                    @"^    - entryPoint: (\d+)\r?\n      exitPoint: (\d+)\r?\n      junction: (-?\d+)\r?\n      signalOffset: (-?\d+)\r?\n      eastWest: (\d+)\r?\n      turning: (\d+)\r?\n      busStop: (\d+)", RegexOptions.Multiline))
                    gates.Add(new AuroraStreetTraffic.Gate
                    {
                        entryPoint = int.Parse(gate.Groups[1].Value, CultureInfo.InvariantCulture),
                        exitPoint = int.Parse(gate.Groups[2].Value, CultureInfo.InvariantCulture),
                        junction = int.Parse(gate.Groups[3].Value, CultureInfo.InvariantCulture),
                        signalOffset = int.Parse(gate.Groups[4].Value, CultureInfo.InvariantCulture),
                        eastWest = gate.Groups[5].Value == "1", turning = gate.Groups[6].Value == "1", busStop = gate.Groups[7].Value == "1"
                    });
                string label = block.Substring(0, block.IndexOf('\n')).Trim().Trim('"');
                lanes.Add(new AuroraStreetTraffic.Lane
                {
                    label = Regex.Unescape(label), walking = walking,
                    highway = Regex.IsMatch(block, @"^    highway: 1\r?$", RegexOptions.Multiline),
                    points = points.ToArray(), gates = gates.ToArray(),
                    population = int.Parse(Regex.Match(block, @"^    population: (\d+)", RegexOptions.Multiline).Groups[1].Value,
                        CultureInfo.InvariantCulture),
                    speed = ParseFloat(Regex.Match(block, @"^    speed: ([-+0-9.Ee]+)", RegexOptions.Multiline).Groups[1].Value)
                });
            }
            Require(lanes.Count >= 10, "Inspect all shipped walking loops, including school, park and harbour routes.");
            return lanes.ToArray();
        }

        private static float ParseFloat(string value) => float.Parse(value, CultureInfo.InvariantCulture);

        private static AuroraStreetTraffic.Lane CopyLane(AuroraStreetTraffic.Lane lane) => new AuroraStreetTraffic.Lane
        {
            label = lane.label, walking = lane.walking, highway = lane.highway, population = lane.population, speed = lane.speed,
            points = (Vector3[])lane.points.Clone(), gates = lane.gates == null ? null : (AuroraStreetTraffic.Gate[])lane.gates.Clone()
        };

        // Independently inspect shared line intervals; winding is an attribute of the whole closed loop.
        private static int CountSharedWalkingSegments(AuroraStreetTraffic.Lane a, AuroraStreetTraffic.Lane b, bool oppositeOnly)
        {
            int count = 0;
            for (int i = 0; i < a.points.Length; i++)
            for (int j = 0; j < b.points.Length; j++)
            {
                Vector3 p = a.points[i], q = a.points[(i + 1) % a.points.Length];
                Vector3 r = b.points[j], s = b.points[(j + 1) % b.points.Length];
                if (Mathf.Max(Mathf.Abs(p.y - r.y), Mathf.Abs(q.y - s.y)) > .2f) continue;
                p.y = q.y = r.y = s.y = 0f;
                Vector3 u = q - p, v = s - r;
                if (u.sqrMagnitude < .01f || v.sqrMagnitude < .01f) continue;
                float dot = Vector3.Dot(u.normalized, v.normalized);
                if (Mathf.Abs(dot) < .9999f || (oppositeOnly && dot > 0f)) continue;
                if (Vector3.Cross(r - p, u.normalized).magnitude > .02f ||
                    Vector3.Cross(s - p, u.normalized).magnitude > .02f) continue;
                float t0 = Vector3.Dot(r - p, u) / u.sqrMagnitude, t1 = Vector3.Dot(s - p, u) / u.sqrMagnitude;
                if ((Mathf.Min(1f, Mathf.Max(t0, t1)) - Mathf.Max(0f, Mathf.Min(t0, t1))) * u.magnitude > .1f) count++;
            }
            return count;
        }

        private static void TestWalkingWinding()
        {
            float schoolNorthZ = AuroraIslandPlan.StreetsZ[1] + AuroraIslandPlan.HalfWidth(AuroraIslandPlan.EastWest(1)) + 1.60f;
            float schoolSouthZ = AuroraIslandPlan.StreetsZ[1] - AuroraIslandPlan.HalfWidth(AuroraIslandPlan.EastWest(1)) - 1.60f;
            float crossX = AuroraIslandPlan.CivicLots[0].CrossingX;

            AuroraStreetTraffic.Lane[] before = ReadShippedWalkingLanes();
            var after = Array.ConvertAll(before, CopyLane);
            AuroraStreetTraffic.AlignSharedWalkingDirections(after);
            int populationBefore = 0, populationAfter = 0;
            for (int i = 0; i < before.Length; i++)
            {
                AuroraStreetTraffic.Lane a = before[i], b = after[i];
                bool isSchool = a.label.Contains("Cổng Trường"), isLibrary = a.label.Contains("Thư viện & Plaza");
                Require(a.gates.Length == b.gates.Length && a.speed == b.speed && a.population == b.population,
                    "Route migration must preserve gates, speed and population: " + a.label);
                populationBefore += a.population;
                populationAfter += b.population;
                if (isSchool)
                {
                    Require(b.gates.Length == 2 && b.gates[0].junction == 250 && b.gates[1].junction == 250,
                        "School loop must retain both crosswalk gates at junction 250.");
                    foreach (Vector3 point in b.points)
                        Require(point.x >= crossX - 28.01f && point.x <= crossX + 32.01f &&
                            ((point.z >= schoolNorthZ - 1.601f && point.z <= schoolNorthZ + 1.601f) ||
                             (point.z >= schoolSouthZ - 1.601f && point.z <= schoolSouthZ + 1.601f) ||
                             Mathf.Abs(point.x - (crossX - .9f)) < .02f || Mathf.Abs(point.x - (crossX + .9f)) < .02f),
                            "School geometry must remain on the two dynamic sidewalks or marked crossing tracks.");
                }
                if (isLibrary)
                {
                    Require(b.gates.Length == 2, "Library loop must retain both avenue crossing gates.");
                }
                for (int g = 0; g < a.gates.Length; g++)
                    Require(a.gates[g].junction == b.gates[g].junction && a.gates[g].signalOffset == b.gates[g].signalOffset &&
                        a.gates[g].eastWest == b.gates[g].eastWest, "Crossing-gate metadata must remain unchanged: " + a.label);
                a.Measure(); b.Measure();
                Require(Mathf.Abs(a.Length - b.Length) < 20f, "Migration must preserve route extent: " + a.label);
            }
            Require(populationBefore == populationAfter && populationAfter >= 150,
                $"Expanded persistent pedestrian population must be preserved (population={populationAfter}).");
            for (int a = 0; a < after.Length; a++)
            for (int b = a + 1; b < after.Length; b++)
            {
                int oldOpposite = CountSharedWalkingSegments(before[a], before[b], true);
                int newOpposite = CountSharedWalkingSegments(after[a], after[b], true);
                Require(newOpposite <= oldOpposite, "Migration must not create a new head-on overlap.");
                Require(newOpposite == 0, "Every shipped walking route pair must be free of opposing shared centerline segments: " +
                    after[a].label + " / " + after[b].label);
            }
            var north = Array.Find(after, lane => lane.label.Contains("Ven Vịnh Bắc"));
            var east = Array.Find(after, lane => lane.label.Contains("Trung tâm Thương mại Đông"));
            Require(north != null && east != null && CountSharedWalkingSegments(east, north, false) > 0 &&
                CountSharedWalkingSegments(east, north, true) == 0,
                "Nested east/north bay loops must be codirectional with zero opposing segments.");
            var snapshot = Array.ConvertAll(after, CopyLane);
            AuroraStreetTraffic.AlignSharedWalkingDirections(after);
            for (int i = 0; i < after.Length; i++)
            for (int p = 0; p < after[i].points.Length; p++)
                Require(after[i].points[p] == snapshot[i].points[p], "Repeated initialization must be idempotent.");

            // Mixed-direction control: a loop sharing both a forward and backward interval must never be blindly reversed.
            float yCtrl = AuroraIslandPlan.Town + .15f;
            var mixedA = new AuroraStreetTraffic.Lane
            {
                label = "Mixed A", walking = true, speed = 1.38f, population = 1,
                points = new[] { new Vector3(0f, yCtrl, 0f), new Vector3(40f, yCtrl, 0f), new Vector3(40f, yCtrl, 20f), new Vector3(0f, yCtrl, 20f) }
            };
            var mixedB = new AuroraStreetTraffic.Lane
            {
                label = "Mixed B", walking = true, speed = 1.38f, population = 1,
                points = new[] { new Vector3(10f, yCtrl, 0f), new Vector3(30f, yCtrl, 0f), new Vector3(30f, yCtrl, 20f), new Vector3(10f, yCtrl, 20f) }
            };
            // Reverse only the top edge direction by making mixedB cross in a figure-8 (shares bottom forward and top backward).
            mixedB.points = new[] { new Vector3(10f, yCtrl, 0f), new Vector3(30f, yCtrl, 0f), new Vector3(10f, yCtrl, 20f), new Vector3(30f, yCtrl, 20f) };
            var mixedBOrig = (Vector3[])mixedB.points.Clone();
            Require(CountSharedWalkingSegments(mixedA, mixedB, true) > 0 && CountSharedWalkingSegments(mixedA, mixedB, false) > 0,
                "The mixed-direction control must share both forward and backward sidewalk intervals.");
            AuroraStreetTraffic.AlignSharedWalkingDirections(new[] { mixedA, mixedB });
            for (int p = 0; p < mixedB.points.Length; p++)
                Require(mixedB.points[p] == mixedBOrig[p], "Mixed-direction overlaps must never be blindly reversed.");
        }

        private static void TestWalkingAuthoring()
        {
            var paths = new List<AuroraStreetTraffic.Lane>();
            MethodInfo buildWithRoutes = typeof(AuroraTownTrafficAuthoring).GetMethod("BuildPedestrianLoops",
                Members, null, new[] { typeof(List<AuroraStreetTraffic.Lane>), typeof(List<AuroraIslandPlan.Route>) }, null);
            if (buildWithRoutes != null)
                buildWithRoutes.Invoke(null, new object[] { paths, AuroraIslandPlan.Routes() });
            else
            {
                var harbour = new AuroraIslandPlan.Route("Walking audit harbour", AuroraIslandPlan.Surface.Highway,
                    new[] { new Vector2(4300f, -200f), new Vector2(4350f, -200f) }, level: 0f);
                typeof(AuroraTownTrafficAuthoring).GetMethod("BuildPedestrianLoops", Members, null,
                    new[] { typeof(List<AuroraStreetTraffic.Lane>), typeof(AuroraIslandPlan.Route) }, null)
                    .Invoke(null, new object[] { paths, harbour });
            }

            int totalPop = 0;
            foreach (AuroraStreetTraffic.Lane lane in paths) totalPop += lane.population;
            Require(totalPop >= 150, $"Authored walking population must be >= 150 (actual={totalPop}).");

            for (int a = 0; a < paths.Count; a++)
            for (int b = a + 1; b < paths.Count; b++)
                Require(CountSharedWalkingSegments(paths[a], paths[b], true) == 0,
                    $"Authored walking loops must have zero opposing shared centerline segments: {paths[a].label} / {paths[b].label}");

            var east = paths.Find(lane => lane.label.Contains("Trung tâm Thương mại Đông"));
            var north = paths.Find(lane => lane.label.Contains("Ven Vịnh Bắc"));
            var library = paths.Find(lane => lane.label.Contains("Thư viện & Plaza"));
            var school = paths.Find(lane => lane.label.Contains("Cổng Trường"));
            Require(east != null && north != null && CountSharedWalkingSegments(east, north, false) > 0 &&
                CountSharedWalkingSegments(east, north, true) == 0, "New authoring must emit codirectional nested bay loops.");
            Require(library != null && school != null && school.gates.Length == 2 &&
                CountSharedWalkingSegments(library, school, true) == 0,
                "New school authoring must retain both crossing gates and avoid the library loop's counterflow centerline.");
            float lateral = Mathf.Abs(WalkingApproachPoint(school, 2880f, Vector3.left).z -
                WalkingApproachPoint(library, 2880f, Vector3.right).z);
            Require(Mathf.Abs(lateral - SchoolLibrarySeparation) < .001f && lateral > 2f * (WalkerHalfWidth + .08f),
                "The authored school return must retain its separation and clear both conservative padded body envelopes.");
            var before = Array.ConvertAll(paths.ToArray(), CopyLane);
            AuroraStreetTraffic.AlignSharedWalkingDirections(paths.ToArray());
            for (int i = 0; i < paths.Count; i++)
            for (int p = 0; p < paths[i].points.Length; p++)
                Require(paths[i].points[p] == before[i].points[p], "Newly authored walking routes must already satisfy the migration.");
        }

        private static void TestWalkingProgress()
        {
            AuroraStreetTraffic.Lane[] lanes = ReadShippedWalkingLanes();
            var east = Array.Find(lanes, lane => lane.label.Contains("Trung tâm Thương mại Đông"));
            var north = Array.Find(lanes, lane => lane.label.Contains("Ven Vịnh Bắc"));
            Require(east != null && north != null, "The regression must use the shipped pair of persistent walking loops.");
            float northWalkZ = AuroraIslandPlan.StreetsZ[3] - AuroraIslandPlan.HalfWidth(AuroraIslandPlan.EastWest(3)) - 1.60f;
            float walkY = WalkingApproachY(east, 3200f, northWalkZ);
            // Keep a counterflow control even after a future scene bake stores the repaired winding.
            if (CountSharedWalkingSegments(east, north, true) == 0) Array.Reverse(north.points, 1, north.points.Length - 1);
            float[] blocked = SimulateWalkingPair(CopyLane(east), CopyLane(north),
                new Vector3(3200f, walkY, northWalkZ), new Vector3(3220f, walkY, northWalkZ));
            Require(blocked[2] < .02f && blocked[3] < .02f, "The uncorrected head-on control must reproduce a sustained ten-second stall.");
            var repaired = new[] { CopyLane(east), CopyLane(north) };
            AuroraStreetTraffic.AlignSharedWalkingDirections(repaired);
            float[] moving = SimulateWalkingPair(repaired[0], repaired[1],
                new Vector3(3200f, walkY, northWalkZ), new Vector3(3220f, walkY, northWalkZ));
            Results.Add(string.Format(CultureInfo.InvariantCulture,
                "DETAIL: 30 s sidewalk control travel={0:F3}/{1:F3} m, final 10 s={2:F3}/{3:F3} m; " +
                "repaired travel={4:F3}/{5:F3} m, final 10 s={6:F3}/{7:F3} m, minimum separation={8:F3} m.",
                blocked[0], blocked[1], blocked[2], blocked[3], moving[0], moving[1], moving[2], moving[3], moving[4]));
            Require(moving[0] > 35f && moving[1] > 35f && moving[2] > 10f && moving[3] > 10f,
                "Both persistent actors must keep progressing throughout all 30 simulated seconds.");
            Require(moving[4] > .48f, "The corrected actors' .24 m half-length footprints must never overlap.");
        }

        private static void TestSchoolLibraryProgress()
        {
            AuroraStreetTraffic.Lane[] lanes = ReadShippedWalkingLanes();
            var library = Array.Find(lanes, lane => lane.label.Contains("Thư viện & Plaza"));
            var school = Array.Find(lanes, lane => lane.label.Contains("Cổng Trường"));
            Require(library != null && school != null,
                "The shipped school and library loops must both exist.");

            Vector3 libraryApproach = WalkingApproachPoint(library, 2880f, Vector3.right);
            Vector3 schoolReturn = WalkingApproachPoint(school, 2895f, Vector3.left);

            var ctrlLibrary = CopyLane(library);
            var ctrlSchool = CopyLane(school);
            if (CountSharedWalkingSegments(ctrlLibrary, ctrlSchool, true) == 0)
            {
                // Synthesize the un-separated counterflow overlap at libraryApproach.z to verify deadlock detection.
                for (int i = 0; i < ctrlSchool.points.Length; i++)
                    if (Mathf.Abs(ctrlSchool.points[i].z - schoolReturn.z) < .1f)
                        ctrlSchool.points[i].z = libraryApproach.z;
            }
            float[] blocked = SimulateWalkingPair(ctrlLibrary, ctrlSchool, libraryApproach,
                new Vector3(2895f, libraryApproach.y, libraryApproach.z), Vector3.left);

            var repaired = new[] { CopyLane(library), CopyLane(school) };
            AuroraStreetTraffic.AlignSharedWalkingDirections(repaired);
            Require(CountSharedWalkingSegments(repaired[0], repaired[1], true) == 0,
                "Runtime migration must remove all opposing centerline overlaps.");
            float[] passing = SimulateWalkingPair(repaired[0], repaired[1],
                WalkingApproachPoint(repaired[0], 2880f, Vector3.right),
                WalkingApproachPoint(repaired[1], 2895f, Vector3.left), Vector3.left);
            Results.Add(string.Format(CultureInfo.InvariantCulture,
                "DETAIL: 30 s school/library control travel={0:F3}/{1:F3} m, final 10 s={2:F3}/{3:F3} m, " +
                "minimum separation={4:F3} m; migrated travel={5:F3}/{6:F3} m, final 10 s={7:F3}/{8:F3} m, " +
                "minimum separation={9:F3} m.",
                blocked[0], blocked[1], blocked[2], blocked[3], blocked[4],
                passing[0], passing[1], passing[2], passing[3], passing[4]));
            Require(blocked[2] < .02f && blocked[3] < .02f,
                "Production Advance/FootprintGap must reproduce the sustained school/library head-on deadlock.");
            Require(passing[0] > 20f && passing[1] > 20f && passing[2] > 6f && passing[3] > 6f,
                "Both actors must continue walking through the crossing-zone approaches for all 30 seconds.");
            Require(passing[4] > SchoolLibrarySeparation - .01f && passing[5] == 0f,
                "The widest shipped bodies must pass with no padded swept-footprint overlap.");
            int phases = 0;
            float minimumFinalTen = float.PositiveInfinity;
            foreach (float libraryX in new[] { 2855f, 2865f, 2873f, 2878f, 2880f, 2895f })
            foreach (float schoolX in new[] { 2878f, 2886f, 2895f, 2905f })
            {
                float[] phase = SimulateWalkingPair(CopyLane(repaired[0]), CopyLane(repaired[1]),
                    WalkingApproachPoint(repaired[0], libraryX, Vector3.right),
                    WalkingApproachPoint(repaired[1], schoolX, Vector3.left), Vector3.left);
                minimumFinalTen = Mathf.Min(minimumFinalTen, Mathf.Min(phase[2], phase[3]));
                Require(phase[2] > 6f && phase[3] > 6f && phase[5] == 0f,
                    "Different arrival phases around the rounded school turn/library merge must remain mobile and collision-free: " +
                    libraryX + "/" + schoolX);
                phases++;
            }
            Results.Add(string.Format(CultureInfo.InvariantCulture,
                "DETAIL: School/library rounded-turn merge: {0} arrival phases, each 30 s, minimum final-10-s travel={1:F3} m, padded overlaps=0.",
                phases, minimumFinalTen));
        }

        private static void TestSchoolLibraryFootprintClearance()
        {
            AuroraStreetTraffic.Lane[] lanes = ReadShippedWalkingLanes();
            var library = Array.Find(lanes, lane => lane.label.Contains("Thư viện & Plaza"));
            var school = Array.Find(lanes, lane => lane.label.Contains("Cổng Trường"));
            Require(library != null && school != null, "The shipped school/library routes must be available for the measured clearance check.");
            var pair = new[] { CopyLane(library), CopyLane(school) };
            AuroraStreetTraffic.AlignSharedWalkingDirections(pair);
            float lateral = Mathf.Abs(WalkingApproachPoint(pair[1], 2880f, Vector3.left).z -
                WalkingApproachPoint(pair[0], 2880f, Vector3.right).z);
            const float probePadding = .08f; // More conservative than one .15 m predictive margin.
            const float comfort = .40f;
            float envelope = 2f * (WalkerHalfWidth + probePadding);
            // Production subtracts comfort along the route after a footprint
            // intersects; it is not an additional lateral exclusion radius.
            Require(Mathf.Abs(lateral - SchoolLibrarySeparation) < .001f && lateral > envelope,
                "The runtime migration must keep both conservative padded body envelopes separate.");
            Results.Add(string.Format(CultureInfo.InvariantCulture,
                "DETAIL: School/library lateral separation={0:F3} m, paired padded envelope={1:F3} m, " +
                "remaining lateral clearance={2:F3} m; route stopping comfort={3:F3} m.",
                lateral, envelope, lateral - envelope, comfort));

            MethodInfo sweep = RuntimeType("AuroraTrafficAvoidance").GetMethod("FootprintGap", Members);
            float clear = (float)sweep.Invoke(null, new object[]
            {
                Vector3.zero, Vector3.forward * 2f, .24f + probePadding, WalkerHalfWidth + probePadding,
                new Vector3(lateral, 0f, 1f), Vector3.forward, .24f + probePadding, WalkerHalfWidth + probePadding, Vector3.zero
            });
            float tangent = (float)sweep.Invoke(null, new object[]
            {
                Vector3.zero, Vector3.forward * 2f, .24f + probePadding, WalkerHalfWidth + probePadding,
                new Vector3(envelope, 0f, 1f), Vector3.forward, .24f + probePadding, WalkerHalfWidth + probePadding, Vector3.zero
            });
            Require(float.IsPositiveInfinity(clear), "Production FootprintGap must not see the separated parallel pedestrian probe envelopes as obstacles.");
            Require(!float.IsPositiveInfinity(tangent), "The control at exactly touching padded envelopes must be detected, not silently treated as clearance.");

            var root = new GameObject("Traffic audit walking stopping comfort");
            GameObject model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var lane = TestLane(true);
                var traffic = root.AddComponent<AuroraStreetTraffic>();
                Call(traffic, "Spawn", lane, model, 10d, 0);
                object actor = ((IList)Read(traffic, "actors"))[0];
                Write(actor, "halfWidth", WalkerHalfWidth);
                Vector3 position = (Vector3)Read(actor, "position");
                float routeClear = (float)Call(traffic, "RouteObstacleGap", actor,
                    position + Vector3.right * lateral + Vector3.forward, Vector3.forward,
                    .24f, WalkerHalfWidth, Vector3.back * 1.38f, true);
                Require(float.IsPositiveInfinity(routeClear),
                    "Production route prediction must allow a conservative-width walker on the separated parallel track.");
                float routeGap = (float)Call(traffic, "RouteObstacleGap", actor,
                    position + Vector3.forward * 3f, Vector3.forward, .24f, WalkerHalfWidth, Vector3.zero, true);
                Require(Mathf.Abs(routeGap - (3f - 2f * .24f - probePadding - comfort)) < .001f,
                    "An obstacle on the same track must retain the full .40 m production stopping comfort beyond the padded footprint.");
            }
            finally
            {
                try { DestroyTrafficFixture(root); }
                finally { Object.DestroyImmediate(model); }
            }
        }

        private static void TestSchoolCirculation()
        {
            AuroraStreetTraffic.Lane[] lanes = ReadShippedWalkingLanes();
            var school = CopyLane(Array.Find(lanes, lane => lane.label.Contains("Cổng Trường")));
            var library = CopyLane(Array.Find(lanes, lane => lane.label.Contains("Thư viện & Plaza")));
            var paths = new[] { library, school };
            AuroraStreetTraffic.AlignSharedWalkingDirections(paths);
            school.Measure(); library.Measure();
            Require(CountSharedWalkingSegments(school, school, true) == 0,
                "The school loop must not retrace either of its own sidewalk stubs.");
            var root = new GameObject("Traffic audit six school walkers");
            GameObject model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            float oldDt = Time.fixedDeltaTime;
            try
            {
                Time.fixedDeltaTime = .02f;
                var traffic = root.AddComponent<AuroraStreetTraffic>();
                traffic.Configure(paths, null, null);
                Call(traffic, "BuildGateConflictGraph");
                for (int i = 0; i < school.population; i++)
                    Call(traffic, "Spawn", school, model, school.Length * ((i + .39d) / school.population), i);
                var actors = (IList)Read(traffic, "actors");
                var start = new double[actors.Count];
                var lastTen = new double[actors.Count];
                var previous = new Vector3[actors.Count];
                for (int i = 0; i < actors.Count; i++)
                {
                    start[i] = (double)Read(actors[i], "distance");
                    Write(actors[i], "speed", 1.32f);
                    Write(actors[i], "cruise", 1.32f);
                    Write(actors[i], "halfWidth", WalkerHalfWidth);
                    Write(actors[i], "nextObstacleCheck", float.PositiveInfinity);
                }
                float minSeparation = float.PositiveInfinity;
                for (int frame = 0; frame < 1500; frame++)
                {
                    for (int i = 0; i < actors.Count; i++) previous[i] = (Vector3)Read(actors[i], "position");
                    Call(traffic, "FixedUpdate");
                    for (int a = 0; a < actors.Count; a++)
                    for (int b = a + 1; b < actors.Count; b++)
                    {
                        minSeparation = Mathf.Min(minSeparation,
                            Vector3.Distance((Vector3)Read(actors[a], "position"), (Vector3)Read(actors[b], "position")));
                        Require(!PaddedWalkingFootprintsOverlap(actors[a], actors[b]) &&
                            !SweptWalkingFootprintsOverlap(actors[a], actors[b], previous[a], previous[b]),
                            "Persistent school walkers must not overlap around either rounded sidewalk return.");
                    }
                    if (frame == 999)
                        for (int i = 0; i < actors.Count; i++) lastTen[i] = (double)Read(actors[i], "distance");
                }
                float minimumTravel = float.PositiveInfinity, minimumFinalTen = float.PositiveInfinity;
                for (int i = 0; i < actors.Count; i++)
                {
                    minimumTravel = Mathf.Min(minimumTravel, (float)((double)Read(actors[i], "distance") - start[i]));
                    minimumFinalTen = Mathf.Min(minimumFinalTen, (float)((double)Read(actors[i], "distance") - lastTen[i]));
                }
                Results.Add(string.Format(CultureInfo.InvariantCulture,
                    "DETAIL: Six persistent school walkers, 30 s minimum travel={0:F3} m, final 10 s={1:F3} m, " +
                    "minimum centre separation={2:F3} m, padded overlaps=0.", minimumTravel, minimumFinalTen, minSeparation));
                Require(actors.Count == school.population && minimumTravel > 20f && minimumFinalTen > 7f,
                    "All six persistent school walkers must sustain movement through both turns and crossings.");
            }
            finally
            {
                Time.fixedDeltaTime = oldDt;
                try { DestroyTrafficFixture(root); }
                finally { Object.DestroyImmediate(model); }
            }
        }

        private static bool PaddedWalkingFootprintsOverlap(object a, object b)
        {
            MethodInfo footprintGap = RuntimeType("AuroraTrafficAvoidance").GetMethod("FootprintGap", Members);
            bool Sweep(object actor, object other)
            {
                Vector3 p = (Vector3)Read(actor, "position"), f = (Vector3)Read(actor, "forward");
                float gap = (float)footprintGap.Invoke(null, new object[]
                {
                    p, p + f * .001f, (float)Read(actor, "halfLength") + .08f, (float)Read(actor, "halfWidth") + .08f,
                    (Vector3)Read(other, "position"), (Vector3)Read(other, "forward"),
                    (float)Read(other, "halfLength") + .08f, (float)Read(other, "halfWidth") + .08f, Vector3.zero
                });
                return !float.IsPositiveInfinity(gap);
            }
            return Sweep(a, b) || Sweep(b, a);
        }

        private static bool SweptWalkingFootprintsOverlap(object a, object b, Vector3 previousA, Vector3 previousB)
        {
            MethodInfo footprintGap = RuntimeType("AuroraTrafficAvoidance").GetMethod("FootprintGap", Members);
            bool Sweep(object actor, object other, Vector3 previous, Vector3 otherPrevious)
            {
                float gap = (float)footprintGap.Invoke(null, new object[]
                {
                    previous, (Vector3)Read(actor, "position"), (float)Read(actor, "halfLength") + .08f,
                    (float)Read(actor, "halfWidth") + .08f, otherPrevious, (Vector3)Read(other, "forward"),
                    (float)Read(other, "halfLength") + .08f, (float)Read(other, "halfWidth") + .08f,
                    (Vector3)Read(other, "position") - otherPrevious
                });
                return !float.IsPositiveInfinity(gap);
            }
            return Sweep(a, b, previousA, previousB) || Sweep(b, a, previousB, previousA);
        }

        // Uses the production Advance/RouteObstacleGap/FootprintGap code. Suppress unrelated scenery probes only.
        private static float[] SimulateWalkingPair(AuroraStreetTraffic.Lane east, AuroraStreetTraffic.Lane north,
            Vector3 eastStart, Vector3 northStart, Vector3 northDirection = default)
        {
            var root = new GameObject("Traffic audit sustained sidewalk progress");
            GameObject model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                east.Measure(); north.Measure();
                var traffic = root.AddComponent<AuroraStreetTraffic>();
                traffic.Configure(new[] { east, north }, null, null);
                Call(traffic, "BuildGateConflictGraph");
                Call(traffic, "Spawn", east, model, StationAt(east, eastStart), 0);
                Call(traffic, "Spawn", north, model, StationAt(north, northStart, northDirection), 0);
                var actors = (IList)Read(traffic, "actors");
                var start = new double[2];
                var atTwentySeconds = new double[2];
                for (int i = 0; i < 2; i++)
                {
                    start[i] = (double)Read(actors[i], "distance");
                    Write(actors[i], "speed", 1.38f);
                    Write(actors[i], "cruise", 1.38f);
                    Write(actors[i], "halfWidth", WalkerHalfWidth);
                    Write(actors[i], "nextObstacleCheck", float.PositiveInfinity);
                }
                float minimumSeparation = float.PositiveInfinity;
                bool probeOverlap = false;
                for (int frame = 0; frame < 1500; frame++)
                {
                    Vector3 previous0 = (Vector3)Read(actors[0], "position"), previous1 = (Vector3)Read(actors[1], "position");
                    Call(traffic, "Advance", actors[0], .02f);
                    Call(traffic, "Advance", actors[1], .02f);
                    Vector3 p0 = (Vector3)Read(actors[0], "position"), p1 = (Vector3)Read(actors[1], "position");
                    minimumSeparation = Mathf.Min(minimumSeparation, Vector3.Distance(p0, p1));
                    probeOverlap |= PaddedWalkingFootprintsOverlap(actors[0], actors[1]) ||
                        SweptWalkingFootprintsOverlap(actors[0], actors[1], previous0, previous1);
                    if (frame == 999)
                        for (int i = 0; i < 2; i++) atTwentySeconds[i] = (double)Read(actors[i], "distance");
                }
                Require(actors.Count == 2, "The same two persistent actors must remain alive throughout the simulation.");
                return new[] { (float)((double)Read(actors[0], "distance") - start[0]),
                    (float)((double)Read(actors[1], "distance") - start[1]),
                    (float)((double)Read(actors[0], "distance") - atTwentySeconds[0]),
                    (float)((double)Read(actors[1], "distance") - atTwentySeconds[1]), minimumSeparation,
                    probeOverlap ? 1f : 0f };
            }
            finally
            {
                try { DestroyTrafficFixture(root); }
                finally { Object.DestroyImmediate(model); }
            }
        }

        private static float WalkingApproachY(AuroraStreetTraffic.Lane lane, float x, float z)
        {
            for (int i = 0; i < lane.points.Length; i++)
            {
                Vector3 a = lane.points[i], b = lane.points[(i + 1) % lane.points.Length];
                if (Mathf.Abs(a.z - z) > .2f || Mathf.Abs(b.z - z) > .2f) continue;
                float minX = Mathf.Min(a.x, b.x), maxX = Mathf.Max(a.x, b.x);
                if (x < minX - .01f || x > maxX + .01f) continue;
                float t = Mathf.Abs(b.x - a.x) > .001f ? Mathf.Clamp01((x - a.x) / (b.x - a.x)) : 0f;
                return Mathf.Lerp(a.y, b.y, t);
            }
            return AuroraIslandPlan.Town + .15f;
        }

        private static Vector3 WalkingApproachPoint(AuroraStreetTraffic.Lane lane, float x, Vector3 direction)
        {
            float schoolNorthZ = AuroraIslandPlan.StreetsZ[1] + AuroraIslandPlan.HalfWidth(AuroraIslandPlan.EastWest(1)) + 1.60f;
            for (int i = 0; i < lane.points.Length; i++)
            {
                Vector3 a = lane.points[i], b = lane.points[(i + 1) % lane.points.Length];
                if ((b.x - a.x) * direction.x <= .1f || Mathf.Abs(a.z - schoolNorthZ) > 2.2f ||
                    Mathf.Abs(b.z - schoolNorthZ) > 2.2f || x < Mathf.Min(a.x, b.x) || x > Mathf.Max(a.x, b.x)) continue;
                return Vector3.Lerp(a, b, (x - a.x) / (b.x - a.x));
            }
            throw new InvalidOperationException("The arrival-phase point must lie on the actual school/library approach: " + lane.label + "/" + x);
        }

        private static void TestSignalQueue()
        {
            var root = new GameObject("Traffic audit intersection");
            GameObject model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            GameObject barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
            float oldDt = Time.fixedDeltaTime;
            try
            {
                const float y = 30000f;
                const float dt = .02f;
                Time.fixedDeltaTime = dt;
                model.transform.localScale = new Vector3(1.8f, 1.4f, 4.4f);
                barrier.transform.position = new Vector3(0f, y + 1f, 95f);
                barrier.transform.localScale = new Vector3(2f, 2f, 2f);
                Physics.SyncTransforms();

                AuroraStreetTraffic.Lane Path(string label, bool greenFirst, params Vector3[] points)
                {
                    var lane = new AuroraStreetTraffic.Lane
                    {
                        label = label, speed = 13f, points = points,
                        gates = new[] { new AuroraStreetTraffic.Gate
                        {
                            entryPoint = 1, exitPoint = 2, junction = 1, signalOffset = 0, eastWest = greenFirst
                        } }
                    };
                    lane.Measure();
                    return lane;
                }

                AuroraStreetTraffic.Lane Straight(float x, string label) => Path(label, true,
                    new Vector3(x, y, 0), new Vector3(x, y, 80), new Vector3(x, y, 98),
                    new Vector3(x, y, 160), new Vector3(x + 150, y, 160), new Vector3(x + 150, y, 0));

                var queued = Straight(0f, "Queue");
                var shared = Straight(0f, "Alternate route using the same lane");
                var parallel = Straight(3.35f, "Parallel lane");
                var crossing = Path("Crossing street", false,
                    new Vector3(-75, y, 88), new Vector3(-7, y, 88), new Vector3(10, y, 88),
                    new Vector3(80, y, 88), new Vector3(80, y, 210), new Vector3(-75, y, 210));
                var traffic = root.AddComponent<AuroraStreetTraffic>();
                traffic.Configure(new[] { queued, shared, parallel, crossing }, null, null);
                Call(traffic, "BuildGateConflictGraph");
                for (int i = 0; i < 3; i++) Call(traffic, "Spawn", i == 1 ? shared : queued, model, 77d - i * 7.2d, i);
                Call(traffic, "Spawn", parallel, model, 77d, 0);
                Call(traffic, "Spawn", crossing, model, 65d, 0);
                var actors = (IList)Read(traffic, "actors");
                var crossings = new float[5];
                float minimumBumperGap = float.PositiveInfinity;
                for (int frame = 0; frame < 1850; frame++)
                {
                    float time = 37f + frame * dt;
                    if (frame == 225)
                    {
                        barrier.SetActive(false);
                        Physics.SyncTransforms();
                    }
                    if (frame % 10 == 0)
                        foreach (object actor in actors) Write(actor, "nextObstacleCheck", -1f);
                    Call(traffic, "SimulateTraffic", dt, time);
                    for (int i = 0; i < actors.Count; i++)
                    {
                        double station = (double)Read(actors[i], "distance");
                        float halfLength = (float)Read(actors[i], "halfLength");
                        float line = i == 4 ? 68f : 80f;
                        if (crossings[i] == 0f && station + halfLength >= line) crossings[i] = time;
                        if (i >= 1 && i < 3)
                            minimumBumperGap = Mathf.Min(minimumBumperGap, (float)((double)Read(actors[i - 1], "distance") - station) -
                                (float)Read(actors[i - 1], "halfLength") - halfLength);
                    }
                }
                Results.Add("DETAIL: Queue crossing times=" + string.Join(", ", crossings) + $" s, minimum bumper gap={minimumBumperGap:F2} m.");
                Require(crossings[3] >= 40f && crossings[3] < 41.5f, "The open parallel lane must start promptly on green.");
                Require(crossings[0] >= 41.5f && crossings[0] < 45f, "A clear signal must wait for the blocked exit to reopen.");
                Require(crossings[1] - crossings[0] > .5f && crossings[2] - crossings[1] > .5f && crossings[2] < 52f,
                    "Three queued cars must leave progressively and clear the same green.");
                Require(minimumBumperGap > 1.8f, "The queue must retain bumper clearance through braking and departure.");
                Require(crossings[4] >= 65f && crossings[4] < 68f, "Cross traffic must wait for its own green.");
            }
            finally
            {
                Time.fixedDeltaTime = oldDt;
                Object.DestroyImmediate(barrier);
                Object.DestroyImmediate(model);
                DestroyTrafficFixture(root);
            }
        }

        private static void TestMultiLaneOvertaking()
        {
            var root = new GameObject("Traffic audit multi-lane overtaking");
            GameObject model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            GameObject barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
            float oldDt = Time.fixedDeltaTime;
            try
            {
                Time.fixedDeltaTime = .02f;
                const float y = 30000f;
                Vector3[] BuildRectPoints(float xLeft, float xRight, float zSouth, float zNorth)
                {
                    var pts = new List<Vector3>();
                    for (float z = zSouth; z < zNorth; z += 25f) pts.Add(new Vector3(xLeft, y, z));
                    for (float x = xLeft; x < xRight; x += 25f) pts.Add(new Vector3(x, y, zNorth));
                    for (float z = zNorth; z > zSouth; z -= 25f) pts.Add(new Vector3(xRight, y, z));
                    for (float x = xRight; x > xLeft; x -= 25f) pts.Add(new Vector3(x, y, zSouth));
                    return pts.ToArray();
                }

                var lane0 = new AuroraStreetTraffic.Lane
                {
                    label = "Overtake Inner", walking = false, highway = true, speed = 15f,
                    points = BuildRectPoints(AuroraIslandPlan.BoulevardLaneCenter(0), 200f + AuroraIslandPlan.BoulevardLaneCenter(0), 0f, 350f)
                };
                var lane1 = new AuroraStreetTraffic.Lane
                {
                    label = "Overtake Outer", walking = false, highway = true, speed = 15f,
                    points = BuildRectPoints(AuroraIslandPlan.BoulevardLaneCenter(1), 200f + AuroraIslandPlan.BoulevardLaneCenter(1), 0f, 350f)
                };
                lane0.Measure();
                lane1.Measure();

                barrier.name = "Overtake Lane Blockage";
                barrier.transform.position = new Vector3(AuroraIslandPlan.BoulevardLaneCenter(0), y + 1.2f, 62f);
                barrier.transform.localScale = new Vector3(1.8f, 2.5f, 3.0f);
                Physics.SyncTransforms();

                var traffic = root.AddComponent<AuroraStreetTraffic>();
                traffic.Configure(new[] { lane0, lane1 }, null, null);
                Call(traffic, "BuildGateConflictGraph");
                Call(traffic, "BuildLaneAdjacency");
                Call(traffic, "Spawn", lane0, model, 12d, 0);

                var actors = (IList)Read(traffic, "actors");
                object overtaker = actors[0];
                Write(overtaker, "speed", 14f);
                Write(overtaker, "cruise", 14f);
                Write(overtaker, "nextObstacleCheck", -1f);

                bool usedPassingLane = false;
                bool clearedBarrier = false;
                for (int frame = 0; frame < 350; frame++)
                {
                    if (frame % 10 == 0) Write(overtaker, "nextObstacleCheck", -1f);
                    Call(traffic, "FixedUpdate");
                    usedPassingLane |= (AuroraStreetTraffic.Lane)Read(overtaker, "lane") == lane1;
                    Vector3 position = (Vector3)Read(overtaker, "position");
                    if (position.z > 58f && position.z < 66f)
                    {
                        Require(Mathf.Abs(position.x - barrier.transform.position.x) > 1.5f,
                            "The swept manoeuvre must clear the barrier across its length.");
                        clearedBarrier = true;
                    }
                }

                var finalLane = (AuroraStreetTraffic.Lane)Read(overtaker, "lane");
                double finalDist = (double)Read(overtaker, "distance");
                float elapsed = (float)Read(overtaker, "laneChangeElapsed");
                float duration = (float)Read(overtaker, "laneChangeDuration");
                Results.Add(string.Format(CultureInfo.InvariantCulture,
                    "DETAIL: Multi-lane overtaking: finalLane={0}, distance={1:F2} m, laneChange={2:F2}/{3:F2} s.",
                    finalLane.label, finalDist, elapsed, duration));
                Require(usedPassingLane && clearedBarrier, "Blocked vehicle must use the clear adjacent lane to go around the barrier.");
                Require(finalDist > 75d, "Overtaking vehicle must clear the blocked 62m zone cleanly (distance=" + finalDist.ToString("F2", CultureInfo.InvariantCulture) + ").");
                Require(finalLane == lane0, "The vehicle must return to its original lane once clear of the barrier.");
                Require(duration > 0f && elapsed >= duration - .01f, "Smooth S-curve lane-change transition must complete.");
            }
            finally
            {
                Time.fixedDeltaTime = oldDt;
                Object.DestroyImmediate(barrier);
                Object.DestroyImmediate(model);
                DestroyTrafficFixture(root);
            }
        }

        private static void TestTurn()
        {
            var root = new GameObject("Traffic audit turn");
            GameObject model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var front = new GameObject("Wheel_Audit_FL");
            front.transform.SetParent(model.transform);
            front.transform.localPosition = new Vector3(-.8f, .4f, 1.4f);
            try
            {
                const float y = 30000f;
                var points = new List<Vector3> { new Vector3(0f, y, 0f) };
                for (int i = 0; i <= 12; i++)
                {
                    float angle = i * Mathf.PI / 24f;
                    points.Add(new Vector3(9f - 9f * Mathf.Cos(angle), y, 78f + 9f * Mathf.Sin(angle)));
                }
                points.Add(new Vector3(150f, y, 87f));
                points.Add(new Vector3(150f, y, 0f));
                var lane = new AuroraStreetTraffic.Lane { label = "Bend", speed = 19f, points = points.ToArray() };
                lane.Measure();
                var traffic = root.AddComponent<AuroraStreetTraffic>();
                traffic.Configure(new[] { lane }, null, null);
                Call(traffic, "BuildGateConflictGraph");
                Call(traffic, "Spawn", lane, model, 45d, 0);
                object actor = ((IList)Read(traffic, "actors"))[0];
                Write(actor, "halfLength", 2.2f);
                Write(actor, "nextObstacleCheck", float.PositiveInfinity);
                Write(actor, "speed", 19f);
                object visuals = Read(actor, "visuals");
                float largestHeadingStep = 0f, largestSteer = 0f, bendSpeed = float.PositiveInfinity;
                for (int i = 0; i < 380; i++)
                {
                    Vector3 before = (Vector3)Read(actor, "forward");
                    Call(traffic, "SimulateTraffic", .02f, i * .02f);
                    largestHeadingStep = Mathf.Max(largestHeadingStep, Vector3.Angle(before, (Vector3)Read(actor, "forward")));
                    largestSteer = Mathf.Max(largestSteer, (float)Read(visuals, "wheelSteering"));
                    double station = (double)Read(actor, "distance");
                    if (station >= 81d && station < 89d) bendSpeed = Mathf.Min(bendSpeed, (float)Read(actor, "speed"));
                    if (station >= 110d) break;
                }
                Results.Add($"DETAIL: Turn speed={bendSpeed:F2} m/s, largest heading step={largestHeadingStep:F2}°, front steer={largestSteer:F2}°.");
                Require((double)Read(actor, "distance") >= 110d && bendSpeed < 11f, "The vehicle must slow for the bend and recover on the exit.");
                Require(largestHeadingStep < 4f && largestSteer > 6f && largestSteer <= 34f,
                    "Body yaw must remain smooth while the front wheels steer into the bend.");
            }
            finally
            {
                Object.DestroyImmediate(model);
                DestroyTrafficFixture(root);
            }
        }

        private static double StationAt(AuroraStreetTraffic.Lane lane, Vector3 point, Vector3 direction = default)
        {
            float best = float.PositiveInfinity;
            double station = 0d;
            for (int i = 0; i < lane.points.Length; i++)
            {
                Vector3 a = lane.points[i], delta = lane.points[(i + 1) % lane.points.Length] - a;
                if (direction.sqrMagnitude > .1f && Vector3.Dot(delta.normalized, direction.normalized) < .9f) continue;
                float t = Mathf.Clamp01(Vector3.Dot(point - a, delta) / Mathf.Max(.0001f, delta.sqrMagnitude));
                float sq = (point - a - delta * t).sqrMagnitude;
                if (sq >= best) continue;
                best = sq;
                station = lane.stations[i] + delta.magnitude * t;
            }
            Require(best < .001f, "The head-on fixtures must start on the exact shipped sidewalk centerline.");
            return station;
        }
    }
}
