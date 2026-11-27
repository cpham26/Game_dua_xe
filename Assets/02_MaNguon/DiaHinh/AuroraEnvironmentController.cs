using System;
using System.Collections.Generic;
using System.Reflection;
using TeslaRoadster.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Live runtime Environment, Sky, Sun, Fog, Wet Road Surface, Dynamic Street & Stadium
    /// Illumination, and 3D Rain/Storm Lightning controller for Aurora Island. Clones all
    /// materials at runtime (HideFlags.DontSave) and restores original baked assets &
    /// RenderSettings cleanly on OnDestroy.
    /// Dynamically attaches a real UnityEngine.ParticleSystem rain rig when ParticleSystemModule
    /// is loaded, with a zero-dependency procedural 3D rain-streak mesh fallback for minimal builds.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraEnvironmentController : MonoBehaviour
    {
        private static readonly int ExposureId = Shader.PropertyToID("_Exposure");
        private static readonly int SkyTintId = Shader.PropertyToID("_SkyTint");
        private static readonly int GroundColorId = Shader.PropertyToID("_GroundColor");
        private static readonly int AtmosphereId = Shader.PropertyToID("_AtmosphereThickness");
        private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private const int StreetLightPoolSize = 14;
        private const int StreetLightForcePixelCount = 8;
        private const float StreetLightMaxDistance = 140f;
        private const float StreetLightFadeStartDistance = 95f;
        private const float StreetLightRepickInterval = 0.10f;

        private static readonly Color StreetLampEmissiveTint = new Color(1.00f, 0.890f, 0.639f, 1f); // #FFE3A3
        private static readonly Color StreetLampSpotColor = new Color(1.00f, 0.851f, 0.588f, 1f);    // #FFD996
        private static readonly Color StreetLampHaloTint = new Color(1.00f, 0.910f, 0.680f, 1f);

        private static readonly string[] WettableRoadMaterialNames =
        {
            "Asphalt",
            "TownPaving",
            "Shoulders",
            "Sidewalk",
            "CircuitRunoff"
        };

        private sealed class RoadMaterialLink
        {
            public Renderer renderer;
            public int slotIndex;
            public Material originalMaterial;
            public Material runtimeMaterial;
        }

        private sealed class RoadRuntimeClone
        {
            public Material clone;
            public Color originalColor;
            public float originalGlossiness;
            public bool hasColor;
            public bool hasGlossiness;
        }

        private sealed class LampRuntimeClone
        {
            public Material clone;
            public Color originalColor;
            public bool hasColor;
            public bool hasEmission;
        }

        private struct StreetLampEntry
        {
            public Vector3 lightPos;
            public Vector3 haloPos;
            public float scale;
        }

        private struct StreetLightSlot
        {
            public Light spot;
            public Transform lightTransform;
            public Transform haloTransform;
            public MeshRenderer haloRenderer;
            public MaterialPropertyBlock haloProps;
        }

        public static AuroraEnvironmentController Current { get; private set; }
        private static bool appQuitting;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null;
            appQuitting = false;
        }

        public float WetGripMultiplier { get; private set; } = 1.0f;
        public bool ShouldAutoHeadlights { get; private set; }
        public string CurrentWeatherLabel { get; private set; } = "Quang đãng";
        public string CurrentTimeLabel { get; private set; } = "11:30";
        public bool IsRainActive { get; private set; }
        public float StreetLampFactor { get; private set; }

        // Cached original scene lighting & sky state (restored on OnDestroy)
        private Light sunLight;
        private Quaternion origSunRotation;
        private Color origSunColor;
        private float origSunIntensity;
        private float origSunShadowStrength;
        private LightShadows origSunShadows;
        private bool hasOrigSun;

        private Material origSkybox;
        private Material runtimeSkybox;
        private AmbientMode origAmbientMode;
        private Color origAmbientSky;
        private Color origAmbientEquator;
        private Color origAmbientGround;
        private bool origFog;
        private FogMode origFogMode;
        private Color origFogColor;
        private float origFogDensity;
        private bool capturedOrigRenderSettings;

        // Runtime cloned wettable road materials (never mutate disk .mat assets!)
        private readonly List<RoadMaterialLink> roadLinks = new List<RoadMaterialLink>(128);
        private readonly Dictionary<Material, RoadRuntimeClone> roadClones = new Dictionary<Material, RoadRuntimeClone>(8);
        private bool roadMaterialsScanned;
        private bool roadsUsingClones;
        private float appliedWetness = -1f;

        // Dynamic Street Lamps & Stadium/City Night Illumination (zero disk asset mutation)
        private readonly List<StreetLampEntry> streetLamps = new List<StreetLampEntry>(700);
        private readonly List<RoadMaterialLink> lampMaterialLinks = new List<RoadMaterialLink>(768);
        private readonly Dictionary<Material, LampRuntimeClone> lampClones = new Dictionary<Material, LampRuntimeClone>(16);
        private readonly int[] selectedLampIndices = new int[StreetLightPoolSize];
        private readonly float[] selectedLampDistSq = new float[StreetLightPoolSize];
        private int selectedLampCount;
        private bool streetLampsScanned;
        private bool lampsUsingClones;
        private float appliedLampFactor = -1f;
        private float streetLightRepickTimer;
        private Vector3 lastStreetLightAnchor;
        private bool streetLightsWereActive;
        private Transform streetLightPoolRoot;
        private StreetLightSlot[] streetLightSlots;
        private Mesh streetHaloMesh;
        private Texture2D streetHaloTexture;
        private Material streetHaloMaterial;

        // Rain system (real ParticleSystem via reflection when module exists + 3D mesh fallback)
        private Transform rainRoot;
        private Component rainParticleSystem;
        private Material rainMaterial;
        private Texture2D rainStreakTexture;
        private bool rainModuleAvailable;
        private bool rainConfiguredForStorm;
        private bool rainCurrentlyPlaying;

        // Reflection cache for UnityEngine.ParticleSystem (avoids compile break when minimal manifest omits particlesystem)
        private Type psType;
        private Type minMaxCurveType;
        private Type minMaxGradientType;
        private PropertyInfo psMainProp;
        private PropertyInfo psEmissionProp;
        private PropertyInfo psShapeProp;
        private PropertyInfo psVelProp;
        private MethodInfo psPlayMethod;
        private MethodInfo psStopMethod;
        private MethodInfo psSimulateMethod;
        private object stopAndClearEnum;

        // Procedural 3D rain streak mesh fallback (used only if ParticleSystemModule is stripped)
        private MeshFilter fallbackRainFilter;
        private MeshRenderer fallbackRainRenderer;
        private Mesh fallbackRainMesh;
        private Vector3[] fallbackDropPositions;
        private float[] fallbackDropSpeeds;
        private Vector3[] fallbackVerts;

        // Storm lightning state
        private float nextLightningTimer = 4.5f;
        private float lightningFlashTimer;
        private float lightningFlashDuration;
        private float lightningIntensity;
        private float pendingThunderDelay;
        private Vector3 pendingThunderPosition;

        // Cached computed values before lightning flash
        private float baseSunIntensity = 1.24f;
        private Color baseSunColor = Color.white;
        private float baseSkyExposure = 1.18f;
        private Color baseAmbientSky = new Color(0.77f, 0.82f, 0.86f);

        private bool initialized;
        private float dynamicEnvironmentRefreshTimer;
        private bool shuttingDown;
        private bool cleanedUp;
        private string boundSceneName = "AuroraIsland";

        public static AuroraEnvironmentController EnsureForIsland()
        {
            if (!Application.isPlaying || appQuitting) return null;

            if (Current != null)
            {
                Current.RefreshCameraAndSettings();
                return Current;
            }

            AuroraEnvironmentController existing = FindAnyObjectByType<AuroraEnvironmentController>();
            if (existing != null)
            {
                Current = existing;
                existing.InitializeIfNeeded();
                existing.RefreshCameraAndSettings();
                return existing;
            }

            var go = new GameObject("Aurora Environment Controller (Runtime)");
            go.hideFlags = HideFlags.DontSave;
            Current = go.AddComponent<AuroraEnvironmentController>();
            Current.InitializeIfNeeded();
            Current.RefreshCameraAndSettings();
            return Current;
        }

        private void Awake()
        {
            if (Current != null && Current != this)
            {
                if (Application.isPlaying) Destroy(gameObject);
                else DestroyImmediate(gameObject);
                return;
            }
            Current = this;
            gameObject.hideFlags = HideFlags.DontSave;
            InitializeIfNeeded();
        }

        private void OnEnable()
        {
            AuroraGameSettings.Changed += HandleSettingsChanged;
            SceneManager.sceneUnloaded += HandleSceneUnloaded;
            SceneManager.activeSceneChanged += HandleActiveSceneChanged;
            Application.quitting += HandleApplicationQuitting;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += HandleEditorPlayModeChanged;
#endif
            if (initialized && Application.isPlaying && !cleanedUp && !shuttingDown && !appQuitting)
            {
                ApplyEnvironment(AuroraGameSettings.Instance);
            }
        }

        private void UnsubscribeLifecycle()
        {
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            SceneManager.sceneUnloaded -= HandleSceneUnloaded;
            SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
            Application.quitting -= HandleApplicationQuitting;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= HandleEditorPlayModeChanged;
#endif
        }

        private void OnDisable()
        {
            UnsubscribeLifecycle();
        }

        private void OnApplicationQuit()
        {
            ShutdownAndDestroy(markAppQuitting: true);
        }

        private void HandleApplicationQuitting()
        {
            ShutdownAndDestroy(markAppQuitting: true);
        }

