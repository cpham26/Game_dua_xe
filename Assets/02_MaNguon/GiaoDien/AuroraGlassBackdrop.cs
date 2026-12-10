using UnityEngine;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Captures and maintains live GPU-blurred scene backdrop RenderTextures
    /// sampled by AuroraLiquidGlassUI.shader for true frosted Liquid Glass transparency.
    /// Uses a 3-pass Dual Kawase pyramid (1/2 -> 1/4 -> 1/8 -> 1/4) and freezes
    /// recaptures while the paused Settings overlay is idle.
    /// </summary>
    public static class AuroraGlassBackdrop
    {
        private static readonly int BlurOffsetId = Shader.PropertyToID("_BlurOffset");
        private const float SettingsBlur = .62f;
        private const double BlurRefreshInterval = 1.0 / 30.0;

        private static RenderTexture cleanRT;
        private static RenderTexture blurRT_A;
        private static RenderTexture blurRT_B;
        private static Material blurMaterial;
        private static int lastCaptureFrame = -1;
        private static float lastBlurStrength = -1f;
        private static double nextBlurRefresh;
        private static bool capturedSettingsBackdrop;
        private static bool blurCleared;
        private static bool dirty;

        public static Texture CleanTexture => cleanRT;
        public static Texture BlurredTexture => blurCleared ? cleanRT : (blurRT_A != null ? (Texture)blurRT_A : cleanRT);
        public static bool HasValidBackdrop => cleanRT != null && cleanRT.IsCreated() && lastCaptureFrame >= 0;
        internal static Texture SettingsBackdrop =>
            capturedSettingsBackdrop && !blurCleared &&
            blurRT_A != null && blurRT_A.IsCreated() ? blurRT_A : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void OnSubsystemReset()
        {
            ReleaseResources();
        }

        public static void MarkDirty()
        {
            dirty = true;
        }

        public static void ReleaseResources()
        {
            lastCaptureFrame = -1;
            lastBlurStrength = -1f;
            nextBlurRefresh = 0d;
            capturedSettingsBackdrop = false;
            blurCleared = true;
            dirty = false;

            ReleaseRT(ref cleanRT);
            ReleaseRT(ref blurRT_A);
            ReleaseRT(ref blurRT_B);

            if (blurMaterial != null)
            {
                if (Application.isPlaying) Object.Destroy(blurMaterial);
                else Object.DestroyImmediate(blurMaterial);
                blurMaterial = null;
            }
        }

        public static void CaptureFromSource(Texture source, float blurStrength, bool force = false,
            Material screenEffects = null, int screenEffectsPass = 0)
        {
            if (source == null || !Application.isPlaying) return;

            bool settingsOpen = AuroraSettingsOverlay.IsOpen;
            float blur = settingsOpen ? SettingsBlur : Mathf.Clamp01(blurStrength);
            int frame = Time.frameCount;
            int srcW = Mathf.Max(64, source.width);
            int srcH = Mathf.Max(64, source.height);
            int halfW = Mathf.Clamp(srcW / 2, 160, 1280);
            int halfH = Mathf.Clamp(srcH / 2, 90, 720);
            int qtrW = Mathf.Clamp(halfW / 2, 96, 640);
            int qtrH = Mathf.Clamp(halfH / 2, 54, 360);
            int eighthW = Mathf.Clamp(qtrW / 2, 48, 320);
            int eighthH = Mathf.Clamp(qtrH / 2, 27, 180);

            bool resized = !HasValidBackdrop || cleanRT.width != halfW || cleanRT.height != halfH;
            bool blurChanged = settingsOpen != capturedSettingsBackdrop || !Mathf.Approximately(lastBlurStrength, blur);
            bool needRefresh = force || dirty || resized || blurChanged;
            if (!needRefresh && lastCaptureFrame == frame) return;

            // While the Settings modal pauses gameplay (timeScale == 0), freeze the backdrop
            // unless settings/resize/weather transition actively requires a fresh capture.
            if (settingsOpen && !needRefresh && Time.timeScale <= 0f && capturedSettingsBackdrop && !blurCleared &&
                blurRT_A != null && blurRT_A.IsCreated())
            {
                AuroraEnvironmentController env = AuroraEnvironmentController.Current;
                if (env == null || !env.IsAtmosphereChanging)
                {
                    lastCaptureFrame = frame;
                    return;
                }
            }

            EnsureRT(ref cleanRT, halfW, halfH, "Aurora Glass Clean Backdrop");

            double now = Time.realtimeSinceStartupAsDouble;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                if (screenEffects != null) Graphics.Blit(source, cleanRT, screenEffects, screenEffectsPass);
                else Graphics.Blit(source, cleanRT);

                if (blur <= 0.005f)
                {
                    blurCleared = true;
                }
                else if (needRefresh || now >= nextBlurRefresh || blurRT_A == null || !blurRT_A.IsCreated())
                {
                    EnsureBlurMaterial();
                    if (blurMaterial == null)
                    {
                        blurCleared = true;
                    }
                    else
                    {
                        EnsureRT(ref blurRT_A, qtrW, qtrH, "Aurora Glass Blur A");
                        EnsureRT(ref blurRT_B, eighthW, eighthH, "Aurora Glass Blur B");

                        // 3-pass Dual Kawase pyramid: 1/2 -> 1/4 (Down) -> 1/8 (Down) -> 1/4 (Up)
                        float spreadDown1 = Mathf.Lerp(0.65f, 1.85f, blur);
                        float spreadDown2 = Mathf.Lerp(0.85f, 2.35f, blur);
                        float spreadUp = Mathf.Lerp(0.80f, 2.25f, blur);

                        blurMaterial.SetVector(BlurOffsetId, new Vector4(0f, 0f, spreadDown1, 0f));
                        Graphics.Blit(cleanRT, blurRT_A, blurMaterial, 0);

                        blurMaterial.SetVector(BlurOffsetId, new Vector4(0f, 0f, spreadDown2, 0f));
                        Graphics.Blit(blurRT_A, blurRT_B, blurMaterial, 0);

                        blurMaterial.SetVector(BlurOffsetId, new Vector4(0f, 0f, spreadUp, 0f));
                        Graphics.Blit(blurRT_B, blurRT_A, blurMaterial, 1);

                        blurCleared = false;
                    }
                    nextBlurRefresh = now + BlurRefreshInterval;
                }

                lastCaptureFrame = frame;
                lastBlurStrength = blur;
                capturedSettingsBackdrop = settingsOpen;
                dirty = false;
            }
            finally
            {
                RenderTexture.active = prevActive;
            }
        }

        private static void EnsureBlurMaterial()
        {
            if (blurMaterial != null) return;
            Shader shader = Resources.Load<Shader>("Shaders/AuroraGlassBlur");
            if (shader == null) shader = Shader.Find("Aurora/GlassBlur");
            if (shader != null && shader.isSupported)
            {
                blurMaterial = new Material(shader)
                {
                    name = "Aurora Glass Blur Runtime",
                    hideFlags = HideFlags.DontSave
                };
            }
        }

        private static void EnsureRT(ref RenderTexture rt, int width, int height, string name)
        {
            if (rt != null && rt.IsCreated() && rt.width == width && rt.height == height) return;
            ReleaseRT(ref rt);
            rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
            {
                name = name,
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false
            };
            rt.Create();
        }

        private static void ReleaseRT(ref RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            if (Application.isPlaying) Object.Destroy(rt);
            else Object.DestroyImmediate(rt);
            rt = null;
        }
    }
}
