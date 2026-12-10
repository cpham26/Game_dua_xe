using System;
using System.Reflection;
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
        public enum WaterDetailMode { Low, Standard, Ultra }
        public enum HudDisplayMode { Full = 0, Minimal = 1, Hidden = 2 }
        public enum SideMirrorDisplayMode { Off = 0, CockpitOnly = 1, Always = 2 }
        public enum PhotoCaptureResolution { Native = 0, FullHd = 1, UltraHd = 2 }
        internal const float DefaultPhotoFlightSpeed = 8f;

        private const string PrefPrefix = "AuroraSettings.";
        private const string LowWaterKeyword = "AURORA_WATER_LOW";
        private const string UltraWaterKeyword = "AURORA_WATER_ULTRA";

        public static readonly int[] TargetFpsOptions = { 0, 30, 60, 90, 120, 144 };
        private static readonly int[] DayLengths = { 60, 120, 240, 1440 };
        private static readonly PropertyInfo MeshLodThresholdProperty =
            typeof(QualitySettings).GetProperty("meshLodThreshold", BindingFlags.Public | BindingFlags.Static);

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
        private int baseQualityPreset = DefaultQualityPreset(Application.isMobilePlatform);
        private AntiAliasingMode antiAliasing = AntiAliasingMode.Fxaa;
        private int shadowQuality = 2;
        private float shadowDistance = 110f;
        private float drawDistanceScale = .90f;
        private int terrainDetail = 1;
        private WaterDetailMode waterDetail = WaterDetailMode.Standard;
        private int trafficDensity = 1;
        private int pedestrianDensity = 1;
        private int wildlifeDensity = 2;
        private int extraGreeneryDensity = 1;
        private int reflectionQuality = 1;
        private bool vehicleTireEffects = true;
        private float renderScale = 1.00f;
        private bool vSync = true;
        private int targetFps = 0;
        private int displayMode = 0;

        // Display / Light
        private bool bloomEnabled = true;
        private int ambientOcclusionQuality = Application.isMobilePlatform ? 0 : 1;
        private bool naturalCharacterMotion = true;
        private bool footstepEffects = true;
        private float sharpenStrength = 0.25f;
        private float brightness = 1.0f;
        private float contrast = 1.0f;
        private float saturation = 1.0f;

        // Environment
        private WeatherMode weather = WeatherMode.Clear;
        private double timeOfDayHours = 11.5;
        private bool dynamicTimeCycle = false;
        private int dayLengthIndex = 1;
        private bool weatherFlashes = true;
        private bool windshieldRain = true;
        private bool autoHeadlights = true;

        // Telemetry
        private bool showFps = true;
        private bool showDetailedMetrics = false;
        private int fpsCorner = 0;

        // Driving / Camera
        private CameraMode driveCamera = CameraMode.Rear;
        private float driveFov = 62f;
        private bool useMph = false;
        private float steerSensitivity = 1.0f;
        private float walkCameraSensitivity = 1.0f;
        private bool walkFreeMouseLook = false;
        private bool absEnabled = true;
        private bool tractionControl = true;
        private bool autoCenterCamera = true;
        private bool reverseVehicleOrbitHorizontal = true;
        private bool cockpitHeadMotion = true;
        private bool cameraShake = true;

        // UI
        private float glassOpacity = 0.45f;
        private float glassTransparency = 0.82f;
        private float glassBlur = 0.48f;
        private int glassStyle = 0; // 0=Pha lê trong suốt, 1=Kính sương sáng, 2=Kính khói tối
        private float uiScale = 1.0f;
        private bool showControlHints = true;
        private bool showCompass = true;
        private HudDisplayMode hudMode = HudDisplayMode.Full;
        private SideMirrorDisplayMode sideMirrorMode = SideMirrorDisplayMode.Always;
        private bool minimapRotateWithCar = true;

        // Photo Mode preferences. Composition, FOV, roll and exposure remain temporary shot state.
        private PhotoCaptureResolution photoResolution = PhotoCaptureResolution.FullHd;
        private float photoCameraSensitivity = 1.0f;
        private float photoFlightSpeed = DefaultPhotoFlightSpeed;
        private bool photoInvertY;
        private bool photoCompositionGrid = true;

        // Audio mix. Separate buses keep motor, effects, score, and world ambience adjustable.
        private float masterVolume = 1f;
        private float musicVolume = .55f;
        private float effectsVolume = .80f;
        private float engineVolume = .95f;
        private float ambienceVolume = .65f;
        private bool cabinAudioMuffling = true;

        private bool loaded;

        // Graphics properties
        public int QualityPreset
        {
            get => qualityPreset;
            set
            {
                qualityPreset = Mathf.Clamp(value, 0, 5);
                if (qualityPreset < 5) baseQualityPreset = qualityPreset;
            }
        }

        internal int EffectiveQualityPreset => baseQualityPreset;

        public AntiAliasingMode AntiAliasing
        {
            get => antiAliasing;
            set => antiAliasing = (AntiAliasingMode)Mathf.Clamp((int)value, 0, (int)AntiAliasingMode.Msaa4xFxaa);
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

        public WaterDetailMode WaterDetail
        {
            get => waterDetail;
            set => waterDetail = (WaterDetailMode)Mathf.Clamp((int)value, 0, (int)WaterDetailMode.Ultra);
        }

        public int TrafficDensity
        {
            get => trafficDensity;
            set => trafficDensity = Mathf.Clamp(value, 0, 2);
        }

        public int WildlifeDensity
        {
            get => wildlifeDensity;
            set => wildlifeDensity = Mathf.Clamp(value, 0, 3);
        }

        public int ExtraGreeneryDensity
        {
            get => extraGreeneryDensity;
            set => extraGreeneryDensity = Mathf.Clamp(value, 0, 2);
        }

        public int ReflectionQuality
        {
            get => reflectionQuality;
            set => reflectionQuality = Mathf.Clamp(value, 0, 2);
        }

        public bool VehicleTireEffects
        {
            get => vehicleTireEffects;
            set => vehicleTireEffects = value;
        }

        public float RenderScale
        {
            get => renderScale;
            set => renderScale = Mathf.Clamp(value, 0.70f, 1.00f);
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
        public bool BloomEnabled
        {
            get => bloomEnabled;
            set => bloomEnabled = value;
        }

        public int AmbientOcclusionQuality
        {
            get => ambientOcclusionQuality;
            set => ambientOcclusionQuality = Mathf.Clamp(value, 0, 2);
        }

        public bool NaturalCharacterMotion
        {
            get => naturalCharacterMotion;
            set => naturalCharacterMotion = value;
        }

        public bool FootstepEffects
        {
            get => footstepEffects;
            set => footstepEffects = value;
        }

        public float SharpenStrength
        {
            get => sharpenStrength;
            set => sharpenStrength = Mathf.Clamp01(value);
        }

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
            set => weather = (WeatherMode)Mathf.Clamp((int)value, 0, (int)WeatherMode.Storm);
        }

        public float TimeOfDayHours
        {
            get => (float)timeOfDayHours;
            set => timeOfDayHours = Mathf.Repeat(value, 24f);
        }

        public bool DynamicTimeCycle
        {
            get => dynamicTimeCycle;
            set => dynamicTimeCycle = value;
        }

        public int DayLengthIndex
        {
            get => dayLengthIndex;
            set => dayLengthIndex = Mathf.Clamp(value, 0, DayLengths.Length - 1);
        }

        public int DayLengthMinutes => DayLengths[dayLengthIndex];

        public bool WeatherFlashes
        {
            get => weatherFlashes;
            set => weatherFlashes = value;
        }

        public bool WindshieldRain
        {
            get => windshieldRain;
            set => windshieldRain = value;
        }

        public bool AutoHeadlights
        {
            get => autoHeadlights;
            set => autoHeadlights = value;
        }

        internal void AdvanceDayClock(float deltaTime)
        {
            if (dynamicTimeCycle && deltaTime > 0f)
                timeOfDayHours = (timeOfDayHours + deltaTime * 24d / (DayLengthMinutes * 60d)) % 24d;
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

        public bool AbsEnabled
        {
            get => absEnabled;
            set => absEnabled = value;
        }

        public bool TractionControl
        {
            get => tractionControl;
            set => tractionControl = value;
        }

        public bool AutoCenterCamera
        {
            get => autoCenterCamera;
            set => autoCenterCamera = value;
        }

        public bool ReverseVehicleOrbitHorizontal
        {
            get => reverseVehicleOrbitHorizontal;
            set => reverseVehicleOrbitHorizontal = value;
        }

        internal float VehicleOrbitYawDelta(float mouseDelta, float sensitivity) =>
            mouseDelta * sensitivity * (reverseVehicleOrbitHorizontal ? 1f : -1f);

        public bool CockpitHeadMotion
        {
            get => cockpitHeadMotion;
            set => cockpitHeadMotion = value;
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

        public HudDisplayMode HudMode
        {
            get => hudMode;
            set => hudMode = (HudDisplayMode)Mathf.Clamp((int)value, 0, (int)HudDisplayMode.Hidden);
        }

        public SideMirrorDisplayMode SideMirrorMode
        {
            get => sideMirrorMode;
            set => sideMirrorMode = (SideMirrorDisplayMode)Mathf.Clamp((int)value, 0, (int)SideMirrorDisplayMode.Always);
        }

        public bool ShowSideMirrors
        {
            get => sideMirrorMode != SideMirrorDisplayMode.Off;
            set => sideMirrorMode = value
                ? (sideMirrorMode == SideMirrorDisplayMode.Off ? SideMirrorDisplayMode.Always : sideMirrorMode)
                : SideMirrorDisplayMode.Off;
        }

        public bool MinimapRotateWithCar
        {
            get => minimapRotateWithCar;
            set => minimapRotateWithCar = value;
        }

        public PhotoCaptureResolution PhotoResolution
        {
            get => photoResolution;
            set => photoResolution = (PhotoCaptureResolution)Mathf.Clamp((int)value, 0, (int)PhotoCaptureResolution.UltraHd);
        }

        public float PhotoCameraSensitivity
        {
            get => photoCameraSensitivity;
            set => photoCameraSensitivity = Mathf.Clamp(value, .25f, 3f);
        }

        public float PhotoFlightSpeed
        {
            get => photoFlightSpeed;
            set => photoFlightSpeed = Mathf.Clamp(value, 1f, 30f);
        }

        public bool PhotoInvertY
        {
            get => photoInvertY;
            set => photoInvertY = value;
        }

        public bool PhotoCompositionGrid
        {
            get => photoCompositionGrid;
            set => photoCompositionGrid = value;
        }

        public int PedestrianDensity
        {
            get => pedestrianDensity;
            set => pedestrianDensity = Mathf.Clamp(value, 0, 2);
        }

        public float WalkCameraSensitivity
        {
            get => walkCameraSensitivity;
            set => walkCameraSensitivity = Mathf.Clamp(value, .5f, 2f);
        }

        public bool WalkFreeMouseLook
        {
            get => walkFreeMouseLook;
            set => walkFreeMouseLook = value;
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

        public bool CabinAudioMuffling
        {
            get => cabinAudioMuffling;
            set => cabinAudioMuffling = value;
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
            if (dynamicTimeCycle)
            {
                PlayerPrefs.SetFloat(PrefPrefix + "TimeOfDayHours", TimeOfDayHours);
                PlayerPrefs.Save();
            }
            shuttingDown = true;
            if (Application.isPlaying) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            if (instance == this)
            {
                ApplyWaterDetail(WaterDetailMode.Standard);
                instance = null;
            }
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
            int minutes = Mathf.FloorToInt(Mathf.Repeat(hours, 24f) * 60f + .0001f) % 1440;
            return $"{minutes / 60:00}:{minutes % 60:00}";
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
            QualityPreset = preset;
            if (qualityPreset < 5)
            {
                ambientOcclusionQuality = qualityPreset < 2 ? 0 : qualityPreset == 2 ? 1 : 2;
                footstepEffects = qualityPreset > 0;
                waterDetail = qualityPreset == 0 ? WaterDetailMode.Low :
                    qualityPreset == 4 ? WaterDetailMode.Ultra : WaterDetailMode.Standard;
                pedestrianDensity = qualityPreset == 0 ? 0 : qualityPreset >= 3 ? 2 : 1;
                wildlifeDensity = qualityPreset == 0 ? 1 : qualityPreset == 4 ? 3 : 2;
                extraGreeneryDensity = qualityPreset == 4 ? 2 : 1;
                sharpenStrength = qualityPreset == 0 ? 0f : 0.25f;
            }
            switch (qualityPreset)
            {
                case 0: // Thấp
                    antiAliasing = AntiAliasingMode.Off;
                    shadowQuality = 1;
                    shadowDistance = 55f;
                    drawDistanceScale = 0.65f;
                    terrainDetail = 0;
                    reflectionQuality = 0;
                    vehicleTireEffects = false;
                    bloomEnabled = false;
                    trafficDensity = 0;
                    renderScale = 0.80f;
                    break;
                case 1: // Trung bình
                    antiAliasing = AntiAliasingMode.Fxaa;
                    shadowQuality = 1;
                    shadowDistance = 100f;
                    drawDistanceScale = 0.85f;
                    terrainDetail = 1;
                    reflectionQuality = 1;
                    vehicleTireEffects = true;
                    bloomEnabled = true;
                    trafficDensity = 1;
                    renderScale = 1.00f;
                    break;
                case 2: // Cao
                    antiAliasing = AntiAliasingMode.Fxaa;
                    shadowQuality = 2;
                    shadowDistance = 110f;
                    drawDistanceScale = .90f;
                    terrainDetail = 1;
                    reflectionQuality = 1;
                    vehicleTireEffects = true;
                    bloomEnabled = true;
                    trafficDensity = 1;
                    renderScale = 1.00f;
                    break;
                case 3: // Rất cao
                    antiAliasing = AntiAliasingMode.Fxaa;
                    shadowQuality = 3;
                    shadowDistance = 180f;
                    drawDistanceScale = 1.0f;
                    terrainDetail = 2;
                    reflectionQuality = 2;
                    vehicleTireEffects = true;
                    bloomEnabled = true;
                    trafficDensity = 2;
                    renderScale = 1.00f;
                    break;
                case 4: // Siêu cao
                    antiAliasing = AntiAliasingMode.Msaa4xFxaa;
                    shadowQuality = 4;
                    shadowDistance = 260f;
                    drawDistanceScale = 1.25f;
                    terrainDetail = 2;
                    reflectionQuality = 2;
                    vehicleTireEffects = true;
                    bloomEnabled = true;
                    trafficDensity = 2;
                    renderScale = 1.00f;
                    break;
                default: // 5 = Tùy chỉnh (preserve individual choices)
                    break;
            }
        }

        internal static int DefaultQualityPreset(bool mobilePlatform) => mobilePlatform ? 1 : 2;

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
            dayLengthIndex = 1;
            weatherFlashes = true;
            windshieldRain = true;
            autoHeadlights = true;

            showFps = true;
            showDetailedMetrics = false;
            fpsCorner = 0;

            driveCamera = CameraMode.Rear;
            driveFov = 62f;
            useMph = false;
            steerSensitivity = 1.0f;
            walkCameraSensitivity = 1f;
            walkFreeMouseLook = false;
            naturalCharacterMotion = true;
            absEnabled = true;
            tractionControl = true;
            autoCenterCamera = true;
            reverseVehicleOrbitHorizontal = true;
            cockpitHeadMotion = true;
            cameraShake = true;

            glassTransparency = 0.82f;
            glassBlur = 0.48f;
            glassStyle = 0;
            glassOpacity = Mathf.Lerp(0.90f, 0.35f, glassTransparency);
            uiScale = 1.0f;
            showControlHints = true;
            showCompass = true;
            hudMode = HudDisplayMode.Full;
            sideMirrorMode = SideMirrorDisplayMode.Always;
            minimapRotateWithCar = true;
            photoResolution = PhotoCaptureResolution.FullHd;
            photoCameraSensitivity = 1f;
            photoFlightSpeed = DefaultPhotoFlightSpeed;
            photoInvertY = false;
            photoCompositionGrid = true;

            masterVolume = 1f;
            musicVolume = .55f;
            effectsVolume = .80f;
            engineVolume = .95f;
            ambienceVolume = .65f;
            cabinAudioMuffling = true;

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

        public void ApplyLightPreference(bool saveToPrefs = true)
        {
            if (saveToPrefs) SaveToPrefs();
            Changed?.Invoke();
        }

        public void ApplyAndSave()
        {
            SaveToPrefs();
            ApplyAll();
        }

        public void ApplyAll()
        {
            int basePreset = EffectiveQualityPreset;
            // 1. Base Unity QualityLevel (applied first so explicit overrides below always win)
            int levelCount = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            if (levelCount > 0)
            {
                int clamped = QualityLevelForPreset(basePreset, levelCount);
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

            // Reserve per-pixel lights for nearby emitters while bounding forward multi-pass cost.
            QualitySettings.pixelLightCount = basePreset switch
            {
                0 => 4,
                1 => 6,
                2 => 8,
                3 => 10,
                _ => 12
            };
            QualitySettings.realtimeReflectionProbes = reflectionQuality > 0;

            // 5. LOD & Anisotropic texture filtering
            QualitySettings.lodBias = Mathf.Lerp(0.65f, 1.55f, Mathf.InverseLerp(0.5f, 1.5f, drawDistanceScale));
            if (MeshLodThresholdProperty != null && MeshLodThresholdProperty.CanWrite && MeshLodThresholdProperty.PropertyType == typeof(float))
            {
                float meshThreshold = Mathf.Lerp(1.5f, 0.75f, Mathf.InverseLerp(0.5f, 1.5f, drawDistanceScale));
                MeshLodThresholdProperty.SetValue(null, meshThreshold);
            }
            QualitySettings.anisotropicFiltering = basePreset == 0
                ? AnisotropicFiltering.Disable
                : (basePreset == 1 ? AnisotropicFiltering.Enable : AnisotropicFiltering.ForceEnable);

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
            ApplyWaterDetail(waterDetail);

            // Existing effects refresh through Changed. A newly loaded main camera may need an effect.
            Camera mainCam = Camera.main;
            if (mainCam != null && !mainCam.TryGetComponent<AuroraScreenFX>(out _))
            {
                AttachScreenFx(mainCam);
            }

            Changed?.Invoke();
        }

        private static void ApplyWaterDetail(WaterDetailMode detail)
        {
            if (detail == WaterDetailMode.Low) Shader.EnableKeyword(LowWaterKeyword);
            else Shader.DisableKeyword(LowWaterKeyword);
            if (detail == WaterDetailMode.Ultra) Shader.EnableKeyword(UltraWaterKeyword);
            else Shader.DisableKeyword(UltraWaterKeyword);
        }

        internal void ApplyTerrainDetail()
        {
            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0) return;

            float pixelError = terrainDetail == 0 ? 14f : (terrainDetail == 1 ? 5f : 3f);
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
            int platformPreset = DefaultQualityPreset(mobilePlatform);
            int savedPreset = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "QualityPreset", platformPreset), 0, 5);
            int savedBasePreset = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "BaseQualityPreset", platformPreset), 0, 4);
            SetQualityPresetValues(savedPreset < 5 ? savedPreset : savedBasePreset);
            QualityPreset = savedPreset;
            antiAliasing = (AntiAliasingMode)Mathf.Clamp(
                PlayerPrefs.GetInt(PrefPrefix + "AntiAliasing", (int)antiAliasing),
                0, (int)AntiAliasingMode.Msaa4xFxaa);
            shadowQuality = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "ShadowQuality", shadowQuality), 0, 4);
            shadowDistance = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "ShadowDistance", shadowDistance), 40f, 360f);
            drawDistanceScale = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "DrawDistanceScale", drawDistanceScale), 0.5f, 1.5f);
            terrainDetail = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "TerrainDetail", terrainDetail), 0, 2);
            WaterDetail = (WaterDetailMode)PlayerPrefs.GetInt(PrefPrefix + "WaterDetail", (int)waterDetail);
            trafficDensity = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "TrafficDensity", trafficDensity), 0, 2);
            WildlifeDensity = PlayerPrefs.GetInt(PrefPrefix + "WildlifeDensity", wildlifeDensity);
            ExtraGreeneryDensity = PlayerPrefs.GetInt(PrefPrefix + "ExtraGreeneryDensity", extraGreeneryDensity);
            reflectionQuality = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "ReflectionQuality", reflectionQuality), 0, 2);
            vehicleTireEffects = PlayerPrefs.GetInt(PrefPrefix + "VehicleTireEffects", vehicleTireEffects ? 1 : 0) != 0;
            renderScale = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "RenderScale", renderScale), 0.70f, 1.00f);
            vSync = PlayerPrefs.GetInt(PrefPrefix + "VSync", 1) != 0;
            targetFps = NormalizeTargetFps(PlayerPrefs.GetInt(PrefPrefix + "TargetFps", 0));
            displayMode = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "DisplayMode", 0), 0, 2);

            bloomEnabled = PlayerPrefs.GetInt(PrefPrefix + "BloomEnabled", bloomEnabled ? 1 : 0) != 0;
            AmbientOcclusionQuality = PlayerPrefs.GetInt(PrefPrefix + "AmbientOcclusionQuality", ambientOcclusionQuality);
            naturalCharacterMotion = PlayerPrefs.GetInt(PrefPrefix + "NaturalCharacterMotion", 1) != 0;
            footstepEffects = PlayerPrefs.GetInt(PrefPrefix + "FootstepEffects", footstepEffects ? 1 : 0) != 0;
            SharpenStrength = PlayerPrefs.GetFloat(PrefPrefix + "SharpenStrength", sharpenStrength);
            brightness = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "Brightness", 1.0f), 0.55f, 1.55f);
            contrast = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "Contrast", 1.0f), 0.75f, 1.35f);
            saturation = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "Saturation", 1.0f), 0.65f, 1.35f);

            weather = (WeatherMode)Mathf.Clamp(
                PlayerPrefs.GetInt(PrefPrefix + "Weather", (int)WeatherMode.Clear),
                0, (int)WeatherMode.Storm);
            timeOfDayHours = Mathf.Repeat(PlayerPrefs.GetFloat(PrefPrefix + "TimeOfDayHours", 11.5f), 24f);
            dynamicTimeCycle = PlayerPrefs.GetInt(PrefPrefix + "DynamicTimeCycle", 0) != 0;
            DayLengthIndex = PlayerPrefs.GetInt(PrefPrefix + "DayLengthIndex", 1);
            weatherFlashes = PlayerPrefs.GetInt(PrefPrefix + "WeatherFlashes", 1) != 0;
            windshieldRain = PlayerPrefs.GetInt(PrefPrefix + "WindshieldRain", 1) != 0;
            autoHeadlights = PlayerPrefs.GetInt(PrefPrefix + "AutoHeadlights", 1) != 0;

            showFps = PlayerPrefs.GetInt(PrefPrefix + "ShowFps", 1) != 0;
            showDetailedMetrics = PlayerPrefs.GetInt(PrefPrefix + "ShowDetailedMetrics", 0) != 0;
            fpsCorner = Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "FpsCorner", 0), 0, 3);

            driveCamera = (CameraMode)Mathf.Clamp(
                PlayerPrefs.GetInt(PrefPrefix + "DriveCameraV2", (int)CameraMode.Rear),
                0, (int)CameraMode.Rear);
            driveFov = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "DriveFov", 62f), 52f, 84f);
            useMph = PlayerPrefs.GetInt(PrefPrefix + "UseMph", 0) != 0;
            steerSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(PrefPrefix + "SteerSensitivity", 1.0f), 0.5f, 1.6f);
            WalkCameraSensitivity = PlayerPrefs.GetFloat(PrefPrefix + "WalkCameraSensitivity", 1f);
            walkFreeMouseLook = PlayerPrefs.GetInt(PrefPrefix + "WalkFreeMouseLook", 0) != 0;
            PedestrianDensity = PlayerPrefs.GetInt(PrefPrefix + "PedestrianDensity", pedestrianDensity);
            absEnabled = PlayerPrefs.GetInt(PrefPrefix + "AbsEnabled", 1) != 0;
            tractionControl = PlayerPrefs.GetInt(PrefPrefix + "TractionControl", 1) != 0;
            autoCenterCamera = PlayerPrefs.GetInt(PrefPrefix + "AutoCenterCamera", 1) != 0;
            reverseVehicleOrbitHorizontal = PlayerPrefs.GetInt(PrefPrefix + "ReverseVehicleOrbitHorizontal", 1) != 0;
            cockpitHeadMotion = PlayerPrefs.GetInt(PrefPrefix + "CockpitHeadMotion", 1) != 0;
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
            hudMode = (HudDisplayMode)Mathf.Clamp(PlayerPrefs.GetInt(PrefPrefix + "HudMode", (int)HudDisplayMode.Full), 0, (int)HudDisplayMode.Hidden);
            if (PlayerPrefs.HasKey(PrefPrefix + "SideMirrorMode"))
            {
                sideMirrorMode = (SideMirrorDisplayMode)Mathf.Clamp(
                    PlayerPrefs.GetInt(PrefPrefix + "SideMirrorMode", (int)SideMirrorDisplayMode.Always),
                    0, (int)SideMirrorDisplayMode.Always);
            }
            else if (PlayerPrefs.HasKey(PrefPrefix + "ShowSideMirrors"))
            {
                sideMirrorMode = PlayerPrefs.GetInt(PrefPrefix + "ShowSideMirrors", 1) != 0
                    ? SideMirrorDisplayMode.Always
                    : SideMirrorDisplayMode.Off;
            }
            else
            {
                sideMirrorMode = SideMirrorDisplayMode.Always;
            }
            minimapRotateWithCar = PlayerPrefs.GetInt(PrefPrefix + "MinimapRotateWithCar", 1) != 0;
            PhotoResolution = (PhotoCaptureResolution)PlayerPrefs.GetInt(PrefPrefix + "PhotoResolution", (int)PhotoCaptureResolution.FullHd);
            PhotoCameraSensitivity = PlayerPrefs.GetFloat(PrefPrefix + "PhotoCameraSensitivity", 1f);
            PhotoFlightSpeed = PlayerPrefs.GetFloat(PrefPrefix + "PhotoFlightSpeed", DefaultPhotoFlightSpeed);
            photoInvertY = PlayerPrefs.GetInt(PrefPrefix + "PhotoInvertY", 0) != 0;
            photoCompositionGrid = PlayerPrefs.GetInt(PrefPrefix + "PhotoCompositionGrid", 1) != 0;

            masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioMaster", 1f));
            musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioMusic", .55f));
            effectsVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioEffects", .80f));
            engineVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioEngine", .95f));
            ambienceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefPrefix + "AudioAmbience", .65f));
            cabinAudioMuffling = PlayerPrefs.GetInt(PrefPrefix + "CabinAudioMuffling", 1) != 0;
        }

        private void SaveToPrefs()
        {
            PlayerPrefs.SetInt(PrefPrefix + "QualityPreset", qualityPreset);
            PlayerPrefs.SetInt(PrefPrefix + "BaseQualityPreset", baseQualityPreset);
            PlayerPrefs.SetInt(PrefPrefix + "AntiAliasing", (int)antiAliasing);
            PlayerPrefs.SetInt(PrefPrefix + "ShadowQuality", shadowQuality);
            PlayerPrefs.SetFloat(PrefPrefix + "ShadowDistance", shadowDistance);
            PlayerPrefs.SetFloat(PrefPrefix + "DrawDistanceScale", drawDistanceScale);
            PlayerPrefs.SetInt(PrefPrefix + "TerrainDetail", terrainDetail);
            PlayerPrefs.SetInt(PrefPrefix + "WaterDetail", (int)waterDetail);
            PlayerPrefs.SetInt(PrefPrefix + "TrafficDensity", trafficDensity);
            PlayerPrefs.SetInt(PrefPrefix + "WildlifeDensity", wildlifeDensity);
            PlayerPrefs.SetInt(PrefPrefix + "ExtraGreeneryDensity", extraGreeneryDensity);
            PlayerPrefs.SetInt(PrefPrefix + "ReflectionQuality", reflectionQuality);
            PlayerPrefs.SetInt(PrefPrefix + "VehicleTireEffects", vehicleTireEffects ? 1 : 0);
            PlayerPrefs.SetFloat(PrefPrefix + "RenderScale", renderScale);
            PlayerPrefs.SetInt(PrefPrefix + "VSync", vSync ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "TargetFps", targetFps);
            PlayerPrefs.SetInt(PrefPrefix + "DisplayMode", displayMode);

            PlayerPrefs.SetInt(PrefPrefix + "BloomEnabled", bloomEnabled ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "AmbientOcclusionQuality", ambientOcclusionQuality);
            PlayerPrefs.SetInt(PrefPrefix + "NaturalCharacterMotion", naturalCharacterMotion ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "FootstepEffects", footstepEffects ? 1 : 0);
            PlayerPrefs.SetFloat(PrefPrefix + "SharpenStrength", sharpenStrength);
            PlayerPrefs.SetFloat(PrefPrefix + "Brightness", brightness);
            PlayerPrefs.SetFloat(PrefPrefix + "Contrast", contrast);
            PlayerPrefs.SetFloat(PrefPrefix + "Saturation", saturation);

            PlayerPrefs.SetInt(PrefPrefix + "Weather", (int)weather);
            PlayerPrefs.SetFloat(PrefPrefix + "TimeOfDayHours", TimeOfDayHours);
            PlayerPrefs.SetInt(PrefPrefix + "DynamicTimeCycle", dynamicTimeCycle ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "DayLengthIndex", dayLengthIndex);
            PlayerPrefs.SetInt(PrefPrefix + "WeatherFlashes", weatherFlashes ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "WindshieldRain", windshieldRain ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "AutoHeadlights", autoHeadlights ? 1 : 0);

            PlayerPrefs.SetInt(PrefPrefix + "ShowFps", showFps ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "ShowDetailedMetrics", showDetailedMetrics ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "FpsCorner", fpsCorner);

            PlayerPrefs.SetInt(PrefPrefix + "DriveCameraV2", (int)driveCamera);
            PlayerPrefs.SetFloat(PrefPrefix + "DriveFov", driveFov);
            PlayerPrefs.SetInt(PrefPrefix + "UseMph", useMph ? 1 : 0);
            PlayerPrefs.SetFloat(PrefPrefix + "SteerSensitivity", steerSensitivity);
            PlayerPrefs.SetFloat(PrefPrefix + "WalkCameraSensitivity", walkCameraSensitivity);
            PlayerPrefs.SetInt(PrefPrefix + "WalkFreeMouseLook", walkFreeMouseLook ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "PedestrianDensity", pedestrianDensity);
            PlayerPrefs.SetInt(PrefPrefix + "AbsEnabled", absEnabled ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "TractionControl", tractionControl ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "AutoCenterCamera", autoCenterCamera ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "ReverseVehicleOrbitHorizontal", reverseVehicleOrbitHorizontal ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "CockpitHeadMotion", cockpitHeadMotion ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "CameraShake", cameraShake ? 1 : 0);

            PlayerPrefs.SetFloat(PrefPrefix + "GlassOpacity", glassOpacity);
            PlayerPrefs.SetFloat(PrefPrefix + "GlassTransparency", glassTransparency);
            PlayerPrefs.SetFloat(PrefPrefix + "GlassBlur", glassBlur);
            PlayerPrefs.SetInt(PrefPrefix + "GlassStyle", glassStyle);
            PlayerPrefs.SetFloat(PrefPrefix + "UiScale", uiScale);
            PlayerPrefs.SetInt(PrefPrefix + "ShowControlHints", showControlHints ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "ShowCompass", showCompass ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "HudMode", (int)hudMode);
            PlayerPrefs.SetInt(PrefPrefix + "SideMirrorMode", (int)sideMirrorMode);
            PlayerPrefs.SetInt(PrefPrefix + "ShowSideMirrors", ShowSideMirrors ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "MinimapRotateWithCar", minimapRotateWithCar ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "PhotoResolution", (int)photoResolution);
            PlayerPrefs.SetFloat(PrefPrefix + "PhotoCameraSensitivity", photoCameraSensitivity);
            PlayerPrefs.SetFloat(PrefPrefix + "PhotoFlightSpeed", photoFlightSpeed);
            PlayerPrefs.SetInt(PrefPrefix + "PhotoInvertY", photoInvertY ? 1 : 0);
            PlayerPrefs.SetInt(PrefPrefix + "PhotoCompositionGrid", photoCompositionGrid ? 1 : 0);

            PlayerPrefs.SetFloat(PrefPrefix + "AudioMaster", masterVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AudioMusic", musicVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AudioEffects", effectsVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AudioEngine", engineVolume);
            PlayerPrefs.SetFloat(PrefPrefix + "AudioAmbience", ambienceVolume);
            PlayerPrefs.SetInt(PrefPrefix + "CabinAudioMuffling", cabinAudioMuffling ? 1 : 0);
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
