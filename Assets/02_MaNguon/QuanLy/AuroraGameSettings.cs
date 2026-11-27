using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Persistent runtime settings engine driving real Unity graphics, anti-aliasing,
    /// display grading, weather/time-of-day, driving/camera feel, and Liquid Glass UI.
    /// Lives in DontDestroyOnLoad during Play Mode so MainScene keeps its exact 3
    /// persistent root objects and Unity destroys it cleanly on Play Mode exit.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraGameSettings : MonoBehaviour
    {
        public enum WeatherMode { Clear, Cloudy, Foggy, Rain, Storm }
        public enum TimePreset { Dawn, Day, Sunset, Night }
        public enum CameraMode { Cockpit = 0, Front = 1, Rear = 2 }
        public enum AntiAliasingMode { Off, Fxaa, Msaa2x, Msaa4x, Msaa8x, Msaa4xFxaa }

        private const string PrefPrefix = "AuroraSettings.";

        public static readonly int[] TargetFpsOptions = { 0, 30, 60, 90, 120, 144 };

        private static AuroraGameSettings instance;
        private static bool shuttingDown;

        public static event Action Changed;

        internal static bool HasInstance => instance != null;

        public static AuroraGameSettings Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = FindAnyObjectByType<AuroraGameSettings>();
                    if (instance == null && Application.isPlaying && !shuttingDown)
                    {
                        var go = new GameObject("Aurora Game Settings (Runtime)");
                        DontDestroyOnLoad(go);
                        instance = go.AddComponent<AuroraGameSettings>();
                    }
                }
                return instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            shuttingDown = false;
            Changed = null;
        }

        // Graphics
        private int qualityPreset = DefaultQualityPreset(Application.isMobilePlatform);
        private AntiAliasingMode antiAliasing = AntiAliasingMode.Fxaa;
        private int shadowQuality = 3;
        private float shadowDistance = 180f;
        private float drawDistanceScale = 1.0f;
        private int terrainDetail = 2;
        private bool vSync = true;
        private int targetFps = 0;
        private int displayMode = 0;

        // Display / Light
        private float brightness = 1.0f;
        private float contrast = 1.0f;
        private float saturation = 1.0f;

        // Environment
        private WeatherMode weather = WeatherMode.Clear;
        private float timeOfDayHours = 11.5f;
        private bool dynamicTimeCycle = false;

        // Telemetry
        private bool showFps = true;
        private bool showDetailedMetrics = false;
        private int fpsCorner = 0;

        // Driving / Camera
        private CameraMode driveCamera = CameraMode.Rear;
        private float driveFov = 62f;
        private bool useMph = false;
        private float steerSensitivity = 1.0f;
        private bool tractionControl = true;
        private bool cameraShake = true;

        // UI
        private float glassOpacity = 0.45f;
        private float glassTransparency = 0.82f;
        private float glassBlur = 0.48f;
        private int glassStyle = 0; // 0=Pha lê trong suốt, 1=Kính sương sáng, 2=Kính khói tối
        private float uiScale = 1.0f;
        private bool showControlHints = true;
        private bool showCompass = true;

        // Audio mix. Separate buses keep motor, effects, score, and world ambience adjustable.
        private float masterVolume = 1f;
        private float musicVolume = .55f;
        private float effectsVolume = .80f;
        private float engineVolume = .95f;
        private float ambienceVolume = .65f;

        private bool loaded;

        // Graphics properties
        public int QualityPreset
        {
            get => qualityPreset;
            set => qualityPreset = Mathf.Clamp(value, 0, 5);
        }

        public AntiAliasingMode AntiAliasing
        {
            get => antiAliasing;
            set => antiAliasing = value;
        }

        public int ShadowQuality
        {
            get => shadowQuality;
            set => shadowQuality = Mathf.Clamp(value, 0, 4);
        }

        public float ShadowDistance
        {
            get => shadowDistance;
            set => shadowDistance = Mathf.Clamp(value, 40f, 360f);
        }

        public float DrawDistanceScale
        {
            get => drawDistanceScale;
            set => drawDistanceScale = Mathf.Clamp(value, 0.5f, 1.5f);
        }

        public int TerrainDetail
        {
            get => terrainDetail;
            set => terrainDetail = Mathf.Clamp(value, 0, 2);
        }

        public bool VSync
        {
            get => vSync;
            set => vSync = value;
        }

        public int TargetFps
        {
            get => targetFps;
            set => targetFps = NormalizeTargetFps(value);
        }

        public int DisplayMode
        {
            get => displayMode;
            set => displayMode = Mathf.Clamp(value, 0, 2);
        }

        // Display / Light properties
        public float Brightness
        {
            get => brightness;
            set => brightness = Mathf.Clamp(value, 0.55f, 1.55f);
        }

        public float Contrast
        {
            get => contrast;
            set => contrast = Mathf.Clamp(value, 0.75f, 1.35f);
        }

        public float Saturation
        {
            get => saturation;
            set => saturation = Mathf.Clamp(value, 0.65f, 1.35f);
        }

        // Environment properties
        public WeatherMode Weather
        {
            get => weather;
            set => weather = value;
        }

        public float TimeOfDayHours
        {
            get => timeOfDayHours;
            set => timeOfDayHours = Mathf.Repeat(value, 24f);
        }

        public bool DynamicTimeCycle
        {
            get => dynamicTimeCycle;
            set => dynamicTimeCycle = value;
        }

        // Telemetry properties
        public bool ShowFps
        {
            get => showFps;
            set => showFps = value;
        }

        public bool ShowDetailedMetrics
        {
            get => showDetailedMetrics;
            set => showDetailedMetrics = value;
        }

        public int FpsCorner
        {
            get => fpsCorner;
            set => fpsCorner = Mathf.Clamp(value, 0, 3);
        }

        // Driving / Camera properties
        public CameraMode DriveCamera
        {
            get => driveCamera;
            set => driveCamera = (CameraMode)Mathf.Clamp((int)value, 0, (int)CameraMode.Rear);
        }

        public float DriveFov
        {
            get => driveFov;
            set => driveFov = Mathf.Clamp(value, 52f, 84f);
        }

        public bool UseMph
        {
            get => useMph;
            set => useMph = value;
        }

        public float SteerSensitivity
        {
            get => steerSensitivity;
            set => steerSensitivity = Mathf.Clamp(value, 0.5f, 1.6f);
        }

        public bool TractionControl
        {
            get => tractionControl;
            set => tractionControl = value;
        }

        public bool CameraShake
        {
            get => cameraShake;
            set => cameraShake = value;
        }

        // UI properties
        public float GlassTransparency
        {
            get => glassTransparency;
            set
            {
                glassTransparency = Mathf.Clamp01(value);
                glassOpacity = Mathf.Lerp(0.90f, 0.35f, glassTransparency);
            }
        }

        public float GlassBlur
        {
            get => glassBlur;
            set => glassBlur = Mathf.Clamp01(value);
        }

        public int GlassStyle
        {
            get => glassStyle;
            set => glassStyle = Mathf.Clamp(value, 0, 2);
        }

        public float UiScale
        {
            get => uiScale;
            set => uiScale = Mathf.Clamp(value, 0.85f, 1.25f);
        }

        public bool ShowControlHints
        {
            get => showControlHints;
            set => showControlHints = value;
        }

        public bool ShowCompass
        {
            get => showCompass;
            set => showCompass = value;
        }

        public float MasterVolume
        {
            get => masterVolume;
            set => masterVolume = Mathf.Clamp01(value);
        }

        public float MusicVolume
        {
            get => musicVolume;
            set => musicVolume = Mathf.Clamp01(value);
        }

        public float EffectsVolume
        {
            get => effectsVolume;
            set => effectsVolume = Mathf.Clamp01(value);
        }

        public float EngineVolume
        {
            get => engineVolume;
            set => engineVolume = Mathf.Clamp01(value);
        }

        public float AmbienceVolume
        {
            get => ambienceVolume;
            set => ambienceVolume = Mathf.Clamp01(value);
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                if (Application.isPlaying) Destroy(gameObject);
                else DestroyImmediate(gameObject);
                return;
            }
            instance = this;
            if (Application.isPlaying) DontDestroyOnLoad(gameObject);

            if (!loaded)
            {
                LoadFromPrefs();
                loaded = true;
            }
            ApplyAll();
            SceneManager.sceneLoaded += HandleSceneLoaded;
            AuroraAudioSystem.Ensure();
        }

        private void OnApplicationQuit()
        {
            shuttingDown = true;
            if (Application.isPlaying) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            if (instance == this) instance = null;
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ApplyAll();
        }

        public static int GetMsaaSamples(AntiAliasingMode mode)
        {
            switch (mode)
            {
                case AntiAliasingMode.Msaa2x: return 2;
                case AntiAliasingMode.Msaa4x: return 4;
                case AntiAliasingMode.Msaa8x: return 8;
                case AntiAliasingMode.Msaa4xFxaa: return 4;
                default: return 0;
            }
        }

        public static bool UsesFxaa(AntiAliasingMode mode)
        {
            return mode == AntiAliasingMode.Fxaa || mode == AntiAliasingMode.Msaa4xFxaa;
        }

        public static string FormatTimeHours(float hours)
        {
            float wrapped = Mathf.Repeat(hours, 24f);
            int h = Mathf.FloorToInt(wrapped);
            int m = Mathf.FloorToInt((wrapped - h) * 60f);
            if (m >= 60) { m = 0; h = (h + 1) % 24; }
            return $"{h:00}:{m:00}";
        }

        public static string GetWeatherDisplayName(WeatherMode mode)
        {
            switch (mode)
            {
                case WeatherMode.Clear: return "Quang đãng";
                case WeatherMode.Cloudy: return "Nhiều mây";
                case WeatherMode.Foggy: return "Sương mù";
                case WeatherMode.Rain: return "Mưa rào";
                case WeatherMode.Storm: return "Mưa bão";
                default: return "Quang đãng";
            }
        }

        public static string GetCameraDisplayName(CameraMode mode)
        {
            switch (mode)
            {
                case CameraMode.Cockpit: return "Trong xe";
                case CameraMode.Front: return "Trước đầu xe";
                case CameraMode.Rear: return "Phía sau xe";
                default: return "Phía sau xe";
            }
        }

        public void ApplyQualityPreset(int preset)
        {
            SetQualityPresetValues(preset);
            ApplyAndSave();
        }

        private void SetQualityPresetValues(int preset)
        {
            qualityPreset = Mathf.Clamp(preset, 0, 5);
            switch (qualityPreset)
            {
                case 0: // Thấp
                    antiAliasing = AntiAliasingMode.Off;
                    shadowQuality = 0;
                    shadowDistance = 60f;
                    drawDistanceScale = 0.65f;
                    terrainDetail = 0;
                    break;
                case 1: // Trung bình
                    antiAliasing = AntiAliasingMode.Fxaa;
                    shadowQuality = 1;
                    shadowDistance = 100f;
                    drawDistanceScale = 0.85f;
                    terrainDetail = 1;
                    break;
                case 2: // Cao
                    antiAliasing = AntiAliasingMode.Msaa2x;
                    shadowQuality = 2;
                    shadowDistance = 140f;
                    drawDistanceScale = 1.0f;
                    terrainDetail = 1;
                    break;
                case 3: // Rất cao
                    antiAliasing = AntiAliasingMode.Fxaa;
                    shadowQuality = 3;
                    shadowDistance = 180f;
                    drawDistanceScale = 1.0f;
                    terrainDetail = 2;
                    break;
                case 4: // Siêu cao
                    antiAliasing = AntiAliasingMode.Msaa4xFxaa;
                    shadowQuality = 4;
                    shadowDistance = 260f;
                    drawDistanceScale = 1.25f;
                    terrainDetail = 2;
                    break;
                default: // 5 = Tùy chỉnh (preserve individual choices)
                    break;
            }
        }

        internal static int DefaultQualityPreset(bool mobilePlatform) => mobilePlatform ? 1 : 3;

        internal static int QualityLevelForPreset(int preset, int levelCount)
        {
            if (levelCount <= 0) return 0;
            int requested = preset switch
            {
                0 => 1, // Low
                1 => 2, // Medium
                2 => 3, // High
                3 => 4, // Very High
                _ => 5, // Ultra/custom
            };
            return Mathf.Clamp(requested, 0, levelCount - 1);
        }

        public void SetTimePreset(TimePreset preset)
        {
            switch (preset)
            {
                case TimePreset.Dawn: timeOfDayHours = 6.5f; break;
                case TimePreset.Day: timeOfDayHours = 11.5f; break;
                case TimePreset.Sunset: timeOfDayHours = 17.75f; break;
                case TimePreset.Night: timeOfDayHours = 22.0f; break;
            }
            ApplyAndSave();
        }

        public void ResetToDefaults()
        {
            ResetToDefaultsForPlatform(Application.isMobilePlatform);
        }

        internal void ResetToDefaultsForPlatform(bool mobilePlatform)
        {
            SetQualityPresetValues(DefaultQualityPreset(mobilePlatform));
            vSync = true;
            targetFps = 0;
            displayMode = 0;

            brightness = 1.0f;
            contrast = 1.0f;
            saturation = 1.0f;

            weather = WeatherMode.Clear;
            timeOfDayHours = 11.5f;
            dynamicTimeCycle = false;

            showFps = true;
            showDetailedMetrics = false;
            fpsCorner = 0;

            driveCamera = CameraMode.Rear;
            driveFov = 62f;
            useMph = false;
            steerSensitivity = 1.0f;
            tractionControl = true;
            cameraShake = true;

            glassTransparency = 0.82f;
            glassBlur = 0.48f;
            glassStyle = 0;
            glassOpacity = Mathf.Lerp(0.90f, 0.35f, glassTransparency);
            uiScale = 1.0f;
            showControlHints = true;
            showCompass = true;

            masterVolume = 1f;
            musicVolume = .55f;
            effectsVolume = .80f;
            engineVolume = .95f;
            ambienceVolume = .65f;

            ApplyAndSave();
        }

        public void AttachScreenFx(Camera cam)
        {
            if (cam == null) return;
            cam.allowMSAA = GetMsaaSamples(antiAliasing) > 0;
            if (!cam.TryGetComponent(out AuroraScreenFX fx))
            {
                fx = cam.gameObject.AddComponent<AuroraScreenFX>();
            }
            fx.SyncFromSettings(this);
        }

        public void ApplyAndSave()
        {
            SaveToPrefs();
            ApplyAll();
        }

        public void ApplyAll()
        {
            // 1. Base Unity QualityLevel (applied first so explicit overrides below always win)
            int levelCount = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            if (levelCount > 0)
            {
                int clamped = QualityLevelForPreset(qualityPreset, levelCount);
                if (QualitySettings.GetQualityLevel() != clamped)
                {
                    QualitySettings.SetQualityLevel(clamped, false);
                }
            }

            // 2. Anti-aliasing (hardware MSAA samples)
            int msaa = GetMsaaSamples(antiAliasing);
            QualitySettings.antiAliasing = msaa;

            // 3. Real shadow configuration
            switch (shadowQuality)
            {
                case 0:
                    QualitySettings.shadows = UnityEngine.ShadowQuality.Disable;
                    QualitySettings.shadowCascades = 0;
                    break;
                case 1:
                    QualitySettings.shadows = UnityEngine.ShadowQuality.HardOnly;
                    QualitySettings.shadowResolution = ShadowResolution.Low;
                    // Hard-only shadows do not use cascades; Unity normalizes the property to 1.
                    QualitySettings.shadowCascades = 1;
                    break;
                case 2:
                    QualitySettings.shadows = UnityEngine.ShadowQuality.All;
                    QualitySettings.shadowResolution = ShadowResolution.Medium;
                    QualitySettings.shadowCascades = 2;
                    break;
                case 3:
                    QualitySettings.shadows = UnityEngine.ShadowQuality.All;
                    QualitySettings.shadowResolution = ShadowResolution.High;
                    QualitySettings.shadowCascades = 4;
                    break;
                default:
                    QualitySettings.shadows = UnityEngine.ShadowQuality.All;
                    QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
                    QualitySettings.shadowCascades = 4;
                    break;
            }
            QualitySettings.shadowDistance = shadowDistance;

            // 4. Real-time pixel light budget (guarantees simultaneous headlights, turn signals & nearby street lamps)
            QualitySettings.pixelLightCount = qualityPreset == 0 ? 12
                : (qualityPreset == 1 ? 16 : (qualityPreset == 2 ? 20 : 24));

            // 5. LOD & Anisotropic texture filtering
            QualitySettings.lodBias = Mathf.Lerp(0.65f, 1.55f, Mathf.InverseLerp(0.5f, 1.5f, drawDistanceScale));
            QualitySettings.anisotropicFiltering = qualityPreset == 0
                ? AnisotropicFiltering.Disable
                : (qualityPreset == 1 ? AnisotropicFiltering.Enable : AnisotropicFiltering.ForceEnable);

            // 6. Frame pacing (V-Sync & FPS cap)
            QualitySettings.vSyncCount = vSync ? 1 : 0;
            Application.targetFrameRate = targetFps > 0 ? targetFps : -1;

            // 6. Display mode (standalone player only; safe no-op in Editor/batchmode)
#if !UNITY_EDITOR
            if (!Application.isBatchMode)
            {
                FullScreenMode desiredMode = displayMode == 1
                    ? FullScreenMode.ExclusiveFullScreen
                    : (displayMode == 2 ? FullScreenMode.Windowed : FullScreenMode.FullScreenWindow);
                if (Screen.fullScreenMode != desiredMode)
                {
                    Screen.fullScreenMode = desiredMode;
                }
            }
#endif

            // 7. Active Terrain detail
            ApplyTerrainDetail();

            // 8. Sync ScreenFX & MSAA on active cameras
            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                AttachScreenFx(mainCam);
            }
            AuroraScreenFX[] allFx = FindObjectsByType<AuroraScreenFX>();
            for (int i = 0; i < allFx.Length; i++)
            {
                if (allFx[i] != null) allFx[i].SyncFromSettings(this);
            }

            Changed?.Invoke();
        }

        internal void ApplyTerrainDetail()
        {
            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0) return;

            float pixelError = terrainDetail == 0 ? 10f : (terrainDetail == 1 ? 4f : 1f);
            float basemapDist = terrainDetail == 0 ? 450f : (terrainDetail == 1 ? 850f : 1350f);
            float detailDensity = terrainDetail == 0 ? 0.35f : (terrainDetail == 1 ? 0.70f : 1.0f);

            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain t = terrains[i];
                if (t == null) continue;
                t.heightmapPixelError = pixelError;
                t.basemapDistance = basemapDist;
                t.detailObjectDensity = detailDensity;
            }
        }

        private void LoadFromPrefs()
        {
            LoadFromPrefsForPlatform(Application.isMobilePlatform);
        }

        internal void LoadFromPrefsForPlatform(bool mobilePlatform)
        {
            // Named saved profiles seed missing fields; custom profiles use platform defaults.
            // Explicitly saved individual choices always win over either seed.
            int platformPreset = DefaultQualityPreset(mobilePlatform);
            int savedPreset = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "QualityPreset", platformPreset), 0, 5);
            SetQualityPresetValues(savedPreset < 5 ? savedPreset : platformPreset);
            qualityPreset = savedPreset;
            antiAliasing = (AntiAliasingMode)Mathf.Clamp(
                PlayerPrefs.GetInt(PrefPrefix + "AntiAliasing", (int)antiAliasing),
                0, (int)AntiAliasingMode.Msaa4xFxaa);
            shadowQuality = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "ShadowQuality", shadowQuality), 0, 4);
            shadowDistance = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "ShadowDistance", shadowDistance), 40f, 360f);
            drawDistanceScale = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "DrawDistanceScale", drawDistanceScale), 0.5f, 1.5f);
            terrainDetail = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "TerrainDetail", terrainDetail), 0, 2);
            vSync = PlayerPrefs.GetInt(PrefPrefix + "VSync", 1) != 0;
            targetFps = NormalizeTargetFps(PlayerPrefs.GetInt(PrefPrefix + "TargetFps", 0));
            displayMode = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "DisplayMode", 0), 0, 2);

            brightness = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "Brightness", 1.0f), 0.55f, 1.55f);
            contrast = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "Contrast", 1.0f), 0.75f, 1.35f);
            saturation = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "Saturation", 1.0f), 0.65f, 1.35f);

            weather = (WeatherMode)Mathf.Clamp(
                PlayerPrefs.GetInt(PrefPrefix + "Weather", (int)WeatherMode.Clear),
                0, (int)WeatherMode.Storm);
            timeOfDayHours = Mathf.Repeat(PlayerPrefs.GetFloat(PrefPrefix + "TimeOfDayHours", 11.5f), 24f);
            dynamicTimeCycle = PlayerPrefs.GetInt(PrefPrefix + "DynamicTimeCycle", 0) != 0;

            showFps = PlayerPrefs.GetInt(PrefPrefix + "ShowFps", 1) != 0;
            showDetailedMetrics = PlayerPrefs.GetInt(PrefPrefix + "ShowDetailedMetrics", 0) != 0;
            fpsCorner = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "FpsCorner", 0), 0, 3);

            driveCamera = (CameraMode)Mathf.Clamp(
                PlayerPrefs.GetInt(PrefPrefix + "DriveCameraV2", (int)CameraMode.Rear),
                0, (int)CameraMode.Rear);
            driveFov = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "DriveFov", 62f), 52f, 84f);
            useMph = PlayerPrefs.GetInt(PrefPrefix + "UseMph", 0) != 0;
            steerSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "SteerSensitivity", 1.0f), 0.5f, 1.6f);
            tractionControl = PlayerPrefs.GetInt(PrefPrefix + "TractionControl", 1) != 0;
            cameraShake = PlayerPrefs.GetInt(PrefPrefix + "CameraShake", 1) != 0;

            glassTransparency = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "GlassTransparency", 0.82f));
            glassBlur = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "GlassBlur", 0.48f));
            glassStyle = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "GlassStyle", 0), 0, 2);
            if (!PlayerPrefs.HasKey(PrefPrefix + "GlassTransparency") && PlayerPrefs.HasKey(PrefPrefix + "GlassOpacity"))
            {
                float legacyOpacity = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "GlassOpacity", 0.45f), 0.35f, 0.90f);
                glassTransparency = Mathf.InverseLerp(0.90f, 0.35f, legacyOpacity);
            }
            glassOpacity = Mathf.Lerp(0.90f, 0.35f, glassTransparency);
            uiScale = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "UiScale", 1.0f), 0.85f, 1.25f);
            showControlHints = PlayerPrefs.GetInt(PrefPrefix + "ShowControlHints", 1) != 0;
            showCompass = PlayerPrefs.GetInt(PrefPrefix + "ShowCompass", 1) != 0;

            masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioMaster", 1f));
            musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioMusic", .55f));
            effectsVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioEffects", .80f));
            engineVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioEngine", .95f));
            ambienceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioAmbience", .65f));
        }

        private void SaveToPrefs()
        {
            PlayerPrefs.SetInt(PrefPrefix + "QualityPreset", qualityPreset);
            PlayerPrefs.SetInt(PrefPrefix + "AntiAliasing", (int)antiAliasing);
            PlayerPrefs.SetInt(PrefPrefix + "ShadowQuality", shadowQuality);
            PlayerPrefs.SetFloat(PrefPrefix + "ShadowDistance", shadowDistance);
            PlayerPrefs.SetFloat(PrefPrefix + "DrawDistanceScale", drawDistanceScale);
            PlayerPrefs.SetInt(PrefPrefix + "TerrainDetail", terrainDetail);
            PlayerPrefs.SetInt(PrefPrefix + "VSync", vSync ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "TargetFps", targetFps);
            PlayerPrefs.SetInt(PrefPrefix + "DisplayMode", displayMode);

            PlayerPrefs.SetFloat(PrefPrefix + "Brightness", brightness);
            PlayerPrefs.SetFloat(PrefPrefix + "Contrast", contrast);
            PlayerPrefs.SetFloat(PrefPrefix + "Saturation", saturation);

            PlayerPrefs.SetInt(PrefPrefix + "Weather", (int)weather);
            PlayerPrefs.SetFloat(PrefPrefix + "TimeOfDayHours", timeOfDayHours);
            PlayerPrefs.SetInt(PrefPrefix + "DynamicTimeCycle", dynamicTimeCycle ? 1 : 0);

            PlayerPrefs.SetInt(PrefPrefix + "ShowFps", showFps ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "ShowDetailedMetrics", showDetailedMetrics ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "FpsCorner", fpsCorner);

            PlayerPrefs.SetInt(PrefPrefix + "DriveCameraV2", (int)driveCamera);
            PlayerPrefs.SetFloat(PrefPrefix + "DriveFov", driveFov);
            PlayerPrefs.SetInt(PrefPrefix + "UseMph", useMph ? 1 : 0);
            PlayerPrefs.SetFloat(PrefPrefix + "SteerSensitivity", steerSensitivity);
            PlayerPrefs.SetInt(PrefPrefix + "TractionControl", tractionControl ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "CameraShake", cameraShake ? 1 : 0);

            PlayerPrefs.SetFloat(PrefPrefix + "GlassOpacity", glassOpacity);
            PlayerPrefs.SetFloat(PrefPrefix + "GlassTransparency", glassTransparency);
            PlayerPrefs.SetFloat(PrefPrefix + "GlassBlur", glassBlur);
            PlayerPrefs.SetInt(PrefPrefix + "GlassStyle", glassStyle);
            PlayerPrefs.SetFloat(PrefPrefix + "UiScale", uiScale);
            PlayerPrefs.SetInt(PrefPrefix + "ShowControlHints", showControlHints ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "ShowCompass", showCompass ? 1 : 0);

            PlayerPrefs.SetFloat(PrefPrefix + "AudioMaster", masterVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AudioMusic", musicVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AudioEffects", effectsVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AudioEngine", engineVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AudioAmbience", ambienceVolume);
            PlayerPrefs.Save();
        }

        private static int NormalizeTargetFps(int value)
        {
            if (value <= 0) return 0;
            int best = 60;
            int bestDiff = int.MaxValue;
            for (int i = 1; i < TargetFpsOptions.Length; i++)
            {
                int diff = Mathf.Abs(TargetFpsOptions[i] - value);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = TargetFpsOptions[i];
                }
            }
            return best;
        }
    }
}
