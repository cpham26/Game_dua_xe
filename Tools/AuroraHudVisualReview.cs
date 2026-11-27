// Isolated fixture only: copy this file AND AuroraHudLayoutRegression.cs into Assets/Editor.
// Add "com.unity.modules.screencapture": "1.0.0" to that fixture's Packages/manifest.json.
// Uses the full runner's AuroraFullAudit.fixture marker, or AURORA_HUD_SOURCE_ROOT for another external fixture.
// Optional AURORA_HUD_OUTPUT stays inside the fixture. Root report: AuroraHudVisualReview.txt.
// Unity -projectPath <fixture> -executeMethod TeslaRoadster.EditorTools.AuroraHudVisualReview.RunBatch -logFile <fixture/log>
// Do NOT pass -quit or -nographics. Try graphics-enabled -batchmode; if it produces no frames/PNGs,
// omit -batchmode so the focused native GameView can render. The state machine exits the editor itself.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraHudVisualReview
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private enum Phase { Boot, Configure, Settle, Capture, Exit }
        private sealed class Shot
        {
            public string Name;
            public AuroraPlayMode Mode;
            public bool Compass = true, Countdown, Narrow, Notices, Results;
        }

        private static readonly List<Shot> Shots = new List<Shot>();
        private static readonly List<string> Report = new List<string>();
        private static readonly List<int> AddedSizes = new List<int>();
        private static readonly Dictionary<int, int> ResolutionIndices = new Dictionary<int, int>();
        private static Phase phase;
        private static double deadline, stageDeadline;
        private static int shotIndex, renderStart, oldSize;
        private static bool running, failed, editorSaved, settingsSaved, createdGameView, safeFixture;
        private static bool oldReloadEnabled, oldRunInBackground, oldPaused, oldCompass, oldFps, oldDetailed, oldHints;
        private static int oldCorner;
        private static float oldTimeScale, oldUiScale;
        private static EnterPlayModeOptions oldReloadOptions;
        private static string fixtureRoot, outputDirectory, capturePath;
        private static EditorWindow gameView;
        private static object sizeGroup;
        private static AuroraGameModeController game;
        private static AuroraIslandCamera camera;
        private static RoadsterIslandDrive driver;
        private static AuroraGameSettings settings;

        public static void RunBatch()
        {
            if (running) throw new InvalidOperationException("HUD visual review is already running.");
            running = true;
            failed = editorSaved = settingsSaved = safeFixture = false;
            outputDirectory = null;
            phase = Phase.Boot;
            Shots.Clear(); Report.Clear(); AddedSizes.Clear(); ResolutionIndices.Clear();
            shotIndex = 0;
            deadline = EditorApplication.timeSinceStartup + 360d;
            try
            {
                fixtureRoot = Path.GetFullPath(Directory.GetParent(Application.dataPath).FullName);
                string source = Environment.GetEnvironmentVariable("AURORA_HUD_SOURCE_ROOT");
                string marker = Path.Combine(fixtureRoot, "AuroraFullAudit.fixture");
                if (string.IsNullOrWhiteSpace(source) && File.Exists(marker)) source = File.ReadAllText(marker).Trim();
                Require(!string.IsNullOrWhiteSpace(source), "Supply AuroraFullAudit.fixture or AURORA_HUD_SOURCE_ROOT to protect the original project.");
                source = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                Require(!Within(fixtureRoot, source), "Run only in a separate disposable project fixture.");
                safeFixture = true;
                string requested = Environment.GetEnvironmentVariable("AURORA_HUD_OUTPUT");
                string baseOutput = Path.GetFullPath(string.IsNullOrWhiteSpace(requested)
                    ? Path.Combine(fixtureRoot, "AuroraHudVisualReview") : requested);
                Require(Within(baseOutput, fixtureRoot) && !Within(baseOutput, Application.dataPath),
                    "All review outputs must stay inside the external fixture, outside Assets.");
                outputDirectory = Path.Combine(baseOutput, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(outputDirectory);
                Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Start the review in Edit Mode.");
                AuroraHudLayoutRegression.Run();
                Report.Add("PASS: pure HUD layout/status regression.");
                Report.Add("Actual GameView/IMGUI captures; frozen telemetry is seeded only in this disposable fixture, not a race simulation test.");
                BuildShots();

                oldReloadEnabled = EditorSettings.enterPlayModeOptionsEnabled;
                oldReloadOptions = EditorSettings.enterPlayModeOptions;
                oldRunInBackground = Application.runInBackground;
                oldTimeScale = Time.timeScale;
                oldPaused = EditorApplication.isPaused;
                editorSaved = true;
                // Preserve this editor-only update delegate across Play Mode without a startup hook or runtime component.
                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
                Application.runInBackground = true;
                EditorApplication.isPaused = false;
                PrepareGameView();
                EditorApplication.update += Advance;
                EditorApplication.playModeStateChanged += PlayModeChanged;
                Application.logMessageReceived += OnLog;
                phase = Phase.Boot;
                EditorSceneManager.OpenScene("Assets/01_Canh/MainScene.unity", OpenSceneMode.Single);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Finish(error); }
        }

        private static void BuildShots()
        {
            Shots.Add(new Shot { Name = "free-roam", Mode = AuroraPlayMode.FreeRoam });
            Shots.Add(new Shot { Name = "free-roam-narrow-notices", Mode = AuroraPlayMode.FreeRoam, Narrow = true, Notices = true });
            Shots.Add(new Shot { Name = "free-roam-compass-off", Mode = AuroraPlayMode.FreeRoam, Compass = false });
            foreach (AuroraPlayMode mode in new[] { AuroraPlayMode.RaceCircuit, AuroraPlayMode.RaceDirtPass, AuroraPlayMode.RaceStreet })
            {
                Shots.Add(new Shot { Name = mode + "-countdown", Mode = mode, Countdown = true });
                Shots.Add(new Shot { Name = mode + "-active", Mode = mode });
                Shots.Add(new Shot { Name = mode + "-compass-off", Mode = mode, Compass = false });
                Shots.Add(new Shot { Name = mode + "-narrow-notices", Mode = mode, Narrow = true, Notices = true });
            }
            Shots.Add(new Shot { Name = "race-results", Mode = AuroraPlayMode.RaceCircuit, Results = true });
        }

        private static void Advance()
        {
            if (!running) return;
            try
            {
                double now = EditorApplication.timeSinceStartup;
                if (now > deadline) throw new TimeoutException("HUD visual review exceeded its 360-second wall-clock limit.");
                if (phase == Phase.Exit)
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode) Complete();
                    else if (now > stageDeadline) Complete();
                    return;
                }
                if (gameView != null) { gameView.Focus(); gameView.Repaint(); }
                EditorApplication.QueuePlayerLoopUpdate();
                switch (phase)
                {
                    case Phase.Boot:
                        if (!EditorApplication.isPlaying || SceneManager.GetActiveScene().name != "AuroraIsland") return;
                        game = Object.FindAnyObjectByType<AuroraGameModeController>();
                        camera = Object.FindAnyObjectByType<AuroraIslandCamera>();
                        driver = game != null ? Read(game, "driver") as RoadsterIslandDrive : null;
                        if (game == null || camera == null || driver == null) return;
                        settings = AuroraGameSettings.Instance;
                        oldCompass = settings.ShowCompass; oldFps = settings.ShowFps;
                        oldDetailed = settings.ShowDetailedMetrics; oldCorner = settings.FpsCorner;
                        oldUiScale = settings.UiScale; oldHints = settings.ShowControlHints;
                        settingsSaved = true;
                        phase = Phase.Configure;
                        break;
                    case Phase.Configure:
                        if (shotIndex >= Shots.Count) { CheckResultActions(); Finish(null); return; }
                        Configure(Shots[shotIndex]);
                        phase = Phase.Settle;
                        renderStart = Time.renderedFrameCount;
                        stageDeadline = now + 25d;
                        break;
                    case Phase.Settle:
                        Shot shot = Shots[shotIndex];
                        if (Time.renderedFrameCount - renderStart < 8 || Screen.width != (shot.Narrow ? 640 : 1280) ||
                            Screen.height != (shot.Narrow ? 360 : 720))
                        {
                            Require(now <= stageDeadline, "GameView did not render/resize. Retry without -batchmode; do not use -nographics.");
                            return;
                        }
                        capturePath = Path.Combine(outputDirectory, (shotIndex + 1).ToString("00") + "-" + shot.Name + ".png");
                        ScreenCapture.CaptureScreenshot(capturePath);
                        renderStart = Time.renderedFrameCount;
                        stageDeadline = now + 20d;
                        phase = Phase.Capture;
                        break;
                    case Phase.Capture:
                        if (Time.renderedFrameCount - renderStart < 3 || !File.Exists(capturePath) || new FileInfo(capturePath).Length < 100)
                        {
                            Require(now <= stageDeadline, "No rendered PNG. Add com.unity.modules.screencapture and retry in a visible focused GameView without -batchmode.");
                            return;
                        }
                        ValidatePng(Shots[shotIndex]);
                        shotIndex++;
                        phase = Phase.Configure;
                        break;
                }
            }
            catch (Exception error) { Finish(error); }
        }

        private static void Configure(Shot shot)
        {
            AuroraSettingsOverlay.Close();
            camera.CloseNavigationMap();
            Time.timeScale = 0f;
            settings.UiScale = 1f;
            settings.ShowCompass = shot.Compass;
            settings.ShowFps = true;
            settings.ShowDetailedMetrics = shot.Narrow;
            settings.FpsCorner = shot.Narrow ? 1 : 0;
            settings.ShowControlHints = true;
            SelectResolution(shot.Narrow ? 640 : 1280, shot.Narrow ? 360 : 720);
            game.StartMode(shot.Mode);
            Require(game.Mode == shot.Mode, "Mode selection did not enter " + shot.Mode);
            Write(camera, "cameraToastLabel", "Bám đuôi");
            Write(camera, "cameraToastTimer", shot.Notices ? 1000f : 0f);
            Write(driver, "RecoveryBlocked", shot.Notices);
            if (shot.Mode == AuroraPlayMode.FreeRoam) return;
            object race = Read(game, "race");
            Require(race != null, "Selected race must own telemetry.");
            Write(race, "Countdown", shot.Countdown ? 3f : 0f);
            Write(race, "Elapsed", shot.Countdown ? 0f : 65.25f);
            Write(race, "playerDistance", shot.Countdown ? -4f : (float)Read(race, "length") * .42f);
            if (!shot.Results) return;
            Write(race, "finishTime", 65.25f);
            Write(race, "playerFinishPosition", 1);
            Array rivals = (Array)Read(race, "rivals");
            var times = new float[rivals.Length];
            for (int i = 0; i < times.Length; i++) times[i] = 66f + i;
            object standings = race.GetType().GetMethod("BuildStandings", Members).Invoke(null, new object[] { 65.25f, times });
            Write(race, "resultStandings", standings);
            Write(race, "resultsReady", true);
            Write(game, "showRaceResults", true);
        }

        private static void CheckResultActions()
        {
            object finished = Read(game, "race");
            Require((bool)Read(game, "showRaceResults"), "Results modal must still be open before replay.");
            game.RestartActiveMode(); // Same public callback used by the existing Đua lại button.
            Require(game.Mode == AuroraPlayMode.RaceCircuit && !ReferenceEquals(finished, Read(game, "race")) &&
                !(bool)Read(game, "showRaceResults"), "Replay action must replace the session and close results.");
            game.OpenLobby(); // Same public callback used by the existing Về sảnh button.
            Require(game.Mode == AuroraPlayMode.Lobby && Read(game, "race") == null, "Lobby action must dispose the race.");
            Report.Add("PASS: real StartMode, results replay and return-to-lobby callbacks (no mouse-input simulation claim).");
        }

        private static void ValidatePng(Shot shot)
        {
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Require(image.LoadImage(File.ReadAllBytes(capturePath)), "Screenshot PNG must decode.");
                Require(image.width == (shot.Narrow ? 640 : 1280) && image.height == (shot.Narrow ? 360 : 720), "Screenshot dimensions must match GameView.");
                Color32[] pixels = image.GetPixels32();
                Require(HasVariation(pixels, image.width, image.height, new Rect(0f, 0f, image.width, image.height)), "Screenshot must contain nonuniform rendered pixels.");
                var layout = AuroraIslandCamera.ComputeDriveTopHudLayout(image.width, image.height, shot.Mode,
                    shot.Compass, true, shot.Narrow, shot.Narrow ? 1 : 0, shot.Notices, shot.Notices);
                if (layout.Panel.height > 0f && !shot.Results)
                    Require(HasVariation(pixels, image.width, image.height, layout.Panel), "Top HUD region must contain rendered detail.");
                Report.Add("PASS: " + Path.GetFileName(capturePath) + " " + image.width + "x" + image.height +
                    " compass=" + shot.Compass + " countdown=" + shot.Countdown + " notices=" + shot.Notices);
            }
            finally { Object.DestroyImmediate(image); }
        }

        private static bool HasVariation(Color32[] pixels, int width, int height, Rect topRect)
        {
            int x0 = Mathf.Clamp((int)topRect.x, 0, width - 1), x1 = Mathf.Clamp((int)topRect.xMax, x0 + 1, width);
            int y0 = Mathf.Clamp(height - (int)topRect.yMax, 0, height - 1), y1 = Mathf.Clamp(height - (int)topRect.y, y0 + 1, height);
            Color32 first = pixels[y0 * width + x0];
            for (int y = y0; y < y1; y += Mathf.Max(1, (y1 - y0) / 40))
            for (int x = x0; x < x1; x += Mathf.Max(1, (x1 - x0) / 80))
            {
                Color32 next = pixels[y * width + x];
                if (Math.Abs(next.r - first.r) + Math.Abs(next.g - first.g) + Math.Abs(next.b - first.b) > 30) return true;
            }
            return false;
        }

        private static void PrepareGameView()
        {
            Type viewType = typeof(Editor).Assembly.GetType("UnityEditor.GameView", true);
            createdGameView = Resources.FindObjectsOfTypeAll(viewType).Length == 0;
            gameView = EditorWindow.GetWindow(viewType, false, "Game", true);
            oldSize = (int)Read(gameView, "selectedSizeIndex");
            Type sizesType = typeof(Editor).Assembly.GetType("UnityEditor.GameViewSizes", true);
            object sizes = sizesType.GetProperty("instance", Members | BindingFlags.FlattenHierarchy).GetValue(null);
            object groupType = Read(sizes, "currentGroupType");
            sizeGroup = sizesType.GetMethod("GetGroup", Members).Invoke(sizes, new[] { groupType });
        }

        private static void SelectResolution(int width, int height)
        {
            if (!ResolutionIndices.TryGetValue(width, out int index))
            {
                Assembly assembly = typeof(Editor).Assembly;
                Type sizeType = assembly.GetType("UnityEditor.GameViewSize", true);
                object fixedResolution = Enum.Parse(assembly.GetType("UnityEditor.GameViewSizeType", true), "FixedResolution");
                object size = Activator.CreateInstance(sizeType, Members, null,
                    new object[] { fixedResolution, width, height, "Aurora HUD review " + width }, null);
                index = (int)sizeGroup.GetType().GetMethod("GetTotalCount", Members).Invoke(sizeGroup, null);
                sizeGroup.GetType().GetMethod("AddCustomSize", Members).Invoke(sizeGroup, new[] { size });
                AddedSizes.Add(index);
                ResolutionIndices.Add(width, index);
            }
            gameView.GetType().GetMethod("SizeSelectionCallback", Members).Invoke(gameView, new object[] { index, null });
            gameView.Focus(); gameView.Repaint();
        }

        private static void PlayModeChanged(PlayModeStateChange state)
        {
            if (running && state == PlayModeStateChange.EnteredEditMode && phase != Phase.Exit)
                Finish(new InvalidOperationException("Play Mode exited before HUD captures completed."));
        }

        private static void OnLog(string text, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            string message = text ?? string.Empty;
            string trace = stack ?? string.Empty;
            // Unity 6000.6 may report editor search-index startup failures in a
            // fresh fixture. They are unrelated to the project and do not affect
            // the rendered GameView capture.
            if (trace.Contains("UnityEditor.Search.SearchDatabase") ||
                trace.Contains("UnityEditor.Search.SearchInit")) return;
            // Unity 6000.6 can emit a stale Hierarchy window assertion while the
            // fixture opens MainScene. It is editor UI state, not a project or
            // GameView error; do not turn it into a HUD capture failure.
            if (type == LogType.Assert && message.Contains("manager != NULL") &&
                trace.Contains("Unity.Hierarchy")) return;
            failed = true;
            Report.Add(type + ": " + message + "\n" + trace);
        }

        private static void Finish(Exception error)
        {
            if (!running) return;
            if (error != null) { failed = true; Report.Add("FAIL: " + error); }
            if (phase == Phase.Exit) { Complete(); return; }
            phase = Phase.Exit;
            try
            {
                if (settingsSaved && settings != null)
                {
                    settings.ShowCompass = oldCompass; settings.ShowFps = oldFps;
                    settings.ShowDetailedMetrics = oldDetailed; settings.FpsCorner = oldCorner;
                    settings.UiScale = oldUiScale; settings.ShowControlHints = oldHints;
                }
                if (game != null) game.OpenLobby();
                if (editorSaved) { Time.timeScale = oldTimeScale; Application.runInBackground = oldRunInBackground; }
                if (camera != null) Write(camera, "cameraToastTimer", 0f);
                if (driver != null) Write(driver, "RecoveryBlocked", false);
            }
            catch (Exception cleanup) { failed = true; Report.Add("FAIL: cleanup: " + cleanup); }
            stageDeadline = EditorApplication.timeSinceStartup + 20d;
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
            else Complete();
        }

        private static void Complete()
        {
            if (!running) return;
            running = false;
            EditorApplication.update -= Advance;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            Application.logMessageReceived -= OnLog;
            try
            {
                if (gameView != null && sizeGroup != null)
                {
                    gameView.GetType().GetMethod("SizeSelectionCallback", Members).Invoke(gameView, new object[] { oldSize, null });
                    for (int i = AddedSizes.Count - 1; i >= 0; i--)
                        sizeGroup.GetType().GetMethod("RemoveCustomSize", Members).Invoke(sizeGroup, new object[] { AddedSizes[i] });
                    if (createdGameView) gameView.Close();
                }
                if (editorSaved)
                {
                    EditorSettings.enterPlayModeOptions = oldReloadOptions;
                    EditorSettings.enterPlayModeOptionsEnabled = oldReloadEnabled;
                    EditorApplication.isPaused = oldPaused;
                    Time.timeScale = oldTimeScale;
                    Application.runInBackground = oldRunInBackground;
                }
            }
            catch (Exception cleanup) { failed = true; Report.Add("FAIL: editor cleanup: " + cleanup); }
            Report.Insert(0, failed ? "Outcome: FAILED" : "Outcome: PASS");
            Report.Add("Captured PNGs: " + shotIndex + "/" + Shots.Count + "; directory: " + outputDirectory);
            if (!string.IsNullOrEmpty(outputDirectory)) File.WriteAllLines(Path.Combine(outputDirectory, "AuroraHudVisualReview.txt"), Report);
            if (safeFixture) File.WriteAllLines(Path.Combine(fixtureRoot, "AuroraHudVisualReview.txt"), Report);
            Debug.Log(string.Join("\n", Report));
            EditorApplication.Exit(failed ? 1 : 0);
        }

        private static object Read(object target, string name)
        {
            Type type = target.GetType();
            PropertyInfo property = type.GetProperty(name, Members);
            return property != null ? property.GetValue(target) : type.GetField(name, Members).GetValue(target);
        }

        private static void Write(object target, string name, object value)
        {
            Type type = target.GetType();
            PropertyInfo property = type.GetProperty(name, Members);
            if (property != null) property.GetSetMethod(true).Invoke(target, new[] { value });
            else type.GetField(name, Members).SetValue(target, value);
        }

        private static bool Within(string candidate, string parent)
        {
            candidate = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            parent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return candidate.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
