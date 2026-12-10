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
            public bool Compass = true, Mirrors = true, Countdown, Narrow, Notices, Results;
            public int FpsCorner;
            public float SpeedKmh;
            public string WalkPhase;
            public AuroraGameSettings.WeatherMode? Weather;
            public float Hours;
            public bool Cockpit, WindshieldRain = true;
            public bool NpcGait;
            public bool Portrait;
            public bool Photo;
            public bool HidePhotoUi;
            public bool? RotateMinimap;
            public float? HeadingDeg;
            public float UiScale = 1f;
            public float RenderScale = 1f;
            public int Width => Portrait ? 360 : Narrow ? 640 : 1280;
            public int Height => Portrait ? 640 : Narrow ? 360 : 720;
        }

        private static readonly List<Shot> Shots = new List<Shot>();
        private static readonly List<string> Report = new List<string>();
        private static readonly List<int> AddedSizes = new List<int>();
        private static readonly Dictionary<int, int> ResolutionIndices = new Dictionary<int, int>();
        private static Phase phase;
        private static double deadline, stageDeadline, shotStarted;
        private static int shotIndex, renderStart, oldSize;
        private static bool running, failed, editorSaved, settingsSaved, createdGameView, safeFixture;
        private static bool oldReloadEnabled, oldRunInBackground, oldPaused, oldCompass, oldFps, oldDetailed, oldHints, oldMirrors, oldMinimapRotate;
        private static int oldCorner;
        private static float oldTimeScale, oldUiScale, oldRenderScale;
        private static EnterPlayModeOptions oldReloadOptions;
        private static string fixtureRoot, outputDirectory, capturePath;
        private static EditorWindow gameView;
        private static object sizeGroup;
        private static AuroraGameModeController game;
        private static AuroraIslandCamera camera;
        private static RoadsterIslandDrive driver;
        private static AuroraGameSettings settings;
        private static object observedPedestrian;
        private static bool weatherReview, lobbyReview, terrainReview, oldDynamicTime, oldWindshieldRain, oldWeatherFlashes;
        private static float oldHours;
        private static AuroraGameSettings.WeatherMode oldWeather;
        private static AuroraGameSettings.CameraMode oldDriveCamera;
        private static AuroraGameSettings.PhotoCaptureResolution oldPhotoResolution;
        private static bool oldPhotoGrid;
        private static string ReviewName => terrainReview ? "AuroraTerrainVisualReview" : weatherReview ? "AuroraWeatherVisualReview" : lobbyReview ? "AuroraLobbyVisualReview" : "AuroraHudVisualReview";

        public static void RunBatch()
        {
            if (running) throw new InvalidOperationException("HUD visual review is already running.");
            running = true;
            weatherReview = Array.IndexOf(Environment.GetCommandLineArgs(), "-aurora-weather-review") >= 0;
            terrainReview = Array.IndexOf(Environment.GetCommandLineArgs(), "-aurora-terrain-review") >= 0;
            lobbyReview = Array.IndexOf(Environment.GetCommandLineArgs(), "-aurora-lobby-review") >= 0;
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
                    ? Path.Combine(fixtureRoot, ReviewName) : requested);
                Require(Within(baseOutput, fixtureRoot) && !Within(baseOutput, Application.dataPath),
                    "All review outputs must stay inside the external fixture, outside Assets.");
                outputDirectory = Path.Combine(baseOutput, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(outputDirectory);
                Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Start the review in Edit Mode.");
                if (terrainReview) CheckModePickerLayout();
                else if (weatherReview) CheckWeatherSimulation();
                else if (lobbyReview) CheckLobbyLayoutAndGait();
                else
                {
                    AuroraHudLayoutRegression.Run();
                    Report.Add("PASS: pure HUD layout/status regression.");
                    Report.Add("Actual GameView/IMGUI captures; frozen telemetry is seeded only in this disposable fixture, not a race simulation test.");
                }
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
            if (terrainReview)
            {
                Shots.Add(new Shot { Name = "terrain-cards-1280x720", Mode = AuroraPlayMode.ModeSelect });
                Shots.Add(new Shot { Name = "terrain-cards-640x360", Mode = AuroraPlayMode.ModeSelect, Narrow = true });
                Shots.Add(new Shot { Name = "terrain-cards-360x640", Mode = AuroraPlayMode.ModeSelect, Portrait = true });
                return;
            }
            if (weatherReview)
            {
                AddWeatherShot("clear-noon", AuroraGameSettings.WeatherMode.Clear, 12f);
                AddWeatherShot("cloudy-late-afternoon", AuroraGameSettings.WeatherMode.Cloudy, 17.4f);
                AddWeatherShot("mist-at-dawn", AuroraGameSettings.WeatherMode.Foggy, 6.6f);
                AddWeatherShot("rain-on-the-road", AuroraGameSettings.WeatherMode.Rain, 11.5f);
                AddWeatherShot("storm-from-cockpit", AuroraGameSettings.WeatherMode.Storm, 11.5f, true);
                AddWeatherShot("storm-with-windshield-rain-off", AuroraGameSettings.WeatherMode.Storm, 11.5f, true, false);
                AddWeatherShot("clear-night", AuroraGameSettings.WeatherMode.Clear, .2f);
                return;
            }
            if (lobbyReview)
            {
                foreach (bool narrow in new[] { false, true })
                {
                    string suffix = narrow ? "-640x360" : "-1280x720";
                    Shots.Add(new Shot { Name = "car-cards" + suffix, Mode = AuroraPlayMode.CarSelect, Narrow = narrow });
                    Shots.Add(new Shot { Name = "play-modes" + suffix, Mode = AuroraPlayMode.ModeSelect, Narrow = narrow });
                    Shots.Add(new Shot { Name = "driver-cards" + suffix, Mode = AuroraPlayMode.DriverSelect, Narrow = narrow });
                }
                Shots.Add(new Shot { Name = "play-modes-360x640", Mode = AuroraPlayMode.ModeSelect, Portrait = true });
                Shots.Add(new Shot { Name = "pedestrian-gait", Mode = AuroraPlayMode.FreeRoam, NpcGait = true });
                return;
            }
            Shots.Add(new Shot { Name = "free-roam-scale-70", Mode = AuroraPlayMode.FreeRoam, RenderScale = .7f });
            Shots.Add(new Shot { Name = "free-roam-scale-85", Mode = AuroraPlayMode.FreeRoam, RenderScale = .85f, Narrow = true });
            Shots.Add(new Shot { Name = "free-roam", Mode = AuroraPlayMode.FreeRoam, SpeedKmh = 258f });
            Shots.Add(new Shot { Name = "flycam-1280x720", Mode = AuroraPlayMode.FreeRoam, Photo = true });
            Shots.Add(new Shot { Name = "flycam-360x640", Mode = AuroraPlayMode.FreeRoam, Photo = true, Portrait = true, RenderScale = .70f });
            Shots.Add(new Shot { Name = "flycam-clean-preview", Mode = AuroraPlayMode.FreeRoam, Photo = true, Portrait = true, HidePhotoUi = true });
            Shots.Add(new Shot { Name = "free-roam-minimap-rotate-87", Mode = AuroraPlayMode.FreeRoam, RotateMinimap = true, HeadingDeg = 87f, UiScale = 1.2f });
            Shots.Add(new Shot { Name = "free-roam-minimap-northup-87", Mode = AuroraPlayMode.FreeRoam, RotateMinimap = false, HeadingDeg = 87f, UiScale = 1.2f });
            Shots.Add(new Shot { Name = "free-roam-minimap-rotate-narrow", Mode = AuroraPlayMode.FreeRoam, RotateMinimap = true, HeadingDeg = 87f, Narrow = true });
            Shots.Add(new Shot { Name = "free-roam-mirrors-off", Mode = AuroraPlayMode.FreeRoam, Mirrors = false, Narrow = true });
            Shots.Add(new Shot { Name = "free-roam-narrow-notices", Mode = AuroraPlayMode.FreeRoam, Narrow = true, Notices = true, FpsCorner = 3, SpeedKmh = 186f });
            Shots.Add(new Shot { Name = "free-roam-compass-off", Mode = AuroraPlayMode.FreeRoam, Compass = false });
            Shots.Add(new Shot { Name = "driver-door-open", Mode = AuroraPlayMode.FreeRoam, WalkPhase = "Exiting" });
            Shots.Add(new Shot { Name = "explore-on-foot", Mode = AuroraPlayMode.FreeRoam, WalkPhase = "Walking" });
            foreach (AuroraPlayMode mode in new[] { AuroraPlayMode.RaceCircuit, AuroraPlayMode.RaceDirtPass, AuroraPlayMode.RaceStreet })
            {
                Shots.Add(new Shot { Name = mode + "-countdown", Mode = mode, Countdown = true });
                Shots.Add(new Shot { Name = mode + "-active", Mode = mode });
                Shots.Add(new Shot { Name = mode + "-compass-off", Mode = mode, Compass = false });
                Shots.Add(new Shot { Name = mode + "-narrow-notices", Mode = mode, Narrow = true, Notices = true, FpsCorner = 1 });
            }
            Shots.Add(new Shot { Name = "race-results", Mode = AuroraPlayMode.RaceCircuit, Results = true });
        }

        private static void AddWeatherShot(string name, AuroraGameSettings.WeatherMode weather, float hours, bool cockpit = false, bool windshieldRain = true)
        {
            Shots.Add(new Shot { Name = name, Mode = AuroraPlayMode.FreeRoam, Mirrors = false, Weather = weather, Hours = hours,
                Cockpit = cockpit, WindshieldRain = windshieldRain });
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
                        oldRenderScale = settings.RenderScale;
                        oldMirrors = settings.ShowSideMirrors; oldMinimapRotate = settings.MinimapRotateWithCar;
                        oldWeather = settings.Weather; oldHours = settings.TimeOfDayHours;
                        oldDynamicTime = settings.DynamicTimeCycle; oldDriveCamera = settings.DriveCamera;
                        oldWindshieldRain = settings.WindshieldRain; oldWeatherFlashes = settings.WeatherFlashes;
                        oldPhotoResolution = settings.PhotoResolution; oldPhotoGrid = settings.PhotoCompositionGrid;
                        settingsSaved = true;
                        phase = Phase.Configure;
                        break;
                    case Phase.Configure:
                        if (shotIndex >= Shots.Count)
                        {
                            if (lobbyReview || terrainReview) CheckLobbyActions();
                            else if (!weatherReview) CheckResultActions();
                            Finish(null);
                            return;
                        }
                        Configure(Shots[shotIndex]);
                        phase = Phase.Settle;
                        renderStart = Time.renderedFrameCount;
                        shotStarted = now;
                        stageDeadline = now + 25d;
                        break;
                    case Phase.Settle:
                        Shot shot = Shots[shotIndex];
                        if (shot.Weather.HasValue && now - shotStarted < 7d) return;
                        if (shot.NpcGait)
                        {
                            if (now - shotStarted < .8d) return;
                            PointCameraAtPedestrian();
                            if ((float)Read(Read(observedPedestrian, "visuals"), "footContactWeight") <= .6f)
                            {
                                Require(now <= stageDeadline, "The nearby NPC did not engage detailed foot contact.");
                                return;
                            }
                        }
                        if (shot.WalkPhase != null && Time.timeScale > 0f)
                        {
                            object walk = Read(camera, "walkaround");
                            bool reachedPhase = Read(walk, "phase").ToString() == shot.WalkPhase;
                            if (reachedPhase && (shot.WalkPhase != "Exiting" || (float)Read(walk, "elapsed") >= .19f))
                            {
                                Write(walk, "snapCamera", true);
                                Time.timeScale = 0f;
                                renderStart = Time.renderedFrameCount;
                            }
                            else
                            {
                                if (now > stageDeadline) throw new TimeoutException("Walking capture did not reach " + shot.WalkPhase);
                                return;
                            }
                        }
                        if (Time.renderedFrameCount - renderStart < 8 || Screen.width != shot.Width || Screen.height != shot.Height)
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
            if (!Mathf.Approximately(settings.RenderScale, shot.RenderScale))
            {
                settings.RenderScale = shot.RenderScale;
                settings.ApplyAll();
            }
            if (lobbyReview || terrainReview)
            {
                ConfigureLobbyShot(shot);
                return;
            }
            if (shot.Weather.HasValue)
            {
                settings.ShowFps = false;
                settings.ShowControlHints = false;
                settings.ShowSideMirrors = false;
                settings.DynamicTimeCycle = false;
                settings.WindshieldRain = shot.WindshieldRain;
                settings.WeatherFlashes = false;
                settings.TimeOfDayHours = shot.Hours;
                settings.Weather = shot.Weather.Value;
                settings.DriveCamera = shot.Cockpit ? AuroraGameSettings.CameraMode.Cockpit : AuroraGameSettings.CameraMode.Rear;
                SelectResolution(1280, 720);
                game.StartMode(shot.Mode);
                settings.ApplyAll();
                Time.timeScale = 1f;
                return;
            }
            Time.timeScale = 0f;
            settings.UiScale = shot.UiScale;
            settings.ShowCompass = shot.Compass;
            settings.ShowFps = true;
            settings.ShowDetailedMetrics = shot.Narrow;
            settings.FpsCorner = shot.FpsCorner;
            settings.ShowControlHints = true;
            if (shot.RotateMinimap.HasValue) settings.MinimapRotateWithCar = shot.RotateMinimap.Value;
            if (settings.ShowSideMirrors != shot.Mirrors)
            {
                settings.ShowSideMirrors = shot.Mirrors;
                settings.ApplyAll();
            }
            SelectResolution(shot.Width, shot.Height);
            game.StartMode(shot.Mode);
            Require(game.Mode == shot.Mode, "Mode selection did not enter " + shot.Mode);
            if (shot.Photo)
            {
                settings.PhotoResolution = AuroraGameSettings.PhotoCaptureResolution.FullHd;
                settings.PhotoCompositionGrid = true;
                object photo = Read(camera, "photoMode");
                Require((bool)Call(photo, "TryEnter"), "Flycam opens in Free Roam.");
                Write(photo, "hideInterface", shot.HidePhotoUi);
                return;
            }
            if (shot.HeadingDeg.HasValue)
            {
                Vector3 fwd = Quaternion.Euler(0f, shot.HeadingDeg.Value, 0f) * Vector3.forward;
                driver.TeleportToPose(driver.transform.position, fwd);
            }
            if (shot.SpeedKmh > 0f)
            {
                driver.GetComponent<Rigidbody>().linearVelocity = driver.transform.forward * (shot.SpeedKmh / 3.6f);
                Require(Mathf.Approximately(driver.SpeedKmh, shot.SpeedKmh), "Capture must display a three-digit speed.");
            }
            Write(camera, "cameraToastLabel", "Bám đuôi");
            Write(camera, "cameraToastTimer", shot.Notices ? 1000f : 0f);
            Write(driver, "RecoveryBlocked", shot.Notices);
            if (shot.WalkPhase != null)
            {
                object walk = Read(camera, "walkaround");
                Require((bool)walk.GetType().GetMethod("Interact", Members).Invoke(walk, null),
                    "The bay-side start must allow getting out for the walking capture: " + Read(walk, "feedback"));
                Time.timeScale = 1f;
            }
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

        private static object Call(object target, string method, params object[] parameters) =>
            target.GetType().GetMethod(method, Members).Invoke(target, parameters);

        private static void ConfigureLobbyShot(Shot shot)
        {
            game.OpenLobby();
            settings.UiScale = 1f;
            settings.ShowFps = false;
            settings.ShowControlHints = false;
            settings.ShowSideMirrors = false;
            settings.ApplyAll();
            Time.timeScale = 1f;
            SelectResolution(shot.Width, shot.Height);
            switch (shot.Mode)
            {
                case AuroraPlayMode.CarSelect: Call(game, "OpenCarSelect"); break;
                case AuroraPlayMode.ModeSelect: game.OpenModeSelect(); break;
                case AuroraPlayMode.DriverSelect:
                    game.OpenModeSelect();
                    Call(game, "OpenDriverSelect", AuroraPlayMode.FreeRoam);
                    break;
                case AuroraPlayMode.FreeRoam:
                    observedPedestrian = null;
                    game.StartMode(AuroraPlayMode.FreeRoam);
                    break;
            }
            Require(game.Mode == shot.Mode, "The normal game controller must enter " + shot.Mode);
        }

        private static void PointCameraAtPedestrian()
        {
            if (observedPedestrian == null)
            {
                float nearest = float.PositiveInfinity;
                var traffic = Object.FindAnyObjectByType<AuroraStreetTraffic>();
                Require(traffic != null, "Free roam must have a street traffic controller.");
                foreach (object actor in (System.Collections.IEnumerable)Read(traffic, "actors"))
                {
                    if (!(bool)Read(Read(actor, "lane"), "walking") || (float)Read(actor, "speed") < .55f) continue;
                    var root = (Transform)Read(actor, "root");
                    float distance = (root.position - driver.transform.position).sqrMagnitude;
                    if (!root.gameObject.activeInHierarchy || distance >= nearest) continue;
                    nearest = distance;
                    observedPedestrian = actor;
                }
                Require(observedPedestrian != null, "Free roam must have an active, moving pedestrian.");
                camera.enabled = false;
            }
            var target = (Transform)Read(observedPedestrian, "root");
            Vector3 eye = target.position + target.right * 2.3f + target.forward * 2.5f + Vector3.up * 1.22f;
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target.position + Vector3.up * .93f - eye));
        }

        private static void ValidateLobbyPng(Shot shot, int width, int height)
        {
            if (shot.Mode == AuroraPlayMode.CarSelect || shot.Mode == AuroraPlayMode.DriverSelect)
            {
                bool cars = shot.Mode == AuroraPlayMode.CarSelect;
                object preview = Read(game, cars ? "carPreview" : "driverPreview");
                var photos = (Texture2D[])Read(preview, cars ? "frames" : "portraits");
                Require(photos.Length == (cars ? 5 : 3), "Every selectable model has a card.");
                Require((GameObject)Read(preview, "root") == null, "The temporary photo studio must be gone after capture.");
                for (int i = 0; i < photos.Length; i++)
                {
                    Texture2D photo = photos[i];
                    Call(preview, "Render");
                    Require(photo != null && !photo.isReadable && ReferenceEquals(photo, photos[i]),
                        "Each model retains one immutable Texture2D across subsequent updates.");
                }
            }
            else if (shot.Mode == AuroraPlayMode.ModeSelect)
            {
                Require((Vector2)Read(game, "modeSelectScroll") == Vector2.zero, "Four modes fit in this GameView without scrolling.");
                var previews = (Texture2D[])Read(game, "modePreviews");
                Require(previews != null && previews.Length == 4, "The terrain picker loads all four actual scene photos.");
                foreach (Texture2D preview in previews)
                    Require(preview != null && preview.width == 960 && preview.height == 540 && !preview.isReadable,
                        "Each terrain card uses a cached, correctly imported 960x540 photo.");
            }
            else if (shot.NpcGait)
            {
                Require((bool)Read(observedPedestrian, "posing") && (float)Read(observedPedestrian, "speed") > .25f,
                    "The normal street-traffic loop animates a moving NPC in Play Mode.");
                Require((float)Read(Read(observedPedestrian, "visuals"), "footContactWeight") > .6f,
                    "A nearby pedestrian uses the detailed contact pose.");
            }
            Report.Add("PASS: " + Path.GetFileName(capturePath) + " " + width + "x" + height);
        }

        private static void CheckLobbyActions()
        {
            camera.enabled = true;
            game.OpenLobby();
            int chosenVehicle = (driver.VehicleModelIndex + 1) % 5;
            Call(game, "OpenCarSelect");
            Call(game, "SelectCar", chosenVehicle);
            Require(driver.VehicleModelIndex == chosenVehicle && game.Mode == AuroraPlayMode.ModeSelect, "Car selection applies the model and opens the mode picker.");
            Require(game.CloseModeSelectIfOpen() && game.Mode == AuroraPlayMode.CarSelect, "Back from the mode picker restores car selection.");
            Call(game, "SelectCar", chosenVehicle);
            Call(game, "OpenDriverSelect", AuroraPlayMode.FreeRoam);
            Require(game.CloseModeSelectIfOpen() && game.Mode == AuroraPlayMode.ModeSelect, "Back from the driver picker restores the mode picker.");
            int chosenDriver = (PlayerPrefs.GetInt("Aurora.DriverProfile", 0) + 1) % 3;
            Call(game, "OpenDriverSelect", AuroraPlayMode.RaceCircuit);
            Call(game, "SelectDriverAndStart", chosenDriver);
            Require(game.Mode == AuroraPlayMode.RaceCircuit && PlayerPrefs.GetInt("Aurora.DriverProfile") == chosenDriver,
                "Choosing a driver loads the avatar, remembers it and starts the selected race.");
            Report.Add("PASS: production car, mode, driver, Back, and race-start callbacks.");
        }

        private static void ValidatePng(Shot shot)
        {
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Require(image.LoadImage(File.ReadAllBytes(capturePath)), "Screenshot PNG must decode.");
                Require(image.width == shot.Width && image.height == shot.Height, "Screenshot dimensions must match GameView.");
                Color32[] pixels = image.GetPixels32();
                Require(HasVariation(pixels, image.width, image.height, new Rect(0f, 0f, image.width, image.height)), "Screenshot must contain nonuniform rendered pixels.");
                if (shot.Weather.HasValue)
                {
                    ValidateWeather(shot);
                    return;
                }
                if (lobbyReview || terrainReview)
                {
                    ValidateLobbyPng(shot, image.width, image.height);
                    return;
                }
                if (shot.Photo)
                {
                    ValidatePhotoPreview(shot, pixels);
                    return;
                }
                ValidateRenderScale(shot, pixels);
                var layout = AuroraIslandCamera.ComputeDriveTopHudLayout(image.width, image.height, shot.Mode,
                    shot.Compass, true, shot.Narrow, shot.FpsCorner, shot.Notices, shot.Notices);
                if (layout.Panel.height > 0f && !shot.Results)
                    Require(HasVariation(pixels, image.width, image.height, layout.Panel), "Top HUD region must contain rendered detail.");
                if (!shot.Results && shot.Mirrors && shot.WalkPhase == null)
                {
                    var lower = AuroraIslandCamera.ComputeDriveLowerHudLayout(image.width, image.height, layout, shot.FpsCorner);
                    object mirrors = Read(camera, "sideMirrors");
                    var left = Read(mirrors, "left") as RenderTexture;
                    var right = Read(mirrors, "right") as RenderTexture;
                    Require(left != null && right != null && left != right && left.IsCreated() && right.IsCreated(),
                        "Driving must produce two separate mirror images.");
                    foreach (Rect frame in new[] { lower.LeftMirror, lower.RightMirror })
                    {
                        var lens = new Rect((frame.x + 6f) * lower.Scale, (frame.y + 6f) * lower.Scale,
                            (frame.width - 12f) * lower.Scale, (frame.height - 12f) * lower.Scale);
                        Require(HasVariation(pixels, image.width, image.height, lens), "Each mirror lens must contain rendered detail.");
                    }
                }
                else
                {
                    object mirrors = Read(camera, "sideMirrors");
                    Require(!(bool)Read(mirrors, "visible"), "Mirrors stay hidden when disabled or showing results.");
                    if (!shot.Mirrors)
                        Require(Read(mirrors, "camera") == null && Read(mirrors, "left") == null && Read(mirrors, "right") == null,
                            "Disabling mirrors releases their camera and both render targets.");
                }
                Report.Add("PASS: " + Path.GetFileName(capturePath) + " " + image.width + "x" + image.height +
                    " compass=" + shot.Compass + " countdown=" + shot.Countdown + " notices=" + shot.Notices);
            }
            finally { Object.DestroyImmediate(image); }
        }

        private static void ValidatePhotoPreview(Shot shot, Color32[] pixels)
        {
            Camera main = Camera.main;
            Require(AuroraPhotoMode.IsAnyActive && Mathf.Approximately(main.aspect, 16f / 9f),
                "Flycam uses the selected photo aspect in GameView.");
            Require(main.targetTexture == null && Read(main.GetComponent<AuroraScreenFX>(), "scaledSceneRT") == null,
                "The flycam composition keeps its exact viewport even at a lower in-game render scale.");
            if (shot.Portrait)
            {
                float expectedViewHeight = shot.Width / (16f / 9f);
                Require(Mathf.Abs(main.rect.height * shot.Height - expectedViewHeight) < 1f,
                    "The portrait screenshot has the centered 16:9 preview crop.");
                Color32 bar = pixels[shot.Width * (shot.Height - 5) + shot.Width - 4];
                Require(bar.r < 8 && bar.g < 8 && bar.b < 8, "The area outside the portrait composition is masked.");
                if (shot.HidePhotoUi)
                {
                    Color32 panelLocation = pixels[shot.Width * (shot.Height - 48) + 45];
                    Require(panelLocation.r < 8 && panelLocation.g < 8 && panelLocation.b < 8,
                        "Clean flycam preview hides the control panel.");
                }
            }
            Require(HasVariation(pixels, shot.Width, shot.Height,
                new Rect(shot.Width * .25f, shot.Height * .43f, shot.Width * .5f, shot.Height * .13f)),
                "The photo preview contains the rendered world.");
            Report.Add("PASS: " + Path.GetFileName(capturePath) + " flycam crop and UI state.");
        }

        private static void ValidateRenderScale(Shot shot, Color32[] screenPixels)
        {
            Camera main = Camera.main;
            var target = Read(main.GetComponent<AuroraScreenFX>(), "scaledSceneRT") as RenderTexture;
            Require(main.targetTexture == null, "A rendered frame must release the main camera's temporary target.");
            if (Mathf.Approximately(shot.RenderScale, 1f))
            {
                Require(target == null, "Native resolution must release any previous scaled target.");
                return;
            }

            int width = Mathf.RoundToInt(shot.Width * shot.RenderScale);
            int height = Mathf.RoundToInt(shot.Height * shot.RenderScale);
            Require(target != null && target.IsCreated() && target.width == width && target.height == height,
                "Render scale must allocate a correctly sized camera target.");
            Require(HasVariation(screenPixels, shot.Width, shot.Height,
                new Rect(shot.Width * .28f, shot.Height * .22f, shot.Width * .44f, shot.Height * .50f)),
                "The center of the scaled GameView must present the world.");
            RenderTexture previous = RenderTexture.active;
            RenderTexture resolved = RenderTexture.GetTemporary(96, 54, 0, RenderTextureFormat.ARGB32);
            var sample = new Texture2D(96, 54, TextureFormat.RGB24, false);
            try
            {
                Graphics.Blit(target, resolved);
                RenderTexture.active = resolved;
                sample.ReadPixels(new Rect(0f, 0f, 96f, 54f), 0, 0);
                Require(HasVariation(sample.GetPixels32(), 96, 54, new Rect(20f, 10f, 56f, 34f)),
                    "The reduced camera target must contain the world the camera rendered.");
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(resolved);
                Object.DestroyImmediate(sample);
            }
            Report.Add($"PASS: render scale {shot.RenderScale:P0} rendered {width}x{height} and presented {shot.Width}x{shot.Height}.");
        }

        private static void CheckWeatherSimulation()
        {
            var root = new GameObject("Weather clock fixture");
            root.SetActive(false);
            try
            {
                var clock = root.AddComponent<AuroraGameSettings>();
                MethodInfo advance = typeof(AuroraGameSettings).GetMethod("AdvanceDayClock", Members);
                clock.DynamicTimeCycle = true;
                clock.DayLengthIndex = 1;
                clock.TimeOfDayHours = 23.99f;
                advance.Invoke(clock, new object[] { 5f });
                Require(Mathf.Abs(clock.TimeOfDayHours - .006667f) < .00002f, "Default clock advances one minute per five seconds and wraps at midnight.");
                clock.DayLengthIndex = 3;
                clock.TimeOfDayHours = 12f;
                advance.Invoke(clock, new object[] { 60f });
                Require(Mathf.Abs(clock.TimeOfDayHours - (12f + 1f / 60f)) < .00002f, "A full-length day advances at real-time speed.");
                clock.DynamicTimeCycle = false;
                advance.Invoke(clock, new object[] { 60f });
                Require(Mathf.Abs(clock.TimeOfDayHours - (12f + 1f / 60f)) < .00002f, "Manual time holds its selected hour.");
                Require(AuroraGameSettings.FormatTimeHours(6.6f) == "06:36" && AuroraGameSettings.FormatTimeHours(17.4f) == "17:24",
                    "Fractional-hour presets display the intended minute.");
            }
            finally { Object.DestroyImmediate(root); }

            Type stateType = typeof(AuroraEnvironmentController).Assembly.GetType("TeslaRoadster.UI.AuroraWeatherState", true);
            object state = Activator.CreateInstance(stateType, true);
            MethodInfo select = stateType.GetMethod("Select", Members);
            MethodInfo step = stateType.GetMethod("Step", Members);
            select.Invoke(state, new object[] { AuroraGameSettings.WeatherMode.Clear });
            select.Invoke(state, new object[] { AuroraGameSettings.WeatherMode.Storm });
            step.Invoke(state, new object[] { 1f, 1f });
            float rain = (float)Read(Read(state, "Current"), "Rain");
            Require(rain > 0f && rain < .5f, "Storm ramps up gradually.");
            step.Invoke(state, new object[] { 4f, 30f });
            Require((float)Read(Read(state, "Current"), "Rain") == 1f && (float)Read(state, "RoadWetness") > .96f,
                "The completed storm saturates the road over time.");
            select.Invoke(state, new object[] { AuroraGameSettings.WeatherMode.Clear });
            step.Invoke(state, new object[] { 5f, 0f });
            float wet = (float)Read(state, "RoadWetness");
            step.Invoke(state, new object[] { 0f, 5f });
            float drying = (float)Read(state, "RoadWetness");
            Require((float)Read(Read(state, "Current"), "Rain") == 0f && wet > drying && drying > .85f,
                "The road stays wet after rain stops and dries gradually.");
            float arrival = (float)stateType.GetMethod("ThunderDelay", Members).Invoke(null, new object[] { 686f });
            Require(Mathf.Abs(arrival - 2f) < .001f, "Thunder delays depend on distance at the speed of sound.");
            Report.Add("PASS: clock rates, midnight wrap, manual hold, continuous rain, road drying and thunder delay.");
        }

        private static void CheckLobbyLayoutAndGait()
        {
            CheckModePickerLayout();

            Type visualType = typeof(AuroraGameModeController).Assembly.GetType("TeslaRoadster.UI.AuroraTravellerVisuals", true);
            var models = new List<GameObject>(Resources.LoadAll<GameObject>("AuroraStreetNPCs"));
            foreach (string name in new[] { "NPC_Duy", "NPC_Khoa", "NPC_Lan" })
                models.Add(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/04_NhanVat/" + name + ".fbx"));
            Require(models.Count >= 15, "The extended roster and the three original NPCs must be included.");
            foreach (GameObject model in models) CheckPedestrianRig(visualType, model);
            Report.Add("PASS: walk contact, swing lift, run blend, frame continuity and idle recovery on " + models.Count + " NPC rigs.");
        }

        private static void CheckModePickerLayout()
        {
            MethodInfo layoutMethod = typeof(AuroraGameModeController).GetMethod("ComputeModePickerLayout", Members);
            foreach (Vector2Int size in new[] { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(640, 360), new Vector2Int(360, 640) })
            {
                object layout = layoutMethod.Invoke(null, new object[] { (float)size.x, (float)size.y });
                Require(!(bool)Read(layout, "RequiresScroll") && (int)Read(layout, "Columns") == 2,
                    "All four terrain cards fit in a 2x2 grid at " + size);
                Rect viewport = (Rect)Read(layout, "Cards");
                for (int i = 0; i < 4; i++)
                {
                    Rect card = (Rect)Call(layout, "Card", i);
                    Require(card.xMin >= 0f && card.yMin >= 0f && card.xMax <= viewport.width + .05f &&
                        card.yMax <= viewport.height + .05f, "Each complete card, including its CTA, fits at " + size);
                }
            }
            foreach (string name in new[] { "Circuit", "Pass", "Street", "Explore" })
                Require(Resources.Load<Texture2D>("AuroraTerrainPreview/" + name) != null, "Terrain photo is present: " + name);
            Report.Add("PASS: four terrain photos and 2x2 layout without scrolling at 1920x1080, 1280x720, 640x360 and 360x640.");
        }

        private static void CheckPedestrianRig(Type type, GameObject prefab)
        {
            Require(prefab != null, "Pedestrian prefab must be present.");
            var root = new GameObject(prefab.name + " gait fixture");
            try
            {
                GameObject model = Object.Instantiate(prefab, root.transform);
                object visual = Activator.CreateInstance(type, Members, null, new object[] { root.transform, model.transform, true }, null);
                Transform foot = Array.Find(model.GetComponentsInChildren<Transform>(), t => t.name == "LeftFoot");
                Require(foot != null, prefab.name + " must bind the left foot.");
                float restHeight = foot.position.y, swingLift = 0f, stanceDrift = 0f;
                int stanceSamples = 0;
                const float dt = 1f / 60f, pace = 1.45f;
                Vector3 previousFoot = foot.position;
                float previousPhase = 0f;
                for (int i = 0; i < 200; i++)
                {
                    float speed = i < 140 ? pace : 3.7f;
                    root.transform.position += Vector3.forward * (speed * dt);
                    Call(visual, "StepHuman", speed * dt, speed, dt, true);
                    float cycle = Mathf.Repeat((float)Read(visual, "phase") / (2f * Mathf.PI) + .25f, 1f);
                    if (i >= 35 && i < 140)
                    {
                        swingLift = Mathf.Max(swingLift, foot.position.y - restHeight);
                        if (cycle > .08f && cycle < .52f && previousPhase > .08f && previousPhase < .52f)
                        {
                            stanceSamples++;
                            stanceDrift += Mathf.Abs(foot.position.z - previousFoot.z);
                        }
                    }
                    Require((foot.position - previousFoot).sqrMagnitude < .20f, prefab.name + " has a discontinuous foot pose.");
                    previousPhase = cycle;
                    previousFoot = foot.position;
                }
                Require(swingLift > .07f && stanceSamples > 16 && stanceDrift / (stanceSamples * dt) < .45f,
                    prefab.name + " needs a visible swing and low stance drift. Measured " + swingLift.ToString("F2") + " m lift, " +
                    (stanceDrift / Mathf.Max(.01f, stanceSamples * dt)).ToString("F2") + " m/s drift.");
                Require((float)Read(visual, "runningBlend") > .9f, prefab.name + " must blend to running pace.");
                for (int i = 0; i < 60; i++) Call(visual, "StepHuman", 0f, 0f, dt, true);
                Require(Mathf.Abs(foot.position.y - restHeight) < .03f && (float)Read(visual, "activity") < .01f,
                    prefab.name + " must return smoothly to its standing pose.");
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void ValidateWeather(Shot shot)
        {
            AuroraEnvironmentController environment = AuroraEnvironmentController.Current;
            Require(environment != null && game.Mode == shot.Mode, "The normal free-roam scene must own its weather.");
            Require(RenderSettings.skybox != null && RenderSettings.skybox.shader.isSupported && (bool)Read(environment, "customSky"),
                "The coastal sky uses its runtime shader.");
            if (shot.Weather == AuroraGameSettings.WeatherMode.Foggy)
                Require(RenderSettings.fog && RenderSettings.fogDensity > .002f, "Fog preset affects the rendered scene.");
            if (shot.Weather == AuroraGameSettings.WeatherMode.Rain || shot.Weather == AuroraGameSettings.WeatherMode.Storm)
            {
                Require(environment.RainIntensity >= .6f && (bool)Read(environment, "rainModuleAvailable"), "The native rain emitter is active.");
                object impacts = Read(environment, "rainImpacts");
                Require(impacts != null && (int)Read(impacts, "VisibleImpacts") > 0, "Rain creates visible local surface impacts.");
                var impactMaterial = (Material)Read(impacts, "material");
                Require(!ShaderUtil.ShaderHasError(impactMaterial.shader), "The surface splash shader renders without compile errors.");
            }
            else Require(environment.RainIntensity < .025f, "Rain is inactive after a dry preset settles.");
            AuroraScreenFX screenFx = Camera.main.GetComponent<AuroraScreenFX>();
            float glassRain = (float)Read(screenFx, "appliedWindshieldRain");
            Require(shot.Cockpit && shot.WindshieldRain ? glassRain > .2f : glassRain <= .01f,
                "Windshield rain is limited to the cockpit and respects its toggle.");
            if (shot.Cockpit && shot.WindshieldRain)
            {
                Write(environment, "lightningIntensity", .55f);
                settings.WeatherFlashes = true;
                settings.ApplyAll();
                Require(RenderSettings.skybox.GetFloat("_Flash") > .5f, "Enabling flashes lights the sky during a pulse.");
                settings.WeatherFlashes = false;
                settings.ApplyAll();
                Require(RenderSettings.skybox.GetFloat("_Flash") == 0f, "Disabling flashes removes the lighting pulse.");
                Write(environment, "lightningIntensity", 0f);
            }
            Report.Add("PASS: " + Path.GetFileName(capturePath) + " 1280x720, rain=" + environment.RainIntensity.ToString("F2") +
                ", fog=" + RenderSettings.fogDensity.ToString("F4") + ", windshield=" + glassRain.ToString("F2"));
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
                    settings.RenderScale = oldRenderScale;
                    settings.PhotoResolution = oldPhotoResolution; settings.PhotoCompositionGrid = oldPhotoGrid;
                    settings.ShowSideMirrors = oldMirrors; settings.MinimapRotateWithCar = oldMinimapRotate;
                    if (weatherReview)
                    {
                        settings.Weather = oldWeather; settings.TimeOfDayHours = oldHours;
                        settings.DynamicTimeCycle = oldDynamicTime; settings.DriveCamera = oldDriveCamera;
                        settings.WindshieldRain = oldWindshieldRain; settings.WeatherFlashes = oldWeatherFlashes;
                    }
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
            if (!string.IsNullOrEmpty(outputDirectory)) File.WriteAllLines(Path.Combine(outputDirectory, ReviewName + ".txt"), Report);
            if (safeFixture) File.WriteAllLines(Path.Combine(fixtureRoot, ReviewName + ".txt"), Report);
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
