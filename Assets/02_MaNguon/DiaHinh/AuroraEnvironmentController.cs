using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Live runtime Environment, Sky, Sun, Fog, Wet Road PBR Surface, Dynamic Street & Stadium
    /// Illumination, Global Water/Rain Shader Lighting, and 3D Rain/Storm Lightning controller
    /// for Aurora Island. Clones all materials at runtime (HideFlags.DontSave) and restores
    /// original baked assets & RenderSettings cleanly on OnDestroy.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraEnvironmentController : MonoBehaviour
    {
        private static readonly int ExposureId = Shader.PropertyToID("_Exposure");
        private static readonly int SkyTintId = Shader.PropertyToID("_SkyTint");
        private static readonly int GroundColorId = Shader.PropertyToID("_GroundColor");
        private static readonly int AtmosphereId = Shader.PropertyToID("_AtmosphereThickness");
        private static readonly int CloudNoiseId = Shader.PropertyToID("_CloudNoise");
        private static readonly int SkyTopId = Shader.PropertyToID("_SkyTop");
        private static readonly int SkyHorizonId = Shader.PropertyToID("_SkyHorizon");
        private static readonly int CloudLightId = Shader.PropertyToID("_CloudLight");
        private static readonly int CloudShadeId = Shader.PropertyToID("_CloudShade");
        private static readonly int SunTintId = Shader.PropertyToID("_SunTint");
        private static readonly int SunDirectionId = Shader.PropertyToID("_SunDirection");
        private static readonly int WeatherId = Shader.PropertyToID("_Weather");
        private static readonly int CloudOffsetId = Shader.PropertyToID("_CloudOffset");
        private static readonly int FlashId = Shader.PropertyToID("_Flash");
        private static readonly int FlashDirectionId = Shader.PropertyToID("_FlashDirection");
        private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
        private static readonly int GlossMapScaleId = Shader.PropertyToID("_GlossMapScale");
        private static readonly int MetallicGlossMapId = Shader.PropertyToID("_MetallicGlossMap");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int BumpScaleId = Shader.PropertyToID("_BumpScale");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int RainClipMatrixId = Shader.PropertyToID("_AuroraRainClipMatrix");
        private static readonly int RainClipCenterId = Shader.PropertyToID("_AuroraRainClipCenter");
        private static readonly int RainClipExtentsId = Shader.PropertyToID("_AuroraRainClipExtents");
        private static readonly int RainClipActiveId = Shader.PropertyToID("_AuroraRainClipActive");

        // Global shader properties feeding Water.shader, AuroraRainStreak.shader, and AuroraRainImpact.shader
        private static readonly int GlobalSunDirId = Shader.PropertyToID("_AuroraSunDir");
        private static readonly int GlobalSunColorId = Shader.PropertyToID("_AuroraSunColor");
        private static readonly int GlobalSkyTopId = Shader.PropertyToID("_AuroraSkyTop");
        private static readonly int GlobalSkyHorizonId = Shader.PropertyToID("_AuroraSkyHorizon");
        private static readonly int GlobalRainLightId = Shader.PropertyToID("_AuroraRainLight");

        private const int StreetLightPoolSize = 14;
        private const int StreetLightForcePixelCount = 6;
        private const int StreetLightShadowCount = 2;
        private const float StreetLightMaxDistance = 140f;
        private const float StreetLightFadeStartDistance = 95f;
        private const float StreetLightRepickInterval = 0.10f;
        private const float ReflectionRefreshCooldown = 2.5f;

        private static readonly Color StreetLampEmissiveTint = new Color(1.00f, 0.890f, 0.639f, 1f); // #FFE3A3
        private static readonly Color StreetLampSpotColor = new Color(1.00f, 0.851f, 0.588f, 1f);    // #FFD996
        private static readonly Color StreetLampHaloTint = new Color(1.00f, 0.910f, 0.680f, 1f);

        private static readonly string[] WettableRoadMaterialNames =
        {
            "Asphalt",
            "TownPaving",
            "Shoulders",
            "Sidewalk",
            "CircuitRunoff",
            "WestParking",
            "WestPromenade",
            "WestWarmStone",
            "Dirt"
        };

        private sealed class RendererSwapGroup
        {
            public Renderer renderer;
            public int[] slots;
            public Material[] originalMaterials;
            public Material[] runtimeMaterials;
        }

        private sealed class RoadRuntimeClone
        {
            public Material clone;
            public Color originalColor;
            public float originalGlossiness;
            public bool hasColor;
            public bool hasGlossiness;
            public bool isPavedSurface;
            public bool hadOriginalBump;
            public bool hadOriginalMetGloss;
            public bool appliedWetMaps;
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
        private static readonly int FoliageWindId = Shader.PropertyToID("_AuroraWindVector");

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
        public float RainIntensity => atmosphere.Current.Rain;
        internal float SurfaceWetness => atmosphere.RoadWetness;
        public float RainExposure01 { get; private set; } = 1f;
        internal float StormIntensity => atmosphere.Current.Storm;
        internal bool IsAtmosphereChanging => atmosphere.IsChanging;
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
        private Texture2D cloudNoise;
        private bool customSky;
        private Vector2 cloudDrift;
        private float windPhase;
        private Vector3 rainWind;
        private readonly AuroraWeatherState atmosphere = new AuroraWeatherState();
        private AmbientMode origAmbientMode;
        private Color origAmbientSky;
        private Color origAmbientEquator;
        private Color origAmbientGround;
        private bool origFog;
        private FogMode origFogMode;
        private Color origFogColor;
        private float origFogDensity;
        private float origReflectionIntensity;
        private bool capturedOrigRenderSettings;

        // Throttled sky reflection refresh state (prevents stale midday reflections at night/storm)
        private float lastReflectedDaylight = -1f;
        private float lastReflectedRain = -1f;
        private float nextReflectionRefreshTime;
        private int lastReflectionQuality = -1;

        // Runtime cloned wettable road materials (never mutate disk .mat assets!)
        private readonly List<RendererSwapGroup> roadSwapGroups = new List<RendererSwapGroup>(64);
        private readonly Dictionary<Material, RoadRuntimeClone> roadClones = new Dictionary<Material, RoadRuntimeClone>(12);
        private bool sceneRenderersScanned;
        private bool roadsUsingClones;
        private float appliedWetness = -1f;
        private Texture2D wetAsphaltNormalTex;
        private Texture2D wetPuddleGlossTex;

        // Dynamic Street Lamps & Stadium/City Night Illumination (zero disk asset mutation)
        private readonly List<StreetLampEntry> streetLamps = new List<StreetLampEntry>(700);
        private readonly List<RendererSwapGroup> lampSwapGroups = new List<RendererSwapGroup>(768);
        private readonly Dictionary<Material, LampRuntimeClone> lampClones = new Dictionary<Material, LampRuntimeClone>(16);
        private readonly int[] selectedLampIndices = new int[StreetLightPoolSize];
        private readonly float[] selectedLampScoreSq = new float[StreetLightPoolSize];
        private int selectedLampCount;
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

        // Direct UnityEngine.ParticleSystem rain rig (zero runtime reflection GC)
        private Transform rainRoot;
        private ParticleSystem rainParticleSystem;
        private Material rainMaterial;
        private Texture2D rainStreakTexture;
        private bool rainModuleAvailable;
        private bool rainCurrentlyPlaying;
        private float configuredRainIntensity = -1f;
        private Vector3 configuredRainWind;
        private int configuredRainQuality = -1;
        private AuroraRainImpacts rainImpacts;
        private bool triedRainImpacts;
        private RoadsterIslandDrive cachedDriveCar;
        private BoxCollider cachedCarBox;
        private float nextDriveCarLookupTime;
        private readonly RaycastHit[] ceilingHitBuffer = new RaycastHit[4];
        private float rainExposureSmooth = 1f;

        // Storm lightning state
        private float nextLightningTimer = 4.5f;
        private float lightningFlashTimer;
        private float lightningFlashDuration;
        private float lightningIntensity;
        private float pendingThunderDelay;
        private Vector3 pendingThunderPosition;
        private Vector3 lightningDirection;
        private float lightningStrength;

        // Cached computed values before lightning flash
        private float baseSunIntensity = 1.24f;
        private Color baseSunColor = Color.white;
        private float baseSkyExposure = 1.18f;
        private Color baseAmbientSky = new Color(0.77f, 0.82f, 0.86f);
        private Color baseRainTint = new Color(0.90f, 0.94f, 0.98f, 1f);
        private float baseDaylight = 1f;
        private float steadyUpdateTimer;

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
            UnsubscribeLifecycle();
            if (Current == this) Current = null;

            RestoreRoadMaterials();
            RestoreLampMaterials();
            Shader.SetGlobalVector(FoliageWindId, Vector4.zero);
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
            UnsubscribeLifecycle();
            if (Current == this) Current = null;

            if (cleanedUp) return;
            cleanedUp = true;

            RestoreRoadMaterials();
            RestoreLampMaterials();
            RestoreSceneLighting();
            Shader.SetGlobalVector(FoliageWindId, Vector4.zero);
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
            ScanSceneRenderersOnce();
            BuildRainRig();
            ApplyEnvironment(AuroraGameSettings.Instance, forceReflectionSync: true);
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
            ApplyStreetLightRenderBudget();
            ApplyRainQualityBudget(AuroraGameSettings.Instance);
            ApplyEnvironment(AuroraGameSettings.Instance, forceReflectionSync: true);
        }

        private void Update()
        {
            if (!Application.isPlaying || !initialized || cleanedUp || shuttingDown || appQuitting) return;
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            if (settings == null) return;

            float dt = Time.deltaTime;
            float transitionDt = AuroraSettingsOverlay.IsOpen
                ? Time.unscaledDeltaTime
                : (Time.timeScale > 0f ? Time.unscaledDeltaTime * Time.timeScale : 0f);
            bool wasChanging = atmosphere.IsChanging;
            settings.AdvanceDayClock(dt);
            atmosphere.Step(transitionDt, dt);
            if (dt > 0f)
            {
                windPhase += dt * .13f;
                float gust = Mathf.PerlinNoise(windPhase, 3.5f);
                float speed = Mathf.Lerp(1.5f, 9f, StormIntensity) * Mathf.Lerp(.72f, 1.28f, gust);
                rainWind = new Vector3(.85f, 0f, .52f) * speed;
                float windAmp = (settings.ExtraGreeneryDensity > 0 || settings.EffectiveQualityPreset > 0)
                    ? Mathf.Lerp(.35f, 1.55f, Mathf.Clamp01((speed - 1.5f) / 7.5f))
                    : 0f;
                Shader.SetGlobalVector(FoliageWindId, new Vector4(.85f, windAmp, .52f, Time.time * 1.45f));
                cloudDrift -= new Vector2(rainWind.x, rainWind.z) * (.00062f * dt);
                cloudDrift.x = Mathf.Repeat(cloudDrift.x, 10f);
                cloudDrift.y = Mathf.Repeat(cloudDrift.y, 10f);
                if (customSky && runtimeSkybox != null)
                    runtimeSkybox.SetVector(CloudOffsetId, new Vector4(cloudDrift.x, cloudDrift.y,
                        cloudDrift.x * .7f + .22f, cloudDrift.y * .7f + .39f));
            }

            bool rainStateFlipped = (RainIntensity > .015f) != IsRainActive;
            if (settings.DynamicTimeCycle || wasChanging || rainStateFlipped)
            {
                dynamicEnvironmentRefreshTimer += transitionDt;
                if (rainStateFlipped || dynamicEnvironmentRefreshTimer >= .125f || (wasChanging && !atmosphere.IsChanging))
                {
                    dynamicEnvironmentRefreshTimer = Mathf.Repeat(dynamicEnvironmentRefreshTimer, .125f);
                    ApplyEnvironment(settings);
                }
            }
            else if (dt > 0f && (RainIntensity > .025f || atmosphere.Current.Fog > .001f))
            {
                // Steady weather: only refresh altitude-dependent fog density & wind slant (skip full sky/lamp/road rebuild)
                steadyUpdateTimer += dt;
                if (steadyUpdateTimer >= 0.25f)
                {
                    steadyUpdateTimer = 0f;
                    UpdateSteadyFogAndRainWind();
                }
            }

            if (pendingThunderDelay > 0f && dt > 0f)
            {
                pendingThunderDelay = Mathf.Max(0f, pendingThunderDelay - dt);
                if (pendingThunderDelay <= 0f)
                    AuroraAudioSystem.Current?.PlayThunder(pendingThunderPosition);
            }

            if (dt > 0f && (StormIntensity > .52f || lightningIntensity > 0f || lightningFlashTimer > 0f))
                UpdateStormLightning(dt, settings.WeatherFlashes);
        }

        private void UpdateSteadyFogAndRainWind()
        {
            AuroraWeatherState.Profile weather = atmosphere.Current;
            Camera cam = Camera.main;
            float altitude = cam != null ? Mathf.Max(0f, cam.transform.position.y - 14f) : 0f;
            float lowMist = Mathf.Lerp(.48f, 1.02f, Mathf.Exp(-altitude * .012f));
            RenderSettings.fogDensity = Mathf.Lerp(.00011f, .000085f, baseDaylight) + weather.Fog * lowMist;

            if (IsRainActive)
            {
                UpdateRainState(weather.Rain);
            }
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || cleanedUp || shuttingDown || appQuitting) return;

            Camera cam = Camera.main;
            UpdateStreetLightPool(cam, Time.unscaledDeltaTime, forceRepick: false);
            if (cam == null) return;

            if (RainIntensity > .01f || IsRainActive)
            {
                UpdateRainOcclusionAndClip(cam, Time.unscaledDeltaTime);
            }
            else
            {
                RainExposure01 = 1f;
                rainExposureSmooth = 1f;
                Shader.SetGlobalFloat(RainClipActiveId, 0f);
            }

            if (RainIntensity > .025f && !triedRainImpacts)
            {
                triedRainImpacts = true;
                rainImpacts = AuroraRainImpacts.Create(transform);
            }
            rainImpacts?.Step(cam, RainIntensity, Time.deltaTime, AuroraGameSettings.Instance.EffectiveQualityPreset);
            if (!IsRainActive || rainRoot == null || !rainModuleAvailable || rainParticleSystem == null) return;

            Vector3 forwardFlat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (forwardFlat.sqrMagnitude < 0.01f) forwardFlat = Vector3.forward;
            forwardFlat.Normalize();

            rainRoot.position = cam.transform.position + forwardFlat * 15f + Vector3.up * 19f;
        }

        private void UpdateRainOcclusionAndClip(Camera cam, float dt)
        {
            if (cachedDriveCar == null && Time.unscaledTime >= nextDriveCarLookupTime)
            {
                nextDriveCarLookupTime = Time.unscaledTime + 0.5f;
                cachedDriveCar = FindAnyObjectByType<RoadsterIslandDrive>();
                cachedCarBox = cachedDriveCar != null ? cachedDriveCar.GetComponent<BoxCollider>() : null;
            }

            if (cachedDriveCar != null && cachedDriveCar.isActiveAndEnabled)
            {
                Vector3 clipCenter = new Vector3(0f, 1.02f, -0.04f);
                Vector3 clipExtents = new Vector3(1.06f, 0.96f, 2.26f);
                if (cachedCarBox != null)
                {
                    clipCenter = cachedCarBox.center + new Vector3(0f, 0.34f, 0f);
                    clipExtents = new Vector3(
                        Mathf.Max(1.06f, cachedCarBox.size.x * 0.56f),
                        Mathf.Max(0.98f, cachedCarBox.size.y * 0.88f),
                        Mathf.Max(2.24f, cachedCarBox.size.z * 0.54f));
                }

                Shader.SetGlobalMatrix(RainClipMatrixId, cachedDriveCar.transform.worldToLocalMatrix);
                Shader.SetGlobalVector(RainClipCenterId, clipCenter);
                Shader.SetGlobalVector(RainClipExtentsId, clipExtents);
                Shader.SetGlobalFloat(RainClipActiveId, 1f);
            }
            else
            {
                Shader.SetGlobalFloat(RainClipActiveId, 0f);
            }

            bool covered = false;
            Vector3 probeOrigin = cam.transform.position + Vector3.up * 0.25f;
            int hitCount = Physics.RaycastNonAlloc(probeOrigin, Vector3.up, ceilingHitBuffer, 42f, ~0, QueryTriggerInteraction.Ignore);
            Transform carRoot = cachedDriveCar != null ? cachedDriveCar.transform : null;
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = ceilingHitBuffer[i].collider;
                if (col == null) continue;
                if (carRoot != null && col.transform.IsChildOf(carRoot)) continue;
                covered = true;
                break;
            }

            float targetExposure = covered ? 0f : 1f;
            float step = dt > 0f ? dt * 4.5f : 1f;
            rainExposureSmooth = Mathf.MoveTowards(rainExposureSmooth, targetExposure, step);
            RainExposure01 = rainExposureSmooth;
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
                origReflectionIntensity = RenderSettings.reflectionIntensity;

                Shader skyShader = Resources.Load<Shader>("Shaders/AuroraCoastalSky");
                customSky = skyShader != null && skyShader.isSupported;
                if (customSky || origSkybox != null)
                {
                    runtimeSkybox = customSky ? new Material(skyShader) : new Material(origSkybox);
                    runtimeSkybox.name = "Aurora Runtime Sky";
                    runtimeSkybox.hideFlags = HideFlags.DontSave;
                    if (customSky)
                    {
                        cloudNoise = BuildCloudNoise();
                        runtimeSkybox.SetTexture(CloudNoiseId, cloudNoise);
                    }
                    RenderSettings.skybox = runtimeSkybox;
                }
            }

            FindSceneSun();
        }

        private void FindSceneSun()
        {
            if (sunLight != null) return;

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
                RenderSettings.reflectionIntensity = origReflectionIntensity;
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
            ApplyEnvironment(settings, forceReflectionSync: false);
        }

        private void ApplyEnvironment(AuroraGameSettings settings, bool forceReflectionSync)
        {
            if (settings == null || cleanedUp || shuttingDown || appQuitting) return;
            FindSceneSun();
            atmosphere.Select(settings.Weather);

            float hours = settings.TimeOfDayHours;
            AuroraWeatherState.Profile weather = atmosphere.Current;
            CurrentWeatherLabel = AuroraGameSettings.GetWeatherDisplayName(settings.Weather);
            CurrentTimeLabel = AuroraGameSettings.FormatTimeHours(hours);
            WetGripMultiplier = atmosphere.Grip;

            float daylight = ComputeDaylightFactor(hours);
            baseDaylight = daylight;
            float twilight = ComputeTwilightFactor(hours);
            Vector3 sunDirection = AuroraWeatherState.SunDirection(hours);
            Vector3 nightDirection = new Vector3(-.34f, .62f, .45f).normalized;
            Vector3 litDirection = Vector3.Slerp(nightDirection, sunDirection, daylight);
            ShouldAutoHeadlights = daylight < .48f || weather.Lamps > .45f;

            Color noonSun = new Color(1f, .95f, .86f);
            Color goldenSun = new Color(1f, .64f, .39f);
            Color moon = new Color(.54f, .67f, .90f);
            baseSunColor = Color.Lerp(Color.Lerp(moon, noonSun, daylight), goldenSun, twilight * .82f) * weather.Tint;
            baseSunIntensity = Mathf.Lerp(.14f, 1.24f * weather.Sun, daylight);

            if (sunLight != null)
            {
                sunLight.transform.rotation = Quaternion.LookRotation(-litDirection, Vector3.up);
                sunLight.color = baseSunColor;
                sunLight.intensity = baseSunIntensity;
                sunLight.shadowStrength = Mathf.Lerp(.25f, .78f, daylight) * Mathf.Lerp(.30f, 1f, weather.Sun);
                // Scale directional shadow bias cleanly across shadow-distance tiers (100m..260m) to avoid cascade acne.
                float distT = Mathf.InverseLerp(100f, 260f, settings.ShadowDistance);
                sunLight.shadowBias = Mathf.Lerp(0.036f, 0.052f, distT);
                sunLight.shadowNormalBias = Mathf.Lerp(0.36f, 0.48f, distT);
                sunLight.shadowNearPlane = 0.2f;
            }

            Color dayFog = new Color(.68f, .77f, .84f);
            Color stormFog = new Color(.48f, .53f, .61f);
            Color nightFog = new Color(.043f, .067f, .104f);
            Color fogCol = Color.Lerp(nightFog, Color.Lerp(dayFog, stormFog, weather.Rain), daylight);
            fogCol = Color.Lerp(fogCol, new Color(.81f, .60f, .50f), twilight * (.48f - weather.Rain * .34f));
            float haze = Mathf.InverseLerp(0f, .0034f, weather.Fog);
            Camera camera = Camera.main;
            float altitude = camera != null ? Mathf.Max(0f, camera.transform.position.y - 14f) : 0f;
            float lowMist = Mathf.Lerp(.48f, 1.02f, Mathf.Exp(-altitude * .012f));
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogCol;
            RenderSettings.fogDensity = Mathf.Lerp(.00011f, .000085f, daylight) + weather.Fog * lowMist;

            Color zenith = ApplySky(sunDirection, daylight, twilight, haze, fogCol, weather);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            Color dayAmbient = new Color(.77f, .82f, .87f);
            Color nightAmbient = new Color(.125f, .175f, .275f);
            Color sunsetAmbient = new Color(.79f, .56f, .46f);
            baseAmbientSky = Color.Lerp(Color.Lerp(nightAmbient, dayAmbient, daylight), sunsetAmbient, twilight * .52f) * weather.Tint;
            RenderSettings.ambientSkyColor = baseAmbientSky;
            RenderSettings.ambientEquatorColor = Color.Lerp(new Color(.088f, .118f, .185f),
                new Color(.53f, .57f, .55f), daylight) * weather.Tint;
            RenderSettings.ambientGroundColor = Color.Lerp(new Color(.058f, .070f, .095f),
                new Color(.40f, .37f, .31f), daylight) * weather.Tint;

            // Keep reflections physically consistent with time-of-day & weather (never bright blue midday at midnight!)
            int reflQ = settings.ReflectionQuality;
            float targetReflIntensity = reflQ <= 0
                ? Mathf.Lerp(0.14f, 0.72f, daylight)
                : Mathf.Lerp(0.28f, 1.00f, daylight) * Mathf.Lerp(1.0f, 0.80f, weather.Rain);
            RenderSettings.reflectionIntensity = targetReflIntensity;

            StreetLampFactor = ComputeStreetLampFactor(hours, weather.Lamps);

            // Push global environment vectors to Water.shader, AuroraRainStreak.shader, and AuroraRainImpact.shader
            Color sunLinearScaled = baseSunColor * baseSunIntensity;
            Shader.SetGlobalVector(GlobalSunDirId, new Vector4(litDirection.x, litDirection.y, litDirection.z, daylight));
            Shader.SetGlobalVector(GlobalSunColorId, new Vector4(sunLinearScaled.r, sunLinearScaled.g, sunLinearScaled.b, Mathf.Max(weather.Rain, weather.Storm)));
            Shader.SetGlobalVector(GlobalSkyTopId, new Vector4(zenith.r, zenith.g, zenith.b, 1f));
            Shader.SetGlobalVector(GlobalSkyHorizonId, new Vector4(fogCol.r, fogCol.g, fogCol.b, 1f));

            float rainNightFloor = 0.24f + StreetLampFactor * 0.14f;
            float rainDayLuma = Mathf.Lerp(rainNightFloor, 0.95f, daylight);
            baseRainTint = new Color(
                Mathf.Lerp(0.76f, 0.94f, daylight) * rainDayLuma,
                Mathf.Lerp(0.84f, 0.97f, daylight) * rainDayLuma,
                Mathf.Lerp(0.98f, 1.00f, daylight) * rainDayLuma,
                1f);
            Shader.SetGlobalVector(GlobalRainLightId, baseRainTint);

            RefreshSkyReflectionsIfNeeded(daylight, weather.Rain, reflQ, forceReflectionSync);

            ApplyRoadWetness(atmosphere.RoadWetness);
            ApplyLampEmission(StreetLampFactor);
            UpdateRainState(weather.Rain);
            ApplyLightningOverlay(settings.WeatherFlashes ? lightningIntensity : 0f);
        }

        private void RefreshSkyReflectionsIfNeeded(float daylight, float rain, int reflectionQuality, bool force)
        {
            if (reflectionQuality <= 0 || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            float now = Time.unscaledTime;
            bool significantChange = Mathf.Abs(daylight - lastReflectedDaylight) >= 0.14f
                || Mathf.Abs(rain - lastReflectedRain) >= 0.25f
                || reflectionQuality != lastReflectionQuality;
            if (!force && (!significantChange || now < nextReflectionRefreshTime)) return;

            lastReflectedDaylight = daylight;
            lastReflectedRain = rain;
            lastReflectionQuality = reflectionQuality;
            nextReflectionRefreshTime = now + ReflectionRefreshCooldown;
            DynamicGI.UpdateEnvironment();
        }

        private Color ApplySky(Vector3 sunDirection, float daylight, float twilight, float haze, Color horizon,
            AuroraWeatherState.Profile weather)
        {
            Color zenith = Color.Lerp(new Color(.023f, .042f, .089f), new Color(.25f, .49f, .74f), daylight);
            zenith = Color.Lerp(zenith, new Color(.33f, .39f, .56f), twilight * .30f);
            zenith = Color.Lerp(zenith, horizon * .88f, haze * .57f);
            if (runtimeSkybox == null) return zenith;

            Color ground = Color.Lerp(new Color(.030f, .045f, .071f), new Color(.30f, .32f, .34f), daylight) * weather.Tint;
            if (customSky)
            {
                Color cloudLight = Color.Lerp(new Color(.10f, .151f, .24f),
                    Color.Lerp(new Color(.91f, .93f, .94f), new Color(.57f, .63f, .69f), weather.Rain), daylight);
                cloudLight = Color.Lerp(cloudLight, new Color(.92f, .64f, .52f), twilight * (.53f - .38f * weather.Rain));
                Color cloudShade = Color.Lerp(new Color(.038f, .055f, .092f),
                    Color.Lerp(new Color(.66f, .71f, .77f), new Color(.26f, .31f, .39f), weather.Rain), daylight);
                runtimeSkybox.SetColor(SkyTopId, zenith);
                runtimeSkybox.SetColor(SkyHorizonId, horizon);
                runtimeSkybox.SetColor(GroundColorId, ground);
                runtimeSkybox.SetColor(CloudLightId, cloudLight);
                runtimeSkybox.SetColor(CloudShadeId, cloudShade);
                runtimeSkybox.SetColor(SunTintId, Color.Lerp(new Color(1f, .96f, .86f), new Color(1f, .52f, .26f), twilight));
                runtimeSkybox.SetVector(SunDirectionId, sunDirection);
                runtimeSkybox.SetVector(WeatherId, new Vector4(weather.CloudCover, daylight, haze, 0f));
            }
            else
            {
                baseSkyExposure = Mathf.Lerp(.24f, 1.18f, daylight) * Mathf.Lerp(.54f, 1f, weather.Sun);
                if (runtimeSkybox.HasProperty(ExposureId)) runtimeSkybox.SetFloat(ExposureId, baseSkyExposure);
                if (runtimeSkybox.HasProperty(SkyTintId)) runtimeSkybox.SetColor(SkyTintId, zenith);
                if (runtimeSkybox.HasProperty(GroundColorId)) runtimeSkybox.SetColor(GroundColorId, ground);
                if (runtimeSkybox.HasProperty(AtmosphereId)) runtimeSkybox.SetFloat(AtmosphereId, .68f + .65f * twilight + .5f * haze);
            }
            return zenith;
        }

        private static float ComputeStreetLampFactor(float hours, float weatherMin)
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

        private void UpdateStormLightning(float dt, bool showFlash)
        {
            if (lightningFlashTimer > 0f)
            {
                lightningFlashTimer -= dt;
                float u = 1f - Mathf.Clamp01(lightningFlashTimer / Mathf.Max(0.05f, lightningFlashDuration));
                float pulse1 = Mathf.Exp(-Mathf.Pow((u - 0.18f) / 0.12f, 2f));
                float pulse2 = Mathf.Exp(-Mathf.Pow((u - 0.62f) / 0.16f, 2f)) * 0.72f;
                lightningIntensity = Mathf.Clamp01(Mathf.Max(pulse1, pulse2)) * lightningStrength;
                if (showFlash) ApplyLightningOverlay(lightningIntensity);
                return;
            }

            if (lightningIntensity > 0.001f)
            {
                lightningIntensity = 0f;
                ApplyLightningOverlay(0f);
            }

            if (StormIntensity <= .52f) return;
            nextLightningTimer -= dt;
            if (nextLightningTimer <= 0f)
            {
                lightningFlashDuration = UnityEngine.Random.Range(.24f, .52f);
                lightningFlashTimer = lightningFlashDuration;
                nextLightningTimer = UnityEngine.Random.Range(10f, 23f);
                Camera camera = Camera.main;
                Vector3 origin = camera != null ? camera.transform.position : transform.position;
                float azimuth = UnityEngine.Random.Range(0f, 360f);
                Vector3 heading = Quaternion.Euler(0f, azimuth, 0f) * Vector3.forward;
                float horizontalDistance = UnityEngine.Random.Range(320f, 1270f);
                Vector3 cloud = heading * horizontalDistance + Vector3.up * UnityEngine.Random.Range(140f, 330f);
                lightningDirection = cloud.normalized;
                lightningStrength = Mathf.Lerp(.28f, .92f, 1f - Mathf.InverseLerp(320f, 1350f, cloud.magnitude));
                pendingThunderPosition = origin + lightningDirection * Mathf.Lerp(12f, 30f, horizontalDistance / 1270f);
                pendingThunderDelay = AuroraWeatherState.ThunderDelay(cloud.magnitude);
            }
        }

        private void ApplyLightningOverlay(float flash)
        {
            if (cleanedUp || shuttingDown || appQuitting) return;
            Color flashCol = new Color(0.84f, 0.90f, 1.00f);
            if (sunLight != null)
            {
                sunLight.intensity = baseSunIntensity + flash * 1.45f;
                sunLight.color = Color.Lerp(baseSunColor, flashCol, flash * .65f);
            }
            if (runtimeSkybox != null && customSky)
            {
                runtimeSkybox.SetFloat(FlashId, flash);
                runtimeSkybox.SetVector(FlashDirectionId, lightningDirection);
            }
            else if (runtimeSkybox != null && runtimeSkybox.HasProperty(ExposureId))
            {
                runtimeSkybox.SetFloat(ExposureId, baseSkyExposure + flash * .82f);
            }
            RenderSettings.ambientSkyColor = Color.Lerp(baseAmbientSky, flashCol, flash * .38f);
            Color rainFlash = Color.Lerp(baseRainTint, new Color(0.95f, 0.98f, 1.0f, 1f), flash * 0.65f);
            rainFlash.a = 1f;
            Shader.SetGlobalVector(GlobalRainLightId, rainFlash);
        }

        // ---- Unified Startup Scene Scan (Roads, Lamps, Flat Shadow Culling, Instancing) ----

        private void ScanSceneRenderersOnce()
        {
            if (sceneRenderersScanned) return;
            sceneRenderersScanned = true;

            bool supportsInstancing = SystemInfo.supportsInstancing;

            var seenLampRoots = new HashSet<Transform>();
            var roadSlotScratch = new List<int>(4);
            var lampSlotScratch = new List<int>(4);
            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>();

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer r = renderers[i];
                if (r == null || r.gameObject.layer == AuroraGarageStage.PreviewLayer) continue;

                Material[] mats = r.sharedMaterials;
                if (mats != null && mats.Length > 0)
                {
                    roadSlotScratch.Clear();
                    lampSlotScratch.Clear();
                    bool allFlatGround = true;

                    for (int slot = 0; slot < mats.Length; slot++)
                    {
                        Material mat = mats[slot];
                        if (mat == null) continue;

#if !UNITY_EDITOR
                        if (supportsInstancing && !mat.enableInstancing && mat.shader != null &&
                            string.Equals(mat.shader.name, "Standard", StringComparison.Ordinal))
                        {
                            mat.enableInstancing = true;
                        }
#endif
                        string matName = mat.name;
                        if (!IsFlatGroundShadowExemptMaterial(matName))
                        {
                            allFlatGround = false;
                        }

                        if (IsWettableRoadMaterial(matName))
                        {
                            roadSlotScratch.Add(slot);
                        }
                        if (IsLampBulbMaterial(matName))
                        {
                            lampSlotScratch.Add(slot);
                        }
                    }

                    // Disable shadow casting on flat 2D road paint, asphalt, sidewalks, lawns, and ocean plane
                    if (allFlatGround && r.shadowCastingMode != ShadowCastingMode.Off)
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                    }

                    if (roadSlotScratch.Count > 0)
                    {
                        int n = roadSlotScratch.Count;
                        var group = new RendererSwapGroup
                        {
                            renderer = r,
                            slots = new int[n],
                            originalMaterials = new Material[n],
                            runtimeMaterials = new Material[n]
                        };
                        for (int k = 0; k < n; k++)
                        {
                            int slot = roadSlotScratch[k];
                            Material mat = mats[slot];
                            RoadRuntimeClone cloneInfo = GetOrCreateRoadClone(mat, supportsInstancing);
                            group.slots[k] = slot;
                            group.originalMaterials[k] = mat;
                            group.runtimeMaterials[k] = cloneInfo.clone;
                        }
                        roadSwapGroups.Add(group);
                    }

                    if (lampSlotScratch.Count > 0 && r.GetComponentInParent<RoadsterColorCustomizer>() == null)
                    {
                        int n = lampSlotScratch.Count;
                        var group = new RendererSwapGroup
                        {
                            renderer = r,
                            slots = new int[n],
                            originalMaterials = new Material[n],
                            runtimeMaterials = new Material[n]
                        };
                        for (int k = 0; k < n; k++)
                        {
                            int slot = lampSlotScratch[k];
                            Material mat = mats[slot];
                            LampRuntimeClone cloneInfo = GetOrCreateLampClone(mat, supportsInstancing);
                            group.slots[k] = slot;
                            group.originalMaterials[k] = mat;
                            group.runtimeMaterials[k] = cloneInfo.clone;
                        }
                        lampSwapGroups.Add(group);
                    }
                }

                // Register every Street_Lamp head world position for real-time pooled SpotLights
                if (TryFindStreetLampRoot(r.transform, out Transform lampRoot) && seenLampRoots.Add(lampRoot))
                {
                    Vector3 poleBase = lampRoot.position;
                    Bounds wb = r.bounds;
                    float lampHeight = wb.max.y - poleBase.y;
                    float scale = lampHeight > 1.5f ? Mathf.Clamp(lampHeight / 6.265f, 0.5f, 2.5f) : 1.0f;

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

        private RoadRuntimeClone GetOrCreateRoadClone(Material mat, bool supportsInstancing)
        {
            if (roadClones.TryGetValue(mat, out RoadRuntimeClone existing)) return existing;

            Material clone = new Material(mat)
            {
                name = mat.name + " (Runtime Wet)",
                hideFlags = HideFlags.DontSave
            };
            if (supportsInstancing) clone.enableInstancing = true;

            bool isPaved = !mat.name.StartsWith("Dirt", StringComparison.OrdinalIgnoreCase)
                        && !mat.name.StartsWith("Shoulders", StringComparison.OrdinalIgnoreCase);

            var info = new RoadRuntimeClone
            {
                clone = clone,
                hasColor = clone.HasProperty(ColorId),
                hasGlossiness = clone.HasProperty(GlossinessId),
                originalColor = clone.HasProperty(ColorId) ? clone.GetColor(ColorId) : Color.white,
                originalGlossiness = clone.HasProperty(GlossinessId) ? clone.GetFloat(GlossinessId) : 0.15f,
                isPavedSurface = isPaved,
                hadOriginalBump = clone.HasProperty(BumpMapId) && clone.GetTexture(BumpMapId) != null,
                hadOriginalMetGloss = clone.HasProperty(MetallicGlossMapId) && clone.GetTexture(MetallicGlossMapId) != null
            };
            roadClones.Add(mat, info);
            return info;
        }

        private LampRuntimeClone GetOrCreateLampClone(Material mat, bool supportsInstancing)
        {
            if (lampClones.TryGetValue(mat, out LampRuntimeClone existing)) return existing;

            Material clone = new Material(mat)
            {
                name = mat.name + " (Runtime Lamp)",
                hideFlags = HideFlags.DontSave
            };
            if (supportsInstancing) clone.enableInstancing = true;

            var info = new LampRuntimeClone
            {
                clone = clone,
                hasColor = clone.HasProperty(ColorId),
                hasEmission = clone.HasProperty(EmissionColorId),
                originalColor = clone.HasProperty(ColorId) ? clone.GetColor(ColorId) : Color.white
            };
            lampClones.Add(mat, info);
            return info;
        }

        private static bool IsFlatGroundShadowExemptMaterial(string matName)
        {
            if (string.IsNullOrEmpty(matName)) return false;
            return matName.StartsWith("WhitePaint", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("YellowPaint", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("DarkPaint", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("RaceRed", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("Asphalt", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("Sidewalk", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("TownPaving", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("Shoulders", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("Dirt", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("MedianLawn", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("ParkGrass", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("Coastal Water", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("CoastalWater", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("ParkingAccessible", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("WestParking", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("WestPromenade", StringComparison.OrdinalIgnoreCase)
                || matName.StartsWith("WestWarmStone", StringComparison.OrdinalIgnoreCase);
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
                    SwapMaterialGroups(roadSwapGroups, useRuntimeClones: false);
                    roadsUsingClones = false;
                }
                return;
            }

            if (roadSwapGroups.Count == 0)
            {
                appliedWetness = wetness;
                return;
            }

            if (!roadsUsingClones)
            {
                SwapMaterialGroups(roadSwapGroups, useRuntimeClones: true);
                roadsUsingClones = true;
            }

            EnsureWetRoadDetailTextures();

            float pavedDarken = Mathf.Lerp(1.0f, 0.48f, wetness);
            float dirtDarken = Mathf.Lerp(1.0f, 0.56f, wetness);
            float pavedGloss = Mathf.Lerp(0.24f, 0.92f, wetness);
            float dirtGloss = Mathf.Lerp(0.10f, 0.46f, wetness);
            float wetBumpScale = Mathf.Lerp(0.28f, 0.12f, wetness); // Rain pools level out micro-roughness

            foreach (KeyValuePair<Material, RoadRuntimeClone> kv in roadClones)
            {
                RoadRuntimeClone info = kv.Value;
                if (info.clone == null) continue;

                float darken = info.isPavedSurface ? pavedDarken : dirtDarken;
                if (info.hasColor)
                {
                    Color c = info.originalColor;
                    info.clone.SetColor(ColorId, new Color(c.r * darken, c.g * darken, c.b * (darken + 0.04f * wetness), c.a));
                }

                if (info.isPavedSurface && !info.appliedWetMaps)
                {
                    info.appliedWetMaps = true;
                    if (!info.hadOriginalBump && wetAsphaltNormalTex != null && info.clone.HasProperty(BumpMapId))
                    {
                        info.clone.SetTexture(BumpMapId, wetAsphaltNormalTex);
                        info.clone.EnableKeyword("_NORMALMAP");
                    }
                    if (!info.hadOriginalMetGloss && wetPuddleGlossTex != null && info.clone.HasProperty(MetallicGlossMapId))
                    {
                        info.clone.SetTexture(MetallicGlossMapId, wetPuddleGlossTex);
                        info.clone.EnableKeyword("_METALLICGLOSSMAP");
                    }
                }

                float targetGloss = info.isPavedSurface
                    ? Mathf.Max(info.originalGlossiness, pavedGloss)
                    : Mathf.Max(info.originalGlossiness, dirtGloss);

                if (info.hasGlossiness)
                {
                    info.clone.SetFloat(GlossinessId, targetGloss);
                }
                if (info.isPavedSurface && !info.hadOriginalMetGloss && info.clone.HasProperty(GlossMapScaleId))
                {
                    info.clone.SetFloat(GlossMapScaleId, targetGloss);
                }
                if (info.isPavedSurface && !info.hadOriginalBump && info.clone.HasProperty(BumpScaleId))
                {
                    info.clone.SetFloat(BumpScaleId, wetBumpScale);
                }
            }

            appliedWetness = wetness;
        }

        private void EnsureWetRoadDetailTextures()
        {
            if (wetAsphaltNormalTex != null && wetPuddleGlossTex != null) return;

            const int size = 128;
            wetAsphaltNormalTex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "Aurora Wet Asphalt MicroNormal",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
            wetPuddleGlossTex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "Aurora Wet Puddle Roughness",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };

            float[] heights = new float[size * size];
            Color32[] glossPixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                float v = y / (float)size;
                // Broad puddles (low frequency) + realistic asphalt aggregate grain (high frequency)
                float puddle = TileCloudNoise(u, v, 3, 19) * 0.65f + TileCloudNoise(u, v, 6, 37) * 0.35f;
                float puddleMask = Mathf.SmoothStep(0.36f, 0.72f, puddle);
                float grain = TileCloudNoise(u, v, 24, 61) * 0.60f + TileCloudNoise(u, v, 48, 89) * 0.40f;
                // Puddles flatten aggregate bumps and create mirror-smooth wet patches (alpha 0.56..0.98)
                heights[y * size + x] = grain * (1f - puddleMask * 0.80f);
                float smoothness = Mathf.Lerp(0.56f + grain * 0.14f, 0.98f, puddleMask);
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(smoothness * 255f), 0, 255);
                // R=0 (non-metallic dielectric asphalt), A=smoothness mask for Standard _METALLICGLOSSMAP
                glossPixels[y * size + x] = new Color32(0, 0, 0, a);
            }

            Color32[] normalPixels = new Color32[size * size];
            const float strength = 2.6f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int xm = (x + size - 1) & (size - 1);
                int xp = (x + 1) & (size - 1);
                int ym = (y + size - 1) & (size - 1);
                int yp = (y + 1) & (size - 1);
                float dx = (heights[y * size + xp] - heights[y * size + xm]) * strength;
                float dy = (heights[yp * size + x] - heights[ym * size + x]) * strength;
                Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                // Standard tangent-space normal packing (Unity unpacks RGB/AG cleanly on RGBA32 runtime textures)
                byte nr = (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255);
                byte ng = (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255);
                byte nb = (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255);
                normalPixels[y * size + x] = new Color32(nr, ng, nb, nr);
            }

            wetAsphaltNormalTex.SetPixels32(normalPixels);
            wetAsphaltNormalTex.Apply(true, true);
            wetPuddleGlossTex.SetPixels32(glossPixels);
            wetPuddleGlossTex.Apply(true, true);
        }

        private static void SwapMaterialGroups(List<RendererSwapGroup> groups, bool useRuntimeClones)
        {
            for (int i = 0; i < groups.Count; i++)
            {
                RendererSwapGroup group = groups[i];
                if (group.renderer == null) continue;
                Material[] mats = group.renderer.sharedMaterials;
                if (mats == null) continue;
                bool changed = false;
                Material[] source = useRuntimeClones ? group.runtimeMaterials : group.originalMaterials;
                for (int k = 0; k < group.slots.Length; k++)
                {
                    int slot = group.slots[k];
                    if (slot >= mats.Length) continue;
                    Material target = source[k];
                    if (target != null && mats[slot] != target)
                    {
                        mats[slot] = target;
                        changed = true;
                    }
                }
                if (changed) group.renderer.sharedMaterials = mats;
            }
        }

        private void RestoreRoadMaterials()
        {
            if (roadsUsingClones)
            {
                SwapMaterialGroups(roadSwapGroups, useRuntimeClones: false);
                roadsUsingClones = false;
            }
            foreach (KeyValuePair<Material, RoadRuntimeClone> kv in roadClones)
            {
                if (kv.Value.clone != null) DisposeObject(kv.Value.clone);
            }
            roadClones.Clear();
            roadSwapGroups.Clear();
            sceneRenderersScanned = false;
            appliedWetness = -1f;
            if (wetAsphaltNormalTex != null) { DisposeObject(wetAsphaltNormalTex); wetAsphaltNormalTex = null; }
            if (wetPuddleGlossTex != null) { DisposeObject(wetPuddleGlossTex); wetPuddleGlossTex = null; }
        }

        // ---- Dynamic Street Lamps & Stadium/City Night Illumination ----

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
            if (lampSwapGroups.Count == 0) return;

            // Avoid swapping ~700 lamp renderers to runtime clones during clear daytime
            if (factor <= 0.01f)
            {
                appliedLampFactor = 0f;
                if (lampsUsingClones)
                {
                    SwapMaterialGroups(lampSwapGroups, useRuntimeClones: false);
                    lampsUsingClones = false;
                }
                return;
            }

            if (Mathf.Abs(factor - appliedLampFactor) < 0.004f && lampsUsingClones) return;

            if (!lampsUsingClones)
            {
                SwapMaterialGroups(lampSwapGroups, useRuntimeClones: true);
                lampsUsingClones = true;
            }

            float emitStrength = Mathf.Lerp(0.18f, 3.8f, factor);
            Color emitLinear = StreetLampEmissiveTint.linear * emitStrength;
            Color litAlbedo = new Color(1.00f, 0.945f, 0.800f, 1f);

            foreach (KeyValuePair<Material, LampRuntimeClone> kv in lampClones)
            {
                LampRuntimeClone info = kv.Value;
                if (info.clone == null) continue;
                info.clone.EnableKeyword("_EMISSION");
                info.clone.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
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

        private void RestoreLampMaterials()
        {
            if (lampsUsingClones)
            {
                SwapMaterialGroups(lampSwapGroups, useRuntimeClones: false);
                lampsUsingClones = false;
            }
            foreach (KeyValuePair<Material, LampRuntimeClone> kv in lampClones)
            {
                if (kv.Value.clone != null) DisposeObject(kv.Value.clone);
            }
            lampClones.Clear();
            lampSwapGroups.Clear();
            streetLamps.Clear();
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
            ApplyStreetLightRenderBudget();
        }

        private void ApplyStreetLightRenderBudget()
        {
            if (streetLightSlots == null) return;
            int forcedLights = Mathf.Min(StreetLightForcePixelCount, Mathf.Max(2, QualitySettings.pixelLightCount / 2));
            // Reserve realtime street-lamp shadow maps strictly for High/VeryHigh shadow presets (>= 3)
            bool castShadows = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance.ShadowQuality >= 3;
            for (int i = 0; i < streetLightSlots.Length; i++)
            {
                Light spot = streetLightSlots[i].spot;
                if (spot == null) continue;
                LightRenderMode mode = i < forcedLights ? LightRenderMode.ForcePixel : LightRenderMode.Auto;
                if (spot.renderMode != mode) spot.renderMode = mode;
                LightShadows shadows = (castShadows && i < StreetLightShadowCount) ? LightShadows.Hard : LightShadows.None;
                if (spot.shadows != shadows) spot.shadows = shadows;
                if (shadows != LightShadows.None)
                {
                    spot.shadowStrength = 0.65f;
                    spot.shadowBias = 0.04f;
                    spot.shadowNormalBias = 0.35f;
                    spot.shadowNearPlane = 0.4f;
                }
            }
        }

        private void UpdateStreetLightPool(Camera cam, float dt, bool forceRepick)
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

            Vector3 camPos;
            Vector3 flatFwd;
            Vector3 anchor;
            if (cam != null)
            {
                camPos = cam.transform.position;
                flatFwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
                if (flatFwd.sqrMagnitude > 0.001f) flatFwd.Normalize();
                else flatFwd = Vector3.forward;
                anchor = camPos + flatFwd * 16f;
            }
            else
            {
                camPos = Vector3.zero;
                flatFwd = Vector3.forward;
                anchor = Vector3.zero;
            }

            streetLightRepickTimer -= dt;
            bool jumpedFar = (anchor - lastStreetLightAnchor).sqrMagnitude > 64f;
            if (forceRepick || !streetLightsWereActive || jumpedFar || streetLightRepickTimer <= 0f)
            {
                streetLightRepickTimer = StreetLightRepickInterval;
                lastStreetLightAnchor = anchor;
                SelectNearestStreetLamps(anchor, camPos, flatFwd);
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

        private void SelectNearestStreetLamps(Vector3 anchor, Vector3 camPos, Vector3 flatFwd)
        {
            float maxDistSq = StreetLightMaxDistance * StreetLightMaxDistance;
            int count = 0;

            for (int i = 0; i < streetLamps.Count; i++)
            {
                Vector3 lampPos = streetLamps[i].lightPos;
                Vector3 delta = lampPos - anchor;
                float dSq = delta.x * delta.x + delta.y * delta.y + delta.z * delta.z;
                if (dSq > maxDistSq) continue;

                // Prioritize lamps ahead of the camera so pooled lights illuminate the visible road ahead
                float toX = lampPos.x - camPos.x;
                float toZ = lampPos.z - camPos.z;
                float forwardDot = toX * flatFwd.x + toZ * flatFwd.z;
                float scoreSq = forwardDot < -6f ? dSq * 2.5f : dSq;

                if (count < StreetLightPoolSize)
                {
                    int pos = count;
                    while (pos > 0 && scoreSq < selectedLampScoreSq[pos - 1])
                    {
                        selectedLampScoreSq[pos] = selectedLampScoreSq[pos - 1];
                        selectedLampIndices[pos] = selectedLampIndices[pos - 1];
                        pos--;
                    }
                    selectedLampScoreSq[pos] = scoreSq;
                    selectedLampIndices[pos] = i;
                    count++;
                }
                else if (scoreSq < selectedLampScoreSq[StreetLightPoolSize - 1])
                {
                    int pos = StreetLightPoolSize - 1;
                    while (pos > 0 && scoreSq < selectedLampScoreSq[pos - 1])
                    {
                        selectedLampScoreSq[pos] = selectedLampScoreSq[pos - 1];
                        selectedLampIndices[pos] = selectedLampIndices[pos - 1];
                        pos--;
                    }
                    selectedLampScoreSq[pos] = scoreSq;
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

        // ---- 3D Rain Particle System (Direct Zero-GC Native API) ----

        private void BuildRainRig()
        {
            var rainGo = new GameObject("Aurora Rain System");
            rainGo.hideFlags = HideFlags.DontSave;
            rainGo.transform.SetParent(transform, false);
            rainRoot = rainGo.transform;

            rainStreakTexture = BuildRainStreakTexture();
            Shader rainShader = Resources.Load<Shader>("Shaders/AuroraRainStreak")
                ?? Shader.Find("Aurora/RainStreak")
                ?? Shader.Find("Sprites/Default")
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

            rainParticleSystem = rainGo.AddComponent<ParticleSystem>();
            if (rainParticleSystem == null)
            {
                rainModuleAvailable = false;
                return;
            }

            var main = rainParticleSystem.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 1600;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.05f, 1.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(18f, 24f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.024f, 0.042f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.84f, 0.91f, 1f, 0.52f));
            main.gravityModifier = 0.45f;

            rainGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var shape = rainParticleSystem.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(44f, 38f, 3f);

            var vel = rainParticleSystem.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = 1.6f;
            vel.y = -2.0f;
            vel.z = 0.8f;

            var coll = rainParticleSystem.collision;
            coll.enabled = true;
            coll.type = ParticleSystemCollisionType.World;
            coll.mode = ParticleSystemCollisionMode.Collision3D;
            coll.quality = ParticleSystemCollisionQuality.Medium;
            coll.lifetimeLoss = 1.0f;
            coll.bounce = 0f;
            coll.dampen = 1f;
            coll.radiusScale = 0.25f;
            coll.enableDynamicColliders = false;

            var emission = rainParticleSystem.emission;
            emission.enabled = false;
            emission.rateOverTime = 0f;

            var psRenderer = rainGo.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null)
            {
                psRenderer.renderMode = ParticleSystemRenderMode.Stretch;
                psRenderer.lengthScale = 11.5f;
                psRenderer.velocityScale = 0.052f;
                psRenderer.minParticleSize = 0f;
                psRenderer.maxParticleSize = 0.032f;
                psRenderer.sharedMaterial = rainMaterial;
                psRenderer.shadowCastingMode = ShadowCastingMode.Off;
                psRenderer.receiveShadows = false;
            }

            rainParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            rainModuleAvailable = true;
            ApplyRainQualityBudget(AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance : null);
        }

        private void ApplyRainQualityBudget(AuroraGameSettings settings)
        {
            if (rainParticleSystem == null) return;
            int q = settings != null ? settings.EffectiveQualityPreset : 2;
            if (q == configuredRainQuality) return;
            configuredRainQuality = q;

            var main = rainParticleSystem.main;
            main.maxParticles = q <= 0 ? 700 : (q == 1 ? 1100 : (q == 2 ? 1600 : 2200));

            var coll = rainParticleSystem.collision;
            // Skip expensive PhysX world raycasts on Low (overhead raycast + shader OBB cabin clip still protect interiors)
            coll.enabled = q >= 1;
            coll.quality = q <= 1 ? ParticleSystemCollisionQuality.Low : ParticleSystemCollisionQuality.Medium;

            // Force rate update on next UpdateRainState
            configuredRainIntensity = -1f;
        }

        private void UpdateRainState(float intensity)
        {
            IsRainActive = intensity > .015f;
            if (!IsRainActive && !rainCurrentlyPlaying) return;
            if (Mathf.Abs(configuredRainIntensity - intensity) < .023f &&
                (configuredRainWind - rainWind).sqrMagnitude < .20f && rainCurrentlyPlaying == IsRainActive) return;

            configuredRainIntensity = intensity;
            configuredRainWind = rainWind;
            if (rainMaterial != null && rainMaterial.HasProperty(ColorId))
                rainMaterial.SetColor(ColorId, new Color(.85f, .91f, 1f, Mathf.Sqrt(intensity)));
            if (!rainModuleAvailable || rainParticleSystem == null) return;

            var emission = rainParticleSystem.emission;
            if (!IsRainActive)
            {
                emission.enabled = false;
                rainParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                rainCurrentlyPlaying = false;
                return;
            }

            int q = configuredRainQuality >= 0 ? configuredRainQuality : 2;
            float baseRate = q <= 0 ? 650f : (q == 1 ? 1050f : (q == 2 ? 1400f : 1750f));
            emission.enabled = true;
            emission.rateOverTime = baseRate * intensity;

            var vel = rainParticleSystem.velocityOverLifetime;
            vel.x = rainWind.x;
            vel.z = rainWind.z;

            if (rainCurrentlyPlaying) return;
            Camera camera = Camera.main;
            if (camera != null && rainRoot != null)
            {
                Vector3 heading = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up);
                if (heading.sqrMagnitude < 0.01f) heading = Vector3.forward;
                rainRoot.position = camera.transform.position + heading.normalized * 15f + Vector3.up * 19f;
            }
            rainParticleSystem.Simulate(.35f, true, false);
            rainParticleSystem.Play(true);
            rainCurrentlyPlaying = true;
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
                float v = (y + 0.5f) / h;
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
            Shader.SetGlobalFloat(RainClipActiveId, 0f);
            Shader.SetGlobalVector(GlobalSunDirId, Vector4.zero);
            Shader.SetGlobalVector(GlobalRainLightId, Vector4.zero);
            rainImpacts?.Dispose();
            rainImpacts = null;
            if (cloudNoise != null) { DisposeObject(cloudNoise); cloudNoise = null; }
            if (rainMaterial != null) { DisposeObject(rainMaterial); rainMaterial = null; }
            if (rainStreakTexture != null) { DisposeObject(rainStreakTexture); rainStreakTexture = null; }
            if (rainRoot != null) { DisposeObject(rainRoot.gameObject); rainRoot = null; }
            rainParticleSystem = null;
        }

        private static Texture2D BuildCloudNoise()
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "Aurora Seamless Cloud Noise",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size, v = y / (float)size;
                float broad = TileCloudNoise(u, v, 4, 11) * .53f + TileCloudNoise(u, v, 8, 23) * .25f +
                    TileCloudNoise(u, v, 16, 41) * .14f + TileCloudNoise(u, v, 32, 71) * .08f;
                float fine = TileCloudNoise(u, v, 7, 53) * .58f + TileCloudNoise(u, v, 14, 67) * .27f +
                    TileCloudNoise(u, v, 28, 97) * .15f;
                pixels[y * size + x] = new Color32((byte)(broad * 255f), (byte)(fine * 255f), 0, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static float TileCloudNoise(float u, float v, int period, int seed)
        {
            float x = u * period, y = v * period;
            int ix = (int)x, iy = (int)y;
            int nx = (ix + 1) % period, ny = (iy + 1) % period;
            float s = Mathf.SmoothStep(0f, 1f, x - ix), t = Mathf.SmoothStep(0f, 1f, y - iy);
            return Mathf.LerpUnclamped(Mathf.LerpUnclamped(CloudHash(ix, iy, seed), CloudHash(nx, iy, seed), s),
                Mathf.LerpUnclamped(CloudHash(ix, ny, seed), CloudHash(nx, ny, seed), s), t);
        }

        private static float CloudHash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 1597334677u ^ (uint)y * 3812015801u ^ (uint)seed * 958282027u;
                h = (h ^ (h >> 16)) * 2246822519u;
                return ((h ^ (h >> 13)) & 65535u) / 65535f;
            }
        }

        private static void DisposeObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
