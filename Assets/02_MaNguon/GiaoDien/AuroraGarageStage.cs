using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// An isolated, render-to-texture vehicle preview. Only transforms, MeshFilters and
    /// MeshRenderers are copied from the live car; its materials/meshes remain shared.
    /// Draw PreviewTexture full screen behind the Launch Screen and Garage panels.
    /// Syncs MSAA and AuroraScreenFX (Brightness, Contrast, Saturation, FXAA) live
    /// from AuroraGameSettings without modifying MainScene's persistent root objects.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraGarageStage : MonoBehaviour
    {
        public const int PreviewLayer = 30;
        private const int PreviewMask = 1 << PreviewLayer;
        private static AuroraGarageStage instance;

        private sealed class VisualLink
        {
            public Transform source;
            public Transform target;
            public Transform parent;
            public int childCount;
            public MeshFilter sourceFilter;
            public MeshFilter targetFilter;
            public MeshRenderer sourceRenderer;
            public MeshRenderer targetRenderer;
            public readonly List<Material> materials = new List<Material>(4);
            public bool hadPropertyBlock;
        }

        private struct LightState
        {
            public Light light;
            public int mask;
        }

        private readonly List<VisualLink> links = new List<VisualLink>(384);
        private readonly List<Material> scratchMaterials = new List<Material>(8);
        private readonly List<Material> ownedMaterials = new List<Material>(16);
        private readonly List<Transform> sourceTransforms = new List<Transform>(384);
        private readonly List<LightState> externalLights = new List<LightState>(32);
        private MaterialPropertyBlock propertyBlock;
        private RoadsterColorCustomizer appearance;
        private Camera previewCamera;
        private RenderTexture previewTexture;
        private Transform workshop;
        private Transform carPivot;
        private Transform visualRoot;
        private Light underglow;
        private Light sourceUnderglow;
        private Cubemap reflectionTexture;
        private Material previewToneMap;
        private bool visible;
        private bool initialized;
        private bool rendering;
        private int renderedFrame = -1;
        private int modelIndex = -1;
        private int textureWidth = 1280;
        private int textureHeight = 720;
        private int targetMsaaSamples = 1;
        private int targetHdrMsaaSamples = 1;
        private float structureTimer;
        private float yaw = -34f;
        private float pitch = 16f;
        private float distance = 7.4f;
        private float framingOffset;
        private float targetFramingOffset;
        private Vector3 lookAt = new Vector3(0f, 0.8f, 0f);

        public Texture PreviewTexture => previewTexture;
        public bool IsVisible => visible;

        /// <summary>Returns the single workshop preview and binds it to the actual car.</summary>
        public static AuroraGarageStage Ensure(RoadsterColorCustomizer appearance)
        {
            if (instance == null)
            {
                var root = new GameObject("Aurora Garage Preview Stage");
                root.hideFlags = HideFlags.DontSave;
                root.layer = PreviewLayer;
                // Spatial isolation also protects against other cameras that render all layers.
                root.transform.position = new Vector3(0f, -4096f, 0f);
                instance = root.AddComponent<AuroraGarageStage>();
                instance.Initialize();
            }

            if (instance.appearance != appearance)
            {
                instance.appearance = appearance;
                instance.RebuildCar();
                instance.renderedFrame = -1;
            }
            return instance;
        }

        /// <summary>Hidden stages retain their texture but perform no updates or renders.</summary>
        public void SetVisible(bool value)
        {
            if (!initialized) Initialize();
            if (visible == value) return;
            visible = value;
            workshop.gameObject.SetActive(value);
            carPivot.gameObject.SetActive(value);
            renderedFrame = -1;
            if (value)
            {
                SyncGraphicsSettings();
                CacheExternalLights();
                structureTimer = 1f;
                TickPreview(0f);
            }
            else
            {
                externalLights.Clear();
            }
        }

        /// <summary>Absolute yaw/pitch in degrees and distance in world metres. No input is captured.</summary>
        public void SetOrbit(float yaw, float pitch, float distance)
        {
            if (float.IsNaN(yaw) || float.IsInfinity(yaw) ||
                float.IsNaN(pitch) || float.IsInfinity(pitch) ||
                float.IsNaN(distance) || float.IsInfinity(distance)) return;
            this.yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
            this.pitch = Mathf.Clamp(pitch, 6f, 55f);
            this.distance = Mathf.Clamp(distance, 4.2f, 11.5f);
            UpdateCamera();
        }

        /// <summary>
        /// Shifts the vehicle gently in screen-space horizontally (positive shifts vehicle
        /// toward the right half of the viewport to clear left-anchored Liquid Glass cards).
        /// </summary>
        public void SetFramingOffset(float metersRight, bool immediate = false)
        {
            if (float.IsNaN(metersRight) || float.IsInfinity(metersRight)) return;
            targetFramingOffset = Mathf.Clamp(metersRight, -2.0f, 2.0f);
            if (immediate)
            {
                framingOffset = targetFramingOffset;
                UpdateCamera();
            }
        }

        /// <summary>Optional display sizing; preserves aspect ratio while clamping to 2560 x 1440.</summary>
        public void SetResolution(int width, int height)
        {
            width = Mathf.Max(320, width);
            height = Mathf.Max(180, height);
            if (width > 2560 || height > 1440)
            {
                float scale = Mathf.Min(2560f / width, 1440f / height);
                width = Mathf.Clamp(Mathf.RoundToInt(width * scale), 320, 2560);
                height = Mathf.Clamp(Mathf.RoundToInt(height * scale), 180, 1440);
            }
            if (width == textureWidth && height == textureHeight && previewTexture != null) return;
            textureWidth = width;
            textureHeight = height;
            SyncGraphicsSettings(recreateTargetIfNeeded: false);
            CreateTarget();
            renderedFrame = -1;
        }

        /// <summary>
        /// Syncs live meshes, material references/property blocks and local active states,
        /// then explicitly renders once per frame, including while game time is paused.
        /// The source vehicle root may be inactive without hiding this presentation.
        /// </summary>
        public void TickPreview(float dt)
        {
            if (!visible || !initialized || rendering || renderedFrame == Time.frameCount) return;
            renderedFrame = Time.frameCount;
            if (previewTexture == null || !previewTexture.IsCreated()) CreateTarget();

            float clampedDt = Mathf.Clamp(dt, 0f, 1f);
            structureTimer += clampedDt;
            if (Mathf.Abs(framingOffset - targetFramingOffset) > 0.001f)
            {
                float blend = clampedDt > 0f ? (1f - Mathf.Exp(-8f * clampedDt)) : 1f;
                framingOffset = Mathf.Lerp(framingOffset, targetFramingOffset, blend);
            }

            bool rebuild = appearance != null && (appearance.CurrentCarModelIndex != modelIndex || links.Count == 0);
            for (int i = 0; !rebuild && i < links.Count; i++)
            {
                VisualLink link = links[i];
                rebuild = link.source == null || link.target == null ||
                    link.source.childCount != link.childCount || link.source.parent != link.parent;
            }
            if (!rebuild && appearance != null && structureTimer >= 0.5f)
            {
                structureTimer = 0f;
                sourceTransforms.Clear();
                appearance.GetComponentsInChildren(true, sourceTransforms);
                rebuild = sourceTransforms.Count != links.Count;
                for (int i = 0; !rebuild && i < sourceTransforms.Count; i++)
                    rebuild = sourceTransforms[i] != links[i].source;
            }
            if (rebuild) RebuildCar();
            if (appearance == null && visualRoot != null) ClearCar();
            SyncCar();
            UpdateCamera();
            RenderPreview();
        }

        private void LateUpdate()
        {
            if (visible) TickPreview(Time.unscaledDeltaTime);
        }

        private void Initialize()
        {
            if (initialized) return;
            initialized = true;
            propertyBlock = new MaterialPropertyBlock();
            workshop = Child("Studio lighting", transform);
            carPivot = Child("Car presentation", transform);
            BuildStudioLighting();

            Transform cameraRoot = Child("Preview Camera (no listener)", transform);
            previewCamera = cameraRoot.gameObject.AddComponent<Camera>();
            previewCamera.enabled = false;
            previewCamera.cullingMask = PreviewMask;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = new Color(0.075f, 0.085f, 0.105f, 1f);
            previewCamera.nearClipPlane = 0.12f;
            previewCamera.farClipPlane = 48f;
            previewCamera.fieldOfView = 42f;
            previewCamera.allowHDR = true;
            previewCamera.allowMSAA = false;
            previewCamera.useOcclusionCulling = false;
            previewCamera.renderingPath = RenderingPath.Forward;

            Shader toneShader = Resources.Load<Shader>("Shaders/MetropolisCrispSharpen");
            if (toneShader != null && toneShader.isSupported)
            {
                previewToneMap = new Material(toneShader) { hideFlags = HideFlags.DontSave, name = "Garage ACES Tonemap" };
                previewToneMap.SetFloat("_Sharpness", .10f);
                previewToneMap.SetFloat("_Clarity", .015f);
                previewToneMap.SetFloat("_BloomIntensity", 0f);
                previewToneMap.SetFloat("_VignetteStrength", .055f);
                previewToneMap.SetFloat("_AAStrength", 0f);
                previewToneMap.SetTexture("_BloomTex", Texture2D.blackTexture);
                ownedMaterials.Add(previewToneMap);
            }

            AuroraGameSettings.Changed += HandleSettingsChanged;
            SyncGraphicsSettings(recreateTargetIfNeeded: false);
            CreateTarget();
            UpdateCamera();
            workshop.gameObject.SetActive(false);
            carPivot.gameObject.SetActive(false);
        }

        private void HandleSettingsChanged()
        {
            if (!initialized) return;
            SyncGraphicsSettings(recreateTargetIfNeeded: true);
            renderedFrame = -1;
            if (visible && Application.isPlaying && previewTexture != null)
            {
                float blur = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                    ? AuroraGameSettings.Instance.GlassBlur
                    : 0.48f;
                AuroraGlassBackdrop.CaptureFromSource(previewTexture, blur, force: true);
            }
        }

        private void SyncGraphicsSettings(bool recreateTargetIfNeeded = true)
        {
            if (previewCamera == null || !Application.isPlaying) return;
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            if (settings == null) return;
            settings.AttachScreenFx(previewCamera);
            int nextMsaa = ResolveRtMsaaSamples(settings.AntiAliasing, RenderTextureFormat.ARGB32);
            targetHdrMsaaSamples = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                ? ResolveRtMsaaSamples(settings.AntiAliasing, RenderTextureFormat.ARGBHalf)
                : 1;
            if (nextMsaa != targetMsaaSamples)
            {
                targetMsaaSamples = nextMsaa;
                if (recreateTargetIfNeeded && previewTexture != null)
                {
                    CreateTarget();
                }
            }
        }

        private int ResolveRtMsaaSamples(AuroraGameSettings.AntiAliasingMode mode, RenderTextureFormat format)
        {
            int raw = AuroraGameSettings.GetMsaaSamples(mode);
            int clamped = raw >= 8 ? 8 : (raw >= 4 ? 4 : (raw >= 2 ? 2 : 1));
            var desc = new RenderTextureDescriptor(textureWidth, textureHeight, format, 24)
            {
                msaaSamples = clamped,
                useMipMap = false,
                autoGenerateMips = false
            };
            int supported = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            if (supported >= 8 && clamped >= 8) return 8;
            if (supported >= 4 && clamped >= 4) return 4;
            if (supported >= 2 && clamped >= 2) return 2;
            return 1;
        }

        private void CreateTarget()
        {
            if (previewCamera != null) previewCamera.targetTexture = null;
            if (previewTexture != null)
            {
                previewTexture.Release();
                Dispose(previewTexture);
            }
            int msaa = Mathf.Clamp(targetMsaaSamples, 1, 8);
            previewTexture = new RenderTexture(textureWidth, textureHeight, 24, RenderTextureFormat.ARGB32)
            {
                name = "Aurora Garage Backdrop",
                hideFlags = HideFlags.DontSave,
                antiAliasing = msaa,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false
            };
            previewTexture.Create();
            if (previewCamera != null)
            {
                previewCamera.targetTexture = previewTexture;
                previewCamera.aspect = (float)textureWidth / textureHeight;
            }
        }

        private void RebuildCar()
        {
            ClearCar();
            if (appearance == null || carPivot == null) return;
            modelIndex = appearance.CurrentCarModelIndex;
            CopyVisualTree(appearance.transform, carPivot, true);
            visualRoot = links.Count > 0 ? links[0].target : null;
            Transform glowRoot = appearance.transform.Find("Underglow_Lights_Root");
            sourceUnderglow = glowRoot != null ? glowRoot.GetComponentInChildren<Light>(true) : null;
            SyncCar();

            // Establish bounds in presentation space, independent of world position/vehicle rotation.
            bool hasBounds = false;
            Bounds bounds = new Bounds();
            for (int i = 0; i < links.Count; i++)
            {
                MeshRenderer renderer = links[i].targetRenderer;
                VisualLink link = links[i];
                if (renderer == null || !renderer.enabled || link.targetFilter.sharedMesh == null ||
                    !IsPartActive(link.source, appearance.transform)) continue;
                // Renderer.bounds is not initialized reliably for an inactive preview.
                // Transform mesh bounds directly so Ensure can frame a hidden stage.
                Bounds meshBounds = link.targetFilter.sharedMesh.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = meshBounds.center + Vector3.Scale(meshBounds.extents,
                        new Vector3((corner & 1) == 0 ? -1f : 1f,
                            (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f));
                    point = link.target.TransformPoint(point);
                    if (!hasBounds) { bounds = new Bounds(point, Vector3.zero); hasBounds = true; }
                    else bounds.Encapsulate(point);
                }
            }
            if (hasBounds)
            {
                Vector3 offset = bounds.center - transform.position;
                carPivot.localPosition = new Vector3(-offset.x, 0.025f - (bounds.min.y - transform.position.y), -offset.z);
                lookAt.y = Mathf.Clamp(bounds.size.y * 0.53f, 0.65f, 1.4f);
            }
            structureTimer = 0f;
        }

        private static bool IsPartActive(Transform part, Transform root)
        {
            while (part != null && part != root)
            {
                if (!part.gameObject.activeSelf) return false;
                part = part.parent;
            }
            return true;
        }

        private void CopyVisualTree(Transform source, Transform parent, bool root)
        {
            Transform target = Child(source.name, parent);
            if (!root)
            {
                target.localPosition = source.localPosition;
                target.localRotation = source.localRotation;
                target.localScale = source.localScale;
                target.gameObject.SetActive(source.gameObject.activeSelf);
            }
            else
            {
                target.localScale = source.lossyScale;
            }
            var link = new VisualLink
            {
                source = source,
                target = target,
                parent = source.parent,
                childCount = source.childCount
            };
            MeshFilter filter;
            MeshRenderer renderer;
            if (source.TryGetComponent(out filter) && source.TryGetComponent(out renderer))
            {
                link.sourceFilter = filter;
                link.sourceRenderer = renderer;
                link.targetFilter = target.gameObject.AddComponent<MeshFilter>();
                link.targetFilter.sharedMesh = filter.sharedMesh;
                link.targetRenderer = target.gameObject.AddComponent<MeshRenderer>();
                link.targetRenderer.shadowCastingMode = renderer.shadowCastingMode;
                link.targetRenderer.receiveShadows = true;
                link.targetRenderer.lightProbeUsage = LightProbeUsage.Off;
                link.targetRenderer.reflectionProbeUsage = ReflectionProbeUsage.Simple;
                link.targetRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            }
            links.Add(link);
            for (int i = 0; i < source.childCount; i++) CopyVisualTree(source.GetChild(i), target, false);
        }

        private void SyncCar()
        {
            for (int i = 0; i < links.Count; i++)
            {
                VisualLink link = links[i];
                if (link.source == null || link.target == null) continue;
                if (i != 0)
                {
                    link.target.localPosition = link.source.localPosition;
                    link.target.localRotation = link.source.localRotation;
                    link.target.localScale = link.source.localScale;
                    bool active = link.source.gameObject.activeSelf;
                    if (link.target.gameObject.activeSelf != active) link.target.gameObject.SetActive(active);
                }
                if (link.sourceRenderer == null || link.sourceFilter == null || link.targetRenderer == null) continue;
                Mesh mesh = link.sourceFilter.sharedMesh;
                if (link.targetFilter.sharedMesh != mesh) link.targetFilter.sharedMesh = mesh;
                link.targetRenderer.enabled = link.sourceRenderer.enabled;
                link.sourceRenderer.GetSharedMaterials(scratchMaterials);
                bool changed = scratchMaterials.Count != link.materials.Count;
                for (int j = 0; !changed && j < scratchMaterials.Count; j++)
                    changed = scratchMaterials[j] != link.materials[j];
                if (changed)
                {
                    link.materials.Clear();
                    link.materials.AddRange(scratchMaterials);
                    link.targetRenderer.SetSharedMaterials(link.materials);
                }
                bool hasPropertyBlock = link.sourceRenderer.HasPropertyBlock();
                if (hasPropertyBlock)
                {
                    link.sourceRenderer.GetPropertyBlock(propertyBlock);
                    link.targetRenderer.SetPropertyBlock(propertyBlock);
                }
                else if (link.hadPropertyBlock) link.targetRenderer.SetPropertyBlock(null);
                link.hadPropertyBlock = hasPropertyBlock;
            }
            if (underglow != null)
            {
                underglow.enabled = appearance != null && appearance.CurrentUnderglowIndex > 0;
                if (sourceUnderglow != null)
                {
                    underglow.color = sourceUnderglow.color;
                    underglow.intensity = Mathf.Clamp(sourceUnderglow.intensity, 0.5f, 2.5f);
                }
            }
        }

        private void ClearCar()
        {
            if (visualRoot != null)
            {
                visualRoot.gameObject.SetActive(false);
                Dispose(visualRoot.gameObject);
            }
            visualRoot = null;
            sourceUnderglow = null;
            links.Clear();
            sourceTransforms.Clear();
            modelIndex = -1;
            if (carPivot != null) carPivot.localPosition = Vector3.zero;
        }

        private void UpdateCamera()
        {
            if (previewCamera == null) return;
            Vector3 direction = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
            Quaternion rotation = Quaternion.LookRotation(-direction, Vector3.up);
            Vector3 camRight = rotation * Vector3.right;
            Vector3 target = transform.position + lookAt - camRight * framingOffset;
            previewCamera.transform.SetPositionAndRotation(target + direction * distance, rotation);
        }

        private void CacheExternalLights()
        {
            externalLights.Clear();
            Light[] lights = FindObjectsByType<Light>();
            for (int i = 0; i < lights.Length; i++)
                if (!lights[i].transform.IsChildOf(transform))
                    externalLights.Add(new LightState { light = lights[i] });
        }

        private void RenderPreview()
        {
            // Camera.Render is synchronous: restore global state and city-light masks
            // before any gameplay camera can render. No settings are left changed.
            bool fog = RenderSettings.fog;
            AmbientMode ambientMode = RenderSettings.ambientMode;
            Color ambient = RenderSettings.ambientLight;
            float ambientIntensity = RenderSettings.ambientIntensity;
            RenderTexture previousTarget = RenderTexture.active;
            RenderTexture hdr = null;
            int lightsFiltered = 0;
            rendering = true;
            try
            {
                for (int i = 0; i < externalLights.Count; i++)
                {
                    LightState state = externalLights[i];
                    if (state.light == null) continue;
                    state.mask = state.light.cullingMask;
                    externalLights[i] = state;
                    state.light.cullingMask = state.mask & ~PreviewMask;
                    lightsFiltered = i + 1;
                }
                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.30f, 0.35f, 0.43f);
                RenderSettings.ambientIntensity = 1f;
                if (previewToneMap != null && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
                {
                    var hdrDesc = new RenderTextureDescriptor(textureWidth, textureHeight, RenderTextureFormat.ARGBHalf, 24)
                    {
                        msaaSamples = Mathf.Clamp(targetHdrMsaaSamples, 1, 8),
                        useMipMap = false,
                        autoGenerateMips = false
                    };
                    hdr = RenderTexture.GetTemporary(hdrDesc);
                    previewCamera.targetTexture = hdr;
                    previewCamera.Render();
                    Graphics.Blit(hdr, previewTexture, previewToneMap, 0);
                }
                else
                {
                    previewCamera.targetTexture = previewTexture;
                    previewCamera.Render();
                }
            }
            finally
            {
                RenderSettings.fog = fog;
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientLight = ambient;
                RenderSettings.ambientIntensity = ambientIntensity;
                previewCamera.targetTexture = previewTexture;
                if (hdr != null) RenderTexture.ReleaseTemporary(hdr);
                for (int i = 0; i < lightsFiltered; i++)
                    if (externalLights[i].light != null)
                        externalLights[i].light.cullingMask = externalLights[i].mask;
                RenderTexture.active = previousTarget;
                rendering = false;
            }
            if (visible && Application.isPlaying && previewTexture != null)
            {
                float blur = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                    ? AuroraGameSettings.Instance.GlassBlur
                    : 0.48f;
                AuroraGlassBackdrop.CaptureFromSource(previewTexture, blur);
            }
        }

        private void BuildStudioLighting()
        {
            // Keep Studio lighting strictly Renderer-free (verified by RoadsterShowroomValidation).
            Light key = StageLight("Overhead inspection key", new Vector3(-2.8f, 5.4f, 2.3f), Color.white, 3.4f, LightType.Spot);
            key.transform.LookAt(transform.position + new Vector3(0f, 0.3f, 0f));
            key.spotAngle = 91f;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.75f;
            key.shadowBias = 0.025f;
            key.shadowNormalBias = 0.12f;
            key.shadowResolution = LightShadowResolution.High;
            Light fill = StageLight("Cool body fill", new Vector3(4f, 3.4f, 3f), new Color(0.72f, 0.85f, 1f), 2.6f, LightType.Spot);
            fill.transform.LookAt(transform.position + new Vector3(0f, 0.7f, 0f));
            fill.spotAngle = 100f;
            Light rim = StageLight("Warm workshop rim", new Vector3(0f, 4.5f, -4.5f), new Color(1f, 0.84f, 0.64f), 3f, LightType.Spot);
            rim.transform.LookAt(transform.position + new Vector3(0f, 0.65f, 0f));
            rim.spotAngle = 110f;
            underglow = StageLight("Live underbody glow", new Vector3(0f, 0.22f, 0f), Color.cyan, 1.2f, LightType.Point);
            underglow.range = 3.2f;
            BuildReflection();
        }

        private void BuildReflection()
        {
            // A private studio environment map keeps chrome/glass readable regardless
            // of the city's sky or night/day state. It is owned and released by this stage.
            reflectionTexture = CreateStudioReflection();
            ReflectionProbe probe = Child("Private studio reflection", workshop).gameObject.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Custom;
            probe.customBakedTexture = reflectionTexture;
            probe.size = new Vector3(22f, 12f, 24f);
            probe.center = new Vector3(0f, 2f, 0f);
            probe.boxProjection = true;
            probe.blendDistance = 0f;
            probe.importance = 1000;
            probe.intensity = 1f;
            probe.cullingMask = PreviewMask;
        }

        /// <summary>Builds a continuous softbox environment. The caller owns and releases the returned texture.</summary>
        public static Cubemap CreateStudioReflection()
        {
            const int size = 128;
            var texture = new Cubemap(size, TextureFormat.RGBAHalf, true)
            {
                name = "Aurora Garage Softbox Reflections",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            var pixels = new Color[size * size];
            for (int face = 0; face < 6; face++)
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float u = 2f * (x + .5f) / size - 1f;
                        float v = 2f * (y + .5f) / size - 1f;
                        Vector3 direction = face == 0 ? new Vector3(1f, -v, -u) :
                            face == 1 ? new Vector3(-1f, -v, u) :
                            face == 2 ? new Vector3(u, 1f, v) :
                            face == 3 ? new Vector3(u, -1f, -v) :
                            face == 4 ? new Vector3(u, -v, 1f) : new Vector3(-u, -v, -1f);
                        direction.Normalize();
                        Color baseColor = Color.Lerp(new Color(.018f, .021f, .027f),
                            new Color(.11f, .125f, .15f), Mathf.Clamp01(direction.y * .65f + .45f));
                        if (direction.y > .06f)
                        {
                            float px = direction.x / direction.y;
                            float pz = direction.z / direction.y;
                            float strip = SoftboxBand(px, -.78f, -.40f, .10f) * SoftboxBand(pz, -1.7f, 1.7f, .18f);
                            float fill = SoftboxBand(px, .48f, .76f, .10f) * SoftboxBand(pz, -1.3f, 1.4f, .18f);
                            baseColor += new Color(2.0f, 2.03f, 2.1f) * strip + new Color(.80f, .88f, 1f) * fill;
                        }
                        if (direction.x < -.06f)
                        {
                            float py = direction.y / -direction.x;
                            float pz = direction.z / -direction.x;
                            float panel = SoftboxBand(py, .08f, .90f, .15f) * SoftboxBand(pz, -.90f, .90f, .18f);
                            baseColor += new Color(.56f, .59f, .65f) * panel;
                        }
                        pixels[y * size + x] = baseColor;
                    }
                }
                texture.SetPixels(pixels, (CubemapFace)face);
            }
            texture.Apply(true, true);
            return texture;
        }

        private static float SoftboxBand(float value, float low, float high, float feather) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(low - feather, low + feather, value)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(high - feather, high + feather, value)));

        private Light StageLight(string label, Vector3 position, Color color, float intensity, LightType type)
        {
            Transform holder = Child(label, workshop);
            holder.localPosition = position;
            Light light = holder.gameObject.AddComponent<Light>();
            light.type = type;
            light.color = color;
            light.intensity = intensity;
            light.range = 19f;
            light.cullingMask = PreviewMask;
            light.renderMode = LightRenderMode.ForcePixel;
            light.shadows = LightShadows.None;
            return light;
        }

        private static Transform Child(string label, Transform parent)
        {
            var child = new GameObject(label) { layer = PreviewLayer, hideFlags = HideFlags.DontSave };
            child.transform.SetParent(parent, false);
            return child.transform;
        }

        private void OnApplicationQuit()
        {
            if (Application.isPlaying) Destroy(gameObject);
        }

        private void OnDisable()
        {
            if (visible) SetVisible(false);
        }

        private void OnDestroy()
        {
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            if (instance == this) instance = null;
            visible = false;
            if (workshop != null) workshop.gameObject.SetActive(false);
            if (carPivot != null) carPivot.gameObject.SetActive(false);
            if (previewCamera != null)
            {
                previewCamera.targetTexture = null;
                Dispose(previewCamera.gameObject);
            }
            if (previewTexture != null) { previewTexture.Release(); Dispose(previewTexture); }
            if (reflectionTexture != null) Dispose(reflectionTexture);
            for (int i = 0; i < ownedMaterials.Count; i++) Dispose(ownedMaterials[i]);
            ownedMaterials.Clear();
            if (workshop != null) Dispose(workshop.gameObject);
            if (carPivot != null) Dispose(carPivot.gameObject);
            // Shared car materials, meshes and the source hierarchy are never destroyed.
            links.Clear();
            externalLights.Clear();
        }

        private static void Dispose(Object item)
        {
            if (item == null) return;
            if (Application.isPlaying) Destroy(item);
            else DestroyImmediate(item);
        }
    }
}
