using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.UI
{
    /// <summary>Bounded, opaque-only contact shading. Transparent glass, rain and HUD render afterwards.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class AuroraAmbientOcclusion : MonoBehaviour
    {
        private static readonly int ProjectionId = Shader.PropertyToID("_ViewProjection");
        private static readonly int InverseProjectionId = Shader.PropertyToID("_InverseProjection");
        private static readonly int OcclusionId = Shader.PropertyToID("_OcclusionTex");
        private static readonly int BlurId = Shader.PropertyToID("_BlurDirection");
        private static readonly int QualityId = Shader.PropertyToID("_HighQuality");
        private static readonly int PixelSizeId = Shader.PropertyToID("_DepthPixelSize");
        private static readonly int AoSizeId = Shader.PropertyToID("_OcclusionPixelSize");
        private Camera view;
        private Material material;
        private bool ownsDepth;
        private int quality;

        internal int ActiveQuality => quality;

        private void OnEnable()
        {
            view = GetComponent<Camera>();
            AuroraGameSettings.Changed += SyncSettings;
            SyncSettings();
        }

        private void SyncSettings()
        {
            if (!isActiveAndEnabled) return;
            quality = AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance.AmbientOcclusionQuality : 0;
            // Only world cameras participate; showroom thumbnails do not need another depth pass.
            if (gameObject.layer == AuroraGarageStage.PreviewLayer || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                quality = 0;
            if (quality > 0 && view != null && (view.depthTextureMode & DepthTextureMode.Depth) == 0)
            {
                view.depthTextureMode |= DepthTextureMode.Depth;
                ownsDepth = true;
            }
            if (quality == 0) ReleaseDepth();
        }

        private void ReleaseDepth()
        {
            if (ownsDepth && view != null) view.depthTextureMode &= ~DepthTextureMode.Depth;
            ownsDepth = false;
        }

        private void OnDisable()
        {
            AuroraGameSettings.Changed -= SyncSettings;
            ReleaseDepth();
            quality = 0;
        }

        private void OnDestroy()
        {
            if (material == null) return;
            if (Application.isPlaying) Destroy(material);
            else DestroyImmediate(material);
        }

        [ImageEffectOpaque]
        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (quality == 0 || !Application.isPlaying || view.orthographic)
            {
                Graphics.Blit(source, destination);
                return;
            }
            if (material == null)
            {
                Shader shader = Resources.Load<Shader>("Shaders/AuroraAmbientOcclusion");
                if (shader == null || !shader.isSupported)
                {
                    Graphics.Blit(source, destination);
                    return;
                }
                material = new Material(shader) { name = "Aurora Contact Shading", hideFlags = HideFlags.HideAndDontSave };
            }
            material.SetMatrix(ProjectionId, view.projectionMatrix);
            material.SetMatrix(InverseProjectionId, view.projectionMatrix.inverse);
            material.SetFloat(QualityId, quality == 2 ? 1f : 0f);
            material.SetVector(PixelSizeId, new Vector4(1f / source.width, 1f / source.height, 0f, 0f));
            int width = Mathf.Max(1, source.width / 2), height = Mathf.Max(1, source.height / 2);
            material.SetVector(AoSizeId, new Vector4(1f / width, 1f / height, width, height));
            RenderTexture a = null, b = null;
            try
            {
                // Prefer full-precision RGFloat for linear eye depth to prevent FP16 depth banding on roads.
                RenderTextureFormat format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGFloat)
                    ? RenderTextureFormat.RGFloat
                    : (SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf)
                        ? RenderTextureFormat.RGHalf
                        : RenderTextureFormat.ARGBHalf);
                if (!SystemInfo.SupportsRenderTextureFormat(format))
                {
                    Graphics.Blit(source, destination);
                    return;
                }
                a = RenderTexture.GetTemporary(width, height, 0, format, RenderTextureReadWrite.Linear);
                b = RenderTexture.GetTemporary(width, height, 0, format, RenderTextureReadWrite.Linear);
                a.filterMode = b.filterMode = FilterMode.Bilinear;
                a.wrapMode = b.wrapMode = TextureWrapMode.Clamp;
                // Pass 0 reads _CameraDepthTexture directly; blitting a non-MSAA dummy keeps AO in canonical depth UV space.
                Graphics.Blit(Texture2D.blackTexture, a, material, 0);
                material.SetVector(BlurId, new Vector4(1f / width, 0f, 0f, 0f));
                Graphics.Blit(a, b, material, 1);
                material.SetVector(BlurId, new Vector4(0f, 1f / height, 0f, 0f));
                Graphics.Blit(b, a, material, 1);
                material.SetTexture(OcclusionId, a);
                Graphics.Blit(source, destination, material, 2);
            }
            finally
            {
                if (a != null) RenderTexture.ReleaseTemporary(a);
                if (b != null) RenderTexture.ReleaseTemporary(b);
                material.SetTexture(OcclusionId, null);
            }
        }
    }
}
