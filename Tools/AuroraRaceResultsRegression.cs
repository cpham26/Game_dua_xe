// Copied into an isolated Unity fixture by Run-AuroraRaceResultsRegression.ps1.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.EditorTools
{
    [InitializeOnLoad]
    public static class AuroraRaceResultsRegression
    {
        private static readonly Stack<IEnumerator> Routines = new Stack<IEnumerator>();
        private static readonly List<string> Checks = new List<string>();
        private static readonly List<string> Errors = new List<string>();
        private static bool failed;
        private static bool finished;
        private static bool exitRequested;

        static AuroraRaceResultsRegression()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Tools/Validation/Run Aurora Race Results Regression")]
        public static void RunBatch()
        {
            Checks.Clear();
            Errors.Clear();
            failed = false;
            finished = false;
            exitRequested = false;
            try
            {
                string scene = Path.Combine(Application.dataPath, "01_Canh/MainScene.unity");
                EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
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

        private static void OnLogMessage(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                // A fresh editor fixture can hit Unity's independent Search indexer startup race.
                if (stackTrace != null && stackTrace.Contains("UnityEditor.Search.SearchDatabase")) return;
                Errors.Add(type + ": " + message + (string.IsNullOrEmpty(stackTrace) ? "" : "\n" + stackTrace));
            }
        }

        private static void Advance()
        {
            if (finished || Routines.Count == 0) return;
            try
            {
                while (Routines.Count > 0)
                {
                    IEnumerator current = Routines.Peek();
                    if (!current.MoveNext())
                    {
                        Routines.Pop();
                        continue;
                    }
                    if (current.Current is IEnumerator nested)
                    {
                        Routines.Push(nested);
                        continue;
                    }
                    return;
                }
            }
            catch (Exception error)
            {
                Check(false, "Unhandled regression exception: " + error);
            }

            foreach (string error in Errors) Check(false, "Runtime error: " + error);
            finished = true;
            exitRequested = true;
            EditorApplication.isPlaying = false;
        }

        private static IEnumerator RunRegression()
        {
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == "AuroraIsland" &&
                UnityEngine.Object.FindAnyObjectByType<AuroraGameModeController>() != null &&
                UnityEngine.Object.FindAnyObjectByType<RoadsterIslandDrive>() != null, 120f,
                "MainScene booted into AuroraIsland with a player and game controller");

            AuroraGameModeController game = UnityEngine.Object.FindAnyObjectByType<AuroraGameModeController>();
            RoadsterIslandDrive driver = game != null ?
                (GetMember(game, "driver") as RoadsterIslandDrive) : null;
            Check(game != null && driver != null, "Race result test found the live game and player vehicle");
            if (game == null || driver == null) yield break;

            TestStandingsForGrid(3, new[] { 12f, 9f }, 2);
            TestStandingsForGrid(6, new[] { 13f, 8f, 10f, 9f, 14f }, 3);
            TestModeLifecycle(game, driver, AuroraPlayMode.RaceCircuit);
            TestModeLifecycle(game, driver, AuroraPlayMode.RaceDirtPass);
            TestModeLifecycle(game, driver, AuroraPlayMode.RaceStreet);
            TestVehicleRebind(game, driver);
            TestHeldFinisherClassification(game, driver);
            TestRaceContactAndRecovery(game, driver);
            TestDifficultyByDistance(game, driver);
            TestSectorTiming();
            TestLegacyRaceRecordCompatibility(game);
            TestLandmarkTour(game, driver);

            game.StartMode(AuroraPlayMode.RaceStreet);
            object race = GetMember(game, "race");
            Check(race != null, "Street race creates a session for finish snapshot test");
            if (race == null) yield break;
            SetMember(race, "Countdown", 0f);
            Invoke(FindMethod(typeof(RoadsterIslandDrive), "SetRaceStartHold", 1), driver, false);

            bool completed = TravelCourseWithGps(game, driver, race);
            Check(completed, "Live race finishes by tracking a continuous GPS trace at a lane offset");
            if (!completed) yield break;

            float finishTime = ReadFloat(race, "Time");
            int finishPosition = ReadInt(race, "Position");
            int fieldSize = ReadInt(race, "FieldSize");
            Check(ReadBool(race, "Finished") && finishTime >= 0f && finishPosition >= 1,
                "Player finish time and position are captured at the finish line");
            CheckSectorSplits(race, finishTime, "Street race");
            Check(ReadBool(game, "showRaceResults"), "Finishing opens the race results panel");

            Array rivals = GetMember(race, "rivals") as Array;
            Check(rivals != null && fieldSize == (rivals != null ? rivals.Length + 1 : 0),
                "Race result field size includes every grid car");
            if (rivals == null) yield break;
            Array provisional = GetMember(race, "provisionalStandings") as Array;
            Check(provisional != null && provisional.Length == fieldSize && !ReadBool(race, "ResultsReady") &&
                float.IsPositiveInfinity((float)GetField(provisional.GetValue(fieldSize - 1), "FinishTime")),
                "Results immediately show all participants, including a row for each unfinished rival");
            for (int i = 0; i < rivals.Length; i++)
                SetMember(rivals.GetValue(i), "Finish", finishTime + i + 1f);
            Invoke(FindMethod(race.GetType(), "Step", 1), race, Time.fixedDeltaTime);

            Check(ReadBool(race, "ResultsReady"), "Completed rival finish times produce final standings");
            Array finalStandings = GetMember(race, "resultStandings") as Array;
            Check(finalStandings != null && finalStandings.Length == fieldSize,
                "Final results contain every car in the 3- and 6-place-capable standing model");
            Check(ReadInt(race, "Position") == finishPosition && Mathf.Approximately(ReadFloat(race, "Time"), finishTime),
                "Player place and finish time do not move after other cars finish");

            if (finalStandings != null)
            {
                var before = new float[finalStandings.Length];
                for (int i = 0; i < finalStandings.Length; i++)
                    before[i] = (float)GetField(finalStandings.GetValue(i), "FinishTime");
                for (int i = 0; i < rivals.Length; i++)
                    SetMember(rivals.GetValue(i), "Finish", finishTime - 10f - i);
                Invoke(FindMethod(race.GetType(), "Step", 1), race, Time.fixedDeltaTime);
                Array after = GetMember(race, "resultStandings") as Array;
                bool unchanged = after != null && after.Length == before.Length;
                if (unchanged)
                    for (int i = 0; i < before.Length; i++)
                        unchanged &= Mathf.Approximately(before[i], (float)GetField(after.GetValue(i), "FinishTime"));
                Check(unchanged && ReadInt(race, "Position") == finishPosition,
                    "Final standings stay immutable after the finish snapshot is finalized");
            }

            game.OpenLobby();
            yield return WaitFrames(2);
            Check(game.Mode == AuroraPlayMode.Lobby && GetMember(game, "race") == null && !ReadBool(driver, "raceStartHold"),
                "Return to lobby still disposes the active race session");
            Check(CountRaceRoots() == 0, "Race results teardown leaves no race grid root");
        }

        private static void TestStandingsForGrid(int carCount, float[] rivalTimes, int expectedPlayerPosition)
        {
            Type session = typeof(AuroraGameModeController).Assembly.GetType("TeslaRoadster.UI.AuroraRaceSession");
            MethodInfo build = session != null ? FindMethod(session, "BuildStandings", 2) : null;
            MethodInfo rank = session != null ? FindMethod(session, "CalculateFinishPosition", 2) : null;
            if (build == null || rank == null)
            {
                Check(false, "Race standings test helpers exist");
                return;
            }

            Array standings = Invoke(build, null, 10f, rivalTimes) as Array;
            int actualPosition = (int)Invoke(rank, null, 10f, rivalTimes);
            bool valid = standings != null && standings.Length == carCount && actualPosition == expectedPlayerPosition;
            if (valid)
            {
                float previous = float.NegativeInfinity;
                int playerRank = 0;
                for (int i = 0; i < standings.Length; i++)
                {
                    object standing = standings.GetValue(i);
                    float time = (float)GetField(standing, "FinishTime");
                    valid &= time >= previous;
                    previous = time;
                    if ((bool)GetField(standing, "IsPlayer")) playerRank = (int)GetField(standing, "Position");
                }
                valid &= playerRank == expectedPlayerPosition;
            }
            Check(valid, carCount + "-car grid standings sort by finish time with a deterministic player tie-break");
        }

        private static bool TravelCourseWithGps(AuroraGameModeController game, RoadsterIslandDrive driver, object race)
        {
            MethodInfo pose = FindMethod(race.GetType(), "Pose", 4);
            MethodInfo fixedUpdate = FindMethod(typeof(AuroraGameModeController), "FixedUpdate", 0);
            MethodInfo requestRecovery = FindMethod(typeof(RoadsterIslandDrive), "RequestRecovery", 1);
            float length = ReadFloat(race, "length");
            if (pose == null || fixedUpdate == null || requestRecovery == null || length <= 0f) return false;
            Transform root = (GetMember(race, "root") as GameObject)?.transform;
            Check(root != null && root.Find("Điểm kiểm soát") == null, "Race spawns its rivals without 3D checkpoint gates");
            object[] finishPose = { length, 0f, Vector3.zero, Quaternion.identity };
            pose.Invoke(race, finishPose);
            Vector3 finishPosition = (Vector3)finishPose[2];
            Vector2 finishFlag = (Vector2)GetMember(race, "FinishPoint");
            Check(Vector2.Distance(finishFlag, new Vector2(finishPosition.x, finishPosition.z)) < .1f,
                "Navigation finish flag marks the GPS finish position");

            for (float station = -1f; station < length; station += 3f)
            {
                PlaceAtRaceDistance(driver, race, station, pose, 1.2f);
                Invoke(fixedUpdate, game);
                if (ReadBool(race, "Finished")) return false;
                if (Mathf.Abs(station - 80f) > .5f) continue;

                float elapsed = ReadFloat(race, "Elapsed");
                Vector3 settled = driver.transform.position;
                GameObject overhead = GameObject.CreatePrimitive(PrimitiveType.Cube);
                try
                {
                    overhead.transform.position = settled + Vector3.up * 6f;
                    overhead.transform.localScale = new Vector3(8f, .5f, 8f);
                    driver.transform.rotation *= Quaternion.AngleAxis(180f, Vector3.forward);
                    Physics.SyncTransforms();
                    Invoke(requestRecovery, driver, false);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(overhead);
                }
                Check(ReferenceEquals(race, GetMember(game, "race")) && Mathf.Approximately(elapsed, ReadFloat(race, "Elapsed"))
                    && Vector3.Dot(driver.transform.up, Vector3.up) > .9f
                    && Vector3.Distance(driver.transform.position, settled) < 2.5f,
                    "The R-key handler rights the car on the road below overhead geometry, within the same race");

                PlaceAtRaceDistance(driver, race, station, pose, 23f);
                Invoke(fixedUpdate, game);
                Check(ReferenceEquals(race, GetMember(game, "race")) && Mathf.Abs(ReadFloat(race, "playerDistance") - station) < 3f
                    && Vector3.Distance(driver.transform.position, settled) < 3f && ReadFloat(race, "Elapsed") > elapsed,
                    "Leaving the course returns the car to the nearby driven section and preserves the clock");

                PlaceAtRaceDistance(driver, race, length * .75f, pose);
                Invoke(fixedUpdate, game);
                Check(ReadFloat(race, "playerDistance") <= station + 3f && !ReadBool(race, "Finished"),
                    "A disconnected GPS jump cannot skip ahead or award a finish");
                PlaceAtRaceDistance(driver, race, station, pose, 1.2f);
                Invoke(fixedUpdate, game);
                Check(Mathf.Abs(ReadFloat(race, "RemainingDistance") - (length - station)) < 3f,
                    "GPS remaining distance follows the driven route");
            }
            PlaceAtRaceDistance(driver, race, length + .6f, pose, 1.2f);
            Invoke(fixedUpdate, game);
            return ReadBool(race, "Finished");
        }

        private static void TestModeLifecycle(AuroraGameModeController game, RoadsterIslandDrive driver, AuroraPlayMode mode)
        {
            string label = mode + ": ";
            game.StartMode(mode);
            object race = GetMember(game, "race");
            Check(race != null, label + "starting creates a race session");
            if (race == null) return;
            MethodInfo fixedUpdate = FindMethod(typeof(AuroraGameModeController), "FixedUpdate", 0);
            MethodInfo reset = FindMethod(typeof(AuroraGameModeController), "HandleResetRequested", 1);
            MethodInfo pose = FindMethod(race.GetType(), "Pose", 4);
            Check(fixedUpdate != null && reset != null && pose != null,
                label + "race lifecycle entry points exist");
            if (fixedUpdate == null || reset == null || pose == null) return;
            string recordKey = mode switch
            {
                AuroraPlayMode.RaceCircuit => "Aurora.BestCircuitLapSeconds",
                AuroraPlayMode.RaceDirtPass => "Aurora.BestDirtStageSeconds",
                _ => "Aurora.BestStreetLapSeconds"
            };
            float length = ReadFloat(race, "length");
            float countdown = ReadFloat(race, "Countdown");
            float distance = ReadFloat(race, "playerDistance");
            Check(countdown > 0f && ReadFloat(race, "Elapsed") == 0f && ReadBool(driver, "raceStartHold") &&
                !ReadBool(game, "showRaceResults") && CountRaceRoots() == 1,
                label + "a fresh grid holds controls, clears results and resets the clock");
            bool manualHandled = (bool)Invoke(reset, game, false);
            bool automaticHandled = (bool)Invoke(reset, game, true);
            Check(manualHandled && automaticHandled && ReferenceEquals(race, GetMember(game, "race")) &&
                ReadFloat(race, "Countdown") == countdown && ReadFloat(race, "playerDistance") == distance,
                label + "manual and automatic reset during countdown cannot restart or advance the race");

            AuroraSettingsOverlay.Open();
            try
            {
                Invoke(fixedUpdate, game);
                Check(ReadFloat(race, "Countdown") == countdown && ReadFloat(race, "Elapsed") == 0f,
                    label + "settings pause freezes countdown and race time");
            }
            finally { AuroraSettingsOverlay.Close(); }

            game.OpenModeSelect();
            Invoke(fixedUpdate, game);
            Check(game.Mode == AuroraPlayMode.ModeSelect && driver.IsShowcaseParked &&
                ReadFloat(race, "Countdown") == countdown && ReadFloat(race, "Elapsed") == 0f,
                label + "opening the mode picker pauses the existing countdown");
            bool closed = game.CloseModeSelectIfOpen();
            Check(closed && game.Mode == mode && !driver.IsShowcaseParked && ReadBool(driver, "raceStartHold") &&
                ReferenceEquals(race, GetMember(game, "race")),
                label + "cancelling mode selection restores the same race and countdown hold");

            // Closed-course finish and start share a location; an open-stage finish is a distant GPS jump.
            PlaceAtRaceDistance(driver, race, length - .2f, pose, 1.2f);
            for (int i = 0; i < 400 && ReadFloat(race, "Countdown") > 0f; i++) Invoke(fixedUpdate, game);
            Check(ReadFloat(race, "Countdown") == 0f && ReadFloat(race, "Elapsed") == 0f &&
                !ReadBool(driver, "raceStartHold") && !ReadBool(race, "Finished"),
                label + "GO releases the countdown hold without charging countdown time");
            Invoke(fixedUpdate, game);
            Check(!ReadBool(race, "Finished") && ReadFloat(race, "playerDistance") < 2f &&
                ReadInt(race, "announcedMilestones") == 0,
                label + "being at the finish during countdown cannot award a lap or skip checkpoints");

            PlaceAtRaceDistance(driver, race, -4f, pose, 1.2f);
            Invoke(fixedUpdate, game);
            for (float s = -7f; s >= -22f; s -= 3f)
            {
                PlaceAtRaceDistance(driver, race, s, pose, 1.2f);
                Invoke(fixedUpdate, game);
            }
            Check(ReadFloat(race, "playerDistance") < -18f && ReadFloat(race, "Progress") == 0f &&
                !ReadBool(race, "Finished"), label + "reversing through the start cannot wrap into a finish");
            for (float s = -19f; s <= 80f; s += 3f)
            {
                PlaceAtRaceDistance(driver, race, s, pose, 1.2f);
                Invoke(fixedUpdate, game);
            }
            float beforeRecovery = ReadFloat(race, "playerDistance");
            float elapsed = ReadFloat(race, "Elapsed");
            driver.transform.rotation *= Quaternion.AngleAxis(180f, Vector3.forward);
            Invoke(reset, game, false);
            Check(ReferenceEquals(race, GetMember(game, "race")) && ReadFloat(race, "Elapsed") == elapsed &&
                Mathf.Abs(ReadFloat(race, "playerDistance") - beforeRecovery) < 1f &&
                Vector3.Dot(driver.transform.up, Vector3.up) > .7f,
                label + "manual reset rights the car and preserves the race clock and progress");
            driver.transform.position += Vector3.down * 7f;
            Invoke(reset, game, true);
            Check(ReadFloat(race, "Elapsed") == elapsed && ReadFloat(race, "playerDistance") <= beforeRecovery + .1f &&
                Vector3.Dot(driver.transform.up, Vector3.up) > .7f,
                label + "automatic recovery stays in the same race and cannot award forward progress");

            beforeRecovery = ReadFloat(race, "playerDistance");
            int milestones = ReadInt(race, "announcedMilestones");
            PlaceAtRaceDistance(driver, race, length * .8f, pose, 1.2f);
            Invoke(fixedUpdate, game);
            Check(ReadFloat(race, "playerDistance") <= beforeRecovery + .1f && !ReadBool(race, "Finished") &&
                ReadInt(race, "announcedMilestones") == milestones && ReadFloat(race, "Elapsed") > elapsed,
                label + "a disconnected jump cannot skip checkpoints, finish, or reset the clock");

            // Walk sideways in steps below MaxGpsStep so this tests the corridor rather than jump rejection.
            float corridor = ReadFloat(race, "corridor");
            for (float offset = 6f; offset < corridor + 7f; offset += 6f)
            {
                PlaceAtRaceDistance(driver, race, beforeRecovery, pose, offset);
                Invoke(fixedUpdate, game);
            }
            Vector3 recoveredPosition = driver.transform.position;
            object[] roadPose = { ReadFloat(race, "playerDistance"), 0f, Vector3.zero, Quaternion.identity };
            pose.Invoke(race, roadPose);
            Check(Vector3.Distance(recoveredPosition, (Vector3)roadPose[2]) < 3f &&
                ReadFloat(race, "playerDistance") <= beforeRecovery + .1f && !ReadBool(race, "Finished"),
                label + "continuous off-course movement recovers onto the driven section without a shortcut");

            bool prematureFinish = false;
            for (float s = ReadFloat(race, "playerDistance") + 3f; s < length; s += 3f)
            {
                PlaceAtRaceDistance(driver, race, s, pose, 1.2f);
                Invoke(fixedUpdate, game);
                if (!ReadBool(race, "Finished")) continue;
                prematureFinish = true;
                break;
            }
            Check(!prematureFinish, label + "a continuous forward trace never finishes before crossing the line");
            if (prematureFinish) return;
            // The synchronous GPS trace skips physics ticks. Clear the static grid from the closed-course finish.
            Array starters = (Array)GetMember(race, "rivals");
            for (int i = 0; i < starters.Length; i++) SetMember(starters.GetValue(i), "Distance", 55f + i * 9f);
            SyncSimulatedRivalPoses(race, starters, pose);
            elapsed = ReadFloat(race, "Elapsed");
            PlaceAtRaceDistance(driver, race, length + 1f, pose, 1.2f);
            Invoke(reset, game, false);
            Check(!ReadBool(race, "Finished") && ReadFloat(race, "playerDistance") < length &&
                ReadFloat(race, "Elapsed") == elapsed,
                label + "manual recovery across the finish cannot award a finish without a driven crossing");
            SetMember(driver, "pedal", 1f);
            SetMember(driver, "steering", .5f);
            SetMember(driver, "nitroRequested", true);
            PlaceAtRaceDistance(driver, race, length + .6f, pose, 1.2f);
            CheckRaceFinishRecord(game, race, fixedUpdate, recordKey, label);
            Check(ReadBool(race, "Finished") && ReadBool(game, "showRaceResults") &&
                ReadBool(driver, "raceStartHold") && driver.ThrottleInput == 0f && !ReadBool(driver, "nitroRequested"),
                label + "crossing the finish opens modal results and clears held throttle and nitro");
            if (ReadBool(race, "Finished")) CheckSectorSplits(race, ReadFloat(race, "Time"), mode.ToString());
            if (!ReadBool(race, "Finished")) return;
            float finishTime = ReadFloat(race, "Time");
            int finishPosition = ReadInt(race, "Position");
            elapsed = ReadFloat(race, "Elapsed");
            Invoke(fixedUpdate, game);
            Check(ReadFloat(race, "Elapsed") > elapsed && ReadFloat(race, "Time") == finishTime &&
                ReadInt(race, "Position") == finishPosition && ReadBool(driver, "raceStartHold"),
                label + "rival classification keeps running behind results while player time, rank and controls stay fixed");
            Invoke(reset, game, false);
            Invoke(reset, game, true);
            Check(ReadBool(game, "showRaceResults") && ReadBool(driver, "raceStartHold") && ReadFloat(race, "Time") == finishTime,
                label + "manual and automatic recovery cannot dismiss the finished results or release the controls");
            game.OpenModeSelect();
            elapsed = ReadFloat(race, "Elapsed");
            Invoke(fixedUpdate, game);
            game.CloseModeSelectIfOpen();
            Check(game.Mode == mode && ReferenceEquals(race, GetMember(game, "race")) &&
                ReadBool(game, "showRaceResults") && ReadBool(driver, "raceStartHold") &&
                ReadFloat(race, "Elapsed") == elapsed,
                label + "cancelling mode selection restores finished results with their control hold");
            elapsed = ReadFloat(race, "Elapsed");
            AuroraSettingsOverlay.Open();
            try
            {
                Invoke(fixedUpdate, game);
                Check(ReadFloat(race, "Elapsed") == elapsed && ReadFloat(race, "Time") == finishTime &&
                    ReadBool(driver, "raceStartHold"), label + "settings pause preserves finished results and their control hold");
            }
            finally { AuroraSettingsOverlay.Close(); }

            GameObject oldRoot = GetMember(race, "root") as GameObject;
            game.RestartActiveMode();
            object retry = GetMember(game, "race");
            Check(retry != null && !ReferenceEquals(race, retry) && !ReadBool(retry, "Finished") &&
                ReadFloat(retry, "Elapsed") == 0f && ReadFloat(retry, "Countdown") > 0f &&
                ReadBool(driver, "raceStartHold") && !ReadBool(game, "showRaceResults") &&
                oldRoot != null && !oldRoot.activeSelf && CountRaceRoots() == 1,
                label + "retry replaces the grid, clears results and starts a fresh countdown");
            object traffic = GetMember(game, "streetTraffic");
            game.StartMode(AuroraPlayMode.FreeRoam);
            Check(game.Mode == AuroraPlayMode.FreeRoam && GetMember(game, "race") == null &&
                !driver.IsShowcaseParked && !ReadBool(driver, "raceStartHold") && CountRaceRoots() == 0 &&
                (traffic == null || !ReadBool(traffic, "raceClosed")),
                label + "switching to free roam releases the countdown, removes rivals and reopens street traffic");
            game.OpenLobby();
            Check(game.Mode == AuroraPlayMode.Lobby && driver.IsShowcaseParked &&
                GetMember(game, "race") == null && !ReadBool(driver, "raceStartHold"),
                label + "returning to lobby leaves no race control hold");
        }

        private static void CheckRaceFinishRecord(AuroraGameModeController game, object race, MethodInfo fixedUpdate,
            string recordKey, string label)
        {
            string carKey = recordKey + ".Car";
            string difficultyKey = recordKey + ".Difficulty";
            float oldTime = PlayerPrefs.GetFloat(recordKey, -1f);
            string oldCar = PlayerPrefs.HasKey(carKey) ? PlayerPrefs.GetString(carKey) : null;
            string oldDifficulty = PlayerPrefs.HasKey(difficultyKey) ? PlayerPrefs.GetString(difficultyKey) : null;
            MethodInfo loadRecords = FindMethod(typeof(AuroraGameModeController), "LoadBestTimes", 0);
            try
            {
                PlayerPrefs.DeleteKey(recordKey);
                PlayerPrefs.DeleteKey(carKey);
                PlayerPrefs.DeleteKey(difficultyKey);
                Invoke(loadRecords, game);
                Invoke(fixedUpdate, game);
                float finish = ReadFloat(race, "Time");
                float saved = PlayerPrefs.GetFloat(recordKey, -1f);
                Check(ReadBool(race, "Finished") && Mathf.Approximately(saved, finish) &&
                    PlayerPrefs.GetString(carKey) == (string)GetMember(race, "CarName") &&
                    PlayerPrefs.GetString(difficultyKey) == (string)GetMember(race, "DifficultyName"),
                    label + $"first finish writes the legacy time key with car and difficulty (saved {saved:F4}, finish {finish:F4})");

                if (!ReadBool(race, "Finished")) return;
                float fasterRecord = finish * .5f;
                PlayerPrefs.SetFloat(recordKey, fasterRecord);
                PlayerPrefs.SetString(carKey, "Earlier driver");
                PlayerPrefs.SetString(difficultyKey, "Earlier difficulty");
                Invoke(loadRecords, game);
                Invoke(FindMethod(typeof(AuroraGameModeController), "SaveRaceResult", 0), game);
                Check(Mathf.Approximately(PlayerPrefs.GetFloat(recordKey), fasterRecord) &&
                    PlayerPrefs.GetString(carKey) == "Earlier driver" && PlayerPrefs.GetString(difficultyKey) == "Earlier difficulty",
                    label + "a slower finish keeps the existing faster time and its metadata");
            }
            finally
            {
                if (oldTime >= 0f) PlayerPrefs.SetFloat(recordKey, oldTime);
                else PlayerPrefs.DeleteKey(recordKey);
                if (oldCar != null) PlayerPrefs.SetString(carKey, oldCar);
                else PlayerPrefs.DeleteKey(carKey);
                if (oldDifficulty != null) PlayerPrefs.SetString(difficultyKey, oldDifficulty);
                else PlayerPrefs.DeleteKey(difficultyKey);
                PlayerPrefs.Save();
                Invoke(loadRecords, game);
            }
        }

        private static void TestVehicleRebind(AuroraGameModeController game, RoadsterIslandDrive driver)
        {
            RoadsterHUD hud = GetMember(game, "hud") as RoadsterHUD;
            RoadsterColorCustomizer customizer = GetMember(game, "customizer") as RoadsterColorCustomizer;
            AuroraIslandCamera camera = GetMember(game, "islandCamera") as AuroraIslandCamera;
            game.StartMode(AuroraPlayMode.FreeRoam);
            float timeScale = Time.timeScale;
            Invoke(FindMethod(typeof(AuroraIslandCamera), "OpenNavigationMap", 0), camera);
            Check(camera != null && ReadBool(camera, "navigationOpen") && Time.timeScale == 0f,
                "Vehicle rebind fixture opens the navigation pause");
            try
            {
                game.BindVehicle(driver, hud, customizer);
                Check(game.Mode == AuroraPlayMode.Lobby && !ReadBool(camera, "navigationOpen") &&
                    Time.timeScale == timeScale, "Rebinding to the lobby closes navigation and restores its saved time scale");
            }
            finally { camera?.CloseNavigationMap(); }

            Invoke(FindMethod(typeof(AuroraGameModeController), "OpenCarSelect", 0), game);
            game.OpenModeSelect();
            game.CloseModeSelectIfOpen();
            Check(GetMember(game, "carPreview") != null && ReadBool(game, "choseCarBeforeMode"),
                "Vehicle rebind fixture returns from modes to an active car preview");
            game.BindVehicle(driver, hud, customizer);
            Check(GetMember(game, "carPreview") == null && !ReadBool(game, "choseCarBeforeMode"),
                "Rebinding disposes car previews and clears the previous selection flow");
            game.OpenModeSelect();
            Invoke(FindMethod(typeof(AuroraGameModeController), "OpenDriverSelect", 1), game, AuroraPlayMode.RaceCircuit);
            Check(GetMember(game, "driverPreview") != null, "Vehicle rebind fixture creates a driver preview");
            game.BindVehicle(driver, hud, customizer);
            Check(GetMember(game, "driverPreview") == null && game.Mode == AuroraPlayMode.Lobby &&
                driver.IsShowcaseParked && !ReadBool(driver, "raceStartHold"),
                "Rebinding disposes driver previews and restores the lobby lifecycle");
        }

        private static void TestHeldFinisherClassification(AuroraGameModeController game, RoadsterIslandDrive driver)
        {
            game.StartMode(AuroraPlayMode.RaceStreet);
            SimulationMode simulation = Physics.simulationMode;
            Rigidbody playerBody = driver.GetComponent<Rigidbody>();
            RigidbodyInterpolation interpolation = playerBody.interpolation;
            Physics.simulationMode = SimulationMode.Script;
            playerBody.interpolation = RigidbodyInterpolation.None;
            try
            {
                object race = GetMember(game, "race");
                Check(race != null, "Held finisher fixture creates a street race");
                if (race == null) return;
                MethodInfo fixedUpdate = FindMethod(typeof(AuroraGameModeController), "FixedUpdate", 0);
                MethodInfo vehicleFixedUpdate = FindMethod(typeof(RoadsterIslandDrive), "FixedUpdate", 0);
                MethodInfo pose = FindMethod(race.GetType(), "Pose", 4);
                MethodInfo gapAhead = FindMethod(race.GetType(), "GapAhead", 3);
                Array rivals = GetMember(race, "rivals") as Array;
                Check(fixedUpdate != null && vehicleFixedUpdate != null && pose != null && gapAhead != null && rivals != null && rivals.Length > 0,
                    "Held finisher fixture finds race simulation and rival avoidance");
                if (fixedUpdate == null || vehicleFixedUpdate == null || pose == null || gapAhead == null || rivals == null || rivals.Length == 0) return;

                float length = ReadFloat(race, "length");
                float lane = ReadFloat(race, "lane");
                PlaceAtRaceDistance(driver, race, length - .02f, pose);
                driver.TeleportToPose(driver.transform.position, driver.transform.forward);
                Vector3 placedPosition = playerBody.position;
                WheelCollider[] wheels = driver.GetComponentsInChildren<WheelCollider>();
                int stableSteps = 0, settleSteps = 0, contacts = 0;
                int maxSettleSteps = Mathf.CeilToInt(3f / Time.fixedDeltaTime);
                // Pose describes the road, not the resting height of a loaded suspension.
                // Establish real wheel contacts before the synthetic four-centimetre finish trace.
                for (; settleSteps < maxSettleSteps && stableSteps < 10; settleSteps++)
                {
                    Invoke(vehicleFixedUpdate, driver);
                    Physics.Simulate(Time.fixedDeltaTime);
                    contacts = 0;
                    foreach (WheelCollider wheel in wheels)
                        if (wheel.enabled && wheel.GetGroundHit(out _)) contacts++;
                    stableSteps = contacts == 4 && playerBody.linearVelocity.sqrMagnitude < .0025f &&
                        playerBody.angularVelocity.sqrMagnitude < .0025f ? stableSteps + 1 : 0;
                }
                Checks.Add($"DETAIL: Held finisher suspension: model={driver.VehicleModelIndex}, steps={settleSteps}, " +
                    $"contacts={contacts}, settle={(playerBody.position - placedPosition):F3}, velocity={playerBody.linearVelocity:F3}.");
                Check(wheels.Length == 4 && stableSteps == 10 && !playerBody.isKinematic &&
                    ReadBool(driver, "raceStartHold"),
                    "Held finisher fixture settles four real wheel contacts under production brakes before the finish crossing");
                if (wheels.Length != 4 || stableSteps != 10) return;

                void MoveSettledPlayer(float distance)
                {
                    object[] args = { distance, 0f, Vector3.zero, Quaternion.identity };
                    pose.Invoke(race, args);
                    Vector3 road = (Vector3)args[2];
                    Vector3 position = new Vector3(road.x, playerBody.position.y, road.z);
                    Quaternion heading = (Quaternion)args[3];
                    driver.transform.SetPositionAndRotation(position, heading);
                    playerBody.position = position;
                    playerBody.rotation = heading;
                    Physics.SyncTransforms();
                }
                SetMember(race, "Countdown", 0f);
                Invoke(FindMethod(typeof(RoadsterIslandDrive), "SetRaceStartHold", 1), driver, false);
                SetMember(race, "playerDistance", length - .02f);
                SetMember(race, "lastGpsPosition", new Vector2(driver.transform.position.x, driver.transform.position.z));
                for (int i = 0; i < rivals.Length; i++)
                {
                    object rival = rivals.GetValue(i);
                    // Seed only approach positions and walking speeds; Advance must earn every finish time.
                    SetMember(rival, "Distance", length - 12f - i * 12f);
                    SetMember(rival, "Speed", 1.4f);
                    SetMember(rival, "TopSpeed", 1.4f);
                }
                SyncSimulatedRivalPoses(race, rivals, pose);
                object leader = rivals.GetValue(0);
                float activeLeftGap = (float)Invoke(gapAhead, race, leader, -lane, false);
                float activeRightGap = (float)Invoke(gapAhead, race, leader, lane, false);
                Check(activeLeftGap > 0f && activeLeftGap < 13f && activeRightGap > 0f && activeRightGap < 13f,
                    "An active centerline player remains an obstacle in both street lanes");

                // A 4 cm crossing at a 20 ms fixed step is walking speed. Stop 10 cm past the line.
                MoveSettledPlayer(length + .02f);
                Invoke(fixedUpdate, game);
                MoveSettledPlayer(length + .1f);
                Checks.Add($"DETAIL: Held finisher crossing: length={length:F3}, distance={ReadFloat(race, "playerDistance"):F3}, " +
                    $"finished={ReadBool(race, "Finished")}, results={ReadBool(game, "showRaceResults")}, " +
                    $"held={ReadBool(driver, "raceStartHold")}, pose={driver.transform.position:F3}, body={playerBody.position:F3}.");
                Check(ReadBool(race, "Finished") && ReadBool(game, "showRaceResults") && ReadBool(driver, "raceStartHold"),
                    "Walking across the street finish holds the player just beyond the line with results open");
                if (!ReadBool(race, "Finished")) return;
                bool allStillRacing = true;
                foreach (object rival in rivals)
                    allStillRacing &= float.IsPositiveInfinity(ReadFloat(rival, "Finish"));
                Check(allStillRacing && !ReadBool(race, "ResultsReady"),
                    "Every rival starts the held-finisher approach without a seeded finish time");
                float finishTime = ReadFloat(race, "Time");
                int finishPosition = ReadInt(race, "Position");
                Vector3 heldPosition = driver.transform.position;
                Check(float.IsPositiveInfinity((float)Invoke(gapAhead, race, leader, -lane, false)) &&
                    float.IsPositiveInfinity((float)Invoke(gapAhead, race, leader, lane, false)),
                    "A finished player stops blocking rival approaches in both street lanes");
                if (rivals.Length > 1)
                {
                    float rivalGap = (float)Invoke(gapAhead, race, rivals.GetValue(rivals.Length - 1),
                        ReadFloat(leader, "Offset"), false);
                    Check(float.IsFinite(rivalGap) && rivalGap > 0f,
                        "Ignoring the finished player preserves avoidance between rivals");
                }

                int maxSteps = Mathf.CeilToInt(60f / Time.fixedDeltaTime);
                for (int step = 0; step < maxSteps && !ReadBool(race, "ResultsReady"); step++)
                {
                    // Script simulation does not invoke MonoBehaviour.FixedUpdate. Exercise the
                    // held car's production brakes and suspension as well as the rival controller.
                    Invoke(vehicleFixedUpdate, driver);
                    Invoke(fixedUpdate, game);
                    Physics.Simulate(Time.fixedDeltaTime);
                }
                bool allCrossed = true;
                foreach (object rival in rivals)
                    allCrossed &= ReadFloat(rival, "Distance") >= length && float.IsFinite(ReadFloat(rival, "Finish")) &&
                        ReadFloat(rival, "Finish") >= finishTime;
                Array standings = GetMember(race, "resultStandings") as Array;
                Check(allCrossed && ReadBool(race, "ResultsReady") && standings != null && standings.Length == rivals.Length + 1,
                    "All walking-speed rivals physically cross and classify within 60 simulated seconds while the finisher holds the line");
                Vector3 drift = driver.transform.position - heldPosition;
                Check(ReadBool(game, "showRaceResults") && ReadBool(driver, "raceStartHold") &&
                    Vector3.ProjectOnPlane(drift, Vector3.up).magnitude < .08f && Mathf.Abs(drift.y) < .35f &&
                    ReadFloat(race, "Time") == finishTime && ReadInt(race, "Position") == finishPosition,
                    $"Classification requires neither Continue nor moving the held player and preserves the player's result (drift {drift:F3})");
            }
            finally
            {
                playerBody.interpolation = interpolation;
                Physics.simulationMode = simulation;
                game.OpenLobby();
            }
        }

        private static void TestRaceContactAndRecovery(AuroraGameModeController game, RoadsterIslandDrive driver)
        {
            game.StartMode(AuroraPlayMode.RaceDirtPass);
            SimulationMode simulation = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            try
            {
                object race = GetMember(game, "race");
                MethodInfo pose = FindMethod(race.GetType(), "Pose", 4);
                MethodInfo step = FindMethod(race.GetType(), "Step", 1);
                Array rivals = (Array)GetMember(race, "rivals");
                object rival = rivals.GetValue(0);
                var rivalBody = (Rigidbody)GetMember(rival, "Body");
                var playerBody = driver.GetComponent<Rigidbody>();
                RigidbodyInterpolation interpolation = playerBody.interpolation;
                SetMember(race, "Countdown", 0f);
                Invoke(FindMethod(typeof(RoadsterIslandDrive), "SetRaceStartHold", 1), driver, false);
                SetMember(rival, "Distance", 189f);
                SetMember(rival, "Offset", 0f);
                SetMember(rival, "TargetOffset", 0f);
                SyncSimulatedRivalPoses(race, rivals, pose);
                PlaceAtRaceDistance(driver, race, 183.8f, pose);
                SetMember(race, "playerDistance", 183.8f);
                SetMember(race, "lastGpsPosition", new Vector2(driver.transform.position.x, driver.transform.position.z));
                Invoke(step, race, .02f);
                BoxCollider playerHull = playerBody.GetComponent<BoxCollider>();
                BoxCollider rivalHull = rivalBody.GetComponent<BoxCollider>();
                Vector3 approach = Vector3.ProjectOnPlane(rivalBody.rotation * Vector3.forward, Vector3.up).normalized;
                Quaternion heading = Quaternion.LookRotation(approach, Vector3.up);
                float halfLength = (playerHull.size.z * playerHull.transform.lossyScale.z + rivalHull.size.z * rivalHull.transform.lossyScale.z) * .5f;
                Vector3 chassisAlignment = heading * (Vector3.Scale(rivalHull.center, rivalHull.transform.lossyScale) -
                    Vector3.Scale(playerHull.center, playerHull.transform.lossyScale));
                // Isolate the two real chassis above the road to measure contact independently of suspension.
                Physics.SyncTransforms();
                playerBody.interpolation = RigidbodyInterpolation.None;
                rivalBody.interpolation = RigidbodyInterpolation.None;
                Vector3 rivalContact = rivalBody.position + Vector3.up * 4f;
                Vector3 playerContact = rivalContact + chassisAlignment - approach * (halfLength + .09f);
                rivalBody.transform.SetPositionAndRotation(rivalContact, heading);
                rivalBody.position = rivalContact;
                rivalBody.rotation = heading;
                playerBody.transform.SetPositionAndRotation(playerContact, heading);
                playerBody.position = playerContact;
                playerBody.rotation = heading;
                rivalBody.linearVelocity = Vector3.zero;
                rivalBody.angularVelocity = Vector3.zero;
                playerBody.angularVelocity = Vector3.zero;
                Physics.SyncTransforms();
                playerBody.linearVelocity = approach * 25f;
                Vector3 bodyBefore = rivalBody.position;
                Vector3 playerBefore = playerBody.position;
                bool expectedOverlap = Physics.ComputePenetration(playerHull, playerBefore + approach * 2f, playerBody.rotation,
                    rivalHull, bodyBefore, rivalBody.rotation, out _, out _);
                for (int frame = 0; frame < 6; frame++) Physics.Simulate(.02f);
                float shoveSpeed = Vector3.Dot(rivalBody.linearVelocity, approach);
                float shoveDistance = Vector3.Dot(rivalBody.position - bodyBefore, approach);
                Check(expectedOverlap && !rivalBody.isKinematic && shoveSpeed > 2f && shoveDistance > .2f,
                    $"A physical collision with the player pushes a dynamic rival on the dirt stage ({shoveSpeed:F2} m/s, {shoveDistance:F2} m)");
                playerBody.interpolation = interpolation;

                Invoke(step, race, .02f);
                float previous = ReadFloat(rival, "Distance");
                Vector3 right = rivalBody.rotation * Vector3.right;
                rivalBody.position += right * 28f + Vector3.down * 5f;
                rivalBody.rotation *= Quaternion.AngleAxis(180f, Vector3.forward);
                Invoke(step, race, .02f);
                object[] road = { ReadFloat(rival, "Distance"), 0f, Vector3.zero, Quaternion.identity };
                pose.Invoke(race, road);
                Check(Vector3.Distance(rivalBody.position, (Vector3)road[2]) < .3f &&
                    Vector3.Dot(rivalBody.rotation * Vector3.up, Vector3.up) > .92f && ReadFloat(rival, "Distance") <= previous + .1f,
                    "A launched rival automatically recovers upright at the centre of the nearby track without gaining progress");

                PlaceAtRaceDistance(driver, race, 235f, pose, 2.4f);
                SetMember(race, "playerDistance", 235f);
                SetMember(race, "lastGpsPosition", new Vector2(driver.transform.position.x, driver.transform.position.z));
                driver.transform.rotation *= Quaternion.AngleAxis(180f, Vector3.forward);
                for (int i = 0; i < 16; i++) Invoke(step, race, .02f);
                road[0] = ReadFloat(race, "playerDistance");
                pose.Invoke(race, road);
                Check(Vector3.Distance(driver.transform.position, (Vector3)road[2]) < .3f &&
                    Vector3.Dot(driver.transform.up, Vector3.up) > .92f && ReadFloat(race, "playerDistance") <= 235.1f,
                    "An overturned player auto-recovers to the same part of the centreline with no reset input");
            }
            finally { Physics.simulationMode = simulation; game.OpenLobby(); }
        }

        private static void TestDifficultyByDistance(AuroraGameModeController game, RoadsterIslandDrive driver)
        {
            SimulationMode simulation = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            Type difficultyType = GetMember(game, "selectedDifficulty").GetType();
            try
            {
                foreach (AuroraPlayMode mode in new[] { AuroraPlayMode.RaceCircuit, AuroraPlayMode.RaceDirtPass, AuroraPlayMode.RaceStreet })
                {
                    float easy = Benchmark(mode, "Easy");
                    float normal = Benchmark(mode, "Normal");
                    float hard = Benchmark(mode, "Hard");
                    Check(easy > 110f && normal > easy * 1.12f && hard > normal * 1.12f,
                        $"{mode}: physical NPC progress over 14 seconds, easy {easy:F1} m, normal {normal:F1} m, hard {hard:F1} m");
                    game.RestartActiveMode();
                    Check(GetMember(GetMember(game, "race"), "difficulty").ToString() == "Hard", $"{mode}: retry retains Hard difficulty");
                }
            }
            finally
            {
                SetMember(game, "selectedDifficulty", Enum.Parse(difficultyType, "Normal"));
                Physics.simulationMode = simulation;
                game.OpenLobby();
            }

            float Benchmark(AuroraPlayMode mode, string setting)
            {
                SetMember(game, "selectedDifficulty", Enum.Parse(difficultyType, setting));
                game.StartMode(mode);
                object race = GetMember(game, "race");
                MethodInfo advance = FindMethod(race.GetType(), "Advance", 2);
                MethodInfo pose = FindMethod(race.GetType(), "Pose", 4);
                Array rivals = (Array)GetMember(race, "rivals");
                object tested = rivals.GetValue(0);
                SetMember(tested, "Distance", 32f);
                SetMember(tested, "Offset", 0f);
                SetMember(tested, "TargetOffset", 0f);
                SyncSimulatedRivalPoses(race, rivals, pose);
                driver.transform.position += Vector3.up * 200f;
                Physics.SyncTransforms();
                for (int i = 0; i < 700; i++)
                {
                    Invoke(advance, race, tested, .02f);
                    Physics.Simulate(.02f);
                }
                return ReadFloat(tested, "Distance") - 32f;
            }
        }

        private static void TestSectorTiming()
        {
            Type session = typeof(AuroraGameModeController).Assembly.GetType("TeslaRoadster.UI.AuroraRaceSession");
            MethodInfo interpolate = session != null ? FindMethod(session, "InterpolateCrossingTime", 5) : null;
            Check(interpolate != null, "Race session exposes the deterministic split-crossing interpolator");
            if (interpolate == null) return;
            float longStep = (float)Invoke(interpolate, null, .18f, .06f, 49f, 55f, 52f);
            float shortStep = (float)Invoke(interpolate, null, .15f, .03f, 49f, 52f, 52f);
            Check(Mathf.Abs(longStep - .15f) < .0001f && Mathf.Abs(shortStep - .15f) < .0001f,
                "Interpolated sector crossing time is stable across different fixed-step durations");
        }

        private static void TestLegacyRaceRecordCompatibility(AuroraGameModeController game)
        {
            const string legacyKey = "Aurora.BestCircuitLapSeconds";
            const string carKey = legacyKey + ".Car";
            const string difficultyKey = legacyKey + ".Difficulty";
            bool hadTime = PlayerPrefs.HasKey(legacyKey);
            float oldTime = PlayerPrefs.GetFloat(legacyKey, 0f);
            bool hadCar = PlayerPrefs.HasKey(carKey);
            string oldCar = PlayerPrefs.GetString(carKey, string.Empty);
            bool hadDifficulty = PlayerPrefs.HasKey(difficultyKey);
            string oldDifficulty = PlayerPrefs.GetString(difficultyKey, string.Empty);
            try
            {
                PlayerPrefs.SetFloat(legacyKey, 123.45f);
                PlayerPrefs.DeleteKey(carKey);
                PlayerPrefs.DeleteKey(difficultyKey);
                Invoke(FindMethod(typeof(AuroraGameModeController), "LoadBestTimes", 0), game);
                Check(Mathf.Approximately(ReadFloat(game, "bestCircuitLapSeconds"), 123.45f),
                    "Legacy route best-time float loads unchanged without optional record metadata");
            }
            finally
            {
                if (hadTime) PlayerPrefs.SetFloat(legacyKey, oldTime);
                else PlayerPrefs.DeleteKey(legacyKey);
                if (hadCar) PlayerPrefs.SetString(carKey, oldCar);
                else PlayerPrefs.DeleteKey(carKey);
                if (hadDifficulty) PlayerPrefs.SetString(difficultyKey, oldDifficulty);
                else PlayerPrefs.DeleteKey(difficultyKey);
                PlayerPrefs.Save();
                Invoke(FindMethod(typeof(AuroraGameModeController), "LoadBestTimes", 0), game);
            }
        }

        private static void CheckSectorSplits(object race, float finishTime, string label)
        {
            Array splits = GetMember(race, "sectorSplits") as Array;
            int completed = ReadInt(race, "CompletedSectorCount");
            bool valid = splits != null && splits.Length == 4 && completed == 4;
            float previous = 0f;
            if (valid)
            {
                for (int i = 0; i < splits.Length; i++)
                {
                    float split = Convert.ToSingle(splits.GetValue(i));
                    valid &= float.IsFinite(split) && split >= previous;
                    previous = split;
                }
                valid &= Mathf.Abs(previous - finishTime) < .0001f;
            }
            Check(valid, label + ": four session-relative sector cumulative timestamps are monotonic and the final gate equals finish time");
        }

        private static void TestLandmarkTour(AuroraGameModeController game, RoadsterIslandDrive driver)
        {
            game.StartMode(AuroraPlayMode.FreeRoam);
            AuroraIslandCamera camera = GetMember(game, "islandCamera") as AuroraIslandCamera;
            object hud = GetMember(camera, "navigation");
            object map = GetMember(hud, "navigation");
            Array stops = GetMember(hud, "LandmarkTourStops") as Array;
            MethodInfo start = hud != null ? FindMethod(hud.GetType(), "StartLandmarkTour", 1) : null;
            MethodInfo cancel = hud != null ? FindMethod(hud.GetType(), "CancelLandmarkTour", 1) : null;
            MethodInfo advance = hud != null ? FindMethod(hud.GetType(), "AdvanceLandmarkTour", 1) : null;
            MethodInfo destination = map != null ? FindMethod(map.GetType(), "SetDestination", 3) : null;
            MethodInfo roadSnap = map != null ? FindMethod(map.GetType(), "TryRoadDirection", 4) : null;
            Check(hud != null && map != null && stops != null && stops.Length == 4 && start != null && cancel != null && advance != null && destination != null && roadSnap != null,
                "FreeRoam GPS exposes the fixed four-stop tour and lifecycle hooks");
            if (hud == null || map == null || stops == null || start == null || cancel == null || advance == null || destination == null || roadSnap == null) return;
            string[] expectedStops = { "Bến cảng", "Sân bay Aurora", "Trường đua Aurora", "Sân vận động Tây Vịnh" };
            bool stopOrderValid = stops.Length == expectedStops.Length;
            for (int i = 0; i < stops.Length && i < expectedStops.Length; i++)
                stopOrderValid &= (string)GetField(stops.GetValue(i), "Label") == expectedStops[i];
            Check(stopOrderValid, "Landmark tour order is harbour, airport, Aurora circuit, then West Bay stadium");

            Vector2 position = new Vector2(driver.transform.position.x, driver.transform.position.z);
            Vector2 priorPoint = (Vector2)GetField(stops.GetValue(stops.Length - 1), "Point");
            bool priorHadDestination = (bool)Invoke(destination, map, priorPoint, 240f, position) && ReadBool(map, "HasRoute");
            Check(priorHadDestination, "Tour regression seeds a reachable GPS destination to preserve");
            if (!priorHadDestination) return;
            Vector2 savedDestination = (Vector2)GetMember(map, "Destination");
            Vector2 tourFirst = (Vector2)GetField(stops.GetValue(0), "Point");
            object[] firstSnap = { tourFirst, 240f, Vector2.zero, Vector2.zero };
            bool firstOnRoad = (bool)Invoke(roadSnap, map, firstSnap);
            Check((bool)Invoke(start, hud, driver.transform) && ReadBool(hud, "landmarkTourActive") &&
                firstOnRoad && (Vector2)GetMember(map, "Destination") == (Vector2)firstSnap[2] && ReadBool(map, "HasRoute"),
                "Tour starts at the first fixed landmark and requires a snapped, reachable road route");
            if (!ReadBool(hud, "landmarkTourActive")) return;

            Invoke(cancel, hud, position);
            bool restoredOnCancel = !ReadBool(hud, "landmarkTourActive") &&
                ReadBool(map, "HasDestination") == priorHadDestination &&
                (!priorHadDestination || (Vector2)GetMember(map, "Destination") == savedDestination);
            Check(restoredOnCancel, "Canceling the opt-in tour restores the prior GPS destination");

            Check((bool)Invoke(start, hud, driver.transform), "Tour can restart after cancellation");
            MethodInfo transitionCancel = FindMethod(hud.GetType(), "CancelLandmarkTourForModeTransition", 1);
            Invoke(transitionCancel, null, driver.transform);
            Check(transitionCancel != null && !ReadBool(hud, "landmarkTourActive") && ReadBool(map, "HasDestination") &&
                (Vector2)GetMember(map, "Destination") == savedDestination,
                "Mode transition cancels a running tour and restores its prior GPS destination");

            bool allLegsReachable = true;
            for (int i = 0; i < stops.Length; i++)
            {
                Vector2 point = (Vector2)GetField(stops.GetValue(i), "Point");
                bool snapped = (bool)Invoke(destination, map, point, 240f, position);
                allLegsReachable &= snapped && ReadBool(map, "HasRoute");
            }
            Check(allLegsReachable, "All four fixed tour landmarks resolve to reachable GPS graph routes");

            if (priorHadDestination) Invoke(destination, map, savedDestination, 1f, position);
            else Invoke(FindMethod(map.GetType(), "Clear", 0), map);
            bool startedForCompletion = (bool)Invoke(start, hud, driver.transform);
            if (startedForCompletion)
            {
                SetMember(hud, "landmarkTourElapsed", 12.345f);
                for (int i = 1; i < stops.Length; i++)
                {
                    object[] snap = { GetField(stops.GetValue(i), "Point"), 240f, Vector2.zero, Vector2.zero };
                    bool onRoad = (bool)Invoke(roadSnap, map, snap);
                    Invoke(advance, hud, position);
                    Check(ReadBool(hud, "landmarkTourActive") && onRoad &&
                        (Vector2)GetMember(map, "Destination") == (Vector2)snap[2] &&
                        ReadBool(map, "HasRoute"), "Tour advances in the declared fixed stop order with a reachable route");
                }
                Invoke(advance, hud, position);
                bool completed = ReadBool(hud, "landmarkTourCompleted") && !ReadBool(hud, "landmarkTourActive") &&
                    ReadBool(map, "HasDestination") == priorHadDestination &&
                    (!priorHadDestination || (Vector2)GetMember(map, "Destination") == savedDestination);
                Check(completed, "Tour completion restores the prior GPS destination and presents a result");
                string bestTimeKey = (string)GetField(hud, "LandmarkTourBestTimePrefKey");
                Check(completed && PlayerPrefs.GetFloat(bestTimeKey, 0f) > 0f,
                    "Tour completion persists its best time");
                Invoke(FindMethod(hud.GetType(), "DismissLandmarkTourResult", 2), hud, position, false);
            }
            else Check(false, "Tour completion fixture can start from the current FreeRoam vehicle");
            game.OpenLobby();
        }

        private static void SyncSimulatedRivalPoses(object race, Array rivals, MethodInfo pose)
        {
            foreach (object rival in rivals)
            {
                object[] args = { ReadFloat(rival, "Distance"), ReadFloat(rival, "Offset"), Vector3.zero, Quaternion.identity };
                pose.Invoke(race, args);
                Rigidbody body = (Rigidbody)GetMember(rival, "Body");
                body.position = (Vector3)args[2];
                body.rotation = (Quaternion)args[3];
                SetMember(rival, "LastGps", new Vector2(body.position.x, body.position.z));
            }
            Physics.SyncTransforms();
        }

        private static void PlaceAtRaceDistance(RoadsterIslandDrive driver, object race, float distance, MethodInfo pose, float offset = 0f)
        {
            object[] args = { distance, offset, Vector3.zero, Quaternion.identity };
            pose.Invoke(race, args);
            driver.transform.SetPositionAndRotation((Vector3)args[2], (Quaternion)args[3]);
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float timeout, string label)
        {
            double deadline = EditorApplication.timeSinceStartup + timeout;
            while (!condition() && EditorApplication.timeSinceStartup < deadline) yield return null;
            Check(condition(), label);
        }

        private static IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private static int CountRaceRoots()
        {
            int count = 0;
            foreach (GameObject item in UnityEngine.Object.FindObjectsByType<GameObject>())
                if (item.name == "Aurora Race") count++;
            return count;
        }

        private static void Check(bool condition, string message)
        {
            Checks.Add((condition ? "PASS: " : "FAIL: ") + message);
            if (!condition) failed = true;
        }

        private static void FinishAfterCleanup()
        {
            string outcome = failed ? "FAILED" : "PASS";
            WriteReport(outcome, null);
            EditorApplication.Exit(failed ? 1 : 0);
        }

        private static void WriteReport(string outcome, string error)
        {
            string project = Directory.GetParent(Application.dataPath).FullName;
            string report = Path.Combine(project, "AuroraRaceResultsRegression.txt");
            var lines = new List<string> { "Outcome: " + outcome };
            if (error != null) lines.Add(error);
            lines.AddRange(Checks);
            File.WriteAllLines(report, lines.ToArray());
            Debug.Log("Aurora race results regression report: " + report);
        }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null) return null;
            for (Type current = type; current != null; current = current.BaseType)
            {
                MethodInfo[] methods = current.GetMethods(BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                foreach (MethodInfo method in methods)
                    if (method.Name == name && method.GetParameters().Length == parameterCount) return method;
            }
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

        private static object GetField(object target, string name)
        {
            for (Type current = target.GetType(); current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(target);
            }
            return null;
        }

        private static void SetMember(object target, string name, object value)
        {
            for (Type current = target.GetType(); current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    field.SetValue(target, value);
                    return;
                }
                PropertyInfo property = current.GetProperty(name, BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (property != null && property.CanWrite)
                {
                    property.SetValue(target, value);
                    return;
                }
            }
            throw new MissingMemberException(target.GetType().FullName, name);
        }

        private static float ReadFloat(object target, string name) => Convert.ToSingle(GetMember(target, name));
        private static int ReadInt(object target, string name) => Convert.ToInt32(GetMember(target, name));
        private static bool ReadBool(object target, string name) => Convert.ToBoolean(GetMember(target, name));
    }
}
