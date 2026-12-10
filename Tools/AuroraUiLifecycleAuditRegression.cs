// Copy into Assets/Editor of an isolated fixture. Invoke RunBatch or RunChecks in Edit Mode.
// No startup hook, scene load/save, Play Mode transition, or generated asset is required.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraUiLifecycleAuditRegression
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly List<string> Results = new List<string>();
        private static int failures;

        public static void RunBatch()
        {
            bool passed = RunChecks();
            File.WriteAllLines(Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                "AuroraUiLifecycleAuditRegression.txt"), Results);
            EditorApplication.Exit(passed ? 0 : 1);
        }

        public static bool RunChecks()
        {
            Results.Clear();
            failures = 0;
            Run("Registered sources do not transfer GameObject ownership", TestRegisteredSourceOwnership);
            Run("Disabled audio restores listeners and preserves listener pause", TestListenerRestoration);
            Run("Camera disable releases input and restores the exact time scale", TestCameraDisable);
            Run("Lobby camera reuses non-allocating physics query buffers", TestLobbyPhysicsBuffers);
            Run("Lobby camera preserves saturated query buffers", AuroraCameraQueryRegression.Run);
            Run("Top HUD combines telemetry and fits mode-specific layouts", AuroraHudLayoutRegression.Run);
            Run("Settings destruction restores the exact time scale", TestOverlayDestruction);
            Run("Legacy glass opacity migrates into persisted transparency", TestLegacyGlassMigration);
            Run("Liquid Glass resets release owned native resources across consumers", TestLiquidGlassResourceLifecycle);
            Run("Quality profiles map to appropriate Unity levels and mobile defaults", TestQualityProfileMapping);
            Run("Platform quality defaults load, apply, reset and preserve saved overrides", TestPlatformQualityDefaults);
            Run("Extended gameplay, realism and display settings load, migrate, apply, persist and reset", TestPhase2SharedContractSettings);
            Run("Preview disposal survives already-destroyed scene roots", TestDestroyedPreviews);
            Results.Insert(0, failures == 0 ? "Outcome: PASS" : "Outcome: FAILED");
            foreach (string result in Results) Debug.Log(result);
            return failures == 0;
        }

        private static void Run(string label, Action test)
        {
            try { test(); Results.Add("PASS: " + label); }
            catch (Exception error) { failures++; Results.Add("FAIL: " + label + ": " + error); }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void Write(object target, string field, object value) =>
            target.GetType().GetField(field, Members).SetValue(target, value);
        private static void WriteStatic(Type type, string field, object value) =>
            type.GetField(field, Members).SetValue(null, value);
        private static object ReadStatic(Type type, string field) => type.GetField(field, Members).GetValue(null);
        private static object Call(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, Members).Invoke(target, args);
        private static object CallStatic(Type type, string method, params object[] args) =>
            type.GetMethod(method, Members).Invoke(null, args);

        private static void TestRegisteredSourceOwnership()
        {
            var service = new GameObject("UI audit audio service");
            var caller = new GameObject("UI audit caller-owned audio host");
            try
            {
                var audio = service.AddComponent<AuroraAudioSystem>();
                var source = caller.AddComponent<AudioSource>();
                audio.RegisterWorldSource(source);
                Write(audio, "initialized", true);
                Call(audio, "Cleanup");
                Require(caller != null && source != null, "Cleanup must retain the registered component and its host.");

                var discarded = new GameObject("UI audit destroyed source");
                var stale = discarded.AddComponent<AudioSource>();
                audio.RegisterWorldSource(stale);
                Object.DestroyImmediate(discarded);
                audio.UnregisterWorldSource(stale);
                var registry = (HashSet<AudioSource>)typeof(AuroraAudioSystem).GetField("ownedSources", Members).GetValue(audio);
                Require(registry.Count == 0, "Destroyed Unity wrappers must still be removable from the managed registry.");
            }
            finally { Object.DestroyImmediate(service); Object.DestroyImmediate(caller); }
        }

        private static void TestListenerRestoration()
        {
            Camera[] existing = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include);
            var states = new bool[existing.Length];
            for (int i = 0; i < existing.Length; i++)
            {
                states[i] = existing[i].enabled;
                existing[i].enabled = false;
            }
            AudioListener[] existingListeners = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include);
            var listenerStates = new bool[existingListeners.Length];
            for (int i = 0; i < existingListeners.Length; i++)
            {
                listenerStates[i] = existingListeners[i].enabled;
                existingListeners[i].enabled = false;
            }
            bool paused = AudioListener.pause;
            var service = new GameObject("UI audit listener service");
            var cameraRoot = new GameObject("UI audit primary camera");
            var userRoot = new GameObject("UI audit caller listener");
            AuroraAudioSystem audio = null;
            try
            {
                audio = service.AddComponent<AuroraAudioSystem>();
                var camera = cameraRoot.AddComponent<Camera>();
                cameraRoot.tag = "MainCamera";
                var primary = cameraRoot.AddComponent<AudioListener>();
                primary.enabled = false;
                var user = userRoot.AddComponent<AudioListener>();
                AudioListener.pause = true;
                Write(audio, "initialized", true);
                Call(audio, "RefreshAudioListener");
                Require(primary.enabled && !user.enabled, "Active camera must listen exclusively while audio is managed.");
                audio.enabled = false;
                Call(audio, "OnDisable");
                Require(!primary.enabled && user.enabled, "Disabling must restore both original listener states.");
                Require(AudioListener.pause, "The pre-existing global listener pause must remain owned by its caller.");

                camera.enabled = false;
                Write(audio, "nextListenerScanTime", 0f);
                Call(audio, "RefreshAudioListener");
                Require(user.enabled && !primary.enabled, "A scene without an active camera must retain its caller listener.");
            }
            finally
            {
                if (audio != null) Call(audio, "Cleanup");
                Object.DestroyImmediate(service);
                Object.DestroyImmediate(cameraRoot);
                Object.DestroyImmediate(userRoot);
                AudioListener.pause = paused;
                for (int i = 0; i < existing.Length; i++) if (existing[i] != null) existing[i].enabled = states[i];
                for (int i = 0; i < existingListeners.Length; i++)
                    if (existingListeners[i] != null) existingListeners[i].enabled = listenerStates[i];
            }
        }

        private static void TestCameraDisable()
        {
            float scale = Time.timeScale;
            int hot = GUIUtility.hotControl;
            var root = new GameObject("UI audit island camera");
            try
            {
                var camera = root.AddComponent<AuroraIslandCamera>();
                Type navigationType = typeof(AuroraIslandCamera).Assembly.GetType("TeslaRoadster.UI.AuroraNavigationHud", true);
                object navigation = FormatterServices.GetUninitializedObject(navigationType);
                Write(camera, "navigation", navigation);
                Write(camera, "navigationOpen", true);
                Write(camera, "previousTimeScale", .35f);
                Write(navigation, "mapControl", 34567);
                Write(camera, "driveOrbitControl", 34567);
                GUIUtility.hotControl = 34567;
                Time.timeScale = 0f;
                Call(camera, "OnDisable");
                Require(Mathf.Approximately(Time.timeScale, .35f), "Map teardown must restore a non-default time scale.");
                Require(GUIUtility.hotControl == 0 && (int)navigationType.GetField("mapControl", Members).GetValue(navigation) == 0,
                    "Disabled cameras must release active navigation-map pointer capture.");

                Write(camera, "navigationOpen", true);
                Write(camera, "previousTimeScale", .65f);
                Write(navigation, "mapControl", 45678);
                GUIUtility.hotControl = 45678;
                Time.timeScale = 0f;
                Require((bool)Call(camera, "CloseNavigationMap"), "Closing the navigation map reports an active overview.");
                Require(GUIUtility.hotControl == 0 &&
                    (int)navigationType.GetField("mapControl", Members).GetValue(navigation) == 0 &&
                    Mathf.Approximately(Time.timeScale, .65f),
                    "Closing an overview releases its map pointer and restores the saved time scale.");
            }
            finally { Object.DestroyImmediate(root); Time.timeScale = scale; GUIUtility.hotControl = hot; }
        }

        private static void TestLobbyPhysicsBuffers()
        {
            var root = new GameObject("UI audit lobby query camera");
            try
            {
                AuroraIslandCamera camera = root.AddComponent<AuroraIslandCamera>();
                MethodInfo sphere = typeof(AuroraIslandCamera).GetMethod("SphereCastLobby", Members);
                MethodInfo ray = typeof(AuroraIslandCamera).GetMethod("RaycastLobby", Members);
                Require(sphere != null && ray != null, "Lobby camera exposes its internal reusable query paths.");

                object[] sphereArgs = { Vector3.zero, .24f, Vector3.forward, 8f, null };
                int sphereCount = (int)sphere.Invoke(camera, sphereArgs);
                RaycastHit[] sphereBuffer = (RaycastHit[])sphereArgs[4];
                sphereArgs[4] = null;
                int sphereCountAgain = (int)sphere.Invoke(camera, sphereArgs);
                Require(sphereCount >= 0 && sphereCountAgain >= 0 && sphereBuffer != null &&
                    ReferenceEquals(sphereBuffer, sphereArgs[4]),
                    "Repeated lobby sphere casts retain their warmed hit buffer.");

                object[] rayArgs = { Vector3.up, Vector3.down, 8f, null };
                int rayCount = (int)ray.Invoke(camera, rayArgs);
                RaycastHit[] rayBuffer = (RaycastHit[])rayArgs[3];
                rayArgs[3] = null;
                int rayCountAgain = (int)ray.Invoke(camera, rayArgs);
                Require(rayCount >= 0 && rayCountAgain >= 0 && rayBuffer != null &&
                    ReferenceEquals(rayBuffer, rayArgs[3]),
                    "Repeated ground-clearance rays retain their warmed hit buffer.");
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void TestOverlayDestruction()
        {
            Type type = typeof(AuroraSettingsOverlay);
            object original = ReadStatic(type, "instance");
            object wasOpen = ReadStatic(type, "isOpen");
            object previous = ReadStatic(type, "previousTimeScale");
            float scale = Time.timeScale;
            int hot = GUIUtility.hotControl;
            var root = new GameObject("UI audit overlay");
            try
            {
                var overlay = root.AddComponent<AuroraSettingsOverlay>();
                WriteStatic(type, "instance", overlay);
                WriteStatic(type, "isOpen", true);
                WriteStatic(type, "previousTimeScale", .65f);
                Time.timeScale = 0f;
                GUIUtility.hotControl = 45678;
                Call(overlay, "OnDestroy");
                Require(!AuroraSettingsOverlay.IsOpen && Mathf.Approximately(Time.timeScale, .65f),
                    "Destroying the owner must close settings and restore the saved time scale.");
                Require(GUIUtility.hotControl == 0, "Closing a modal must release its abandoned input control.");
            }
            finally
            {
                Object.DestroyImmediate(root);
                WriteStatic(type, "instance", original);
                WriteStatic(type, "isOpen", wasOpen);
                WriteStatic(type, "previousTimeScale", previous);
                Time.timeScale = scale;
                GUIUtility.hotControl = hot;
            }
        }

        private static void TestLegacyGlassMigration()
        {
            const string transparency = "AuroraSettings.GlassTransparency";
            const string opacity = "AuroraSettings.GlassOpacity";
            bool hadTransparency = PlayerPrefs.HasKey(transparency), hadOpacity = PlayerPrefs.HasKey(opacity);
            float oldTransparency = PlayerPrefs.GetFloat(transparency), oldOpacity = PlayerPrefs.GetFloat(opacity);
            var root = new GameObject("UI audit settings migration");
            try
            {
                var settings = root.AddComponent<AuroraGameSettings>();
                PlayerPrefs.DeleteKey(transparency);
                PlayerPrefs.SetFloat(opacity, .79f);
                Call(settings, "LoadFromPrefs");
                Require(Mathf.Abs(settings.GlassTransparency - .2f) < .0001f, "Legacy opacity must initialize the transparency used by rendering.");
                PlayerPrefs.SetFloat(transparency, .61f);
                Call(settings, "LoadFromPrefs");
                Require(Mathf.Abs(settings.GlassTransparency - .61f) < .0001f, "The modern setting must take precedence over a legacy key.");
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (hadTransparency) PlayerPrefs.SetFloat(transparency, oldTransparency); else PlayerPrefs.DeleteKey(transparency);
                if (hadOpacity) PlayerPrefs.SetFloat(opacity, oldOpacity); else PlayerPrefs.DeleteKey(opacity);
                PlayerPrefs.Save();
            }
        }

        private static void TestDestroyedPreviews()
        {
            foreach (string name in new[] { "AuroraCarPreview", "AuroraDriverPreview" })
            {
                Type type = typeof(AuroraIslandCamera).Assembly.GetType("TeslaRoadster.UI." + name, true);
                object preview = FormatterServices.GetUninitializedObject(type);
                var root = new GameObject("UI audit destroyed preview");
                Write(preview, "root", root);
                Write(preview, "camera", root.AddComponent<Camera>());
                if (name == "AuroraCarPreview")
                {
                    Write(preview, "frames", Array.Empty<Texture2D>());
                    Write(preview, "materials", new List<Material>());
                }
                else Write(preview, "portraits", Array.Empty<Texture2D>());
                Object.DestroyImmediate(root);
                ((IDisposable)preview).Dispose();
                ((IDisposable)preview).Dispose();
                Call(preview, "Render");
            }
        }

        private static void TestLiquidGlassResourceLifecycle()
        {
            const string materialName = "Aurora Liquid Glass SDF Material";
            const string whiteTextureName = "Aurora Glass White";
            const string dividerTextureName = "Aurora Glass Divider";
            CallStatic(typeof(AuroraLiquidGlass), "ReleaseResources");
            try
            {
                Require(CountOwned<Material>(materialName) == 0 &&
                    CountOwned<Texture2D>(whiteTextureName) == 0 &&
                    CountOwned<Texture2D>(dividerTextureName) == 0,
                    "Reset must remove prior Liquid Glass native resources before recreation.");

                for (int cycle = 0; cycle < 3; cycle++)
                {
                    GUIStyle firstConsumer = AuroraLiquidGlass.TitleStyle;
                    GUIStyle secondConsumer = AuroraLiquidGlass.TitleStyle;
                    Require(firstConsumer != null && ReferenceEquals(firstConsumer, secondConsumer),
                        "Consumers must share the cached style and its native resources.");
                    Require(CountOwned<Material>(materialName) == 1 &&
                        CountOwned<Texture2D>(whiteTextureName) == 1 &&
                        CountOwned<Texture2D>(dividerTextureName) == 1,
                        "Initialization must own exactly one material and two textures regardless of consumer count.");

                    CallStatic(typeof(AuroraLiquidGlass), "ReleaseResources");
                    Require(CountOwned<Material>(materialName) == 0 &&
                        CountOwned<Texture2D>(whiteTextureName) == 0 &&
                        CountOwned<Texture2D>(dividerTextureName) == 0,
                        "Each lifecycle reset must destroy all owned native resources.");
                }
            }
            finally { CallStatic(typeof(AuroraLiquidGlass), "ReleaseResources"); }
        }

        private static int CountOwned<T>(string name) where T : UnityEngine.Object
        {
            T[] objects = Resources.FindObjectsOfTypeAll<T>();
            int count = 0;
            for (int i = 0; i < objects.Length; i++)
            {
                T item = objects[i];
                if (item != null && item.name == name && (item.hideFlags & HideFlags.DontSave) != 0) count++;
            }
            return count;
        }

        private static void TestQualityProfileMapping()
        {
            MethodInfo defaultPreset = typeof(AuroraGameSettings).GetMethod("DefaultQualityPreset",
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo qualityLevel = typeof(AuroraGameSettings).GetMethod("QualityLevelForPreset",
                BindingFlags.Static | BindingFlags.NonPublic);
            Require(defaultPreset != null && qualityLevel != null, "Quality profile helpers exist for runtime application.");
            int DefaultFor(bool mobile) => (int)defaultPreset.Invoke(null, new object[] { mobile });
            int LevelFor(int preset, int count) => (int)qualityLevel.Invoke(null, new object[] { preset, count });
            Require(DefaultFor(mobile: false) == 2 && DefaultFor(mobile: true) == 1,
                "First-run desktop defaults to High while mobile starts at Medium.");
            Require(LevelFor(0, 6) == 1 && LevelFor(1, 6) == 2 && LevelFor(2, 6) == 3 &&
                    LevelFor(3, 6) == 4 && LevelFor(4, 6) == 5 && LevelFor(5, 6) == 5,
                "Named quality profiles must not accidentally promote Very High to Ultra.");
            Require(LevelFor(3, 4) == 3 && LevelFor(4, 4) == 3 && LevelFor(0, 0) == 0,
                "Quality mapping safely clamps when a platform exposes fewer Unity quality levels.");
        }

        private static void TestPlatformQualityDefaults()
        {
            const string prefix = "AuroraSettings.";
            PropertyInfo[] options = typeof(AuroraGameSettings)
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(property => property.CanWrite && property.Name != nameof(AuroraGameSettings.ShowSideMirrors))
                .ToArray();
            var keyAliases = new Dictionary<string, string>
            {
                [nameof(AuroraGameSettings.DriveCamera)] = "DriveCameraV2",
                [nameof(AuroraGameSettings.MasterVolume)] = "AudioMaster",
                [nameof(AuroraGameSettings.MusicVolume)] = "AudioMusic",
                [nameof(AuroraGameSettings.EffectsVolume)] = "AudioEffects",
                [nameof(AuroraGameSettings.EngineVolume)] = "AudioEngine",
                [nameof(AuroraGameSettings.AmbienceVolume)] = "AudioAmbience"
            };
            string KeyFor(PropertyInfo option) => keyAliases.TryGetValue(option.Name, out string alias) ? alias : option.Name;
            // Reset persists every setting, so preserve all keys, including their absence.
            string[] intKeys = options.Where(option => option.PropertyType != typeof(float)).Select(KeyFor)
                .Concat(new[] { "BaseQualityPreset", "ShowSideMirrors" }).ToArray();
            string[] floatKeys = options.Where(option => option.PropertyType == typeof(float)).Select(KeyFor)
                .Append("GlassOpacity").ToArray();
            var savedInts = new Dictionary<string, int>();
            var savedFloats = new Dictionary<string, float>();
            foreach (string key in intKeys)
                if (PlayerPrefs.HasKey(prefix + key)) savedInts.Add(key, PlayerPrefs.GetInt(prefix + key));
            foreach (string key in floatKeys)
                if (PlayerPrefs.HasKey(prefix + key)) savedFloats.Add(key, PlayerPrefs.GetFloat(prefix + key));

            int originalLevel = QualitySettings.GetQualityLevel();
            var originalQuality = (
                aa: QualitySettings.antiAliasing, shadows: QualitySettings.shadows,
                resolution: QualitySettings.shadowResolution, cascades: QualitySettings.shadowCascades,
                distance: QualitySettings.shadowDistance, lights: QualitySettings.pixelLightCount,
                lod: QualitySettings.lodBias, anisotropic: QualitySettings.anisotropicFiltering,
                vsync: QualitySettings.vSyncCount, fps: Application.targetFrameRate,
                reflectionProbes: QualitySettings.realtimeReflectionProbes);
            var meshLod = (PropertyInfo)ReadStatic(typeof(AuroraGameSettings), "MeshLodThresholdProperty");
            object originalMeshLod = meshLod?.CanWrite == true ? meshLod.GetValue(null) : null;
            var originalTerrains = new List<(Terrain terrain, float error, float basemap, float density, bool instanced)>();
            foreach (Terrain item in Terrain.activeTerrains)
                originalTerrains.Add((item, item.heightmapPixelError, item.basemapDistance, item.detailObjectDensity, item.drawInstanced));

            GameObject root = null, terrainRoot = null;
            TerrainData terrainData = null;
            Terrain terrain = null;

            void ClearPrefs()
            {
                foreach (string key in intKeys) PlayerPrefs.DeleteKey(prefix + key);
                foreach (string key in floatKeys) PlayerPrefs.DeleteKey(prefix + key);
            }

            void RequireDefaults(AuroraGameSettings settings, bool mobile, string context)
            {
                Require(settings.ShowSideMirrors, context + ": side mirrors default to enabled.");
                Require(settings.PedestrianDensity == 1 && Mathf.Approximately(settings.WalkCameraSensitivity, 1f),
                    context + ": walking settings use the standard defaults.");
                Require(settings.WildlifeDensity == 2 && settings.ExtraGreeneryDensity == 1,
                    context + ": wildlife and greenery settings use the standard defaults.");
                Require(settings.WaterDetail == AuroraGameSettings.WaterDetailMode.Standard &&
                    !Shader.IsKeywordEnabled("AURORA_WATER_LOW") && !Shader.IsKeywordEnabled("AURORA_WATER_ULTRA"),
                    context + ": standard water must clear both shader overrides.");
                Require(settings.DayLengthMinutes == 120 && settings.WeatherFlashes && settings.WindshieldRain,
                    context + ": the standard clock and weather effects load and reset consistently.");
                Require(settings.QualityPreset == (mobile ? 1 : 2) &&
                    settings.AntiAliasing == AuroraGameSettings.AntiAliasingMode.Fxaa &&
                    settings.ShadowQuality == (mobile ? 1 : 2) &&
                    Mathf.Approximately(settings.ShadowDistance, mobile ? 100f : 110f) &&
                    Mathf.Approximately(settings.DrawDistanceScale, mobile ? .85f : .90f) &&
                    settings.TerrainDetail == 1,
                    context + ": all graphics fields must match the platform profile.");
                int levelCount = QualitySettings.names.Length;
                Require(levelCount == 0 || QualitySettings.GetQualityLevel() == Mathf.Clamp(mobile ? 2 : 3, 0, levelCount - 1),
                    context + ": applying defaults must select the expected Unity quality level.");
                var expectedShadows = mobile ? UnityEngine.ShadowQuality.HardOnly : UnityEngine.ShadowQuality.All;
                var expectedResolution = mobile ? ShadowResolution.Low : ShadowResolution.Medium;
                // Unity 6000.6 normalizes shadowCascades to 1 for HardOnly shadows.
                int expectedCascades = mobile ? 1 : 2;
                float expectedDistance = mobile ? 100f : 110f;
                int actualMsaa = QualitySettings.antiAliasing;
                var actualShadows = QualitySettings.shadows;
                var actualResolution = QualitySettings.shadowResolution;
                int actualCascades = QualitySettings.shadowCascades;
                float actualDistance = QualitySettings.shadowDistance;
                bool nativeDefaultsMatch = actualMsaa == 0 && actualShadows == expectedShadows &&
                    actualResolution == expectedResolution && actualCascades == expectedCascades &&
                    Mathf.Approximately(actualDistance, expectedDistance);
                if (!nativeDefaultsMatch)
                {
                    string expected = "MSAA=0, shadows=" + expectedShadows + ", resolution=" + expectedResolution +
                        ", cascades=" + expectedCascades + ", distance=" + expectedDistance;
                    string applied = "MSAA=" + actualMsaa + ", shadows=" + actualShadows +
                        ", resolution=" + actualResolution + ", cascades=" + actualCascades +
                        ", distance=" + actualDistance;
                    // Probe the native setters only after capturing the failed production result.
                    // This distinguishes API readback normalization from application interference;
                    // it cannot make the assertion pass, and the outer finally restores all values.
                    QualitySettings.antiAliasing = 0;
                    QualitySettings.shadows = expectedShadows;
                    QualitySettings.shadowResolution = expectedResolution;
                    QualitySettings.shadowCascades = expectedCascades;
                    QualitySettings.shadowDistance = expectedDistance;
                    string direct = "MSAA=" + QualitySettings.antiAliasing + ", shadows=" + QualitySettings.shadows +
                        ", resolution=" + QualitySettings.shadowResolution + ", cascades=" + QualitySettings.shadowCascades +
                        ", distance=" + QualitySettings.shadowDistance;
                    Require(false, context + ": Unity MSAA and shadow overrides must match the actual default fields." +
                        " Unity=" + Application.unityVersion + "; expected: " + expected +
                        "; after ApplyAll: " + applied + "; direct setter/getter probe: " + direct);
                }
                Require(QualitySettings.pixelLightCount == (mobile ? 6 : 8) &&
                    Mathf.Abs(QualitySettings.lodBias - (mobile ? .965f : 1.01f)) < .0001f &&
                    QualitySettings.anisotropicFiltering == (mobile ? AnisotropicFiltering.Enable : AnisotropicFiltering.ForceEnable) &&
                    QualitySettings.vSyncCount == 1 && Application.targetFrameRate == -1,
                    context + ": light budget, draw distance, filtering and frame pacing must apply.");
                Require(Mathf.Approximately(terrain.heightmapPixelError, 5f) &&
                    Mathf.Approximately(terrain.basemapDistance, 850f) &&
                    Mathf.Approximately(terrain.detailObjectDensity, .70f) &&
                    terrain.drawInstanced,
                    context + ": the profile must reach real active-terrain detail settings.");
            }

            try
            {
                // Keep Awake from loading the host platform or creating singleton/audio services.
                root = new GameObject("UI audit platform quality settings");
                root.SetActive(false);
                var settings = root.AddComponent<AuroraGameSettings>();
                terrainData = new TerrainData { heightmapResolution = 33, size = new Vector3(10f, 1f, 10f) };
                terrainRoot = Terrain.CreateTerrainGameObject(terrainData);
                terrain = terrainRoot.GetComponent<Terrain>();
                terrain.drawInstanced = true;

                foreach (bool mobile in new[] { true, false })
                {
                    string platform = mobile ? "Mobile" : "Desktop";
                    ClearPrefs();
                    Call(settings, "LoadFromPrefsForPlatform", mobile);
                    settings.ApplyAll();
                    RequireDefaults(settings, mobile, platform + " first run");
                    foreach (string key in intKeys)
                        Require(!PlayerPrefs.HasKey(prefix + key), "Loading defaults must not write preferences: " + key);
                    foreach (string key in floatKeys)
                        Require(!PlayerPrefs.HasKey(prefix + key), "Loading defaults must not write preferences: " + key);

                    settings.ShowSideMirrors = false;
                    settings.PedestrianDensity = 2;
                    settings.WalkCameraSensitivity = 1.65f;
                    settings.DayLengthIndex = 3;
                    settings.WeatherFlashes = false;
                    settings.WindshieldRain = false;
                    Call(settings, "SaveToPrefs");
                    Require(PlayerPrefs.GetInt(prefix + "ShowSideMirrors", 1) == 0, "The disabled mirror preference is saved.");
                    settings.ShowSideMirrors = true;
                    Call(settings, "LoadFromPrefsForPlatform", mobile);
                    Require(!settings.ShowSideMirrors, "An explicit disabled mirror preference survives reloading.");
                    Require(settings.PedestrianDensity == 2 && Mathf.Approximately(settings.WalkCameraSensitivity, 1.65f),
                        "Pedestrian density and walking sensitivity survive reloading.");
                    Require(settings.DayLengthMinutes == 1440 && !settings.WeatherFlashes && !settings.WindshieldRain,
                        "Clock length, lightning and windshield preferences survive reloading.");
                    ClearPrefs();

                    // A partial named profile must not inherit the other platform's defaults.
                    PlayerPrefs.SetInt(prefix + "QualityPreset", mobile ? 2 : 1);
                    Call(settings, "LoadFromPrefsForPlatform", mobile);
                    settings.ApplyAll();
                    RequireDefaults(settings, !mobile, platform + " partial saved named profile");
                    ClearPrefs();

                    PlayerPrefs.SetInt(prefix + "QualityPreset", 5);
                    PlayerPrefs.SetInt(prefix + "AntiAliasing", (int)AuroraGameSettings.AntiAliasingMode.Msaa4xFxaa);
                    PlayerPrefs.SetInt(prefix + "ShadowQuality", 4);
                    PlayerPrefs.SetFloat(prefix + "ShadowDistance", 233f);
                    Call(settings, "LoadFromPrefsForPlatform", mobile);
                    Require(settings.QualityPreset == 5 &&
                        (int)settings.GetType().GetProperty("EffectiveQualityPreset", Members).GetValue(settings) == (mobile ? 1 : 2) &&
                        settings.AntiAliasing == AuroraGameSettings.AntiAliasingMode.Msaa4xFxaa &&
                        settings.ShadowQuality == 4 && Mathf.Approximately(settings.ShadowDistance, 233f) &&
                        Mathf.Approximately(settings.DrawDistanceScale, mobile ? .85f : .90f) &&
                        settings.TerrainDetail == 1,
                        platform + ": partial preferences must preserve saved choices and default only absent fields.");

                    // A named preset must also retain explicitly saved per-field customizations.
                    PlayerPrefs.SetInt(prefix + "QualityPreset", 1);
                    PlayerPrefs.SetFloat(prefix + "DrawDistanceScale", 1.30f);
                    PlayerPrefs.SetInt(prefix + "TerrainDetail", 0);
                    Call(settings, "LoadFromPrefsForPlatform", mobile);
                    settings.ApplyAll();
                    Require(settings.QualityPreset == 1 &&
                        settings.AntiAliasing == AuroraGameSettings.AntiAliasingMode.Msaa4xFxaa &&
                        settings.ShadowQuality == 4 && Mathf.Approximately(settings.ShadowDistance, 233f) &&
                        Mathf.Approximately(settings.DrawDistanceScale, 1.30f) && settings.TerrainDetail == 0,
                        platform + ": loading a named preset must not overwrite saved individual custom settings.");
                    Require(QualitySettings.antiAliasing == 4 && QualitySettings.shadows == UnityEngine.ShadowQuality.All &&
                        QualitySettings.shadowResolution == ShadowResolution.VeryHigh && QualitySettings.shadowCascades == 4 &&
                        Mathf.Approximately(QualitySettings.shadowDistance, 233f) &&
                        Mathf.Abs(QualitySettings.lodBias - 1.37f) < .0001f &&
                        Mathf.Approximately(terrain.heightmapPixelError, 14f) &&
                        Mathf.Approximately(terrain.basemapDistance, 450f) &&
                        Mathf.Approximately(terrain.detailObjectDensity, .35f),
                        platform + ": saved custom fields must win over the base Unity quality level during application.");

                    Call(settings, "ResetToDefaultsForPlatform", mobile);
                    RequireDefaults(settings, mobile, platform + " reset applies immediately");
                    Call(settings, "LoadFromPrefsForPlatform", !mobile);
                    settings.ApplyAll();
                    RequireDefaults(settings, mobile, platform + " reset persists every graphics field across platforms");
                }

                ClearPrefs();
                Call(settings, "LoadFromPrefs");
                settings.ApplyAll();
                RequireDefaults(settings, Application.isMobilePlatform, "Production preference-loading entry point");
                settings.ShadowQuality = 4;
                settings.ShadowDistance = 233f;
                settings.DrawDistanceScale = 1.30f;
                settings.TerrainDetail = 0;
                settings.ResetToDefaults();
                RequireDefaults(settings, Application.isMobilePlatform, "Production reset entry point");

                ClearPrefs();
                PlayerPrefs.SetInt(prefix + "QualityPreset", 4);
                Call(settings, "LoadFromPrefsForPlatform", false);
                settings.ApplyAll();
                Require(settings.WaterDetail == AuroraGameSettings.WaterDetailMode.Ultra &&
                    Shader.IsKeywordEnabled("AURORA_WATER_ULTRA") && !Shader.IsKeywordEnabled("AURORA_WATER_LOW"),
                    "An older Ultra profile without a water preference must pick the Ultra shader.");
                ClearPrefs();
                settings.ApplyQualityPreset(0);
                Require(settings.WaterDetail == AuroraGameSettings.WaterDetailMode.Low &&
                    Shader.IsKeywordEnabled("AURORA_WATER_LOW") && !Shader.IsKeywordEnabled("AURORA_WATER_ULTRA") &&
                    Mathf.Approximately(settings.RenderScale, .80f) && settings.ShadowQuality == 1 &&
                    settings.SharpenStrength == 0f && settings.PedestrianDensity == 0 && settings.WildlifeDensity == 1,
                    "Low must reduce pixel work and population while retaining nearby hard shadows.");
                int lowQualityLevel = QualitySettings.GetQualityLevel();
                settings.RenderScale = .75f;
                settings.BloomEnabled = true;
                settings.QualityPreset = 5;
                settings.ApplyAndSave();
                Require(QualitySettings.GetQualityLevel() == lowQualityLevel && QualitySettings.pixelLightCount == 4 &&
                    QualitySettings.anisotropicFiltering == AnisotropicFiltering.Disable,
                    "Customizing Low must preserve its base quality level, light budget and filtering.");
                Call(settings, "SetQualityPresetValues", 4);
                Call(settings, "LoadFromPrefsForPlatform", false);
                settings.ApplyAll();
                Require(settings.QualityPreset == 5 && settings.BloomEnabled && Mathf.Approximately(settings.RenderScale, .75f) &&
                    QualitySettings.GetQualityLevel() == lowQualityLevel && QualitySettings.pixelLightCount == 4,
                    "A saved custom profile must reload its original base and explicit overrides.");

                ClearPrefs();
                CheckAllSettingsRoundTrip(settings, options);
                terrain.drawInstanced = false;
                Call(settings, "ApplyTerrainDetail");
                Require(!terrain.drawInstanced, "Changing terrain quality must preserve the scene's rendering mode.");
            }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
                if (terrainRoot != null) Object.DestroyImmediate(terrainRoot);
                if (terrainData != null) Object.DestroyImmediate(terrainData);
                ClearPrefs();
                foreach (var pair in savedInts) PlayerPrefs.SetInt(prefix + pair.Key, pair.Value);
                foreach (var pair in savedFloats) PlayerPrefs.SetFloat(prefix + pair.Key, pair.Value);
                PlayerPrefs.Save();
                if (QualitySettings.names.Length > 0) QualitySettings.SetQualityLevel(originalLevel, false);
                QualitySettings.antiAliasing = originalQuality.aa;
                QualitySettings.shadows = originalQuality.shadows;
                QualitySettings.shadowResolution = originalQuality.resolution;
                QualitySettings.shadowCascades = originalQuality.cascades;
                QualitySettings.shadowDistance = originalQuality.distance;
                QualitySettings.pixelLightCount = originalQuality.lights;
                QualitySettings.lodBias = originalQuality.lod;
                QualitySettings.anisotropicFiltering = originalQuality.anisotropic;
                QualitySettings.vSyncCount = originalQuality.vsync;
                Application.targetFrameRate = originalQuality.fps;
                QualitySettings.realtimeReflectionProbes = originalQuality.reflectionProbes;
                if (originalMeshLod != null) meshLod.SetValue(null, originalMeshLod);
                foreach (var state in originalTerrains)
                {
                    if (state.terrain == null) continue;
                    state.terrain.heightmapPixelError = state.error;
                    state.terrain.basemapDistance = state.basemap;
                    state.terrain.detailObjectDensity = state.density;
                    state.terrain.drawInstanced = state.instanced;
                }
            }
        }

        private static void CheckAllSettingsRoundTrip(AuroraGameSettings settings, PropertyInfo[] options)
        {
            var numericChanges = new Dictionary<string, object>
            {
                [nameof(settings.QualityPreset)] = 5,
                [nameof(settings.ShadowQuality)] = 4,
                [nameof(settings.ShadowDistance)] = 230f,
                [nameof(settings.DrawDistanceScale)] = 1.25f,
                [nameof(settings.TerrainDetail)] = 2,
                [nameof(settings.TrafficDensity)] = 2,
                [nameof(settings.WildlifeDensity)] = 3,
                [nameof(settings.ExtraGreeneryDensity)] = 2,
                [nameof(settings.ReflectionQuality)] = 0,
                [nameof(settings.RenderScale)] = .7f,
                [nameof(settings.TargetFps)] = 120,
                [nameof(settings.DisplayMode)] = 2,
                [nameof(settings.SharpenStrength)] = .8f,
                [nameof(settings.AmbientOcclusionQuality)] = 2,
                [nameof(settings.Brightness)] = 1.3f,
                [nameof(settings.Contrast)] = .9f,
                [nameof(settings.Saturation)] = .8f,
                [nameof(settings.TimeOfDayHours)] = 22.25f,
                [nameof(settings.DayLengthIndex)] = 3,
                [nameof(settings.FpsCorner)] = 3,
                [nameof(settings.DriveFov)] = 78f,
                [nameof(settings.SteerSensitivity)] = 1.4f,
                [nameof(settings.GlassTransparency)] = .2f,
                [nameof(settings.GlassBlur)] = .75f,
                [nameof(settings.GlassStyle)] = 2,
                [nameof(settings.UiScale)] = 1.15f,
                [nameof(settings.PhotoCameraSensitivity)] = 1.7f,
                [nameof(settings.PhotoFlightSpeed)] = 16f,
                [nameof(settings.PedestrianDensity)] = 2,
                [nameof(settings.WalkCameraSensitivity)] = 1.6f,
                [nameof(settings.MasterVolume)] = .65f,
                [nameof(settings.MusicVolume)] = .25f,
                [nameof(settings.EffectsVolume)] = .4f,
                [nameof(settings.EngineVolume)] = .5f,
                [nameof(settings.AmbienceVolume)] = .35f
            };
            Call(settings, "LoadFromPrefsForPlatform", false);
            object[] defaults = options.Select(option => option.GetValue(settings)).ToArray();
            var changes = new object[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                PropertyInfo option = options[i];
                if (defaults[i] is bool flag) changes[i] = !flag;
                else if (option.PropertyType.IsEnum)
                {
                    Array values = Enum.GetValues(option.PropertyType);
                    object last = values.GetValue(values.Length - 1);
                    changes[i] = Equals(defaults[i], last) ? values.GetValue(0) : last;
                }
                else changes[i] = numericChanges[option.Name];

                Require(!Equals(defaults[i], changes[i]), option.Name + ": sample must differ from the default.");
                option.SetValue(settings, changes[i]);
                Require(Equals(option.GetValue(settings), changes[i]), option.Name + ": sample must be accepted.");
            }

            settings.ApplyAndSave();
            Require(QualitySettings.vSyncCount == 0 && Application.targetFrameRate == 120 &&
                !QualitySettings.realtimeReflectionProbes,
                "The selected V-Sync, frame cap and reflection preferences must reach Unity.");
            for (int i = 0; i < options.Length; i++) options[i].SetValue(settings, defaults[i]);
            Call(settings, "LoadFromPrefsForPlatform", false);
            for (int i = 0; i < options.Length; i++)
                Require(Equals(options[i].GetValue(settings), changes[i]), options[i].Name + ": reload must recover the saved value.");

            Call(settings, "ResetToDefaultsForPlatform", false);
            for (int i = 0; i < options.Length; i++)
            {
                Require(Equals(options[i].GetValue(settings), defaults[i]), options[i].Name + ": reset must restore the initial default.");
                options[i].SetValue(settings, changes[i]);
            }
            Call(settings, "LoadFromPrefsForPlatform", false);
            for (int i = 0; i < options.Length; i++)
            {
                Require(Equals(options[i].GetValue(settings), defaults[i]), options[i].Name + ": reset must persist after reload.");
                Results.Add("PASS: Setting " + options[i].Name + " applies to the settings model, saves, reloads and resets.");
            }
        }

        private static void TestPhase2SharedContractSettings()
        {
            const string prefix = "AuroraSettings.";
            string[] intKeys =
            {
                "QualityPreset", "TrafficDensity", "ReflectionQuality", "VehicleTireEffects", "BloomEnabled",
                "AbsEnabled", "TractionControl", "AutoHeadlights", "AutoCenterCamera", "CockpitHeadMotion", "WalkFreeMouseLook",
                "HudMode", "SideMirrorMode", "ShowSideMirrors", "MinimapRotateWithCar", "CabinAudioMuffling"
            };
            string[] floatKeys = { "RenderScale", "SharpenStrength" };
            var savedInts = new Dictionary<string, int>();
            var savedFloats = new Dictionary<string, float>();
            foreach (string key in intKeys)
                if (PlayerPrefs.HasKey(prefix + key)) savedInts[key] = PlayerPrefs.GetInt(prefix + key);
            foreach (string key in floatKeys)
                if (PlayerPrefs.HasKey(prefix + key)) savedFloats[key] = PlayerPrefs.GetFloat(prefix + key);

            GameObject root = null;
            int changedCount = 0;
            Action onChanged = () => changedCount++;

            void ClearExtendedPrefs()
            {
                foreach (string key in intKeys) PlayerPrefs.DeleteKey(prefix + key);
                foreach (string key in floatKeys) PlayerPrefs.DeleteKey(prefix + key);
            }

            void RequireExtendedDefaults(AuroraGameSettings settings, string context)
            {
                Require(settings.TrafficDensity == 1, context + ": TrafficDensity defaults to 1.");
                Require(settings.ReflectionQuality == 1, context + ": ReflectionQuality defaults to 1 on Med/High.");
                Require(settings.VehicleTireEffects, context + ": VehicleTireEffects defaults to true on Med+.");
                Require(Mathf.Abs(settings.RenderScale - 1f) < 0.001f, context + ": RenderScale defaults to 1.00.");
                Require(settings.BloomEnabled, context + ": BloomEnabled defaults to true on Med+.");
                Require(Mathf.Abs(settings.SharpenStrength - 0.25f) < 0.001f, context + ": SharpenStrength defaults to 0.25.");
                Require(settings.AbsEnabled, context + ": AbsEnabled defaults to true.");
                Require(settings.TractionControl, context + ": TractionControl defaults to true.");
                Require(settings.AutoHeadlights, context + ": AutoHeadlights defaults to true.");
                Require(settings.AutoCenterCamera, context + ": AutoCenterCamera defaults to true.");
                Require(settings.CockpitHeadMotion, context + ": CockpitHeadMotion defaults to true.");
                Require(!settings.WalkFreeMouseLook, context + ": WalkFreeMouseLook defaults to false.");
                Require(settings.HudMode == AuroraGameSettings.HudDisplayMode.Full, context + ": HudMode defaults to Full.");
                Require(settings.SideMirrorMode == AuroraGameSettings.SideMirrorDisplayMode.Always && settings.ShowSideMirrors,
                    context + ": SideMirrorMode defaults to Always and ShowSideMirrors delegates to true.");
                Require(settings.MinimapRotateWithCar, context + ": MinimapRotateWithCar defaults to true.");
                Require(settings.CabinAudioMuffling, context + ": CabinAudioMuffling defaults to true.");
            }

            try
            {
                root = new GameObject("UI audit phase 2 shared contract settings");
                root.SetActive(false);
                var settings = root.AddComponent<AuroraGameSettings>();
                AuroraGameSettings.Changed += onChanged;

                // 1. Legacy missing-key defaults on both mobile and desktop
                foreach (bool mobile in new[] { true, false })
                {
                    ClearExtendedPrefs();
                    Call(settings, "LoadFromPrefsForPlatform", mobile);
                    RequireExtendedDefaults(settings, (mobile ? "Mobile" : "Desktop") + " missing-key load");
                }

                // 2. Legacy ShowSideMirrors=0 migration when SideMirrorMode key is absent
                ClearExtendedPrefs();
                PlayerPrefs.SetInt(prefix + "ShowSideMirrors", 0);
                Call(settings, "LoadFromPrefsForPlatform", false);
                Require(settings.SideMirrorMode == AuroraGameSettings.SideMirrorDisplayMode.Off && !settings.ShowSideMirrors,
                    "Legacy ShowSideMirrors=0 must migrate into SideMirrorMode.Off.");

                // 3. ApplyLightPreference live notification + save/reload persistence
                ClearExtendedPrefs();
                Call(settings, "LoadFromPrefsForPlatform", false);
                settings.TrafficDensity = 2;
                settings.ReflectionQuality = 0;
                settings.VehicleTireEffects = false;
                settings.RenderScale = 0.80f;
                settings.BloomEnabled = false;
                settings.SharpenStrength = 0.65f;
                settings.AbsEnabled = false;
                settings.TractionControl = false;
                settings.AutoHeadlights = false;
                settings.AutoCenterCamera = false;
                settings.CockpitHeadMotion = false;
                settings.WalkFreeMouseLook = true;
                settings.HudMode = AuroraGameSettings.HudDisplayMode.Minimal;
                settings.SideMirrorMode = AuroraGameSettings.SideMirrorDisplayMode.CockpitOnly;
                settings.MinimapRotateWithCar = false;
                settings.CabinAudioMuffling = false;

                int beforeApply = changedCount;
                settings.ApplyLightPreference(saveToPrefs: true);
                Require(changedCount > beforeApply, "ApplyLightPreference must notify Changed subscribers.");
                Require(settings.ShowSideMirrors, "ShowSideMirrors must delegate to SideMirrorMode != Off (CockpitOnly -> true).");

                // Mutate in-memory then reload from PlayerPrefs to verify persistence
                settings.TrafficDensity = 0;
                settings.HudMode = AuroraGameSettings.HudDisplayMode.Hidden;
                settings.SideMirrorMode = AuroraGameSettings.SideMirrorDisplayMode.Off;
                settings.WalkFreeMouseLook = false;
                settings.AbsEnabled = true;
                settings.TractionControl = true;
                Call(settings, "LoadFromPrefsForPlatform", false);
                Require(settings.TrafficDensity == 2, "TrafficDensity must persist across reload.");
                Require(settings.ReflectionQuality == 0, "ReflectionQuality must persist across reload.");
                Require(!settings.VehicleTireEffects, "VehicleTireEffects must persist across reload.");
                Require(Mathf.Abs(settings.RenderScale - 0.80f) < 0.001f, "RenderScale must persist across reload.");
                Require(!settings.BloomEnabled, "BloomEnabled must persist across reload.");
                Require(Mathf.Abs(settings.SharpenStrength - 0.65f) < 0.001f, "SharpenStrength must persist across reload.");
                Require(!settings.AbsEnabled && !settings.AutoHeadlights, "AbsEnabled and AutoHeadlights must persist.");
                Require(!settings.TractionControl, "TractionControl must persist across reload.");
                Require(!settings.AutoCenterCamera && !settings.CockpitHeadMotion && settings.WalkFreeMouseLook,
                    "Camera and walk look preferences must persist.");
                Require(settings.HudMode == AuroraGameSettings.HudDisplayMode.Minimal, "HudMode must persist.");
                Require(settings.SideMirrorMode == AuroraGameSettings.SideMirrorDisplayMode.CockpitOnly && settings.ShowSideMirrors,
                    "SideMirrorMode must persist and take precedence over legacy ShowSideMirrors.");
                Require(!settings.MinimapRotateWithCar && !settings.CabinAudioMuffling,
                    "MinimapRotateWithCar and CabinAudioMuffling must persist.");

                // 4. ResetToDefaultsForPlatform restores and persists defaults
                Call(settings, "ResetToDefaultsForPlatform", false);
                RequireExtendedDefaults(settings, "Desktop ResetToDefaultsForPlatform immediate");
                Call(settings, "LoadFromPrefsForPlatform", false);
                RequireExtendedDefaults(settings, "Desktop ResetToDefaultsForPlatform persisted reload");
            }
            finally
            {
                AuroraGameSettings.Changed -= onChanged;
                if (root != null) Object.DestroyImmediate(root);
                ClearExtendedPrefs();
                foreach (var pair in savedInts) PlayerPrefs.SetInt(prefix + pair.Key, pair.Value);
                foreach (var pair in savedFloats) PlayerPrefs.SetFloat(prefix + pair.Key, pair.Value);
                PlayerPrefs.Save();
            }
        }
    }
}
