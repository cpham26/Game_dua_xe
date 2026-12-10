#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    // Installed only into the disposable fixture by Tools/Run-AuroraTrafficVisualReview.ps1.
    // Never modifies source scenes, source assets, or player preferences.
    public static class AuroraTrafficVisualReview
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const float MaxHandDistanceMeters = 0.08f;
        private const float MaxFootDistanceMeters = 0.14f;

        private static readonly string[] AllRoadModels =
        {
            "PoliceCar", "Sedan", "Hatchback", "Coupe", "Convertible", "Supercar",
            "Suv", "Minivan", "Pickup", "Taxi", "DeliveryVan", "Ambulance",
            "Bus", "Truck", "FireEngine", "Scooter", "Motorcycle", "Bicycle"
        };

        private static readonly string[] LineupBackRow =
        {
            "PoliceCar", "Sedan", "Hatchback", "Coupe", "Supercar"
        };

        private static readonly string[] LineupFrontTraffic =
        {
            "Scooter", "Motorcycle", "Bicycle"
        };

        private static readonly string[] PrimaryCarCloseups =
        {
            "PoliceCar", "Sedan", "Hatchback",
            "Convertible", "Taxi", "Bus"
        };

        private static readonly string[] SecondaryCarCloseups =
        {
            "Coupe", "Supercar", "Suv",
            "Pickup", "Ambulance", "Truck"
        };

        private static readonly string[] TwoWheelers =
        {
            "Bicycle", "Scooter", "Motorcycle"
        };

        private static readonly StringBuilder Report = new StringBuilder();
        private static readonly List<string> Failures = new List<string>();
        private static readonly List<string> RuntimeErrors = new List<string>();
        private static readonly List<Object> OwnedAssets = new List<Object>();

        private static IEnumerator activeRoutine;
        private static bool waitingForExit, exitRequested;
        private static bool oldEnterPlayModeEnabled;
        private static EnterPlayModeOptions oldEnterPlayModeOptions;
        private static double deadline;
        private static string outputDirectory;

        private sealed class SpawnedTrafficVehicle
        {
            public string modelName;
            public GameObject root;
            public GameObject visual;
            public object visuals;
            public object trafficDriver;
            public Bounds localBounds;
            public bool isTwoWheeler;
            public bool isBicycle;
            public bool isConvertible;
        }

        public static void RunBatch()
        {
            Report.Clear();
            Failures.Clear();
            RuntimeErrors.Clear();
            OwnedAssets.Clear();

            outputDirectory = Path.GetFullPath(Argument("-auroraTrafficOutput") ??
                Path.Combine(Directory.GetParent(Application.dataPath).FullName, "TrafficVisualOutput"));
            Directory.CreateDirectory(outputDirectory);

            Report.AppendLine("Aurora Traffic & Driver Visual Verification Audit");
            Report.AppendLine("Unity " + Application.unityVersion + "; GPU=" + SystemInfo.graphicsDeviceName +
                "; ColorSpace=" + QualitySettings.activeColorSpace);
            Report.AppendLine("Output=" + outputDirectory);

            if (!Application.isBatchMode || !File.Exists(Path.Combine(Directory.GetCurrentDirectory(), ".aurora-traffic-visual-fixture")))
            {
                Failures.Add("Run only through Tools/Run-AuroraTrafficVisualReview.ps1 inside an isolated fixture.");
                WriteReportAndExit(1);
                return;
            }

            oldEnterPlayModeEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            oldEnterPlayModeOptions = EditorSettings.enterPlayModeOptions;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            activeRoutine = RunFullSuite();
            deadline = EditorApplication.timeSinceStartup + 480d;
            waitingForExit = false;
            exitRequested = false;

            Application.logMessageReceived -= OnUnityLog;
            Application.logMessageReceived += OnUnityLog;
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
            // Delay EnterPlaymode one editor tick so Unity 6 SearchDatabase finishes startup cleanly.
            EditorApplication.delayCall += () => EditorApplication.EnterPlaymode();
        }

        private static void OnUnityLog(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (stack != null && stack.Contains("UnityEditor.Search.SearchDatabase")) return;
            if (message != null && message.Contains("Account API did not become accessible")) return;
            RuntimeErrors.Add(type + ": " + message);
        }

        private static void OnEditorUpdate()
        {
            try
            {
                if (waitingForExit)
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode)
                        CompleteAndExit();
                    return;
                }

                EditorApplication.QueuePlayerLoopUpdate();
                if (EditorApplication.timeSinceStartup > deadline)
                    throw new TimeoutException("Aurora traffic visual review timed out.");

                if (!Application.isPlaying) return;

                if (activeRoutine != null && !activeRoutine.MoveNext())
                {
                    RequestExit();
                }
            }
            catch (Exception ex)
            {
                Failures.Add("Unhandled harness exception: " + ex);
                RequestExit();
            }
        }

        private static void RequestExit()
        {
            if (exitRequested) return;
            exitRequested = true;
            waitingForExit = true;
            if (EditorApplication.isPlaying)
                EditorApplication.isPlaying = false;
            else
                CompleteAndExit();
        }

        private static void CompleteAndExit()
        {
            EditorApplication.update -= OnEditorUpdate;
            Application.logMessageReceived -= OnUnityLog;
            EditorSettings.enterPlayModeOptionsEnabled = oldEnterPlayModeEnabled;
            EditorSettings.enterPlayModeOptions = oldEnterPlayModeOptions;

            foreach (string err in RuntimeErrors)
                Failures.Add("Unity log error: " + err);

            int code = Failures.Count == 0 ? 0 : 1;
            WriteReportAndExit(code);
        }

        private static void WriteReportAndExit(int exitCode)
        {
            Report.AppendLine();
            Report.AppendLine("Outcome: " + (exitCode == 0 ? "PASS" : "FAIL"));
            Report.AppendLine("Failures: " + Failures.Count);
            foreach (string f in Failures) Report.AppendLine("FAIL: " + f);

            string reportPath = Path.Combine(outputDirectory, "AuroraTrafficVisualReview.txt");
            File.WriteAllText(reportPath, Report.ToString(), new UTF8Encoding(false));
            Debug.Log(Report.ToString());
            EditorApplication.Exit(exitCode);
        }

        private static IEnumerator RunFullSuite()
        {
            // Wait a couple of Play Mode frames so Unity runtime subsystems finish initializing.
            yield return null;
            yield return null;

            // =========================================================================
            // PHASE 1: Studio Showcase, All-18 Programmatic Audit, & Crisp 1920x1080 Shots
            // =========================================================================
            GameObject studioRoot = new GameObject("AuroraTrafficVisualStudio");
            Camera studioCam = null;
            var spawned = new Dictionary<string, SpawnedTrafficVehicle>(StringComparer.Ordinal);
            GameObject playerRoadster = null;

            try
            {
                studioCam = SetupDaylightStreetStudio(studioRoot.transform);
                List<GameObject> peoplePool = LoadRuntimePeoplePool();
                Report.AppendLine("Loaded people pool count=" + peoplePool.Count + ": " +
                    string.Join(", ", peoplePool.Select(p => p.name)));
                Require(peoplePool.Count >= 3, "People pool has fewer than 3 NPCs: " + peoplePool.Count);

                // Spawn all 18 road vehicles at neutral origin first, run strict straight & turning assertions.
                for (int i = 0; i < AllRoadModels.Length; i++)
                {
                    string modelName = AllRoadModels[i];
                    int colorSeed = PickVividColorSeed(modelName, i);
                    int driverSeed = i * 17 + 11;
                    SpawnedTrafficVehicle v = SpawnTrafficVehicle(studioRoot.transform, modelName, peoplePool, colorSeed, driverSeed);
                    if (v == null) continue;
                    spawned[modelName] = v;

                    // Position cleanly in isolated space while stepping & asserting.
                    v.root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    v.root.SetActive(true);

                    // Step straight driving
                    StepTrafficVehicle(v, 0f, 0.25f, v.isBicycle ? 4.2f : 9.0f, 0.05f, 18);
                    yield return null;
                    AuditVehicleAndDriver(v, "straight");

                    Transform wheelCheck = FindSteeringWheel(v.visual.transform, v.trafficDriver);
                    Quaternion wheelStraightRot = wheelCheck != null ? wheelCheck.localRotation : Quaternion.identity;
                    Transform crankCheck = FindVehicleAnchor(v.visual.transform, v.trafficDriver, "PedalCrank", "pedalCrank");
                    Quaternion crankStraightRot = crankCheck != null ? crankCheck.localRotation : Quaternion.identity;

                    // Step turning driving (steerAngle = 22 deg, plus pedaling on Bicycle)
                    StepTrafficVehicle(v, 22f, v.isBicycle ? 0.14f : 0.25f, v.isBicycle ? 4.2f : 9.0f, 0.05f, 24);
                    yield return null;
                    AuditVehicleAndDriver(v, "turning22");

                    if (!v.isTwoWheeler && wheelCheck != null)
                    {
                        float wheelDelta = Quaternion.Angle(wheelStraightRot, wheelCheck.localRotation);
                        if (wheelDelta < 15f)
                            Failures.Add($"{modelName}: SteeringWheel did not rotate smoothly on steerAngle=22 (delta={wheelDelta:F1} deg).");
                    }
                    if (v.isBicycle && crankCheck != null)
                    {
                        float crankDelta = Quaternion.Angle(crankStraightRot, crankCheck.localRotation);
                        if (crankDelta < 15f)
                            Failures.Add($"{modelName}: PedalCrank did not rotate while pedaling (delta={crankDelta:F1} deg).");
                    }

                    v.root.SetActive(false);
                }

                // Spawn player's real blue RoadsterApex right beside the traffic fleet for direct comparison!
                playerRoadster = SpawnPlayerRoadsterApex(studioRoot.transform);
                yield return null;

                // --- SHOT 1: unity_01_street_lineup.png (1920x1080) ---
                foreach (var kv in spawned) kv.Value.root.SetActive(false);

                // Back row: 5 traffic cars angled front-3/4 toward camera with zero overlap
                float[] backX = { -6.4f, -3.2f, 0.0f, 3.2f, 6.4f };
                for (int i = 0; i < LineupBackRow.Length; i++)
                {
                    if (!spawned.TryGetValue(LineupBackRow[i], out var v)) continue;
                    v.root.SetActive(true);
                    v.root.transform.SetPositionAndRotation(new Vector3(backX[i], 0f, -2.55f), Quaternion.Euler(0f, 25f, 0f));
                    StepTrafficVehicle(v, 10f, 0.2f, 8f, 0.05f, 6);
                }

                // Front row: Player's blue RoadsterApex front-right, two-wheelers cleanly spaced front-left
                if (playerRoadster != null)
                {
                    playerRoadster.SetActive(true);
                    playerRoadster.transform.SetPositionAndRotation(new Vector3(-5.1f, 0f, 3.35f), Quaternion.Euler(0f, 25f, 0f));
                }

                float[] frontX = { -0.6f, 1.9f, 4.3f };
                for (int i = 0; i < LineupFrontTraffic.Length; i++)
                {
                    if (!spawned.TryGetValue(LineupFrontTraffic[i], out var v)) continue;
                    v.root.SetActive(true);
                    v.root.transform.SetPositionAndRotation(new Vector3(frontX[i], 0f, 3.35f), Quaternion.Euler(0f, 28f, 0f));
                    StepTrafficVehicle(v, 16f, v.isBicycle ? 0.16f : 0.2f, v.isBicycle ? 4.2f : 8f, 0.05f, 8);
                }

                yield return null;
                CaptureSingle(studioCam, new Vector3(0.0f, 4.15f, 13.8f), new Vector3(0.0f, 0.72f, 0.25f), 36f,
                    Path.Combine(outputDirectory, "unity_01_street_lineup.png"), 1920, 1080);

                if (playerRoadster != null) playerRoadster.SetActive(false);

                // --- SHOT 2: unity_02_car_drivers_closeup.png (1920x1080, 3x2 crisp cabin close-ups) ---
                CaptureCarDriverGrid(studioCam, spawned, PrimaryCarCloseups,
                    Path.Combine(outputDirectory, "unity_02_car_drivers_closeup.png"), 1920, 1080);

                // Bonus SHOT 2b: 6 more fleet cars for thorough visual coverage
                CaptureCarDriverGrid(studioCam, spawned, SecondaryCarCloseups,
                    Path.Combine(outputDirectory, "unity_02b_more_cars_closeup.png"), 1920, 1080);

                // --- SHOT 3: unity_03_twowheelers_closeup.png (1920x1080, 3x2 front-3/4 + side close-ups) ---
                CaptureTwoWheelerGrid(studioCam, spawned,
                    Path.Combine(outputDirectory, "unity_03_twowheelers_closeup.png"), 1920, 1080);

                // Dispose all studio traffic drivers cleanly before transitioning to live scene
                foreach (var kv in spawned)
                {
                    CallMethod(kv.Value.trafficDriver, "Dispose");
                    CallMethod(kv.Value.visuals, "Dispose");
                }
            }
            finally
            {
                if (studioRoot != null) Object.DestroyImmediate(studioRoot);
                RenderSettings.customReflectionTexture = null;
                foreach (Object asset in OwnedAssets)
                    if (asset != null) Object.DestroyImmediate(asset);
                OwnedAssets.Clear();
            }

            // =========================================================================
            // PHASE 2: Live AuroraIsland.unity Play Mode Traffic Verification & Capture
            // =========================================================================
            yield return null;
            SceneManager.LoadScene("MainScene", LoadSceneMode.Single);

            double liveWaitEnd = EditorApplication.timeSinceStartup + 140d;
            AuroraGameModeController game = null;
            AuroraStreetTraffic traffic = null;
            RoadsterIslandDrive playerDrive = null;

            while (EditorApplication.timeSinceStartup < liveWaitEnd)
            {
                if (SceneManager.GetActiveScene().name == "AuroraIsland")
                {
                    game = AuroraGameModeController.Current ?? Object.FindAnyObjectByType<AuroraGameModeController>();
                    traffic = Object.FindAnyObjectByType<AuroraStreetTraffic>();
                    playerDrive = Object.FindAnyObjectByType<RoadsterIslandDrive>();
                    if (game != null && traffic != null && playerDrive != null)
                        break;
                }
                yield return null;
            }

            if (game == null || traffic == null || playerDrive == null)
            {
                Failures.Add("Live AuroraIsland scene failed to initialize game/traffic/player.");
                yield break;
            }

            // Start FreeRoam at Phố ven vịnh (SpawnZone.Town) with bright daylight & high traffic density
            game.StartMode(AuroraPlayMode.FreeRoam);
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            if (settings != null)
            {
                settings.ShowSideMirrors = false;
                settings.TrafficDensity = 2;
                settings.ApplyAll();
            }

            // Let AuroraStreetTraffic simulate ~2.5 seconds of real live frames at Phố ven vịnh
            float simStart = Time.time;
            int liveFrames = 0;
            while (Time.time - simStart < 2.5f && liveFrames < 220)
            {
                liveFrames++;
                yield return null;
            }

            // Inspect live spawned road actors near Phố ven vịnh / player
            Vector3 playerPos = playerDrive.transform.position;
            Vector3 playerFwd = playerDrive.transform.forward;
            Report.AppendLine($"Live AuroraIsland ready after {liveFrames} frames ({(Time.time - simStart):F2}s); playerPos={playerPos:F2}");

            List<object> roadActors = GetLiveRoadActors(traffic);
            Report.AppendLine("Live road vehicle actor count=" + roadActors.Count);
            Require(roadActors.Count >= 100, "Expected >=100 live road vehicles in AuroraIsland, got " + roadActors.Count);

            // Pick a vantage point right at Phố ven vịnh intersection showing the player car + live traffic vehicles!
            // Find the densest live traffic cluster near the Phố ven vịnh intersection (around playerPos or (2620, y, -210)).
            Vector3 townCenter = new Vector3(2620f, playerPos.y, -210f);
            List<(object actor, Transform root, string name, float distToPlayer, float distToTown)> candidates =
                new List<(object, Transform, string, float, float)>();

            foreach (object actor in roadActors)
            {
                Transform r = GetFieldValue(actor, "root") as Transform;
                if (r == null || !r.gameObject.activeInHierarchy) continue;
                float dp = Vector3.Distance(r.position, playerPos);
                float dt = Vector3.Distance(r.position, townCenter);
                candidates.Add((actor, r, r.name, dp, dt));
            }

            // Pick the anchor cluster with the most vehicles within 30m, preferring near Phố ven vịnh / player!
            Transform focusVehicle = playerDrive.transform;
            int bestScore = -1;
            foreach (var cand in candidates)
            {
                if (cand.distToPlayer > 180f && cand.distToTown > 180f) continue;
                int nearbyCount = 0;
                int twoWheelerBonus = 0;
                foreach (var other in candidates)
                {
                    float d = Vector3.Distance(cand.root.position, other.root.position);
                    if (d < 30f)
                    {
                        nearbyCount++;
                        if (other.name.StartsWith("Bicycle", StringComparison.Ordinal) ||
                            other.name.StartsWith("Scooter", StringComparison.Ordinal) ||
                            other.name.StartsWith("Motorcycle", StringComparison.Ordinal))
                            twoWheelerBonus += 2;
                    }
                }
                int playerBonus = cand.distToPlayer < 28f ? 4 : 0;
                int score = nearbyCount * 2 + twoWheelerBonus + playerBonus;
                if (score > bestScore)
                {
                    bestScore = score;
                    focusVehicle = cand.root;
                }
            }

            Vector3 focusPoint = focusVehicle.position;
            Vector3 focusFwd = Vector3.ProjectOnPlane(focusVehicle.forward, Vector3.up);
            if (focusFwd.sqrMagnitude < 1e-4f) focusFwd = Vector3.forward;
            focusFwd.Normalize();
            Vector3 focusRight = Vector3.Cross(Vector3.up, focusFwd).normalized;

            // Sync Camera.main / AuroraStreetTraffic's viewCamera to an unobstructed street-corridor vantage!
            Camera mainCam = Camera.main;
            GameObject liveCamGo = new GameObject("LiveTrafficCaptureCamera");
            Camera liveCam = liveCamGo.AddComponent<Camera>();
            liveCam.enabled = false;
            liveCam.clearFlags = CameraClearFlags.Skybox;
            liveCam.nearClipPlane = 0.08f;
            liveCam.farClipPlane = 1800f;
            liveCam.fieldOfView = 46f;
            liveCam.renderingPath = RenderingPath.Forward;
            liveCam.allowHDR = false;
            liveCam.allowMSAA = false;
            liveCam.cullingMask = mainCam != null ? mainCam.cullingMask : ~0;

            Vector3 liveCamTarget = focusPoint + Vector3.up * 1.15f;
            Vector3 liveCamPos = PickClearStreetCameraPos(liveCam, focusVehicle, liveCamTarget, focusFwd, focusRight, candidates, playerDrive.transform);
            liveCam.transform.SetPositionAndRotation(liveCamPos, Quaternion.LookRotation(liveCamTarget - liveCamPos));

            // Temporarily point AuroraStreetTraffic's viewCamera at liveCam so LOD distance is measured from liveCam!
            SetFieldValue(traffic, "viewCamera", liveCam.transform);
            for (int f = 0; f < 10; f++) yield return null;

            // Verify EVERY active live road vehicle within 65m of liveCam has an active spawned TrafficDriver!
            int checkedNearby = 0;
            int missingDrivers = 0;
            var nearbyList = new List<string>();
            Transform bestCloseupVehicle = null;
            float bestCloseupScore = float.MaxValue;

            foreach (object actor in roadActors)
            {
                Transform r = GetFieldValue(actor, "root") as Transform;
                if (r == null || !r.gameObject.activeInHierarchy) continue;
                float dist = Vector3.Distance(liveCamPos, r.position);
                if (dist > 65f) continue;

                checkedNearby++;
                Transform drv = FindChildNamed(r, "TrafficDriver");
                bool active = drv != null && drv.gameObject.activeInHierarchy;
                nearbyList.Add($"{r.name}@{dist:F1}m[driver={(active ? "OK" : "MISSING")}]");
                if (!active)
                {
                    missingDrivers++;
                    Failures.Add($"Live scene vehicle missing active TrafficDriver at {dist:F1}m: {r.name}");
                }

                // Prefer a nearby two-wheeler or car for the bonus live closeup
                float prio = dist - ((r.name.StartsWith("Bicycle", StringComparison.Ordinal) ||
                    r.name.StartsWith("Scooter", StringComparison.Ordinal) ||
                    r.name.StartsWith("Motorcycle", StringComparison.Ordinal)) ? 18f : 0f);
                if (prio < bestCloseupScore && dist > 2.5f && dist < 45f)
                {
                    bestCloseupScore = prio;
                    bestCloseupVehicle = r;
                }
            }

            Report.AppendLine($"Live scene check within 65m of Phố ven vịnh camera: checked={checkedNearby}, missingDrivers={missingDrivers}");
            foreach (string line in nearbyList.Take(20)) Report.AppendLine("  Live: " + line);
            Require(checkedNearby >= 2, "Expected >=2 live road vehicles within 65m of live camera, found " + checkedNearby);
            Require(missingDrivers == 0, $"Found {missingDrivers} driverless live road vehicles within 65m!");

            // Capture main live intersection shot
            CaptureSingle(liveCam, liveCamPos, liveCamTarget, 46f,
                Path.Combine(outputDirectory, "unity_04_live_scene_traffic.png"), 1920, 1080);

            // Capture bonus live closeup right next to a live moving vehicle in AuroraIsland (with LOS check)
            if (bestCloseupVehicle != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(bestCloseupVehicle.forward, Vector3.up).normalized;
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
                Vector3 closeTarget = bestCloseupVehicle.position + Vector3.up * 1.05f;
                Vector3[] offsets =
                {
                    fwd * 3.8f - right * 2.4f + Vector3.up * 1.65f,
                    fwd * 3.8f + right * 2.4f + Vector3.up * 1.65f,
                    fwd * 4.5f - right * 1.2f + Vector3.up * 1.85f,
                    -fwd * 3.8f - right * 2.4f + Vector3.up * 1.75f
                };
                Vector3 closePos = bestCloseupVehicle.position + offsets[0];
                foreach (Vector3 off in offsets)
                {
                    Vector3 p = bestCloseupVehicle.position + off;
                    if (IsCameraLineClear(closeTarget, p, bestCloseupVehicle))
                    {
                        closePos = p;
                        break;
                    }
                }
                CaptureSingle(liveCam, closePos, closeTarget, 38f,
                    Path.Combine(outputDirectory, "unity_04b_live_scene_closeup.png"), 1920, 1080);
            }

            Object.DestroyImmediate(liveCamGo);
        }

        private static bool IsCameraLineClear(Vector3 target, Vector3 camPos, Transform ignoreRoot)
        {
            Vector3 delta = camPos - target;
            float dist = delta.magnitude;
            if (dist < 0.5f) return false;
            RaycastHit[] hits = Physics.SphereCastAll(target, 0.35f, delta / dist, dist, ~0, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null) continue;
                if (ignoreRoot != null && hit.collider.transform.IsChildOf(ignoreRoot)) continue;
                if (hit.collider is TerrainCollider) continue;
                // Ignore other traffic box colliders on the street; reject buildings/walls/props!
                if (hit.collider.GetComponentInParent<AuroraStreetTraffic>() != null) continue;
                if (hit.collider.GetComponentInParent<RoadsterIslandDrive>() != null) continue;
                return false;
            }
            return true;
        }

        private static Vector3 PickClearStreetCameraPos(Camera cam, Transform focusVehicle, Vector3 target,
            Vector3 fwd, Vector3 right, List<(object actor, Transform root, string name, float distToPlayer, float distToTown)> candidates,
            Transform playerTransform)
        {
            // Try street-corridor positions along the road first (so we stay over open asphalt/intersection!)
            Vector3[] offsets =
            {
                fwd * 12.5f - right * 3.6f + Vector3.up * 3.8f,
                fwd * 12.5f + right * 3.6f + Vector3.up * 3.8f,
                fwd * 15.0f - right * 2.2f + Vector3.up * 4.5f,
                fwd * 15.0f + right * 2.2f + Vector3.up * 4.5f,
                -fwd * 12.5f - right * 3.6f + Vector3.up * 4.0f,
                -fwd * 12.5f + right * 3.6f + Vector3.up * 4.0f,
                fwd * 9.5f - right * 5.2f + Vector3.up * 3.4f,
                fwd * 9.5f + right * 5.2f + Vector3.up * 3.4f,
                fwd * 11.0f + Vector3.up * 4.8f,
                -fwd * 11.0f + Vector3.up * 4.8f
            };

            Vector3 bestPos = focusVehicle.position + offsets[0];
            int bestVisible = -1;
            cam.aspect = 16f / 9f;

            foreach (Vector3 off in offsets)
            {
                Vector3 pos = focusVehicle.position + off;
                if (!IsCameraLineClear(target, pos, focusVehicle)) continue;

                cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(target - pos));
                int visScore = 0;
                foreach (var c in candidates)
                {
                    if (c.root == null) continue;
                    Vector3 vp = cam.WorldToViewportPoint(c.root.position + Vector3.up * 1.0f);
                    if (vp.z > 2.5f && vp.z < 55f && vp.x > 0.06f && vp.x < 0.94f && vp.y > 0.06f && vp.y < 0.94f)
                    {
                        visScore += 2;
                        if (vp.z < 22f) visScore += 2;
                    }
                }
                if (playerTransform != null)
                {
                    Vector3 pvp = cam.WorldToViewportPoint(playerTransform.position + Vector3.up * 0.8f);
                    if (pvp.z > 2.5f && pvp.z < 45f && pvp.x > 0.06f && pvp.x < 0.94f && pvp.y > 0.06f && pvp.y < 0.94f)
                        visScore += 3;
                }
                if (visScore > bestVisible)
                {
                    bestVisible = visScore;
                    bestPos = pos;
                }
            }
            return bestPos;
        }

        private static Camera SetupDaylightStreetStudio(Transform parent)
        {
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.72f, 0.86f);
            RenderSettings.ambientEquatorColor = new Color(0.42f, 0.45f, 0.50f);
            RenderSettings.ambientGroundColor = new Color(0.22f, 0.23f, 0.26f);
            RenderSettings.ambientIntensity = 1.05f;
            RenderSettings.reflectionIntensity = 0.95f;

            Cubemap reflection = AuroraGarageStage.CreateStudioReflection();
            if (reflection != null)
            {
                OwnedAssets.Add(reflection);
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = reflection;

                var probeGo = new GameObject("StudioReflectionProbe");
                probeGo.transform.SetParent(parent, false);
                var probe = probeGo.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Custom;
                probe.customBakedTexture = reflection;
                probe.size = new Vector3(60f, 30f, 60f);
                probe.importance = 100;
            }

            Shader.SetGlobalFloat("_RoadsterCockpitView", 0f);
            Shader.SetGlobalVector("_MetropolisAerialParams", Vector4.zero);
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowDistance = 55f;
            QualitySettings.antiAliasing = 0;

            // Daylight asphalt street surface + crisp lane stripes + sidewalk edge
            GameObject asphalt = GameObject.CreatePrimitive(PrimitiveType.Cube);
            asphalt.name = "DaylightAsphaltRoad";
            asphalt.transform.SetParent(parent, false);
            asphalt.transform.position = new Vector3(0f, -0.05f, 0f);
            asphalt.transform.localScale = new Vector3(60f, 0.10f, 60f);
            var asphaltMat = new Material(Shader.Find("Standard")) { color = new Color(0.23f, 0.245f, 0.265f) };
            asphaltMat.SetFloat("_Glossiness", 0.20f);
            OwnedAssets.Add(asphaltMat);
            asphalt.GetComponent<Renderer>().sharedMaterial = asphaltMat;

            var paintMat = new Material(Shader.Find("Standard")) { color = new Color(0.92f, 0.93f, 0.94f) };
            paintMat.SetFloat("_Glossiness", 0.12f);
            OwnedAssets.Add(paintMat);
            for (int d = -3; d <= 3; d++)
            {
                GameObject dash = GameObject.CreatePrimitive(PrimitiveType.Cube);
                dash.name = "LaneDash_" + d;
                dash.transform.SetParent(parent, false);
                dash.transform.position = new Vector3(d * 3.8f, 0.004f, 0.75f);
                dash.transform.localScale = new Vector3(2.0f, 0.008f, 0.16f);
                dash.GetComponent<Renderer>().sharedMaterial = paintMat;
                Object.DestroyImmediate(dash.GetComponent<Collider>());
            }

            // Bright coastal midday sun angled from front-left 3/4 so cabins & riders are brightly lit!
            AddDirectionalLight(parent, "DaylightSunKey", new Vector3(40f, -150f, 0f), 1.45f, new Color(1.0f, 0.97f, 0.91f), true);
            AddDirectionalLight(parent, "SkyFrontalFill", new Vector3(24f, 140f, 0f), 0.58f, new Color(0.80f, 0.90f, 1.0f), false);
            AddDirectionalLight(parent, "WarmRimBounce", new Vector3(18f, 25f, 0f), 0.35f, new Color(1.0f, 0.94f, 0.85f), false);

            var camGo = new GameObject("TrafficVisualReviewCamera");
            camGo.transform.SetParent(parent, false);
            Camera cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.58f, 0.76f, 0.94f); // Bright coastal daylight sky
            cam.nearClipPlane = 0.04f;
            cam.farClipPlane = 160f;
            cam.renderingPath = RenderingPath.Forward;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.useOcclusionCulling = false;
            cam.cullingMask = ~0;
            return cam;
        }

        private static void AddDirectionalLight(Transform parent, string name, Vector3 euler, float intensity, Color color, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.rotation = Quaternion.Euler(euler);
            Light l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = intensity;
            l.color = color;
            l.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            l.shadowStrength = 0.72f;
            l.shadowBias = 0.02f;
            l.shadowNormalBias = 0.12f;
        }

        private static List<GameObject> LoadRuntimePeoplePool()
        {
            var pool = new List<GameObject>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string baseNpc in new[] { "NPC_Duy", "NPC_Lan", "NPC_Khoa" })
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/04_NhanVat/" + baseNpc + ".fbx");
                if (prefab != null && seen.Add(prefab.name)) pool.Add(prefab);
            }
            GameObject[] street = Resources.LoadAll<GameObject>("AuroraStreetNPCs");
            Array.Sort(street, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
            foreach (GameObject p in street)
                if (p != null && seen.Add(p.name)) pool.Add(p);
            return pool;
        }

        private static int PickVividColorSeed(string modelName, int index)
        {
            switch (modelName)
            {
                case "Sedan": return 4;       // Sport Red
                case "Hatchback": return 5;   // Aurora Teal
                case "Coupe": return 8;       // Racing Yellow
                case "Convertible": return 6; // Burnt Copper
                case "Supercar": return 4;    // Sport Red
                case "Suv": return 3;         // Deep Ocean Blue
                case "Scooter": return 4;     // Sport Red
                case "Motorcycle": return 11; // Coastal Sky Blue
                case "Bicycle": return 5;     // Aurora Teal
                default: return index;
            }
        }

        private static SpawnedTrafficVehicle SpawnTrafficVehicle(Transform parent, string modelName,
            List<GameObject> peoplePool, int colorSeed, int driverSeed)
        {
            GameObject prefab = Resources.Load<GameObject>("AuroraTraffic/" + modelName);
            if (prefab == null)
            {
                Failures.Add(modelName + ": Resources.Load(\"AuroraTraffic/" + modelName + "\") returned null.");
                return null;
            }

            var root = new GameObject("Traffic_" + modelName);
            root.transform.SetParent(parent, false);
            GameObject visual = Object.Instantiate(prefab, root.transform, false);
            visual.name = modelName;

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                Failures.Add(modelName + ": vehicle FBX has zero renderers.");
                return null;
            }

            Bounds bounds = renderers[0].bounds;
            for (int r = 1; r < renderers.Length; r++) bounds.Encapsulate(renderers[r].bounds);
            float halfWidth = Mathf.Clamp(bounds.extents.x, 0.22f, 1.35f);
            float halfLength = Mathf.Max(0.65f, bounds.extents.z);
            Vector3 boxCenter = bounds.center - root.transform.position;

            // Construct exact runtime AuroraTravellerVisuals + ApplyTrafficMaterialsAndPaint + indicators
            Type visualsType = typeof(AuroraStreetTraffic).Assembly.GetType("TeslaRoadster.UI.AuroraTravellerVisuals", true);
            object visuals = visualsType.GetConstructor(AnyInstance, null,
                new[] { typeof(Transform), typeof(Transform), typeof(bool) }, null)
                .Invoke(new object[] { root.transform, visual.transform, false });

            visualsType.GetMethod("ApplyTrafficMaterialsAndPaint", AnyInstance)
                .Invoke(visuals, new object[] { modelName, colorSeed });

            if (modelName != "Bicycle")
            {
                var initInd = visualsType.GetMethod("InitVehicleIndicatorsForModel", AnyInstance);
                if (initInd != null)
                    initInd.Invoke(visuals, new object[] { root.transform, modelName, boxCenter, halfWidth, halfLength, bounds.size.y });
            }

            // Construct exact runtime AuroraTrafficDriver
            Type driverType = typeof(AuroraStreetTraffic).Assembly.GetType("TeslaRoadster.UI.AuroraTrafficDriver", true);
            object driver = driverType.GetConstructor(AnyInstance, null,
                new[] { typeof(Transform), typeof(string), typeof(IReadOnlyList<GameObject>), typeof(int) }, null)
                .Invoke(new object[] { visual.transform, modelName, peoplePool, driverSeed });

            return new SpawnedTrafficVehicle
            {
                modelName = modelName,
                root = root,
                visual = visual,
                visuals = visuals,
                trafficDriver = driver,
                localBounds = new Bounds(boxCenter, bounds.size),
                isTwoWheeler = modelName == "Bicycle" || modelName == "Scooter" || modelName == "Motorcycle",
                isBicycle = modelName == "Bicycle",
                isConvertible = modelName == "Convertible"
            };
        }

        private static void StepTrafficVehicle(SpawnedTrafficVehicle v, float steerDeg, float metresPerStep, float speed, float dt, int steps)
        {
            MethodInfo visStep = v.visuals.GetType().GetMethod("Step", AnyInstance, null,
                new[] { typeof(float), typeof(float), typeof(float), typeof(float) }, null);
            MethodInfo drvStep = v.trafficDriver.GetType().GetMethod("Step", AnyInstance);
            ParameterInfo[] drvParams = drvStep != null ? drvStep.GetParameters() : Array.Empty<ParameterInfo>();

            for (int s = 0; s < steps; s++)
            {
                visStep?.Invoke(v.visuals, new object[] { metresPerStep, speed, dt, steerDeg });
                if (drvStep != null)
                {
                    if (drvParams.Length == 8)
                    {
                        drvStep.Invoke(v.trafficDriver, new object[]
                        {
                            9.0f, // distSq = 3m away
                            metresPerStep,
                            speed,
                            steerDeg,
                            0f,
                            dt,
                            Vector3.zero,
                            false
                        });
                    }
                    else
                    {
                        // Defensive fallback if signature grew optional args
                        object[] args = new object[drvParams.Length];
                        if (args.Length > 0) args[0] = 9.0f;
                        if (args.Length > 1) args[1] = metresPerStep;
                        if (args.Length > 2) args[2] = speed;
                        if (args.Length > 3) args[3] = steerDeg;
                        if (args.Length > 4) args[4] = 0f;
                        if (args.Length > 5) args[5] = dt;
                        if (args.Length > 6) args[6] = Vector3.zero;
                        if (args.Length > 7) args[7] = false;
                        for (int k = 8; k < args.Length; k++)
                            args[k] = drvParams[k].HasDefaultValue ? drvParams[k].DefaultValue : null;
                        drvStep.Invoke(v.trafficDriver, args);
                    }
                }
            }
        }

        private static void AuditVehicleAndDriver(SpawnedTrafficVehicle v, string phaseLabel)
        {
            string tag = $"{v.modelName}[{phaseLabel}]";
            Transform root = v.root.transform;
            Transform visual = v.visual.transform;

            // 1. Validate vehicle shaders, outward body normals, & glass transparency (once on straight pass)
            if (phaseLabel == "straight")
            {
                int triCount = 0;
                int glassMatCount = 0;
                int bodyOuterSamples = 0;
                int bodyInvertedSamples = 0;
                Vector3 centerLocal = v.localBounds.center;

                foreach (MeshFilter mf in visual.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (IsInsideDriverHierarchy(mf.transform)) continue;
                    Mesh mesh = mf.sharedMesh;
                    if (mesh == null) continue;
                    triCount += mesh.triangles.Length / 3;

                    // Verify exterior body paint triangles do not have inverted (inward) normals!
                    // Metropolis/CarBodyPBR shades backfaces (VFACE < 0) as flat dark Alcantara charcoal.
                    MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null) continue;
                    Material[] mats = mr.sharedMaterials;
                    Vector3[] verts = mesh.vertices;
                    for (int sm = 0; sm < mesh.subMeshCount && sm < mats.Length; sm++)
                    {
                        Material mat = mats[sm];
                        if (mat == null || mat.shader == null) continue;
                        if (mat.shader.name != "Metropolis/CarBodyPBR") continue;
                        int[] tris = mesh.GetTriangles(sm);
                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            Vector3 p0 = root.InverseTransformPoint(mf.transform.TransformPoint(verts[tris[t]]));
                            Vector3 p1 = root.InverseTransformPoint(mf.transform.TransformPoint(verts[tris[t + 1]]));
                            Vector3 p2 = root.InverseTransformPoint(mf.transform.TransformPoint(verts[tris[t + 2]]));
                            Vector3 c = (p0 + p1 + p2) * (1f / 3f);
                            // Check exterior hull faces (away from cabin center / upper hood / sides / fenders)
                            Vector3 outward = c - centerLocal;
                            if (outward.sqrMagnitude < 0.16f) continue;
                            Vector3 faceNormal = Vector3.Cross(p1 - p0, p2 - p0);
                            if (faceNormal.sqrMagnitude < 1e-8f) continue;
                            bodyOuterSamples++;
                            if (Vector3.Dot(faceNormal.normalized, outward.normalized) < -0.15f)
                                bodyInvertedSamples++;
                        }
                    }
                }
                if (bodyOuterSamples >= 20)
                {
                    float invRatio = (float)bodyInvertedSamples / bodyOuterSamples;
                    Report.AppendLine($"    {v.modelName}: CarBodyPBR exterior tris={bodyOuterSamples}, inwardFacing={bodyInvertedSamples} ({invRatio * 100f:F1}%)");
                    if (invRatio > 0.30f)
                        Failures.Add($"{tag}: CarBodyPBR body shell has INVERTED face winding ({invRatio * 100f:F1}% inward-facing -> renders pitch-black Alcantara in Unity)!");
                }
                foreach (Renderer r in visual.GetComponentsInChildren<Renderer>(true))
                {
                    if (IsInsideDriverHierarchy(r.transform)) continue;
                    foreach (Material mat in r.sharedMaterials)
                    {
                        if (mat == null) { Failures.Add($"{tag}: null material on {r.name}"); continue; }
                        if (mat.shader == null || !mat.shader.isSupported || ShaderUtil.ShaderHasError(mat.shader))
                            Failures.Add($"{tag}: unsupported/broken shader '{mat.shader?.name}' on {mat.name}");

                        if (!v.isTwoWheeler && mat.name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            glassMatCount++;
                            float alpha = mat.HasProperty("_Color") ? mat.GetColor("_Color").a : 1f;
                            float extOp = mat.HasProperty("_ExteriorOpacity") ? mat.GetFloat("_ExteriorOpacity") : alpha;
                            bool isTransparent = mat.renderQueue >= 2900 || alpha < 0.78f || extOp < 0.78f;
                            if (!isTransparent)
                                Failures.Add($"{tag}: glass material '{mat.name}' appears opaque (queue={mat.renderQueue}, alpha={alpha:F2}, extOp={extOp:F2}) — driver would be hidden!");
                        }
                    }
                }
                Report.AppendLine($"  {v.modelName}: tris={triCount}, bounds={v.localBounds.size:F2}, glassMats={glassMatCount}");
            }

            // 2. Verify TrafficDriver spawned, active, skinned, valid bounds
            Transform driverRoot = FindChildNamed(root, "TrafficDriver");
            if (driverRoot == null || !driverRoot.gameObject.activeInHierarchy)
            {
                Failures.Add($"{tag}: TrafficDriver was NOT spawned or is inactive!");
                return;
            }

            SkinnedMeshRenderer[] skins = driverRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (skins.Length == 0)
            {
                Failures.Add($"{tag}: TrafficDriver has zero SkinnedMeshRenderers!");
                return;
            }

            Bounds bakedDriverWorld = default;
            bool hasBaked = false;
            foreach (SkinnedMeshRenderer smr in skins)
            {
                if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null || smr.sharedMesh.vertexCount == 0)
                {
                    Failures.Add($"{tag}: driver SkinnedMeshRenderer '{smr.name}' disabled or empty.");
                    continue;
                }
                Bounds b = BakeWorldBounds(smr);
                if (!IsFinite(b.center) || !IsFinite(b.size) || b.size.sqrMagnitude < 0.001f || b.size.magnitude > 3.5f)
                    Failures.Add($"{tag}: exploded/collapsed driver mesh bounds {b}");

                if (!smr.updateWhenOffscreen)
                {
                    // Check whether tight culling bounds missed the moved skeleton!
                    Bounds cull = smr.bounds;
                    if (!cull.Intersects(b) || Vector3.Distance(cull.center, b.center) > 0.45f)
                        Failures.Add($"{tag}: SkinnedMeshRenderer '{smr.name}' has updateWhenOffscreen=false with mismatched bounds (cull={cull.center:F2}, baked={b.center:F2}) — risk of driver vanishing close-up!");
                }

                if (!hasBaked) { bakedDriverWorld = b; hasBaked = true; }
                else bakedDriverWorld.Encapsulate(b);
            }

            // 3. Find skeleton bones
            Transform[] bones = driverRoot.GetComponentsInChildren<Transform>(true);
            Transform FindBone(string n) => Array.Find(bones, t => t.name == n);
            Transform hips = FindBone("Hips");
            Transform head = FindBone("Head");
            Transform lHand = FindBone("LeftHand");
            Transform rHand = FindBone("RightHand");
            Transform lKnee = FindBone("LeftLowerLeg");
            Transform rKnee = FindBone("RightLowerLeg");
            Transform lFoot = FindBone("LeftFoot");
            Transform rFoot = FindBone("RightFoot");

            if (hips == null || head == null || lHand == null || rHand == null ||
                lKnee == null || rKnee == null || lFoot == null || rFoot == null)
            {
                Failures.Add($"{tag}: TrafficDriver is missing essential human bones!");
                return;
            }

            Vector3 hipsLocal = root.InverseTransformPoint(hips.position);
            Vector3 headLocal = root.InverseTransformPoint(head.position);
            Vector3 lHandLocal = root.InverseTransformPoint(lHand.position);
            Vector3 rHandLocal = root.InverseTransformPoint(rHand.position);

            // Check arms are NEVER crossed across the chest, and maintain real grip separation
            float handSeparation3D = Vector3.Distance(lHand.position, rHand.position);
            if (lHandLocal.x >= rHandLocal.x - 0.04f || handSeparation3D < 0.20f)
            {
                Failures.Add($"{tag}: hands are CROSSED or collapsed! LeftHand.x={lHandLocal.x:F3}, RightHand.x={rHandLocal.x:F3}, dist3D={handSeparation3D:F3}m");
            }

            // 4. Hand grip checks (<= 0.08m) + Leg & Helmet checks
            if (v.isTwoWheeler)
            {
                Transform lGrip = FindVehicleAnchor(visual, v.trafficDriver, "LeftGrip", "leftGrip");
                Transform rGrip = FindVehicleAnchor(visual, v.trafficDriver, "RightGrip", "rightGrip");
                if (lGrip == null || rGrip == null)
                {
                    Failures.Add($"{tag}: missing LeftGrip/RightGrip anchor on two-wheeler!");
                }
                else
                {
                    float lGripX = root.InverseTransformPoint(lGrip.position).x;
                    float rGripX = root.InverseTransformPoint(rGrip.position).x;
                    if (lGripX >= rGripX - 0.15f)
                        Failures.Add($"{tag}: handlebar grip anchors inverted! LeftGrip.x={lGripX:F3}, RightGrip.x={rGripX:F3}");

                    float distL = Vector3.Distance(lHand.position, lGrip.position);
                    float distR = Vector3.Distance(rHand.position, rGrip.position);
                    Report.AppendLine($"    {tag}: gripDist L={distL:F3}m R={distR:F3}m (max {MaxHandDistanceMeters:F2}m); handsX=({lHandLocal.x:F2},{rHandLocal.x:F2})");
                    if (distL > MaxHandDistanceMeters || distR > MaxHandDistanceMeters)
                        Failures.Add($"{tag}: hands missed handlebar grips! L={distL:F3}m, R={distR:F3}m (limit {MaxHandDistanceMeters:F2}m)");
                }

                Transform lFootAnchor = FindVehicleAnchor(visual, v.trafficDriver, "LeftFoot", "leftFootTarget");
                Transform rFootAnchor = FindVehicleAnchor(visual, v.trafficDriver, "RightFoot", "rightFootTarget");
                if (lFootAnchor != null && rFootAnchor != null)
                {
                    float fDistL = Vector3.Distance(lFoot.position, lFootAnchor.position);
                    float fDistR = Vector3.Distance(rFoot.position, rFootAnchor.position);
                    Report.AppendLine($"    {tag}: footDist L={fDistL:F3}m R={fDistR:F3}m");
                    if (fDistL > MaxFootDistanceMeters || fDistR > MaxFootDistanceMeters)
                        Failures.Add($"{tag}: feet missed pedal/footboard anchors! L={fDistL:F3}m, R={fDistR:F3}m (limit {MaxFootDistanceMeters:F2}m)");
                }

                // Natural forward knee bend check (NO reversed knees / twisted hips!)
                Vector3 lKneeLocal = root.InverseTransformPoint(lKnee.position);
                Vector3 rKneeLocal = root.InverseTransformPoint(rKnee.position);
                Vector3 lFootLocal = root.InverseTransformPoint(lFoot.position);
                Vector3 rFootLocal = root.InverseTransformPoint(rFoot.position);
                float midLZ = (hipsLocal.z + lFootLocal.z) * 0.5f;
                float midRZ = (hipsLocal.z + rFootLocal.z) * 0.5f;
                if (lKneeLocal.z < hipsLocal.z + 0.04f || rKneeLocal.z < hipsLocal.z + 0.04f ||
                    lKneeLocal.z < midLZ - 0.02f || rKneeLocal.z < midRZ - 0.02f)
                {
                    Failures.Add($"{tag}: unnatural/reversed knee bend! hipsZ={hipsLocal.z:F2}, lKneeZ={lKneeLocal.z:F2}, rKneeZ={rKneeLocal.z:F2}, lFootZ={lFootLocal.z:F2}, rFootZ={rFootLocal.z:F2}");
                }
                if (lKneeLocal.x >= rKneeLocal.x - 0.04f)
                {
                    Failures.Add($"{tag}: crossed/collapsed knees! lKneeX={lKneeLocal.x:F2}, rKneeX={rKneeLocal.x:F2}");
                }

                // Helmet check (if attached under head)
                MeshRenderer[] headMeshes = head.GetComponentsInChildren<MeshRenderer>(true);
                if (headMeshes.Length > 0)
                {
                    Bounds hb = headMeshes[0].bounds;
                    for (int h = 1; h < headMeshes.Length; h++) hb.Encapsulate(headMeshes[h].bounds);
                    float helmetOffset = Vector3.Distance(hb.center, head.position);
                    float helmetMaxDim = Mathf.Max(hb.size.x, Mathf.Max(hb.size.y, hb.size.z));
                    Report.AppendLine($"    {tag}: helmet meshes={headMeshes.Length}, offset={helmetOffset:F3}m, size={hb.size:F3}");
                    if (helmetOffset > 0.19f || helmetMaxDim > 0.38f)
                        Failures.Add($"{tag}: helmet detached/oversized! offset={helmetOffset:F3}m, size={hb.size:F3}");
                }
            }
            else
            {
                // 4+ wheel vehicle: verify SteeringWheel exists and BOTH hands grip the steering wheel rim within 0.08m!
                Transform wheel = FindSteeringWheel(visual, v.trafficDriver);
                if (wheel == null)
                {
                    Failures.Add($"{tag}: missing SteeringWheel transform!");
                }
                else
                {
                    float distL = DistanceToSteeringWheelRim(wheel, lHand.position);
                    float distR = DistanceToSteeringWheelRim(wheel, rHand.position);
                    Report.AppendLine($"    {tag}: steeringRimDist L={distL:F3}m R={distR:F3}m (max {MaxHandDistanceMeters:F2}m); headY={headLocal.y:F2}");
                    if (distL > MaxHandDistanceMeters || distR > MaxHandDistanceMeters)
                        Failures.Add($"{tag}: hands missed steering wheel rim! L={distL:F3}m, R={distR:F3}m (limit {MaxHandDistanceMeters:F2}m)");

                    Vector3 wheelLocal = root.InverseTransformPoint(wheel.position);
                    if (wheelLocal.x > -0.10f)
                        Failures.Add($"{tag}: SteeringWheel is not LHD (-X)! wheelLocal.x={wheelLocal.x:F3}");
                    if (headLocal.y < wheelLocal.y + 0.05f)
                        Failures.Add($"{tag}: driver head sunk too low below steering wheel! headY={headLocal.y:F2}, wheelY={wheelLocal.y:F2}");
                }

                // Roof clearance check for enclosed vehicles (exclude Convertible)
                if (!v.isConvertible && hasBaked)
                {
                    float driverTopY = root.InverseTransformPoint(new Vector3(head.position.x, bakedDriverWorld.max.y, head.position.z)).y;
                    if (TryMeasureRoofOuterY(root, visual, headLocal, out float roofOuterY))
                    {
                        float clearance = roofOuterY - driverTopY;
                        Report.AppendLine($"    {tag}: roofOuterY={roofOuterY:F3}m, driverTopY={driverTopY:F3}m, clearance={clearance:F3}m");
                        if (clearance < 0.005f)
                            Failures.Add($"{tag}: driver head POKES THROUGH ROOF! driverTopY={driverTopY:F3}m > roofOuterY={roofOuterY:F3}m");
                    }
                }
            }
        }

        private static bool TryMeasureRoofOuterY(Transform root, Transform visual, Vector3 headLocal, out float roofOuterY)
        {
            roofOuterY = float.NegativeInfinity;
            foreach (MeshFilter mf in visual.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || IsInsideDriverHierarchy(mf.transform)) continue;
                string n = mf.name;
                if (n.IndexOf("Lightbar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Beacon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Siren", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("TaxiSign", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("RoofSign", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Antenna", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Ladder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Wing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Spoiler", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                Vector3[] verts = mf.sharedMesh.vertices;
                Transform mt = mf.transform;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 lp = root.InverseTransformPoint(mt.TransformPoint(verts[i]));
                    float dx = lp.x - headLocal.x;
                    float dz = lp.z - headLocal.z;
                    if (dx * dx + dz * dz <= 0.48f * 0.48f && lp.y > headLocal.y - 0.15f)
                    {
                        if (lp.y > roofOuterY) roofOuterY = lp.y;
                    }
                }
            }
            return !float.IsNegativeInfinity(roofOuterY);
        }

        private static float DistanceToSteeringWheelRim(Transform wheel, Vector3 handWorld)
        {
            // Sample actual SteeringWheel mesh vertices on the outer rim (radius > 62% of max radius)
            var rimWorldPoints = new List<Vector3>();
            MeshFilter[] filters = wheel.GetComponentsInChildren<MeshFilter>(true);
            if (filters.Length > 0)
            {
                var localVerts = new List<Vector3>();
                Vector3 centroid = Vector3.zero;
                foreach (MeshFilter mf in filters)
                {
                    if (mf.sharedMesh == null) continue;
                    Vector3[] verts = mf.sharedMesh.vertices;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 wp = mf.transform.TransformPoint(verts[i]);
                        localVerts.Add(wp);
                        centroid += wp;
                    }
                }
                if (localVerts.Count > 0)
                {
                    centroid /= localVerts.Count;
                    float maxR = 0f;
                    for (int i = 0; i < localVerts.Count; i++)
                        maxR = Mathf.Max(maxR, Vector3.Distance(localVerts[i], centroid));

                    float rimThresh = maxR * 0.62f;
                    float best = float.PositiveInfinity;
                    for (int i = 0; i < localVerts.Count; i++)
                    {
                        if (Vector3.Distance(localVerts[i], centroid) >= rimThresh)
                        {
                            float d = Vector3.Distance(localVerts[i], handWorld);
                            if (d < best) best = d;
                        }
                    }
                    if (!float.IsPositiveInfinity(best)) return best;
                }
            }

            // Fallback if SteeringWheel is an Empty pivot without mesh children: ring of radius 0.175m around wheel pivot
            float fallback = float.PositiveInfinity;
            for (int a = 0; a < 36; a++)
            {
                float rad = a * 10f * Mathf.Deg2Rad;
                Vector3 pXY = wheel.TransformPoint(new Vector3(Mathf.Cos(rad) * 0.175f, Mathf.Sin(rad) * 0.175f, 0f));
                Vector3 pXZ = wheel.TransformPoint(new Vector3(Mathf.Cos(rad) * 0.175f, 0f, Mathf.Sin(rad) * 0.175f));
                fallback = Mathf.Min(fallback, Mathf.Min(Vector3.Distance(pXY, handWorld), Vector3.Distance(pXZ, handWorld)));
            }
            return fallback;
        }

        private static Transform FindSteeringWheel(Transform visual, object trafficDriver)
        {
            Transform fromField = GetFieldValue(trafficDriver, "steeringWheel") as Transform;
            if (fromField != null) return fromField;
            foreach (Transform t in visual.GetComponentsInChildren<Transform>(true))
                if (t.name == "SteeringWheel" || t.name.StartsWith("SteeringWheel_", StringComparison.Ordinal))
                    return t;
            return null;
        }

        private static Transform FindVehicleAnchor(Transform visual, object trafficDriver, string childName, string fieldName)
        {
            Transform fromField = GetFieldValue(trafficDriver, fieldName) as Transform;
            if (fromField != null) return fromField;
            foreach (Transform t in visual.GetComponentsInChildren<Transform>(true))
                if (!IsInsideDriverHierarchy(t) && t.name == childName)
                    return t;
            return null;
        }

        private static GameObject SpawnPlayerRoadsterApex(Transform parent)
        {
            GameObject carObject = new GameObject("Player_RoadsterApex_Reference");
            carObject.transform.SetParent(parent, false);
            carObject.SetActive(false);

            Rigidbody body = carObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            BoxCollider box = carObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.58f, 0f);
            box.size = new Vector3(1.95f, 1.05f, 4.5f);

            GameObject shell = new GameObject("TeslaRoadster_3D_Mesh");
            shell.transform.SetParent(carObject.transform, false);

            var appearance = carObject.AddComponent<RoadsterColorCustomizer>();
            appearance.enabled = false;
            SetFieldValue(appearance, "currentCarModelIndex", 0); // 0 = Roadster Apex
            SetFieldValue(appearance, "currentColorIndex", 4);    // 4 = Deep Blue
            SetFieldValue(appearance, "currentFinishIndex", 0);   // Gloss Metallic
            SetFieldValue(appearance, "currentWheelIndex", 1);    // Cyber Silver
            SetFieldValue(appearance, "currentTintIndex", 0);     // Sport Smoke
            SetFieldValue(appearance, "currentUnderglowIndex", 0);

            appearance.RestoreBodyShell();
            appearance.CollectRenderers();
            appearance.ApplyAllCustomizations();
            appearance.UpdateDynamicLightStates(false, false, false);
            carObject.SetActive(true);
            return carObject;
        }

        private static void CaptureCarDriverGrid(Camera cam, Dictionary<string, SpawnedTrafficVehicle> spawned,
            string[] modelList, string filePath, int width, int height)
        {
            foreach (var kv in spawned) kv.Value.root.SetActive(false);

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture prev = RenderTexture.active;
            Rect prevRect = cam.rect;
            try
            {
                rt.Create();
                RenderTexture.active = rt;
                GL.Clear(true, true, new Color(0.08f, 0.10f, 0.13f, 1f));

                float padX = 4f / width;
                float padY = 4f / height;
                float cellW = (1f - padX * 4f) / 3f;
                float cellH = (1f - padY * 3f) / 2f;

                for (int idx = 0; idx < Mathf.Min(6, modelList.Length); idx++)
                {
                    if (!spawned.TryGetValue(modelList[idx], out var v)) continue;
                    v.root.SetActive(true);
                    v.root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    StepTrafficVehicle(v, 22f, 0.25f, 8f, 0.05f, 6);

                    Transform drv = FindChildNamed(v.root.transform, "TrafficDriver");
                    Transform head = drv != null ? FindChildNamed(drv, "Head") : null;
                    Transform wheel = FindSteeringWheel(v.visual.transform, v.trafficDriver);

                    Vector3 target = v.localBounds.center + Vector3.up * (v.localBounds.extents.y * 0.25f);
                    if (head != null && wheel != null)
                        target = Vector3.Lerp(head.position, wheel.position, 0.38f) - Vector3.up * 0.04f;
                    else if (head != null)
                        target = head.position - Vector3.up * 0.12f;

                    bool largeCab = v.modelName == "Bus" || v.modelName == "Truck" || v.modelName == "FireEngine" || v.modelName == "Ambulance";
                    Vector3 offset = largeCab
                        ? new Vector3(-1.45f, 0.35f, 2.55f)
                        : (v.isConvertible ? new Vector3(-1.15f, 0.58f, 1.72f) : new Vector3(-1.12f, 0.30f, 1.85f));

                    int col = idx % 3;
                    int row = 1 - (idx / 3); // top row first
                    cam.rect = new Rect(padX + col * (cellW + padX), padY + row * (cellH + padY), cellW, cellH);
                    cam.aspect = (cellW * width) / (cellH * height);
                    cam.fieldOfView = 35f;
                    cam.transform.SetPositionAndRotation(target + offset, Quaternion.LookRotation(target - (target + offset)));
                    cam.targetTexture = rt;
                    cam.Render();

                    v.root.SetActive(false);
                }

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(filePath, tex.EncodeToPNG());
                Report.AppendLine("Capture: " + filePath + " [" + string.Join(", ", modelList) + "]");
            }
            finally
            {
                cam.targetTexture = null;
                cam.rect = prevRect;
                RenderTexture.active = prev;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
        }

        private static void CaptureTwoWheelerGrid(Camera cam, Dictionary<string, SpawnedTrafficVehicle> spawned,
            string filePath, int width, int height)
        {
            foreach (var kv in spawned) kv.Value.root.SetActive(false);

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture prev = RenderTexture.active;
            Rect prevRect = cam.rect;
            try
            {
                rt.Create();
                RenderTexture.active = rt;
                GL.Clear(true, true, new Color(0.08f, 0.10f, 0.13f, 1f));

                float padX = 4f / width;
                float padY = 4f / height;
                float cellW = (1f - padX * 4f) / 3f;
                float cellH = (1f - padY * 3f) / 2f;

                for (int col = 0; col < TwoWheelers.Length; col++)
                {
                    string name = TwoWheelers[col];
                    if (!spawned.TryGetValue(name, out var v)) continue;
                    v.root.SetActive(true);
                    v.root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    StepTrafficVehicle(v, 18f, v.isBicycle ? 0.15f : 0.20f, v.isBicycle ? 4.2f : 8f, 0.05f, 8);

                    Bounds combined = ComputeFullBounds(v.root.transform);
                    Vector3 center = combined.center;

                    // Top row (row = 1): Front-3/4 close-up
                    cam.rect = new Rect(padX + col * (cellW + padX), padY + 1 * (cellH + padY), cellW, cellH);
                    cam.aspect = (cellW * width) / (cellH * height);
                    cam.fieldOfView = 35f;
                    Vector3 frontPos = center + new Vector3(-1.55f, 0.42f, 2.25f);
                    cam.transform.SetPositionAndRotation(frontPos, Quaternion.LookRotation(center - frontPos));
                    cam.targetTexture = rt;
                    cam.Render();

                    // Bottom row (row = 0): Side profile close-up
                    cam.rect = new Rect(padX + col * (cellW + padX), padY + 0 * (cellH + padY), cellW, cellH);
                    cam.aspect = (cellW * width) / (cellH * height);
                    cam.fieldOfView = 34f;
                    Vector3 sidePos = center + new Vector3(-2.75f, 0.15f, 0.18f);
                    cam.transform.SetPositionAndRotation(sidePos, Quaternion.LookRotation(center - sidePos));
                    cam.targetTexture = rt;
                    cam.Render();

                    v.root.SetActive(false);
                }

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(filePath, tex.EncodeToPNG());
                Report.AppendLine("Capture: " + filePath + " [Top=Front3/4, Bottom=Side; Bicycle, Scooter, Motorcycle]");
            }
            finally
            {
                cam.targetTexture = null;
                cam.rect = prevRect;
                RenderTexture.active = prev;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
        }

        private static void CaptureSingle(Camera cam, Vector3 position, Vector3 target, float fov, string filePath, int width, int height)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture prev = RenderTexture.active;
            Rect prevRect = cam.rect;
            try
            {
                rt.Create();
                cam.rect = new Rect(0f, 0f, 1f, 1f);
                cam.fieldOfView = fov;
                cam.aspect = (float)width / height;
                cam.transform.SetPositionAndRotation(position, Quaternion.LookRotation(target - position));
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(filePath, tex.EncodeToPNG());
                Report.AppendLine($"Capture: {filePath} ({width}x{height})");
            }
            finally
            {
                cam.targetTexture = null;
                cam.rect = prevRect;
                RenderTexture.active = prev;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
        }

        private static List<object> GetLiveRoadActors(AuroraStreetTraffic traffic)
        {
            var list = new List<object>();
            if (GetFieldValue(traffic, "actors") is IEnumerable enumerable)
            {
                foreach (object actor in enumerable)
                {
                    if (actor == null) continue;
                    object lane = GetFieldValue(actor, "lane");
                    if (lane == null) continue;
                    object walkingObj = GetFieldValue(lane, "walking");
                    if (walkingObj is bool w && !w) list.Add(actor);
                }
            }
            return list;
        }

        private static Bounds ComputeFullBounds(Transform root)
        {
            bool first = true;
            Bounds total = default;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                Bounds b = r is SkinnedMeshRenderer smr ? BakeWorldBounds(smr) : r.bounds;
                if (!IsFinite(b.center) || !IsFinite(b.size)) continue;
                if (first) { total = b; first = false; }
                else total.Encapsulate(b);
            }
            return first ? new Bounds(root.position + Vector3.up * 0.9f, Vector3.one) : total;
        }

        private static Bounds BakeWorldBounds(SkinnedMeshRenderer smr)
        {
            var baked = new Mesh();
            try
            {
                smr.BakeMesh(baked);
                Vector3[] verts = baked.vertices;
                if (verts.Length == 0) return smr.bounds;
                Bounds b = new Bounds(smr.transform.TransformPoint(verts[0]), Vector3.zero);
                for (int i = 1; i < verts.Length; i++)
                    b.Encapsulate(smr.transform.TransformPoint(verts[i]));
                return b;
            }
            finally { Object.DestroyImmediate(baked); }
        }

        private static bool IsInsideDriverHierarchy(Transform t)
        {
            while (t != null)
            {
                if (t.name == "TrafficDriver" || t.name == "TrafficPassenger") return true;
                t = t.parent;
            }
            return false;
        }

        private static Transform FindChildNamed(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static object GetFieldValue(object target, string name)
        {
            if (target == null) return null;
            FieldInfo f = target.GetType().GetField(name, AnyInstance);
            return f != null ? f.GetValue(target) : null;
        }

        private static void SetFieldValue(object target, string name, object value)
        {
            if (target == null) return;
            FieldInfo f = target.GetType().GetField(name, AnyInstance);
            if (f != null) f.SetValue(target, value);
        }

        private static void CallMethod(object target, string name)
        {
            if (target == null) return;
            MethodInfo m = target.GetType().GetMethod(name, AnyInstance, null, Type.EmptyTypes, null);
            m?.Invoke(target, null);
        }

        private static void Require(bool cond, string message)
        {
            if (!cond) Failures.Add(message);
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        private static string Argument(string key)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == key) return args[i + 1];
            return null;
        }
    }
}
#endif
