using UnityEngine;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Full-screen post-processing effect for Aurora Island and Garage cameras:
    /// real FXAA 3.11 edge smoothing, brightness/exposure, contrast, saturation,
    /// and subtle atmospheric wet/rain edge vignette.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class AuroraScreenFX : MonoBehaviour
    {
        private static readonly int FxaaEnabledId = Shader.PropertyToID("_FxaaEnabled");
        private static readonly int FxaaStrengthId = Shader.PropertyToID("_FxaaStrength");
        private static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
        private static readonly int ContrastId = Shader.PropertyToID("_Contrast");
        private static readonly int SaturationId = Shader.PropertyToID("_Saturation");
        private static readonly int RainVignetteId = Shader.PropertyToID("_RainVignette");

        private Material material;
        private Camera attachedCamera;

        public bool FxaaEnabled { get; set; }
        public float FxaaStrength { get; set; } = 0.88f;
        public float Brightness { get; set; } = 1.0f;
        public float Contrast { get; set; } = 1.0f;
        public float Saturation { get; set; } = 1.0f;
        public float RainVignette { get; set; }

        private void Awake()
        {
            attachedCamera = GetComponent<Camera>();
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
                EnsureMaterial();
                PushMaterialProperties();
            }
        }

        private void OnDisable()
        {
            AuroraGameSettings.Changed -= HandleSettingsChanged;
        }

        private void OnDestroy()
        {
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            if (material != null)
            {
                if (Application.isPlaying) Destroy(material);
                else DestroyImmediate(material);
                material = null;
            }
        }

        private void HandleSettingsChanged()
        {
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

            bool isIslandScene = gameObject.scene.name == "AuroraIsland";
            RainVignette = !isIslandScene ? 0f :
                settings.Weather == AuroraGameSettings.WeatherMode.Storm ? 0.72f :
                settings.Weather == AuroraGameSettings.WeatherMode.Rain ? 0.42f : 0f;

            if (attachedCamera != null)
            {
                attachedCamera.allowMSAA = AuroraGameSettings.GetMsaaSamples(settings.AntiAliasing) > 0;
            }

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
            }
        }

        private void PushMaterialProperties()
        {
            if (material == null) return;
            material.SetFloat(FxaaEnabledId, FxaaEnabled ? 1f : 0f);
            material.SetFloat(FxaaStrengthId, Mathf.Clamp01(FxaaStrength));
            material.SetFloat(BrightnessId, Mathf.Clamp(Brightness, 0.5f, 1.6f));
            material.SetFloat(ContrastId, Mathf.Clamp(Contrast, 0.7f, 1.4f));
            material.SetFloat(SaturationId, Mathf.Clamp(Saturation, 0.5f, 1.5f));
            material.SetFloat(RainVignetteId, Mathf.Clamp01(RainVignette));
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            if (!Application.isPlaying)
            {
                Graphics.Blit(src, dst);
                return;
            }

            if (attachedCamera == null) attachedCamera = GetComponent<Camera>();
            bool captureBackdrop = gameObject.layer != AuroraGarageStage.PreviewLayer && attachedCamera == Camera.main;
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

            PushMaterialProperties();

            bool neutral = !FxaaEnabled
                && Mathf.Abs(Brightness - 1f) < 0.001f
                && Mathf.Abs(Contrast - 1f) < 0.001f
                && Mathf.Abs(Saturation - 1f) < 0.001f
                && RainVignette <= 0.001f;

            if (neutral)
            {
                Graphics.Blit(src, dst);
                if (captureBackdrop) AuroraGlassBackdrop.CaptureFromSource(src, blur);
                return;
            }

            if (captureBackdrop && dst == null)
            {
                RenderTexture tmp = RenderTexture.GetTemporary(src.width, src.height, 0, src.format);
                Graphics.Blit(src, tmp, material, 0);
                AuroraGlassBackdrop.CaptureFromSource(tmp, blur);
                Graphics.Blit(tmp, dst);
                RenderTexture.ReleaseTemporary(tmp);
                return;
            }

            Graphics.Blit(src, dst, material, 0);
            if (captureBackdrop && dst != null)
            {
                AuroraGlassBackdrop.CaptureFromSource(dst, blur);
            }
        }
    }
}
