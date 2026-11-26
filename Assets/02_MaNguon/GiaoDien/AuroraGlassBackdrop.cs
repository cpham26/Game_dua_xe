using UnityEngine;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Captures and maintains live GPU-blurred scene backdrop RenderTextures
    /// sampled by AuroraLiquidGlassUI.shader for true frosted Liquid Glass transparency.
    /// Zero-leak lifecycle: all RTs/Materials use HideFlags.DontSave and are freed cleanly
    /// via ReleaseResources().
    /// </summary>
    public static class AuroraGlassBackdrop
    {
        private static readonly int BlurOffsetId = Shader.PropertyToID("_BlurOffset");
        private const float SettingsBlur = .62f;

        private static RenderTexture cleanRT;
        private static RenderTexture blurRT_A;
        private static RenderTexture blurRT_B;
        private static Material blurMaterial;
        private static int lastCaptureFrame = -1;
        private static float lastBlurStrength = -1f;
        private static bool blurCleared;

        public static Texture CleanTexture => cleanRT;
        public static Texture BlurredTexture => blurCleared ? cleanRT : (blurRT_A != null ? (Texture)blurRT_A : cleanRT);
        public static bool HasValidBackdrop => cleanRT != null && cleanRT.IsCreated() && lastCaptureFrame >= 0;
        internal static Texture SettingsBackdrop =>
            !blurCleared && Mathf.Approximately(lastBlurStrength, SettingsBlur) &&
            blurRT_A != null && blurRT_A.IsCreated() ? blurRT_A : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void OnSubsystemReset()
        {
            ReleaseResources();
        }

        public static void ReleaseResources()
        {
            lastCaptureFrame = -1;
            lastBlurStrength = -1f;
            blurCleared = true;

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

        public static void CaptureFromSource(Texture source, float blurStrength, bool force = false)
        {
            if (source == null || !Application.isPlaying) return;

            float blur = AuroraSettingsOverlay.IsOpen ? SettingsBlur : Mathf.Clamp01(blurStrength);
            int frame = Time.frameCount;
            if (!force && lastCaptureFrame == frame && Mathf.Abs(lastBlurStrength - blur) < 0.01f && HasValidBackdrop)
            {
                return;
            }

            int srcW = Mathf.Max(64, source.width);
            int srcH = Mathf.Max(64, source.height);
            int halfW = Mathf.Clamp(srcW / 2, 160, 1280);
            int halfH = Mathf.Clamp(srcH / 2, 90, 720);
            int qtrW = Mathf.Clamp(halfW / 2, 96, 640);
            int qtrH = Mathf.Clamp(halfH / 2, 54, 360);

            EnsureRT(ref cleanRT, halfW, halfH, "Aurora Glass Clean Backdrop");

            RenderTexture prevActive = RenderTexture.active;
            try
            {
                Graphics.Blit(source, cleanRT);

                if (blur <= 0.005f)
                {
                    blurCleared = true;
                }
                else
                {
                    EnsureBlurMaterial();
                    if (blurMaterial == null)
                    {
                        blurCleared = true;
                    }
                    else
                    {
                        EnsureRT(ref blurRT_A, qtrW, qtrH, "Aurora Glass Blur A");
                        EnsureRT(ref blurRT_B, qtrW, qtrH, "Aurora Glass Blur B");

                        Graphics.Blit(cleanRT, blurRT_A);

                        float invW = 1f / qtrW;
                        float invH = 1f / qtrH;
                        float baseRadius = Mathf.Lerp(0.85f, 5.8f, blur);
                        int passes = blur > 0.65f ? 4 : (blur > 0.30f ? 3 : 2);

                        for (int p = 0; p < passes; p++)
                        {
                            float mult = p == 0 ? 1.0f : (p == 1 ? 1.45f : (p == 2 ? 1.95f : 2.4f));
                            float radius = baseRadius * mult;

                            blurMaterial.SetVector(BlurOffsetId, new Vector4(radius * invW, 0f, 0f, 0f));
                            Graphics.Blit(blurRT_A, blurRT_B, blurMaterial, 0);

                            blurMaterial.SetVector(BlurOffsetId, new Vector4(0f, radius * invH, 0f, 0f));
                            Graphics.Blit(blurRT_B, blurRT_A, blurMaterial, 0);
                        }

                        blurCleared = false;
                    }
                }

                lastCaptureFrame = frame;
                lastBlurStrength = blur;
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