#if UNITY_EDITOR
        private void HandleEditorPlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode ||
                state == UnityEditor.PlayModeStateChange.EnteredEditMode)
            {
                ShutdownAndDestroy(markAppQuitting: true);
            }
        }
#endif

        private void ShutdownAndDestroy(bool markAppQuitting)
        {
            if (!cleanedUp)
            {
                cleanedUp = true;
                UnsubscribeLifecycle();
                if (Current == this) Current = null;
                RestoreRoadMaterials();
                RestoreLampMaterials();
                RestoreSceneLighting();
                CleanupStreetLightPool();
                CleanupRainResources();
            }
            shuttingDown = true;
            if (markAppQuitting) appQuitting = true;
            if (this != null && gameObject != null)
            {
                if (Application.isPlaying) Destroy(gameObject);
                else DestroyImmediate(gameObject);
            }
        }

        private void HandleSceneUnloaded(Scene unloaded)
        {
            if (cleanedUp || string.IsNullOrEmpty(boundSceneName)) return;
            if (string.Equals(unloaded.name, boundSceneName, StringComparison.Ordinal))
            {
                TeardownOnSceneExit();
            }
        }

        private void HandleActiveSceneChanged(Scene previous, Scene next)
        {
            if (cleanedUp || string.IsNullOrEmpty(boundSceneName)) return;
            if (!string.Equals(next.name, boundSceneName, StringComparison.Ordinal))
            {
                TeardownOnSceneExit();
            }
        }

        private void TeardownOnSceneExit()
        {
            if (cleanedUp) return;
            cleanedUp = true;
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            SceneManager.sceneUnloaded -= HandleSceneUnloaded;
            SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
            Application.quitting -= HandleApplicationQuitting;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= HandleEditorPlayModeChanged;
#endif
            if (Current == this) Current = null;

            RestoreRoadMaterials();
            RestoreLampMaterials();
            // Active scene has already switched away from AuroraIsland; never overwrite
            // the new scene's RenderSettings — only dispose our runtime skybox clone.
            if (runtimeSkybox != null)
            {
                if (!shuttingDown && !appQuitting) DisposeObject(runtimeSkybox);
                runtimeSkybox = null;
            }
            CleanupStreetLightPool();
            CleanupRainResources();
            if (!shuttingDown && !appQuitting) DisposeObject(gameObject);
        }

        private void OnDestroy()
        {
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            SceneManager.sceneUnloaded -= HandleSceneUnloaded;
            SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
            Application.quitting -= HandleApplicationQuitting;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= HandleEditorPlayModeChanged;
#endif
            if (Current == this) Current = null;

            if (cleanedUp) return;
            cleanedUp = true;

            RestoreRoadMaterials();
            RestoreLampMaterials();
            RestoreSceneLighting();
            CleanupStreetLightPool();
            CleanupRainResources();
        }

        private void InitializeIfNeeded()
        {
            if (initialized) return;
            initialized = true;
            Scene active = SceneManager.GetActiveScene();
            if (active.isLoaded && !string.IsNullOrEmpty(active.name))
            {
                boundSceneName = active.name;
            }

            CaptureOriginalSceneLighting();
            BuildStreetLightPool();
            EnsureStreetLampsScanned();
            BuildRainRig();
            ApplyEnvironment(AuroraGameSettings.Instance);
        }

        private void RefreshCameraAndSettings()
        {
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                settings.AttachScreenFx(mainCam);
            }
            ApplyEnvironment(settings);
        }

        private void HandleSettingsChanged()
        {
            if (!initialized) return;
            ApplyEnvironment(AuroraGameSettings.Instance);
        }

        private void Update()
        {
            if (!Application.isPlaying || !initialized || cleanedUp || shuttingDown || appQuitting) return;
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            if (settings == null) return;

            bool needsReapply = false;
            if (settings.DynamicTimeCycle)
            {
                settings.TimeOfDayHours = Mathf.Repeat(settings.TimeOfDayHours + Time.deltaTime * 0.28f, 24f);
                dynamicEnvironmentRefreshTimer += Time.deltaTime;
                if (dynamicEnvironmentRefreshTimer >= 0.1f)
                {
                    dynamicEnvironmentRefreshTimer = Mathf.Repeat(dynamicEnvironmentRefreshTimer, 0.1f);
                    needsReapply = true;
                }
            }
            else
            {
                dynamicEnvironmentRefreshTimer = 0f;
            }

            if (needsReapply)
            {
                ApplyEnvironment(settings);
            }

            if (settings.Weather == AuroraGameSettings.WeatherMode.Storm && pendingThunderDelay > 0f && Time.timeScale > 0f)
            {
                pendingThunderDelay = Mathf.Max(0f, pendingThunderDelay - Time.deltaTime);
                if (pendingThunderDelay <= 0f)
                    AuroraAudioSystem.Current?.PlayThunder(pendingThunderPosition);
            }

            // Storm lightning flash simulation
            if (settings.Weather == AuroraGameSettings.WeatherMode.Storm)
            {
                UpdateStormLightning(Time.deltaTime);
            }
            else if (lightningIntensity > 0.001f)
            {
                lightningIntensity = 0f;
                ApplyLightningOverlay(0f);
            }
            if (settings.Weather != AuroraGameSettings.WeatherMode.Storm)
                pendingThunderDelay = 0f;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || cleanedUp || shuttingDown || appQuitting) return;

            UpdateStreetLightPool(Time.unscaledDeltaTime, forceRepick: false);

            if (!IsRainActive || rainRoot == null) return;

            Camera cam = Camera.main;
            if (cam == null) return;

            Vector3 forwardFlat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (forwardFlat.sqrMagnitude < 0.01f) forwardFlat = Vector3.forward;
            forwardFlat.Normalize();

            if (rainModuleAvailable && rainParticleSystem != null)
            {
                rainRoot.position = cam.transform.position + forwardFlat * 16f + Vector3.up * 16f;
            }
            else if (fallbackRainMesh != null)
            {
                rainRoot.position = cam.transform.position;
                UpdateFallbackRainMesh(Time.deltaTime,
                    AuroraGameSettings.Instance.Weather == AuroraGameSettings.WeatherMode.Storm);
            }
        }

        private void CaptureOriginalSceneLighting()
        {
            if (!capturedOrigRenderSettings)
            {
                capturedOrigRenderSettings = true;
                origSkybox = RenderSettings.skybox;
                origAmbientMode = RenderSettings.ambientMode;
                origAmbientSky = RenderSettings.ambientSkyColor;
                origAmbientEquator = RenderSettings.ambientEquatorColor;
                origAmbientGround = RenderSettings.ambientGroundColor;
                origFog = RenderSettings.fog;
                origFogMode = RenderSettings.fogMode;
                origFogColor = RenderSettings.fogColor;
                origFogDensity = RenderSettings.fogDensity;

                if (origSkybox != null)
                {
                    runtimeSkybox = new Material(origSkybox)
                    {
                        name = "Aurora Runtime Sky",
                        hideFlags = HideFlags.DontSave
                    };
                    RenderSettings.skybox = runtimeSkybox;
                }
            }

            FindSceneSun();
        }

        private void FindSceneSun()
        {
            if (sunLight != null) return;

            // A replacement sun needs its own restoration snapshot.
            hasOrigSun = false;
            sunLight = RenderSettings.sun;
            if (sunLight == null)
            {
                GameObject sunObj = GameObject.Find("Nắng ven biển");
                if (sunObj != null) sunLight = sunObj.GetComponent<Light>();
            }
            if (sunLight == null)
            {
                Light[] lights = FindObjectsByType<Light>();
                for (int i = 0; i < lights.Length; i++)
                {
                    Light l = lights[i];
                    if (l != null && l.type == LightType.Directional && l.gameObject.layer != AuroraGarageStage.PreviewLayer)
                    {
                        sunLight = l;
                        break;
                    }
                }
            }

            if (sunLight != null && !hasOrigSun)
            {
                hasOrigSun = true;
                origSunRotation = sunLight.transform.rotation;
                origSunColor = sunLight.color;
                origSunIntensity = sunLight.intensity;
                origSunShadowStrength = sunLight.shadowStrength;
                origSunShadows = sunLight.shadows;
            }
        }

        private void RestoreSceneLighting()
        {
            // Never touch RenderSettings during application shutdown / PlayMode exit or after
            // leaving AuroraIsland (RenderSettings native manager may already be torn down).
            Scene active = SceneManager.GetActiveScene();
            bool canRestoreRenderSettings = capturedOrigRenderSettings
                && !shuttingDown
                && !appQuitting
                && Application.isPlaying
                && SceneManager.loadedSceneCount > 0
                && active.isLoaded
                && string.Equals(active.name, boundSceneName, StringComparison.Ordinal);

            if (canRestoreRenderSettings)
            {
                RenderSettings.skybox = origSkybox;
                RenderSettings.ambientMode = origAmbientMode;
                RenderSettings.ambientSkyColor = origAmbientSky;
                RenderSettings.ambientEquatorColor = origAmbientEquator;
                RenderSettings.ambientGroundColor = origAmbientGround;
                RenderSettings.fog = origFog;
                RenderSettings.fogMode = origFogMode;
                RenderSettings.fogColor = origFogColor;
                RenderSettings.fogDensity = origFogDensity;
            }

            if (runtimeSkybox != null)
            {
                if (!shuttingDown && !appQuitting) DisposeObject(runtimeSkybox);
                runtimeSkybox = null;
            }

            if (hasOrigSun && sunLight != null && !shuttingDown && !appQuitting)
            {
                sunLight.transform.rotation = origSunRotation;
                sunLight.color = origSunColor;
                sunLight.intensity = origSunIntensity;
                sunLight.shadowStrength = origSunShadowStrength;
                sunLight.shadows = origSunShadows;
            }
        }

        public void ApplyEnvironment(AuroraGameSettings settings)
        {
            if (settings == null || cleanedUp || shuttingDown || appQuitting) return;
            FindSceneSun();

            AuroraGameSettings.WeatherMode weather = settings.Weather;
            if (weather != AuroraGameSettings.WeatherMode.Storm)
            {
                pendingThunderDelay = 0f;
                lightningFlashTimer = 0f;
                lightningIntensity = 0f;
            }
            float hours = Mathf.Repeat(settings.TimeOfDayHours, 24f);

            CurrentWeatherLabel = AuroraGameSettings.GetWeatherDisplayName(weather);
            CurrentTimeLabel = AuroraGameSettings.FormatTimeHours(hours);
            WetGripMultiplier = weather == AuroraGameSettings.WeatherMode.Storm ? 0.78f
                : (weather == AuroraGameSettings.WeatherMode.Rain ? 0.86f : 1.0f);
            ShouldAutoHeadlights = hours < 6.6f || hours >= 18.2f
                || weather == AuroraGameSettings.WeatherMode.Foggy
                || weather == AuroraGameSettings.WeatherMode.Rain
                || weather == AuroraGameSettings.WeatherMode.Storm;

            // 1. Compute solar elevation & azimuth across 24h cycle
            //    At default 11.5h -> elevation ~53 deg, azimuth -39 deg (matching AuroraIslandAuthoring)
            float sunPhase = (hours - 6.0f) / 12.0f; // 0 at 06:00 sunrise, 0.5 at 12:00 noon, 1.0 at 18:00 sunset
            float dayArc = Mathf.Sin(Mathf.Clamp01(sunPhase) * Mathf.PI);
            bool isNight = hours < 5.5f || hours > 18.75f;
            float daylight = ComputeDaylightFactor(hours); // 0 = deep night, 1 = bright noon
            float twilight = ComputeTwilightFactor(hours); // peaks around dawn (6.3h) & sunset (17.8h)

            float elevation = isNight
                ? Mathf.Lerp(26f, 44f, 0.5f + 0.5f * Mathf.Cos((hours - 23f) * 0.4f)) // moonlight angle
                : Mathf.Lerp(5f, 56f, dayArc);
            float azimuth = isNight
                ? 142f
                : Mathf.Lerp(-108f, 34f, Mathf.Clamp01(sunPhase));

            // 2. Weather visual modifiers
            float weatherSunMul;
            float weatherSkyExpMul;
            float weatherAtmosAdd;
            float weatherFogDensity;
            Color weatherTint;
            float wetness;

            switch (weather)
            {
                case AuroraGameSettings.WeatherMode.Cloudy:
                    weatherSunMul = 0.58f;
                    weatherSkyExpMul = 0.82f;
                    weatherAtmosAdd = 0.25f;
                    weatherFogDensity = 0.00028f;
                    weatherTint = new Color(0.80f, 0.85f, 0.90f);
                    wetness = 0f;
                    break;
                case AuroraGameSettings.WeatherMode.Foggy:
                    weatherSunMul = 0.42f;
                    weatherSkyExpMul = 0.78f;
                    weatherAtmosAdd = 0.45f;
                    weatherFogDensity = 0.0036f;
                    weatherTint = new Color(0.76f, 0.82f, 0.87f);
                    wetness = 0.15f;
                    break;
                case AuroraGameSettings.WeatherMode.Rain:
                    weatherSunMul = 0.44f;
                    weatherSkyExpMul = 0.66f;
                    weatherAtmosAdd = 0.35f;
                    weatherFogDensity = 0.00145f;
                    weatherTint = new Color(0.62f, 0.70f, 0.79f);
                    wetness = 0.72f;
                    break;
                case AuroraGameSettings.WeatherMode.Storm:
                    weatherSunMul = 0.28f;
                    weatherSkyExpMul = 0.50f;
                    weatherAtmosAdd = 0.55f;
                    weatherFogDensity = 0.00245f;
                    weatherTint = new Color(0.46f, 0.53f, 0.64f);
                    wetness = 1.0f;
                    break;
                default: // Clear
                    weatherSunMul = 1.0f;
                    weatherSkyExpMul = 1.0f;
                    weatherAtmosAdd = 0f;
                    weatherFogDensity = Mathf.Lerp(0.00009f, 0.000019f, daylight);
                    weatherTint = Color.white;
                    wetness = 0f;
                    break;
            }

            // 3. Sun / Moon directional light
            Color noonSunColor = new Color(1.00f, 0.941f, 0.843f);      // #FFF0D7
            Color goldenSunColor = new Color(1.00f, 0.62f, 0.34f);      // warm dawn/sunset amber
            Color moonLightColor = new Color(0.56f, 0.70f, 0.94f);      // cool coastal moonlight

            Color timeSunColor = Color.Lerp(moonLightColor, noonSunColor, daylight);
            timeSunColor = Color.Lerp(timeSunColor, goldenSunColor, twilight * 0.82f);
            baseSunColor = Color.Lerp(timeSunColor, timeSunColor * weatherTint, weather == AuroraGameSettings.WeatherMode.Clear ? 0f : 0.65f);

            float timeSunIntensity = Mathf.Lerp(0.24f, 1.24f, daylight);
            baseSunIntensity = Mathf.Max(0.14f, timeSunIntensity * weatherSunMul);

            if (sunLight != null)
            {
                sunLight.transform.rotation = Quaternion.Euler(elevation, azimuth, 0f);
                sunLight.color = baseSunColor;
                sunLight.intensity = baseSunIntensity;
                sunLight.shadowStrength = Mathf.Lerp(0.42f, 0.68f, daylight) * Mathf.Lerp(0.45f, 1.0f, weatherSunMul);
            }

            // 4. Procedural runtime skybox copy
            Color daySkyTint = new Color(0.675f, 0.753f, 0.800f);       // #ACC0CC
            Color twilightSkyTint = new Color(0.92f, 0.55f, 0.42f);
            Color nightSkyTint = new Color(0.11f, 0.17f, 0.30f);

            Color skyTint = Color.Lerp(nightSkyTint, daySkyTint, daylight);
            skyTint = Color.Lerp(skyTint, twilightSkyTint, twilight * 0.70f);
            skyTint *= weatherTint;

            Color dayGround = new Color(0.369f, 0.349f, 0.341f);
            Color nightGround = new Color(0.05f, 0.07f, 0.11f);
            Color groundCol = Color.Lerp(nightGround, dayGround, daylight) * weatherTint;

            baseSkyExposure = Mathf.Lerp(0.26f, 1.18f, daylight) * weatherSkyExpMul;
            float atmosphere = Mathf.Clamp(Mathf.Lerp(0.48f, 0.83f, daylight) + twilight * 0.92f + weatherAtmosAdd, 0.35f, 2.4f);

            if (runtimeSkybox != null)
            {
                if (runtimeSkybox.HasProperty(ExposureId)) runtimeSkybox.SetFloat(ExposureId, baseSkyExposure);
                if (runtimeSkybox.HasProperty(SkyTintId)) runtimeSkybox.SetColor(SkyTintId, skyTint);
                if (runtimeSkybox.HasProperty(GroundColorId)) runtimeSkybox.SetColor(GroundColorId, groundCol);
                if (runtimeSkybox.HasProperty(AtmosphereId)) runtimeSkybox.SetFloat(AtmosphereId, atmosphere);
            }

            // 5. Trilight Ambient & Atmospheric Fog
            RenderSettings.ambientMode = AmbientMode.Trilight;
            Color dayAmbSky = new Color(0.769f, 0.824f, 0.863f);        // #C4D2DC
            Color nightAmbSky = new Color(0.13f, 0.19f, 0.31f);
            Color twilightAmbSky = new Color(0.84f, 0.56f, 0.46f);
            baseAmbientSky = Color.Lerp(Color.Lerp(nightAmbSky, dayAmbSky, daylight), twilightAmbSky, twilight * 0.55f) * weatherTint;

            Color dayAmbEq = new Color(0.529f, 0.565f, 0.541f);         // #87908A
            Color nightAmbEq = new Color(0.09f, 0.12f, 0.19f);
            Color ambEq = Color.Lerp(nightAmbEq, dayAmbEq, daylight) * weatherTint;

            Color dayAmbGnd = new Color(0.396f, 0.365f, 0.302f);        // #655D4D
            Color nightAmbGnd = new Color(0.05f, 0.06f, 0.09f);
            Color ambGnd = Color.Lerp(nightAmbGnd, dayAmbGnd, daylight) * weatherTint;

            RenderSettings.ambientSkyColor = baseAmbientSky;
            RenderSettings.ambientEquatorColor = ambEq;
            RenderSettings.ambientGroundColor = ambGnd;

            Color dayFog = new Color(0.686f, 0.765f, 0.812f);           // #AFC3CF
            Color twilightFog = new Color(0.78f, 0.56f, 0.49f);
            Color nightFog = new Color(0.07f, 0.10f, 0.17f);
            Color fogCol = Color.Lerp(Color.Lerp(nightFog, dayFog, daylight), twilightFog, twilight * 0.62f);
            if (weather == AuroraGameSettings.WeatherMode.Foggy)
            {
                fogCol = Color.Lerp(fogCol, Color.Lerp(new Color(0.22f, 0.27f, 0.34f), new Color(0.82f, 0.86f, 0.90f), daylight), 0.55f);
            }
            else if (weather == AuroraGameSettings.WeatherMode.Rain || weather == AuroraGameSettings.WeatherMode.Storm)
            {
                fogCol = Color.Lerp(fogCol, Color.Lerp(new Color(0.09f, 0.13f, 0.20f), new Color(0.54f, 0.60f, 0.68f), daylight), 0.50f);
            }

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogCol;
            RenderSettings.fogDensity = weatherFogDensity;

            // 6. Active Terrain detail sync
            settings.ApplyTerrainDetail();

            // 7. Wet road material reflection & darkening (runtime clones only)
            ApplyRoadWetness(wetness);

            // 8. Dynamic Street Lamps, City & West Stadium Night Illumination
            StreetLampFactor = ComputeStreetLampFactor(hours, weather);
            if (!streetLampsScanned || (streetLamps.Count == 0 && lampMaterialLinks.Count == 0))
            {
                EnsureStreetLampsScanned();
            }
            ApplyLampEmission(StreetLampFactor);
            UpdateStreetLightPool(0f, forceRepick: true);

            // 9. 3D Falling Rain ParticleSystem / fallback
            bool raining = weather == AuroraGameSettings.WeatherMode.Rain || weather == AuroraGameSettings.WeatherMode.Storm;
            UpdateRainState(raining, weather == AuroraGameSettings.WeatherMode.Storm);

            // Re-apply active lightning flash on top if currently flashing
            if (weather == AuroraGameSettings.WeatherMode.Storm && lightningIntensity > 0.001f)
            {
                ApplyLightningOverlay(lightningIntensity);
            }
        }

        private static float ComputeStreetLampFactor(float hours, AuroraGameSettings.WeatherMode weather)
        {
            float timeFactor;
            if (hours >= 7.25f && hours <= 17.25f)
            {
                timeFactor = 0f;
            }
            else if (hours > 17.25f && hours < 18.75f)
            {
                timeFactor = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(17.25f, 18.75f, hours));
            }
            else if (hours > 5.50f && hours < 7.25f)
            {
                timeFactor = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(5.50f, 7.25f, hours));
            }
            else
            {
                timeFactor = 1.0f;
            }

            float weatherMin = weather == AuroraGameSettings.WeatherMode.Storm ? 0.90f
                : (weather == AuroraGameSettings.WeatherMode.Rain ? 0.75f
                : (weather == AuroraGameSettings.WeatherMode.Foggy ? 0.65f : 0f));

            return Mathf.Clamp01(Mathf.Max(timeFactor, weatherMin));
        }

        private static float ComputeDaylightFactor(float hours)
        {
            if (hours >= 7.5f && hours <= 16.5f) return 1f;
            if (hours < 5.0f || hours > 19.5f) return 0f;
            if (hours < 7.5f) return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5.0f, 7.5f, hours));
            return Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(16.5f, 19.5f, hours));
        }

        private static float ComputeTwilightFactor(float hours)
        {
            float dawn = Mathf.Exp(-Mathf.Pow((hours - 6.35f) / 1.15f, 2f));
            float dusk = Mathf.Exp(-Mathf.Pow((hours - 17.85f) / 1.15f, 2f));
            return Mathf.Clamp01(Mathf.Max(dawn, dusk));
        }

        private void UpdateStormLightning(float dt)
        {
            if (lightningFlashTimer > 0f)
            {
                lightningFlashTimer -= dt;
                float u = 1f - Mathf.Clamp01(lightningFlashTimer / Mathf.Max(0.05f, lightningFlashDuration));
                // Crisp double-pulse storm flash envelope
                float pulse1 = Mathf.Exp(-Mathf.Pow((u - 0.18f) / 0.12f, 2f));
                float pulse2 = Mathf.Exp(-Mathf.Pow((u - 0.62f) / 0.16f, 2f)) * 0.72f;
                lightningIntensity = Mathf.Clamp01(Mathf.Max(pulse1, pulse2));
                ApplyLightningOverlay(lightningIntensity);
                return;
            }

            if (lightningIntensity > 0.001f)
            {
                lightningIntensity = 0f;
                ApplyLightningOverlay(0f);
            }

            nextLightningTimer -= dt;
            if (nextLightningTimer <= 0f)
            {
                lightningFlashDuration = UnityEngine.Random.Range(0.28f, 0.44f);
                lightningFlashTimer = lightningFlashDuration;
                nextLightningTimer = UnityEngine.Random.Range(4.2f, 8.8f);
                Camera camera = Camera.main;
                pendingThunderPosition = camera != null
                    ? camera.transform.position + camera.transform.forward * 18f + camera.transform.right * 11f
                    : transform.position;
                pendingThunderDelay = UnityEngine.Random.Range(.55f, 1.85f);
            }
        }

        private void ApplyLightningOverlay(float flash)
        {
            if (cleanedUp || shuttingDown || appQuitting) return;
            Color flashCol = new Color(0.84f, 0.90f, 1.00f);
            if (sunLight != null)
            {
                sunLight.intensity = baseSunIntensity + flash * 2.4f;
                sunLight.color = Color.Lerp(baseSunColor, flashCol, flash * 0.85f);
            }
            if (runtimeSkybox != null && runtimeSkybox.HasProperty(ExposureId))
            {
                runtimeSkybox.SetFloat(ExposureId, baseSkyExposure + flash * 1.15f);
            }
            RenderSettings.ambientSkyColor = Color.Lerp(baseAmbientSky, flashCol, flash * 0.65f);
        }

        // ---- Wet Road Runtime Material Cloning (Zero Disk Asset Mutation) ----

        private void EnsureRoadMaterialsScanned()
        {
            if (roadMaterialsScanned) return;
            roadMaterialsScanned = true;

            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer r = renderers[i];
                if (r == null || r.gameObject.layer == AuroraGarageStage.PreviewLayer) continue;

                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int slot = 0; slot < mats.Length; slot++)
                {
                    Material mat = mats[slot];
                    if (mat == null || !IsWettableRoadMaterial(mat.name)) continue;

                    if (!roadClones.TryGetValue(mat, out RoadRuntimeClone cloneInfo))
                    {
                        Material clone = new Material(mat)
                        {
                            name = mat.name + " (Runtime Wet)",
                            hideFlags = HideFlags.DontSave
                        };
                        cloneInfo = new RoadRuntimeClone
                        {
                            clone = clone,
                            hasColor = clone.HasProperty(ColorId),
                            hasGlossiness = clone.HasProperty(GlossinessId),
                            originalColor = clone.HasProperty(ColorId) ? clone.GetColor(ColorId) : Color.white,
                            originalGlossiness = clone.HasProperty(GlossinessId) ? clone.GetFloat(GlossinessId) : 0.15f
                        };
                        roadClones.Add(mat, cloneInfo);
                    }

                    roadLinks.Add(new RoadMaterialLink
                    {
                        renderer = r,
                        slotIndex = slot,
                        originalMaterial = mat,
                        runtimeMaterial = cloneInfo.clone
                    });
                }
            }
        }

        private static bool IsWettableRoadMaterial(string matName)
        {
            if (string.IsNullOrEmpty(matName)) return false;
            for (int i = 0; i < WettableRoadMaterialNames.Length; i++)
            {
                if (matName.StartsWith(WettableRoadMaterialNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private void ApplyRoadWetness(float wetness)
        {
            if (Mathf.Abs(wetness - appliedWetness) < 0.01f) return;

            if (wetness <= 0.01f)
            {
                appliedWetness = 0f;
                if (roadsUsingClones)
                {
                    SwapRoadMaterials(useRuntimeClones: false);
                }
                return;
            }

            EnsureRoadMaterialsScanned();
            if (roadLinks.Count == 0)
            {
                appliedWetness = wetness;
                return;
            }

            if (!roadsUsingClones)
            {
                SwapRoadMaterials(useRuntimeClones: true);
            }

            float darken = Mathf.Lerp(1.0f, 0.52f, wetness);
            float wetGloss = Mathf.Lerp(0.18f, 0.82f, wetness);
            foreach (KeyValuePair<Material, RoadRuntimeClone> kv in roadClones)
            {
                RoadRuntimeClone info = kv.Value;
                if (info.clone == null) continue;
                if (info.hasColor)
                {
                    Color c = info.originalColor;
                    info.clone.SetColor(ColorId, new Color(c.r * darken, c.g * darken, c.b * (darken + 0.04f * wetness), c.a));
                }
                if (info.hasGlossiness)
                {
                    info.clone.SetFloat(GlossinessId, Mathf.Max(info.originalGlossiness, wetGloss));
                }
            }

            appliedWetness = wetness;
        }

        private void SwapRoadMaterials(bool useRuntimeClones)
        {
            roadsUsingClones = useRuntimeClones;
            // Group updates per renderer via sharedMaterials array copy
            for (int i = 0; i < roadLinks.Count; i++)
            {
                RoadMaterialLink link = roadLinks[i];
                if (link.renderer == null) continue;
                Material[] mats = link.renderer.sharedMaterials;
                if (mats == null || link.slotIndex >= mats.Length) continue;
                Material target = useRuntimeClones ? link.runtimeMaterial : link.originalMaterial;
                if (target != null && mats[link.slotIndex] != target)
                {
                    mats[link.slotIndex] = target;
                    link.renderer.sharedMaterials = mats;
                }
            }
        }

        private void RestoreRoadMaterials()
        {
            if (roadsUsingClones)
            {
                SwapRoadMaterials(useRuntimeClones: false);
            }
            foreach (KeyValuePair<Material, RoadRuntimeClone> kv in roadClones)
            {
                if (kv.Value.clone != null) DisposeObject(kv.Value.clone);
            }
            roadClones.Clear();
            roadLinks.Clear();
            roadMaterialsScanned = false;
            appliedWetness = -1f;
        }

        // ---- Dynamic Street Lamps & Stadium/City Night Illumination ----

        private void EnsureStreetLampsScanned()
        {
            streetLampsScanned = true;
            if (streetLamps.Count > 0 || lampMaterialLinks.Count > 0) return;

            var seenLampRoots = new HashSet<Transform>();
            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer r = renderers[i];
                if (r == null || r.gameObject.layer == AuroraGarageStage.PreviewLayer) continue;
                if (r.GetComponentInParent<RoadsterColorCustomizer>() != null) continue;

                // Collect emissive lamp bulb materials across Street_Lamp, West_Stadium floodlights,
                // sports venues, harbour lighthouse, parks, bus shelters, and storefronts.
                Material[] mats = r.sharedMaterials;
                if (mats != null)
                {
                    for (int slot = 0; slot < mats.Length; slot++)
                    {
                        Material mat = mats[slot];
                        if (mat == null || !IsLampBulbMaterial(mat.name)) continue;

                        if (!lampClones.TryGetValue(mat, out LampRuntimeClone cloneInfo))
                        {
                            Material clone = new Material(mat)
                            {
                                name = mat.name + " (Runtime Lamp)",
                                hideFlags = HideFlags.DontSave
                            };
                            cloneInfo = new LampRuntimeClone
                            {
                                clone = clone,
                                hasColor = clone.HasProperty(ColorId),
                                hasEmission = clone.HasProperty(EmissionColorId),
                                originalColor = clone.HasProperty(ColorId) ? clone.GetColor(ColorId) : Color.white
                            };
                            lampClones.Add(mat, cloneInfo);
                        }

                        lampMaterialLinks.Add(new RoadMaterialLink
                        {
                            renderer = r,
                            slotIndex = slot,
                            originalMaterial = mat,
                            runtimeMaterial = cloneInfo.clone
                        });
                    }
                }

                // Register every Street_Lamp head world position for real-time pooled SpotLights
                if (TryFindStreetLampRoot(r.transform, out Transform lampRoot) && seenLampRoots.Add(lampRoot))
                {
                    Vector3 poleBase = lampRoot.position;
                    Bounds wb = r.bounds;
                    float lampHeight = wb.max.y - poleBase.y;
                    float scale = lampHeight > 1.5f ? Mathf.Clamp(lampHeight / 6.265f, 0.5f, 2.5f) : 1.0f;

                    // Street_Lamp arm reaches 1.30m forward from pole base at height 6.109m (aurora_props.py).
                    // Renderer world bounds center shifts horizontally strictly along the arm direction.
                    Vector3 armDir = new Vector3(wb.center.x - poleBase.x, 0f, wb.center.z - poleBase.z);
                    if (armDir.sqrMagnitude > 0.02f)
                    {
                        armDir.Normalize();
                    }
                    else
                    {
                        Vector3 fwd = Vector3.ProjectOnPlane(lampRoot.forward, Vector3.up);
                        armDir = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.zero;
                    }

                    Vector3 headPos = poleBase + armDir * (1.30f * scale) + Vector3.up * (6.09f * scale);
                    streetLamps.Add(new StreetLampEntry
                    {
                        lightPos = headPos - Vector3.up * (0.14f * scale),
                        haloPos = headPos - Vector3.up * (0.045f * scale),
                        scale = scale
                    });
                }
            }
        }

        private static bool TryFindStreetLampRoot(Transform t, out Transform lampRoot)
        {
            Transform cur = t;
            for (int depth = 0; depth < 3 && cur != null; depth++)
            {
                if (cur.name.StartsWith("Street_Lamp", StringComparison.OrdinalIgnoreCase))
                {
                    lampRoot = cur;
                    return true;
                }
                cur = cur.parent;
            }
            lampRoot = null;
            return false;
        }

        private static bool IsLampBulbMaterial(string matName)
        {
            if (string.IsNullOrEmpty(matName)) return false;
            if (matName.StartsWith("Kính đèn trắng", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(matName, "lamp", StringComparison.OrdinalIgnoreCase)) return true;
            if (matName.IndexOf("floodlight", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return matName.IndexOf("lamp", StringComparison.OrdinalIgnoreCase) >= 0
                && matName.IndexOf("clamp", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private void ApplyLampEmission(float factor)
        {
            if (lampMaterialLinks.Count == 0) return;
            if (Mathf.Abs(factor - appliedLampFactor) < 0.004f && lampsUsingClones) return;

            if (!lampsUsingClones)
            {
                SwapLampMaterials(useRuntimeClones: true);
            }

            float emitStrength = Mathf.Lerp(0.12f, 3.8f, factor);
            Color emitLinear = StreetLampEmissiveTint.linear * emitStrength;
            Color litAlbedo = new Color(1.00f, 0.945f, 0.800f, 1f);

            foreach (KeyValuePair<Material, LampRuntimeClone> kv in lampClones)
            {
                LampRuntimeClone info = kv.Value;
                if (info.clone == null) continue;
                info.clone.EnableKeyword("_EMISSION");
                info.clone.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                if (info.hasEmission)
                {
                    info.clone.SetColor(EmissionColorId, emitLinear);
                }
                if (info.hasColor)
                {
                    info.clone.SetColor(ColorId, Color.Lerp(info.originalColor, litAlbedo, factor * 0.85f));
                }
            }

            appliedLampFactor = factor;
        }

        private void SwapLampMaterials(bool useRuntimeClones)
        {
            lampsUsingClones = useRuntimeClones;
            for (int i = 0; i < lampMaterialLinks.Count; i++)
            {
                RoadMaterialLink link = lampMaterialLinks[i];
                if (link.renderer == null) continue;
                Material[] mats = link.renderer.sharedMaterials;
                if (mats == null || link.slotIndex >= mats.Length) continue;
                Material target = useRuntimeClones ? link.runtimeMaterial : link.originalMaterial;
                if (target != null && mats[link.slotIndex] != target)
                {
                    mats[link.slotIndex] = target;
                    link.renderer.sharedMaterials = mats;
                }
            }
        }

        private void RestoreLampMaterials()
        {
            if (lampsUsingClones)
            {
                SwapLampMaterials(useRuntimeClones: false);
            }
            foreach (KeyValuePair<Material, LampRuntimeClone> kv in lampClones)
            {
                if (kv.Value.clone != null) DisposeObject(kv.Value.clone);
            }
            lampClones.Clear();
            lampMaterialLinks.Clear();
            streetLamps.Clear();
            streetLampsScanned = false;
            appliedLampFactor = -1f;
        }

        private void BuildStreetLightPool()
        {
            if (streetLightSlots != null) return;

            var poolGo = new GameObject("Aurora Street Light Pool");
            poolGo.hideFlags = HideFlags.DontSave;
            poolGo.transform.SetParent(transform, false);
            streetLightPoolRoot = poolGo.transform;

            streetHaloTexture = BuildLampHaloTexture();
            streetHaloMesh = BuildUnitQuadMesh("Aurora Lamp Halo Quad");
            Shader haloShader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
            if (haloShader != null)
            {
                streetHaloMaterial = new Material(haloShader)
                {
                    name = "Aurora Lamp Halo Runtime",
                    hideFlags = HideFlags.DontSave,
                    renderQueue = 3050
                };
                if (streetHaloMaterial.HasProperty("_MainTex")) streetHaloMaterial.mainTexture = streetHaloTexture;
                if (streetHaloMaterial.HasProperty(ColorId)) streetHaloMaterial.SetColor(ColorId, Color.white);
            }

            streetLightSlots = new StreetLightSlot[StreetLightPoolSize];
            Quaternion downRot = Quaternion.Euler(90f, 0f, 0f);

            for (int i = 0; i < StreetLightPoolSize; i++)
            {
                var lightGo = new GameObject($"Aurora Street Spot {i:00}");
                lightGo.hideFlags = HideFlags.DontSave;
                lightGo.transform.SetParent(streetLightPoolRoot, false);
                lightGo.transform.rotation = downRot;

                Light spot = lightGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.range = 32f;
                spot.spotAngle = 122f;
                spot.innerSpotAngle = 56f;
                spot.color = StreetLampSpotColor;
                spot.intensity = 0f;
                spot.shadows = LightShadows.None;
                spot.renderMode = i < StreetLightForcePixelCount ? LightRenderMode.ForcePixel : LightRenderMode.Auto;
                spot.enabled = false;

                Transform haloTf = null;
                MeshRenderer haloMr = null;
                MaterialPropertyBlock haloBlock = null;
                if (streetHaloMaterial != null && streetHaloMesh != null)
                {
                    var haloGo = new GameObject($"Aurora Street Halo {i:00}");
                    haloGo.hideFlags = HideFlags.DontSave;
                    haloGo.transform.SetParent(streetLightPoolRoot, false);
                    haloTf = haloGo.transform;

                    MeshFilter mf = haloGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = streetHaloMesh;

                    haloMr = haloGo.AddComponent<MeshRenderer>();
                    haloMr.sharedMaterial = streetHaloMaterial;
                    haloMr.shadowCastingMode = ShadowCastingMode.Off;
                    haloMr.receiveShadows = false;
                    haloMr.lightProbeUsage = LightProbeUsage.Off;
                    haloMr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    haloMr.enabled = false;
                    haloBlock = new MaterialPropertyBlock();
                }

                streetLightSlots[i] = new StreetLightSlot
                {
                    spot = spot,
                    lightTransform = lightGo.transform,
                    haloTransform = haloTf,
                    haloRenderer = haloMr,
                    haloProps = haloBlock
                };
            }
        }

        private void UpdateStreetLightPool(float dt, bool forceRepick)
        {
            if (streetLightSlots == null || streetLamps.Count == 0) return;

            float factor = StreetLampFactor;
            if (factor <= 0.01f)
            {
                if (streetLightsWereActive || forceRepick)
                {
                    for (int i = 0; i < streetLightSlots.Length; i++)
                    {
                        if (streetLightSlots[i].spot != null) streetLightSlots[i].spot.enabled = false;
                        if (streetLightSlots[i].haloRenderer != null) streetLightSlots[i].haloRenderer.enabled = false;
                    }
                    streetLightsWereActive = false;
                    selectedLampCount = 0;
                }
                return;
            }

            Camera cam = Camera.main;
            Vector3 anchor;
            if (cam != null)
            {
                Vector3 flatFwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
                if (flatFwd.sqrMagnitude > 0.001f) flatFwd.Normalize();
                else flatFwd = Vector3.forward;
                anchor = cam.transform.position + flatFwd * 9f;
            }
            else
            {
                anchor = Vector3.zero;
            }

            streetLightRepickTimer -= dt;
            bool jumpedFar = (anchor - lastStreetLightAnchor).sqrMagnitude > 64f;
            if (forceRepick || !streetLightsWereActive || jumpedFar || streetLightRepickTimer <= 0f)
            {
                streetLightRepickTimer = StreetLightRepickInterval;
                lastStreetLightAnchor = anchor;
                SelectNearestStreetLamps(anchor);
            }

            int activeCount = 0;
            bool showHalos = factor > 0.10f;
            Quaternion haloRot = cam != null ? cam.transform.rotation : Quaternion.identity;

            for (int i = 0; i < streetLightSlots.Length; i++)
            {
                StreetLightSlot slot = streetLightSlots[i];
                if (slot.spot == null) continue;

                if (i < selectedLampCount)
                {
                    StreetLampEntry lamp = streetLamps[selectedLampIndices[i]];
                    float dist = Vector3.Distance(anchor, lamp.lightPos);
                    float distFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StreetLightFadeStartDistance, StreetLightMaxDistance, dist));
                    float intensity = 2.55f * factor * distFade;

                    if (intensity > 0.02f)
                    {
                        slot.lightTransform.position = lamp.lightPos;
                        slot.spot.intensity = intensity;
                        if (!slot.spot.enabled) slot.spot.enabled = true;
                        activeCount++;

                        if (slot.haloRenderer != null && slot.haloTransform != null)
                        {
                            if (showHalos && distFade > 0.02f)
                            {
                                float haloScale = Mathf.Lerp(0.90f, 1.55f, factor) * lamp.scale;
                                slot.haloTransform.SetPositionAndRotation(lamp.haloPos, haloRot);
                                slot.haloTransform.localScale = new Vector3(haloScale, haloScale, 1f);
                                Color hc = StreetLampHaloTint;
                                hc.a = Mathf.Clamp01(0.76f * factor * distFade);
                                slot.haloProps.SetColor(ColorId, hc);
                                slot.haloRenderer.SetPropertyBlock(slot.haloProps);
                                if (!slot.haloRenderer.enabled) slot.haloRenderer.enabled = true;
                            }
                            else if (slot.haloRenderer.enabled)
                            {
                                slot.haloRenderer.enabled = false;
                            }
                        }
                        continue;
                    }
                }

                if (slot.spot.enabled) slot.spot.enabled = false;
                if (slot.haloRenderer != null && slot.haloRenderer.enabled) slot.haloRenderer.enabled = false;
            }

            streetLightsWereActive = activeCount > 0;
        }

        private void SelectNearestStreetLamps(Vector3 anchor)
        {
            float maxDistSq = StreetLightMaxDistance * StreetLightMaxDistance;
            int count = 0;

            for (int i = 0; i < streetLamps.Count; i++)
            {
                Vector3 delta = streetLamps[i].lightPos - anchor;
                float dSq = delta.x * delta.x + delta.y * delta.y + delta.z * delta.z;
                if (dSq > maxDistSq) continue;

                if (count < StreetLightPoolSize)
                {
                    int pos = count;
                    while (pos > 0 && dSq < selectedLampDistSq[pos - 1])
                    {
                        selectedLampDistSq[pos] = selectedLampDistSq[pos - 1];
                        selectedLampIndices[pos] = selectedLampIndices[pos - 1];
                        pos--;
                    }
                    selectedLampDistSq[pos] = dSq;
                    selectedLampIndices[pos] = i;
                    count++;
                }
                else if (dSq < selectedLampDistSq[StreetLightPoolSize - 1])
                {
                    int pos = StreetLightPoolSize - 1;
                    while (pos > 0 && dSq < selectedLampDistSq[pos - 1])
                    {
                        selectedLampDistSq[pos] = selectedLampDistSq[pos - 1];
                        selectedLampIndices[pos] = selectedLampIndices[pos - 1];
                        pos--;
                    }
                    selectedLampDistSq[pos] = dSq;
                    selectedLampIndices[pos] = i;
                }
            }

            selectedLampCount = count;
        }

        private static Texture2D BuildLampHaloTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Aurora Lamp Halo Glow",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = ((y + 0.5f) / size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((x + 0.5f) / size) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float falloff = Mathf.Clamp01(1f - r);
                    float core = Mathf.Pow(falloff, 2.6f);
                    float outer = Mathf.Pow(falloff, 1.35f) * 0.45f;
                    float alpha = Mathf.Clamp01(core * 0.92f + outer);
                    float hot = Mathf.Pow(falloff, 4.0f);
                    Color col = Color.Lerp(new Color(1.00f, 0.84f, 0.52f, alpha), new Color(1.00f, 0.98f, 0.90f, alpha), hot);
                    pixels[y * size + x] = col;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private static Mesh BuildUnitQuadMesh(string meshName)
        {
            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.DontSave
            };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            var white = new Color32(255, 255, 255, 255);
            mesh.colors32 = new[] { white, white, white, white };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private void CleanupStreetLightPool()
        {
            selectedLampCount = 0;
            streetLightsWereActive = false;
            streetLightSlots = null;
            if (streetHaloMesh != null) { DisposeObject(streetHaloMesh); streetHaloMesh = null; }
            if (streetHaloMaterial != null) { DisposeObject(streetHaloMaterial); streetHaloMaterial = null; }
            if (streetHaloTexture != null) { DisposeObject(streetHaloTexture); streetHaloTexture = null; }
            if (streetLightPoolRoot != null) { DisposeObject(streetLightPoolRoot.gameObject); streetLightPoolRoot = null; }
        }

        // ---- 3D Rain Particle System (with Zero-Dependency Fallback) ----

        private void BuildRainRig()
        {
            var rainGo = new GameObject("Aurora Rain System");
            rainGo.hideFlags = HideFlags.DontSave;
            rainGo.transform.SetParent(transform, false);
            rainRoot = rainGo.transform;

            rainStreakTexture = BuildRainStreakTexture();
            // Sprites/Default is guaranteed in GraphicsSettings.m_AlwaysIncludedShaders,
            // supports vertex colors + _MainTex alpha blending identically in Editor & Standalone.
            Shader rainShader = Shader.Find("Sprites/Default")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("UI/Default");

            if (rainShader != null)
            {
                rainMaterial = new Material(rainShader)
                {
                    name = "Aurora Rain Streaks Runtime",
                    hideFlags = HideFlags.DontSave
                };
                if (rainMaterial.HasProperty("_MainTex")) rainMaterial.mainTexture = rainStreakTexture;
                if (rainMaterial.HasProperty("_Color")) rainMaterial.SetColor("_Color", Color.white);
                if (rainMaterial.HasProperty("_TintColor")) rainMaterial.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
                if (rainMaterial.HasProperty("_Mode"))
                {
                    rainMaterial.SetFloat("_Mode", 2f);
                    rainMaterial.EnableKeyword("_ALPHABLEND_ON");
                }
                if (rainMaterial.HasProperty("_SrcBlend")) rainMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                if (rainMaterial.HasProperty("_DstBlend")) rainMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                if (rainMaterial.HasProperty("_ZWrite")) rainMaterial.SetInt("_ZWrite", 0);
                rainMaterial.renderQueue = 3000;
            }

            if (!TrySetupNativeParticleSystem(rainGo))
            {
                SetupFallbackRainMesh(rainGo);
            }
        }

        private bool TrySetupNativeParticleSystem(GameObject rainGo)
        {
            try
            {
                psType = Type.GetType("UnityEngine.ParticleSystem, UnityEngine.ParticleSystemModule");
                if (psType == null) return false;

                Assembly psAsm = psType.Assembly;
                minMaxCurveType = psAsm.GetType("UnityEngine.ParticleSystem+MinMaxCurve");
                minMaxGradientType = psAsm.GetType("UnityEngine.ParticleSystem+MinMaxGradient");
                Type simSpaceType = psAsm.GetType("UnityEngine.ParticleSystemSimulationSpace");
                Type shapeEnumType = psAsm.GetType("UnityEngine.ParticleSystemShapeType");
                Type stopBehaviorType = psAsm.GetType("UnityEngine.ParticleSystemStopBehavior");
                Type rendererType = psAsm.GetType("UnityEngine.ParticleSystemRenderer");
                Type renderModeType = psAsm.GetType("UnityEngine.ParticleSystemRenderMode");

                if (minMaxCurveType == null || minMaxGradientType == null || simSpaceType == null ||
                    shapeEnumType == null || stopBehaviorType == null)
                {
                    return false;
                }

                rainParticleSystem = rainGo.AddComponent(psType);
                if (rainParticleSystem == null) return false;

                psMainProp = psType.GetProperty("main");
                psEmissionProp = psType.GetProperty("emission");
                psShapeProp = psType.GetProperty("shape");
                psVelProp = psType.GetProperty("velocityOverLifetime");
                psPlayMethod = psType.GetMethod("Play", new[] { typeof(bool) });
                psStopMethod = psType.GetMethod("Stop", new[] { typeof(bool), stopBehaviorType });
                psSimulateMethod = psType.GetMethod("Simulate", new[] { typeof(float), typeof(bool), typeof(bool) });
                stopAndClearEnum = Enum.Parse(stopBehaviorType, "StopEmittingAndClear");

                // Configure MainModule
                object main = psMainProp.GetValue(rainParticleSystem);
                Type mainT = main.GetType();
                mainT.GetProperty("loop").SetValue(main, true);
                mainT.GetProperty("playOnAwake").SetValue(main, false);
                mainT.GetProperty("simulationSpace").SetValue(main, Enum.Parse(simSpaceType, "World"));
                mainT.GetProperty("maxParticles").SetValue(main, 2200);
                mainT.GetProperty("startLifetime").SetValue(main, MakeMinMaxCurve(1.05f, 1.45f));
                mainT.GetProperty("startSpeed").SetValue(main, MakeMinMaxCurve(18f, 24f));
                mainT.GetProperty("startSize").SetValue(main, MakeMinMaxCurve(0.024f, 0.042f));
                mainT.GetProperty("startColor").SetValue(main, MakeMinMaxGradient(new Color(0.84f, 0.91f, 1f, 0.52f)));
                mainT.GetProperty("gravityModifier").SetValue(main, MakeMinMaxCurve(0.45f));

                // Configure ShapeModule (wide overhead box shifted forward for clean near-lens clearance)
                rainGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                object shape = psShapeProp.GetValue(rainParticleSystem);
                Type shapeT = shape.GetType();
                shapeT.GetProperty("enabled").SetValue(shape, true);
                shapeT.GetProperty("shapeType").SetValue(shape, Enum.Parse(shapeEnumType, "Box"));
                shapeT.GetProperty("scale").SetValue(shape, new Vector3(44f, 38f, 3f));

                // Configure VelocityOverLifetimeModule (wind slant)
                object vel = psVelProp.GetValue(rainParticleSystem);
                Type velT = vel.GetType();
                velT.GetProperty("enabled").SetValue(vel, true);
                velT.GetProperty("space").SetValue(vel, Enum.Parse(simSpaceType, "World"));
                velT.GetProperty("x").SetValue(vel, MakeMinMaxCurve(1.6f));
                velT.GetProperty("y").SetValue(vel, MakeMinMaxCurve(-2.0f));
                velT.GetProperty("z").SetValue(vel, MakeMinMaxCurve(0.8f));

                // Configure EmissionModule (starts disabled until Rain/Storm)
                object emission = psEmissionProp.GetValue(rainParticleSystem);
                Type emissionT = emission.GetType();
                emissionT.GetProperty("enabled").SetValue(emission, false);
                emissionT.GetProperty("rateOverTime").SetValue(emission, MakeMinMaxCurve(0f));

                // Configure ParticleSystemRenderer (slim stretched raindrop streaks, capped screen size)
                if (rendererType != null && renderModeType != null)
                {
                    Component psRenderer = rainGo.GetComponent(rendererType);
                    if (psRenderer != null)
                    {
                        rendererType.GetProperty("renderMode").SetValue(psRenderer, Enum.Parse(renderModeType, "Stretch"));
                        rendererType.GetProperty("lengthScale").SetValue(psRenderer, 11.5f);
                        rendererType.GetProperty("velocityScale").SetValue(psRenderer, 0.052f);
                        PropertyInfo minSizeProp = rendererType.GetProperty("minParticleSize");
                        PropertyInfo maxSizeProp = rendererType.GetProperty("maxParticleSize");
                        if (minSizeProp != null) minSizeProp.SetValue(psRenderer, 0f);
                        if (maxSizeProp != null) maxSizeProp.SetValue(psRenderer, 0.032f);
                        if (psRenderer is Renderer r)
                        {
                            r.sharedMaterial = rainMaterial;
                            r.shadowCastingMode = ShadowCastingMode.Off;
                            r.receiveShadows = false;
                        }
                    }
                }

                psStopMethod.Invoke(rainParticleSystem, new[] { (object)true, stopAndClearEnum });
                rainModuleAvailable = true;
                return true;
            }
            catch (Exception)
            {
                rainModuleAvailable = false;
                rainParticleSystem = null;
                return false;
            }
        }

        private object MakeMinMaxCurve(float constant)
        {
            return Activator.CreateInstance(minMaxCurveType, new object[] { constant });
        }

        private object MakeMinMaxCurve(float min, float max)
        {
            return Activator.CreateInstance(minMaxCurveType, new object[] { min, max });
        }

        private object MakeMinMaxGradient(Color color)
        {
            return Activator.CreateInstance(minMaxGradientType, new object[] { color });
        }

        private void UpdateRainState(bool active, bool storm)
        {
            IsRainActive = active;

            if (rainModuleAvailable && rainParticleSystem != null)
            {
                try
                {
                    object main = psMainProp.GetValue(rainParticleSystem);
                    Type mainT = main.GetType();
                    object emission = psEmissionProp.GetValue(rainParticleSystem);
                    Type emissionT = emission.GetType();
                    object vel = psVelProp.GetValue(rainParticleSystem);
                    Type velT = vel.GetType();

                    if (!active)
                    {
                        emissionT.GetProperty("enabled").SetValue(emission, false);
                        emissionT.GetProperty("rateOverTime").SetValue(emission, MakeMinMaxCurve(0f));
                        if (rainCurrentlyPlaying)
                        {
                            psStopMethod.Invoke(rainParticleSystem, new[] { (object)true, stopAndClearEnum });
                            rainCurrentlyPlaying = false;
                        }
                        return;
                    }

                    // Position overhead & forward right away before prewarm/play
                    Camera cam = Camera.main;
                    if (cam != null && rainRoot != null)
                    {
                        Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
                        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                        rainRoot.position = cam.transform.position + fwd.normalized * 16f + Vector3.up * 16f;
                    }

                    if (!rainCurrentlyPlaying || rainConfiguredForStorm != storm)
                    {
                        rainConfiguredForStorm = storm;
                        mainT.GetProperty("startSpeed").SetValue(main, MakeMinMaxCurve(storm ? 25f : 18f, storm ? 33f : 24f));
                        mainT.GetProperty("startSize").SetValue(main, MakeMinMaxCurve(storm ? 0.030f : 0.024f, storm ? 0.052f : 0.042f));
                        mainT.GetProperty("startColor").SetValue(main, MakeMinMaxGradient(
                            storm ? new Color(0.80f, 0.88f, 0.98f, 0.64f) : new Color(0.86f, 0.92f, 1.00f, 0.50f)));

                        velT.GetProperty("x").SetValue(vel, MakeMinMaxCurve(storm ? 7.5f : 1.8f));
                        velT.GetProperty("y").SetValue(vel, MakeMinMaxCurve(storm ? -4.5f : -2.0f));
                        velT.GetProperty("z").SetValue(vel, MakeMinMaxCurve(storm ? 4.2f : 0.9f));

                        emissionT.GetProperty("enabled").SetValue(emission, true);
                        emissionT.GetProperty("rateOverTime").SetValue(emission, MakeMinMaxCurve(storm ? 1550f : 820f));
                    }

                    if (!rainCurrentlyPlaying)
                    {
                        // Pre-warm briefly so streaks are visibly falling on the very first frame
                        psSimulateMethod?.Invoke(rainParticleSystem, new object[] { 0.55f, true, false });
                        psPlayMethod.Invoke(rainParticleSystem, new object[] { true });
                        rainCurrentlyPlaying = true;
                    }
                }
                catch (Exception)
                {
                    // Guard against unexpected reflection issues
                }
                return;
            }

            if (fallbackRainRenderer != null)
            {
                fallbackRainRenderer.enabled = active;
            }
        }

        private void SetupFallbackRainMesh(GameObject rainGo)
        {
            const int dropCount = 480;
            fallbackDropPositions = new Vector3[dropCount];
            fallbackDropSpeeds = new float[dropCount];
            fallbackVerts = new Vector3[dropCount * 4];
            var uvs = new Vector2[dropCount * 4];
            var colors = new Color32[dropCount * 4];
            var tris = new int[dropCount * 6];

            var rng = new System.Random(2026);
            for (int i = 0; i < dropCount; i++)
            {
                fallbackDropPositions[i] = new Vector3(
                    (float)(rng.NextDouble() * 46.0 - 23.0),
                    (float)(rng.NextDouble() * 24.0 - 6.0),
                    (float)(rng.NextDouble() * 46.0 - 23.0));
                fallbackDropSpeeds[i] = 19f + (float)rng.NextDouble() * 9f;

                int vi = i * 4;
                uvs[vi + 0] = new Vector2(0f, 0f);
                uvs[vi + 1] = new Vector2(1f, 0f);
                uvs[vi + 2] = new Vector2(1f, 1f);
                uvs[vi + 3] = new Vector2(0f, 1f);
                var c = new Color32(215, 232, 250, 145);
                colors[vi + 0] = c;
                colors[vi + 1] = c;
                colors[vi + 2] = c;
                colors[vi + 3] = c;

                int ti = i * 6;
                tris[ti + 0] = vi + 0;
                tris[ti + 1] = vi + 2;
                tris[ti + 2] = vi + 1;
                tris[ti + 3] = vi + 0;
                tris[ti + 4] = vi + 3;
                tris[ti + 5] = vi + 2;
            }

            fallbackRainMesh = new Mesh
            {
                name = "Aurora Fallback Rain Mesh",
                hideFlags = HideFlags.DontSave
            };
            fallbackRainMesh.MarkDynamic();
            fallbackRainMesh.vertices = fallbackVerts;
            fallbackRainMesh.uv = uvs;
            fallbackRainMesh.colors32 = colors;
            fallbackRainMesh.triangles = tris;
            fallbackRainMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 80f);

            fallbackRainFilter = rainGo.AddComponent<MeshFilter>();
            fallbackRainFilter.sharedMesh = fallbackRainMesh;
            fallbackRainRenderer = rainGo.AddComponent<MeshRenderer>();
            fallbackRainRenderer.sharedMaterial = rainMaterial;
            fallbackRainRenderer.shadowCastingMode = ShadowCastingMode.Off;
            fallbackRainRenderer.receiveShadows = false;
            fallbackRainRenderer.enabled = false;
        }

        private void UpdateFallbackRainMesh(float dt, bool storm)
        {
            if (fallbackDropPositions == null || fallbackRainMesh == null) return;
            Camera cam = Camera.main;
            Vector3 right = cam != null ? cam.transform.right * (storm ? 0.022f : 0.018f) : Vector3.right * 0.02f;
            Vector3 wind = storm ? new Vector3(7.5f, 0f, 4.0f) : new Vector3(1.5f, 0f, 0.8f);
            float streakLen = storm ? 1.15f : 0.85f;
            float speedMul = storm ? 1.32f : 1.0f;

            for (int i = 0; i < fallbackDropPositions.Length; i++)
            {
                Vector3 p = fallbackDropPositions[i];
                float vy = fallbackDropSpeeds[i] * speedMul;
                p.x = Mathf.Repeat(p.x + wind.x * dt + 23f, 46f) - 23f;
                p.y = Mathf.Repeat(p.y - vy * dt + 6f, 24f) - 6f;
                p.z = Mathf.Repeat(p.z + wind.z * dt + 23f, 46f) - 23f;
                fallbackDropPositions[i] = p;

                Vector3 streakDir = new Vector3(-wind.x, vy, -wind.z).normalized * streakLen;
                int vi = i * 4;
                fallbackVerts[vi + 0] = p - right;
                fallbackVerts[vi + 1] = p + right;
                fallbackVerts[vi + 2] = p + streakDir + right;
                fallbackVerts[vi + 3] = p + streakDir - right;
            }
            fallbackRainMesh.vertices = fallbackVerts;
        }

        private static Texture2D BuildRainStreakTexture()
        {
            const int w = 16;
            const int h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "Aurora Rain Streak",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color[] pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h; // 0=bottom tip, 1=top tail
                float verticalFade = Mathf.Sin(v * Mathf.PI);
                verticalFade = Mathf.Pow(Mathf.Clamp01(verticalFade), 0.75f);
                for (int x = 0; x < w; x++)
                {
                    float u = Mathf.Abs(((x + 0.5f) / w) * 2f - 1f);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - u), 2.2f);
                    float a = core * verticalFade;
                    pixels[y * w + x] = new Color(0.92f, 0.96f, 1f, a);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private void CleanupRainResources()
        {
            if (fallbackRainMesh != null) { DisposeObject(fallbackRainMesh); fallbackRainMesh = null; }
            if (rainMaterial != null) { DisposeObject(rainMaterial); rainMaterial = null; }
            if (rainStreakTexture != null) { DisposeObject(rainStreakTexture); rainStreakTexture = null; }
            if (rainRoot != null) { DisposeObject(rainRoot.gameObject); rainRoot = null; }
            rainParticleSystem = null;
        }

        private static void DisposeObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
