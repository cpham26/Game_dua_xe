using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Full-screen post-processing effect for Aurora Island and Garage cameras:
    /// 1/4->1/8 Kawase HDR soft bloom, exposure/contrast/saturation grading,
    /// ACES Filmic tonemapping, post-ACES edge-aware CAS + FXAA 3.11,
    /// speed-reactive cockpit windshield raindrops, and optional RenderScale.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class AuroraScreenFX : MonoBehaviour
    {
        private const int PassBloomPrefilterDown = 0;
        private const int PassBloomKawaseDown = 1;
        private const int PassBloomKawaseUp = 2;
        private const int PassCompositeTonemap = 3;
        private const int PassPostCasFxaaAndRain = 4;
        private const int PassBackdropTonemap = 5;

        private static readonly int BloomTexId = Shader.PropertyToID("_BloomTex");
        private static readonly int FxaaEnabledId = Shader.PropertyToID("_FxaaEnabled");
        private static readonly int FxaaStrengthId = Shader.PropertyToID("_FxaaStrength");
        private static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
        private static readonly int ContrastId = Shader.PropertyToID("_Contrast");
        private static readonly int SaturationId = Shader.PropertyToID("_Saturation");
        private static readonly int RainVignetteId = Shader.PropertyToID("_RainVignette");
        private static readonly int WindshieldRainId = Shader.PropertyToID("_WindshieldRain");
        private static readonly int VehicleSpeedId = Shader.PropertyToID("_VehicleSpeed");
        private static readonly int BloomStrengthId = Shader.PropertyToID("_BloomStrength");
        private static readonly int BloomThresholdId = Shader.PropertyToID("_BloomThreshold");
        private static readonly int SharpenStrengthId = Shader.PropertyToID("_SharpenStrength");
        private static readonly int FilmicEnabledId = Shader.PropertyToID("_FilmicEnabled");
        private static readonly int BlurSpreadId = Shader.PropertyToID("_BlurSpread");

        private Material material;
        private Camera attachedCamera;
        private AuroraIslandCamera islandCamera;
        private AuroraAmbientOcclusion ambientOcclusion;
        private bool windshieldRainEnabled;
        private float appliedWindshieldRain = -1f;
        private float appliedVehicleSpeed = -1f;
        private Vector4 appliedColor;
        private Vector2 appliedFxaa;
        private Vector3 appliedUpgradeFx;
        private bool materialPropertiesApplied;

        // Optional RenderScale off-screen target (only allocated when RenderScale < 0.995 on main camera)
        private float renderScale = 1f;
        private int scaledTargetRequestedMsaa;
        private RenderTexture scaledSceneRT;
        private Camera scaledPresenter;
        private CommandBuffer scaledPresentation;

        public bool FxaaEnabled { get; set; }
        public float FxaaStrength { get; set; } = 0.88f;
        public float Brightness { get; set; } = 1.0f;
        public float Contrast { get; set; } = 1.0f;
        public float Saturation { get; set; } = 1.0f;
        public float RainVignette { get; set; }
        public float BloomStrength { get; set; }
        public float SharpenStrength { get; set; }
        public bool FilmicEnabled { get; set; } = true;
        public float VehicleSpeedKmh { get; set; }
        /// <summary>Photo capture must not refresh the shared settings backdrop from the clean render.</summary>
        public bool SuppressBackdropCapture { get; set; }

        private void Awake()
        {
            attachedCamera = GetComponent<Camera>();
            islandCamera = GetComponent<AuroraIslandCamera>();
            if (gameObject.layer != AuroraGarageStage.PreviewLayer &&
                !TryGetComponent(out ambientOcclusion))
                ambientOcclusion = gameObject.AddComponent<AuroraAmbientOcclusion>();
            EnsureMaterial();
        }

        private void OnEnable()
        {
            if (attachedCamera == null) attachedCamera = GetComponent<Camera>();
            AuroraGameSettings.Changed += HandleSettingsChanged;
            if (AuroraGameSettings.HasInstance)
            {
                SyncFromSettings(AuroraGameSettings.Instance);
            }
            else
            {
                if (ambientOcclusion != null) ambientOcclusion.enabled = false;
                EnsureMaterial();
                PushMaterialProperties();
            }
        }

        private void OnDisable()
        {
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            if (ambientOcclusion != null) ambientOcclusion.enabled = false;
            ReleaseScaledRendering();
        }

        private void OnDestroy()
        {
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            ReleaseScaledRendering();
            if (material != null)
            {
                if (Application.isPlaying) Destroy(material);
                else DestroyImmediate(material);
                material = null;
            }
        }

        private void HandleSettingsChanged()
        {
            AuroraGlassBackdrop.MarkDirty();
            if (AuroraGameSettings.HasInstance)
            {
                SyncFromSettings(AuroraGameSettings.Instance);
            }
        }

        public void SyncFromSettings(AuroraGameSettings settings)
        {
            if (settings == null) return;
            if (attachedCamera == null) attachedCamera = GetComponent<Camera>();

            FxaaEnabled = AuroraGameSettings.UsesFxaa(settings.AntiAliasing);
            FxaaStrength = settings.AntiAliasing == AuroraGameSettings.AntiAliasingMode.Msaa4xFxaa ? 0.76f : 0.90f;
            Brightness = settings.Brightness;
            Contrast = settings.Contrast;
            Saturation = settings.Saturation;

            int q = settings.EffectiveQualityPreset;
            bool bloomOn = settings.BloomEnabled;
            BloomStrength = !bloomOn ? 0f : (q <= 0 ? 0.14f : q == 1 ? 0.20f : q == 2 ? 0.28f : 0.34f);
            SharpenStrength = Mathf.Clamp01(settings.SharpenStrength);
            // Keep ACES Filmic consistent across all presets (no harsh tone jump on Low)
            FilmicEnabled = true;

            renderScale = Mathf.Clamp(settings.RenderScale, 0.70f, 1.0f);
            if (renderScale >= 0.995f)
            {
                ReleaseScaledRendering();
            }

            windshieldRainEnabled = settings.WindshieldRain;

            if (attachedCamera != null)
            {
                attachedCamera.allowMSAA = AuroraGameSettings.GetMsaaSamples(settings.AntiAliasing) > 0;
                attachedCamera.allowHDR = q >= 1;
            }
            if (ambientOcclusion != null)
                ambientOcclusion.enabled = isActiveAndEnabled && settings.AmbientOcclusionQuality > 0
                    && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

            EnsureMaterial();
            PushMaterialProperties();
        }

        private void EnsureMaterial()
        {
            if (material != null) return;
            Shader shader = Resources.Load<Shader>("Shaders/AuroraScreenFX");
            if (shader == null) shader = Shader.Find("Aurora/ScreenFX");
            if (shader != null && shader.isSupported)
            {
                material = new Material(shader)
                {
                    name = "Aurora ScreenFX Runtime",
                    hideFlags = HideFlags.DontSave
                };
                material.SetFloat(BloomThresholdId, 0.96f);
                material.SetFloat(BlurSpreadId, 1.15f);
            }
        }

        private void PushMaterialProperties()
        {
            if (material == null) return;
            var fxaa = new Vector2(FxaaEnabled ? 1f : 0f, Mathf.Clamp01(FxaaStrength));
            var color = new Vector4(Mathf.Clamp(Brightness, 0.5f, 1.6f), Mathf.Clamp(Contrast, 0.7f, 1.4f),
                Mathf.Clamp(Saturation, 0.5f, 1.5f), Mathf.Clamp01(RainVignette));
            if (!materialPropertiesApplied || !appliedFxaa.Equals(fxaa))
            {
                material.SetFloat(FxaaEnabledId, fxaa.x);
                material.SetFloat(FxaaStrengthId, fxaa.y);
                appliedFxaa = fxaa;
            }
            var upgradeFx = new Vector3(
                Mathf.Clamp(BloomStrength, 0f, 1.5f),
                Mathf.Clamp01(SharpenStrength),
                FilmicEnabled ? 1f : 0f);
            if (!materialPropertiesApplied || !appliedColor.Equals(color))
            {
                material.SetFloat(BrightnessId, color.x);
                material.SetFloat(ContrastId, color.y);
                material.SetFloat(SaturationId, color.z);
                material.SetFloat(RainVignetteId, color.w);
                appliedColor = color;
            }
            if (!materialPropertiesApplied || !appliedUpgradeFx.Equals(upgradeFx))
            {
                material.SetFloat(BloomStrengthId, upgradeFx.x);
                material.SetFloat(SharpenStrengthId, upgradeFx.y);
                material.SetFloat(FilmicEnabledId, upgradeFx.z);
                appliedUpgradeFx = upgradeFx;
            }
            materialPropertiesApplied = true;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || renderScale >= 0.995f) return;
            // The photo preview uses the real screen viewport to match the exported crop.
            if (AuroraPhotoMode.IsAnyActive)
            {
                ReleaseScaledRendering();
                return;
            }
            if (attachedCamera == null) attachedCamera = GetComponent<Camera>();
            if (attachedCamera == null || !attachedCamera.isActiveAndEnabled || attachedCamera != Camera.main ||
                (attachedCamera.targetTexture != null && attachedCamera.targetTexture != scaledSceneRT))
            {
                ReleaseScaledRendering();
                return;
            }

            int targetW = Mathf.Max(1, Mathf.RoundToInt(Screen.width * renderScale));
            int targetH = Mathf.Max(1, Mathf.RoundToInt(Screen.height * renderScale));
            if (targetW == Screen.width && targetH == Screen.height)
            {
                ReleaseScaledRendering();
                return;
            }

            EnsureScaledTarget(targetW, targetH);
            if (scaledSceneRT != null && scaledSceneRT.IsCreated())
            {
                // Unity resolves the camera target before OnPreCull. Bind it before rendering begins.
                attachedCamera.targetTexture = scaledSceneRT;
                scaledPresenter.depth = attachedCamera.depth + 1f;
                scaledPresenter.targetDisplay = attachedCamera.targetDisplay;
            }
        }

        private void ConfigureScaledPresentation()
        {
            if (scaledPresenter == null)
            {
                var output = new GameObject("Aurora Scaled Scene Output") { hideFlags = HideFlags.HideAndDontSave };
                output.transform.SetParent(transform, false);
                scaledPresenter = output.AddComponent<Camera>();
                scaledPresenter.cullingMask = 0;
                scaledPresenter.clearFlags = CameraClearFlags.SolidColor;
                scaledPresenter.backgroundColor = Color.black;
                scaledPresenter.allowHDR = false;
                scaledPresenter.allowMSAA = false;
                scaledPresenter.useOcclusionCulling = false;
                scaledPresentation = new CommandBuffer { name = "Aurora Scaled Scene Presentation" };
                scaledPresenter.AddCommandBuffer(CameraEvent.AfterEverything, scaledPresentation);
            }
            scaledPresentation.Clear();
            scaledPresentation.Blit(scaledSceneRT, BuiltinRenderTextureType.CameraTarget);
            scaledPresenter.enabled = true;
        }

        private void EnsureScaledTarget(int width, int height)
        {
            int msaa = attachedCamera != null && attachedCamera.allowMSAA
                ? Mathf.Max(1, QualitySettings.antiAliasing)
                : 1;
            RenderTextureFormat fmt = (attachedCamera != null && attachedCamera.allowHDR &&
                SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
                ? RenderTextureFormat.ARGBHalf
                : RenderTextureFormat.ARGB32;

            var desc = new RenderTextureDescriptor(width, height, fmt, 24)
            {
                msaaSamples = msaa,
                useMipMap = false,
                autoGenerateMips = false,
                sRGB = fmt == RenderTextureFormat.ARGB32 && QualitySettings.activeColorSpace == ColorSpace.Linear
            };
            if (scaledSceneRT != null && scaledSceneRT.IsCreated() &&
                scaledSceneRT.width == width && scaledSceneRT.height == height &&
                scaledSceneRT.graphicsFormat == desc.graphicsFormat && scaledTargetRequestedMsaa == msaa)
            {
                return;
            }

            ReleaseScaledTarget();
            int supportedMsaa = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            desc.msaaSamples = supportedMsaa > 0 ? Mathf.Min(msaa, supportedMsaa) : 1;
            scaledTargetRequestedMsaa = msaa;

            scaledSceneRT = new RenderTexture(desc)
            {
                name = "Aurora Scaled Scene RT",
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            scaledSceneRT.Create();
            if (scaledSceneRT.IsCreated()) ConfigureScaledPresentation();
        }

        private void ReleaseScaledTarget()
        {
            if (scaledPresentation != null) scaledPresentation.Clear();
            if (scaledPresenter != null) scaledPresenter.enabled = false;
            if (scaledSceneRT == null) return;
            if (attachedCamera != null && attachedCamera.targetTexture == scaledSceneRT)
            {
                attachedCamera.targetTexture = null;
            }
            scaledSceneRT.Release();
            if (Application.isPlaying) Destroy(scaledSceneRT);
            else DestroyImmediate(scaledSceneRT);
            scaledSceneRT = null;
        }

        private void ReleaseScaledRendering()
        {
            ReleaseScaledTarget();
            if (scaledPresenter != null)
            {
                scaledPresenter.RemoveCommandBuffer(CameraEvent.AfterEverything, scaledPresentation);
                if (Application.isPlaying) Destroy(scaledPresenter.gameObject);
                else DestroyImmediate(scaledPresenter.gameObject);
                scaledPresenter = null;
            }
            scaledPresentation?.Release();
            scaledPresentation = null;
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            bool renderedToScaledTarget = scaledSceneRT != null && attachedCamera.targetTexture == scaledSceneRT;
            try { RenderImage(src, dst); }
            finally
            {
                if (renderedToScaledTarget) attachedCamera.targetTexture = null;
            }
        }

        private void RenderImage(RenderTexture src, RenderTexture dst)
        {
            if (!Application.isPlaying)
            {
                Graphics.Blit(src, dst);
                return;
            }

            if (attachedCamera == null) attachedCamera = GetComponent<Camera>();
            bool captureBackdrop = !SuppressBackdropCapture && gameObject.layer != AuroraGarageStage.PreviewLayer && attachedCamera == Camera.main;
            float blur = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                ? AuroraGameSettings.Instance.GlassBlur
                : 0.48f;

            EnsureMaterial();
            if (material == null)
            {
                Graphics.Blit(src, dst);
                if (captureBackdrop) AuroraGlassBackdrop.CaptureFromSource(src, blur);
                return;
            }

            float wetGlass = 0f;
            if (islandCamera != null)
            {
                AuroraEnvironmentController env = AuroraEnvironmentController.Current;
                float rain = env != null ? env.RainIntensity : 0f;
                float exposure = env != null ? env.RainExposure01 : 1f;
                RainVignette = rain * exposure * .42f;
                if (windshieldRainEnabled && islandCamera.IsCockpitView) wetGlass = rain * exposure;
            }
            if (!Mathf.Approximately(appliedWindshieldRain, wetGlass))
            {
                appliedWindshieldRain = wetGlass;
                material.SetFloat(WindshieldRainId, wetGlass);
            }
            float speedKmh = Mathf.Max(0f, VehicleSpeedKmh);
            if (Mathf.Abs(appliedVehicleSpeed - speedKmh) > 0.5f)
            {
                appliedVehicleSpeed = speedKmh;
                material.SetFloat(VehicleSpeedId, speedKmh);
            }
            PushMaterialProperties();

            bool neutralGrading = Mathf.Abs(Brightness - 1f) < 0.001f
                && Mathf.Abs(Contrast - 1f) < 0.001f
                && Mathf.Abs(Saturation - 1f) < 0.001f
                && RainVignette <= 0.001f && wetGlass <= .001f;
            bool hasBloom = BloomStrength > 0.005f;
            bool hasPostAA = FxaaEnabled || SharpenStrength > 0.005f || wetGlass > 0.001f;

            if (!hasPostAA && neutralGrading && !hasBloom && !FilmicEnabled)
            {
                Graphics.Blit(src, dst);
                if (captureBackdrop) AuroraGlassBackdrop.CaptureFromSource(src, blur);
                return;
            }

            RenderTexture bloomQtr = null;
            RenderTexture bloomEighth = null;
            RenderTexture ldrRT = null;
            try
            {
                // 1. Multi-pass 1/4 -> 1/8 -> 1/4 Kawase optical HDR soft bloom
                if (hasBloom)
                {
                    RenderTextureFormat bloomFmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                        ? RenderTextureFormat.ARGBHalf
                        : RenderTextureFormat.ARGB32;
                    int qW = Mathf.Max(64, src.width / 4);
                    int qH = Mathf.Max(36, src.height / 4);
                    int eW = Mathf.Max(32, qW / 2);
                    int eH = Mathf.Max(18, qH / 2);

                    bloomQtr = RenderTexture.GetTemporary(qW, qH, 0, bloomFmt);
                    bloomQtr.filterMode = FilterMode.Bilinear;
                    bloomEighth = RenderTexture.GetTemporary(eW, eH, 0, bloomFmt);
                    bloomEighth.filterMode = FilterMode.Bilinear;

                    Graphics.Blit(src, bloomQtr, material, PassBloomPrefilterDown);
                    material.SetFloat(BlurSpreadId, 1.0f);
                    Graphics.Blit(bloomQtr, bloomEighth, material, PassBloomKawaseDown);
                    material.SetFloat(BlurSpreadId, 1.35f);
                    Graphics.Blit(bloomEighth, bloomQtr, material, PassBloomKawaseUp);
                    material.SetTexture(BloomTexId, bloomQtr);
                }
                else
                {
                    material.SetTexture(BloomTexId, Texture2D.blackTexture);
                }

                // 2. Clean tonemap pass -> optional clean UI backdrop capture -> post-ACES FXAA + CAS + Rain
                if (hasPostAA)
                {
                    ldrRT = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                    ldrRT.filterMode = FilterMode.Bilinear;

                    Graphics.Blit(src, ldrRT, material, PassCompositeTonemap);
                    if (captureBackdrop)
                    {
                        // ldrRT is already ACES-tonemapped and free of windshield raindrops!
                        AuroraGlassBackdrop.CaptureFromSource(ldrRT, blur);
                    }
                    Graphics.Blit(ldrRT, dst, material, PassPostCasFxaaAndRain);
                }
                else
                {
                    if (captureBackdrop && dst == null)
                    {
                        AuroraGlassBackdrop.CaptureFromSource(src, blur, screenEffects: material, screenEffectsPass: PassBackdropTonemap);
                    }
                    Graphics.Blit(src, dst, material, PassCompositeTonemap);
                    if (captureBackdrop && dst != null)
                    {
                        AuroraGlassBackdrop.CaptureFromSource(dst, blur);
                    }
                }
            }
            finally
            {
                if (ldrRT != null) RenderTexture.ReleaseTemporary(ldrRT);
                if (bloomEighth != null) RenderTexture.ReleaseTemporary(bloomEighth);
                if (bloomQtr != null) RenderTexture.ReleaseTemporary(bloomQtr);
            }
        }
    }
}
