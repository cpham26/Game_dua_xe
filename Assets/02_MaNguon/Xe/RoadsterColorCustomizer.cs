using System;
using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.Vehicle
{
    public struct ColorPreset
    {
        public string name;
        public Color color;

        public ColorPreset(string name, Color color)
        {
            this.name = name;
            this.color = color;
        }
    }

    /// <summary>
    /// Hệ Thống Sơn Màu & Tùy Biến Siêu Xe Tesla Roadster 2026 Chuẩn Thực Tế (Authentic Hypercar Showroom).
    /// - Sơn đổi màu thân xe THẬT: Chỉ đổi màu các mảng vỏ kim loại (Body Panels), giữ nguyên kính, đèn, carbon.
    /// - Không nhân đè lên texture đen cũ shaded_0.png làm xe bị ám đen hay dị dạng.
    /// - Quản lý 8 PBR materials chuyên dụng: Sơn Thân xe, Kính Obsidian, Sợi Carbon, Đèn Pha LED, Đèn Hậu OLED, Lốp Cao Su, Mâm Khí Động Học, Cùm Phanh Thể Thao.
    /// - Giữ nguyên vẹn 4 bánh xe thể thao và cho phép tùy biến màu mâm, màu phanh, độ tối kính, LED gầm.
    /// - Lưu trữ đầy đủ trạng thái người chơi vào PlayerPrefs.
    /// </summary>
    public class RoadsterColorCustomizer : MonoBehaviour
    {
        public static RoadsterColorCustomizer Instance { get; private set; }

        public static readonly ColorPreset[] ColorPresets = new ColorPreset[]
        {
            new ColorPreset("🍒 Đỏ Ultra Red", new Color(0.85f, 0.05f, 0.08f)),
            new ColorPreset("🌑 Đen Obsidian", new Color(0.07f, 0.07f, 0.08f)),
            new ColorPreset("⚪ Trắng Pearl White", new Color(0.96f, 0.97f, 0.98f)),
            new ColorPreset("🩶 Bạc Quicksilver", new Color(0.72f, 0.74f, 0.77f)),
            new ColorPreset("🔵 Xanh Deep Blue", new Color(0.05f, 0.22f, 0.58f)),
            new ColorPreset("🟡 Vàng Electric Gold", new Color(0.94f, 0.75f, 0.12f)),
            new ColorPreset("🟢 Xanh Cyber Lime", new Color(0.0f, 0.90f, 0.46f)),
            new ColorPreset("🟣 Tím Cosmic Nebula", new Color(0.48f, 0.08f, 0.85f)),
            new ColorPreset("🟠 Cam Sunset Flame", new Color(0.98f, 0.32f, 0.04f)),
            new ColorPreset("🪨 Xám Stealth Matte", new Color(0.24f, 0.25f, 0.27f))
        };

        public static readonly string[] CarModelNames = Array.ConvertAll(AuroraPlayerCars.All, car => car.Name);


        public static readonly string[] FinishNames = { "🌟 Bóng Kim Loại", "🌫️ Sơn Mờ Nhám", "🪞 Siêu Gương Chrome" };
        public static readonly string[] WheelColorNames = { "Đen Nhám", "Bạc Cyber", "Xám Titan", "Vàng Gold", "Màu Thân Xe" };
        public static readonly string[] CaliperNames = { "Đỏ Tesla", "Cam Neon", "Xanh Acid", "Vàng Gốm", "Đen Nhám" };
        public static readonly string[] WindowTintNames = { "Kính Khói Thể Thao", "Kính Đen Limo", "Kính Trong Xanh" };
        public static readonly string[] UnderglowNames = { "Tắt LED Gầm", "Xanh Băng Cyber", "Đỏ Rocket", "Vàng Kim", "Xanh Lime", "Tím UV" };

        private static readonly Color[] UnderglowColors = {
            Color.clear,
            new Color(0.0f, 0.90f, 1.0f),
            new Color(1.0f, 0.09f, 0.22f),
            new Color(1.0f, 0.84f, 0.0f),
            new Color(0.35f, 1.0f, 0.05f),
            new Color(0.85f, 0.05f, 1.0f)
        };

        [Header("Trạng Thái Tùy Biến Hiện Tại")]
        [SerializeField] private int currentCarModelIndex;
        [SerializeField] private int currentColorIndex = 0;
        [SerializeField] private int currentFinishIndex = 0; // 0 = Metallic, 1 = Matte, 2 = Chrome
        [SerializeField] private int currentWheelIndex = 1;   // 0 = Satin Black, 1 = Cyber Silver, 2 = Titan, 3 = Gold, 4 = Body Match
        [SerializeField] private int currentCaliperIndex = 0; // 0 = Tesla Red, 1 = Neon Orange, 2 = Acid Green, 3 = Ceramic Yellow, 4 = Stealth
        [SerializeField] private int currentTintIndex = 0;    // 0 = Sport Smoke, 1 = Limo Dark, 2 = Crystal Blue
        [SerializeField] private int currentUnderglowIndex = 1;

        [Header("Cache Lưới Xe Runtime (Tự động đồng bộ cho Build)")]
        [SerializeField] private Mesh[] cached2026Meshes = new Mesh[5];
        [SerializeField] private Mesh[] cachedClassicMeshes = new Mesh[5];
        private readonly Mesh[][] offRoadMeshes = new Mesh[AuroraPlayerCars.All.Length - 2][];

        // Vật liệu PBR cho hai mẫu Roadster
        private Material matBodyPaint;
        private Material matGlass;
        private Material matCarbon;
        private Material matHeadlight;
        private Material matTaillight;
        private Material matTire;
        private Material matRim;
        private Material matWheelBarrel;
        private Material matBrakeRotor;
        private Material matCaliper;
        private static class ShaderIds
        {
            public static readonly int ColorPropId = Shader.PropertyToID("_Color");
            public static readonly int MetallicPropId = Shader.PropertyToID("_Metallic");
            public static readonly int GlossinessPropId = Shader.PropertyToID("_Glossiness");
            public static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");
            public static readonly int GlossyReflectionsPropId = Shader.PropertyToID("_GlossyReflections");
            public static readonly int SpecularHighlightsPropId = Shader.PropertyToID("_SpecularHighlights");
            public static readonly int InteriorClarityPropId = Shader.PropertyToID("_InteriorClarity");
            public static readonly int ExteriorOpacityPropId = Shader.PropertyToID("_ExteriorOpacity");
            public static readonly int FresnelColorPropId = Shader.PropertyToID("_FresnelColor");
            public static readonly int RoadsterCockpitViewPropId = Shader.PropertyToID("_RoadsterCockpitView");
            public static readonly int ModePropId = Shader.PropertyToID("_Mode");
            public static readonly int SrcBlendPropId = Shader.PropertyToID("_SrcBlend");
            public static readonly int DstBlendPropId = Shader.PropertyToID("_DstBlend");
            public static readonly int ZWritePropId = Shader.PropertyToID("_ZWrite");
            public static readonly int CullPropId = Shader.PropertyToID("_Cull");
            public static readonly int BumpMapPropId = Shader.PropertyToID("_BumpMap");
            public static readonly int BumpScalePropId = Shader.PropertyToID("_BumpScale");
            public static readonly int CabinBoxCenterPropId = Shader.PropertyToID("_CabinBoxCenter");
            public static readonly int CabinBoxHalfPropId = Shader.PropertyToID("_CabinBoxHalf");
        }

        private const string LightingRigRootName = "Vehicle_Underbody_LightingRig";

        internal event Action BodyShellRestored;

        private float lastHeadlightEmission = -1f;
        private float lastTaillightEmission = -1f;
        private bool lastReversingState = false;
        private bool lastHeadlightsOn = false;
        private bool lastHighBeam = false;
        private bool lastBrakingState = false;
        private float lastBrakeIntensity = 1f;
        private bool dynamicLightStateInitialized = false;
        private bool suppressPreferenceSave = false;
        private float baseHeadlightPitch = 7.5f;
        private Vector3 baseHeadlightFlareScale = new Vector3(0.34f, 0.14f, 1f);
        private float nextProbeRenderTime;
        private int probeRenderId = -1;
        private Vector3 lastProbeRenderPosition;
        private float lastProbeTimeHours = -100f;
        private int lastProbeWeather = -1;
        private bool probeDirty = true;
        private Transform underglowRoot;
        private bool lastLeftSignalLit = false;
        private bool lastRightSignalLit = false;
        private bool hasTurnSignalState = false;
        private float lastTurnPointIntensity = -1f;
        private bool cockpitInteriorView = false;

        // Runtime vehicle lighting rig (HideFlags.DontSave, cleaned up in OnDestroy)
        private GameObject vehicleLightingRig;
        private ReflectionProbe vehicleReflectionProbe;
        private Light headlightSpotLeft;
        private Light headlightSpotRight;
        private Light headlightLowBeamFill;
        private Light rearBrakePointLight;
        private Light reverseSpotLight;
        private Light turnLightFL;
        private Light turnLightFR;
        private Light turnLightRL;
        private Light turnLightRR;
        private Transform headlightFlareLeft;
        private Transform headlightFlareRight;
        private Transform reverseLensLeft;
        private Transform reverseLensRight;
        private Transform turnLensFL;
        private Transform turnLensFR;
        private Transform turnLensRL;
        private Transform turnLensRR;
        private Transform turnFlareFL;
        private Transform turnFlareFR;
        private Transform turnFlareRL;
        private Transform turnFlareRR;
        private Material matHeadlightFlare;
        private Material matReverseLens;
        private Material matTurnLeft;
        private Material matTurnRight;
        private Material matTurnFlare;
        private Mesh runtimeLensBarMesh;
        private Mesh runtimeFlareQuadMesh;
        private Texture2D runtimeGlowTexture;

        private readonly List<Renderer> bodyRenderers = new List<Renderer>();
        private readonly List<Renderer> multiSubmeshBodyRenderers = new List<Renderer>();
        private readonly List<Renderer> wheelRenderers = new List<Renderer>();
        private readonly List<Light> underglowLights = new List<Light>();
        private readonly List<Renderer> tempRendererList = new List<Renderer>(32);

        private RoadsterCabinDetail cabinDetail;
        private bool skipNextOnEnable;

        private static Shader cachedStandardShader;
        private static Shader cachedCarBodyShader;
        private static Shader cachedCoachworkShader;
        private static Shader cachedWheelShader;
        private static Shader cachedGlassShader;

        private static readonly float[] TireGrooveChannels = { 0.22f, 0.40f, 0.60f, 0.78f };
        private static readonly Vector3[] UnderglowLightPositions =
        {
            new Vector3(-0.52f, 0.08f,  0.42f),
            new Vector3( 0.52f, 0.08f,  0.42f),
            new Vector3(-0.52f, 0.08f, -0.42f),
            new Vector3( 0.52f, 0.08f, -0.42f)
        };
        private static readonly Color TireBaseColor = new Color(0.10f, 0.10f, 0.11f);

        private static bool ContainsIgnoreCase(string source, string value)
        {
            return !string.IsNullOrEmpty(source) && source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void EnsureCachedShaders()
        {
            if (cachedStandardShader == null)
                cachedStandardShader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (cachedCarBodyShader == null)
            {
                var s = Resources.Load<Shader>("Shaders/MetropolisCarBodyPBR") ?? Shader.Find("Metropolis/CarBodyPBR");
                cachedCarBodyShader = (s != null && s.isSupported) ? s : cachedStandardShader;
            }
            if (cachedCoachworkShader == null)
            {
                var s = Resources.Load<Shader>("Shaders/MetropolisRoadsterCoachwork") ?? Shader.Find("Metropolis/RoadsterCoachwork");
                cachedCoachworkShader = s != null && s.isSupported ? s : cachedCarBodyShader;
            }
            if (cachedWheelShader == null)
            {
                var s = Resources.Load<Shader>("Shaders/MetropolisWheelPBR") ?? Shader.Find("Metropolis/WheelPBR");
                cachedWheelShader = (s != null && s.isSupported) ? s : cachedCarBodyShader;
            }
            if (cachedGlassShader == null)
            {
                var s = Resources.Load<Shader>("Shaders/MetropolisAutomotiveGlass") ?? Shader.Find("Metropolis/AutomotiveGlass");
                cachedGlassShader = (s != null && s.isSupported) ? s : cachedStandardShader;
            }
        }

        public int CurrentCarModelIndex => currentCarModelIndex;
        public int CurrentColorIndex => currentColorIndex;
        public int CurrentFinishIndex => currentFinishIndex;
        public int CurrentWheelIndex => currentWheelIndex;
        public int CurrentCaliperIndex => currentCaliperIndex;
        public int CurrentTintIndex => currentTintIndex;
        public int CurrentUnderglowIndex => currentUnderglowIndex;
        public Color CurrentBodyColor => (currentColorIndex >= 0 && currentColorIndex < ColorPresets.Length)
            ? ColorPresets[currentColorIndex].color
            : new Color(0.85f, 0.05f, 0.08f);

        public void ApplyCarModel(int modelIndex)
        {
            modelIndex = Mathf.Clamp(modelIndex, 0, CarModelNames.Length - 1);
            if (modelIndex != currentCarModelIndex)
            {
                SaveCustomizationPreferences();
                currentCarModelIndex = modelIndex;
                LoadModelCustomization(modelIndex);
            }
            RestoreBodyShell();
        }

        internal Mesh[] ModelParts(int modelIndex)
        {
            if (modelIndex == 0) return cached2026Meshes;
            if (modelIndex == 1) return cachedClassicMeshes;
            int slot = modelIndex - 2;
            if (offRoadMeshes[slot] == null)
            {
                string name = AuroraPlayerCars.Get(modelIndex).Asset;
                offRoadMeshes[slot] = Array.ConvertAll(AuroraPlayerCars.PartNames,
                    part => AuroraPlayerCars.LoadPart(name + "_" + part));
            }
            return offRoadMeshes[slot];
        }

        internal Color ModelPreviewPaint(int modelIndex) =>
            ColorPresets[ReadCustomization(modelIndex, "Color", AuroraPlayerCars.Get(modelIndex).DefaultColor, ColorPresets.Length)].color;

        internal int ModelPreviewFinish(int modelIndex) =>
            ReadCustomization(modelIndex, "Finish", 0, FinishNames.Length);

        internal Color ModelPreviewWheelColor(int modelIndex)
        {
            switch (ReadCustomization(modelIndex, "Wheel", modelIndex < 2 ? 0 : 1, WheelColorNames.Length))
            {
                case 0: return new Color(.19f, .215f, .25f);
                case 1: return new Color(.80f, .84f, .89f);
                case 2: return new Color(.45f, .48f, .52f);
                case 3: return new Color(.92f, .75f, .22f);
                default: return ModelPreviewPaint(modelIndex);
            }
        }

        private void Awake()
        {
            Instance = this;
            skipNextOnEnable = true;
            LoadCustomizationPreferences();
            EnsureUpgradedCockpit();
            SetupUnderglowLights();
            SetupVehicleLightingRig();
            suppressPreferenceSave = true;
            try
            {
                RestoreBodyShell();
            }
            finally
            {
                suppressPreferenceSave = false;
            }
            TeslaRoadster.UI.AuroraGameSettings.Changed += HandleSettingsChanged;
            dynamicLightStateInitialized = false;
            UpdateDynamicLightStates(lastHeadlightsOn, lastBrakingState, lastReversingState, lastBrakeIntensity, lastHighBeam);
            UpdateTurnSignals(false, false);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            EnsureSerializedMeshCache();
        }

        public void EnsureSerializedMeshCache()
        {
            cached2026Meshes = LoadModelMeshSet(0, cached2026Meshes);
            cachedClassicMeshes = LoadModelMeshSet(1, cachedClassicMeshes);
        }

        private static Mesh[] LoadModelMeshSet(int modelIdx, Mesh[] existing)
        {
            Mesh[] result = (existing != null && existing.Length == 5) ? existing : new Mesh[5];
            string prefix = (modelIdx == 1) ? "TeslaRoadsterClassic" : "TeslaRoadster";
            string folder = (modelIdx == 1) ? "Assets/03_Xe/TeslaRoadsterClassic" : "Assets/03_Xe/TeslaRoadster2026";
            string[] fileNames =
            {
                $"{prefix}_Body.obj",
                $"{prefix}_Glass.obj",
                $"{prefix}_Carbon.obj",
                $"{prefix}_Headlight.obj",
                $"{prefix}_Taillight.obj"
            };
            for (int i = 0; i < 5; i++)
            {
                Mesh loaded = LoadMeshFromModel($"{folder}/{fileNames[i]}");
                if (loaded != null) result[i] = loaded;
            }
            return result;
        }
#endif

        private void OnEnable()
        {
            if (skipNextOnEnable)
            {
                skipNextOnEnable = false;
                return;
            }
            RestoreBodyShell();
        }

        private void OnDestroy()
        {
            TeslaRoadster.UI.AuroraGameSettings.Changed -= HandleSettingsChanged;
            bool wasInstance = (Instance == this);
            if (wasInstance) Instance = null;

            DestroyRuntimeMaterial(ref matBodyPaint);
            DestroyRuntimeMaterial(ref matGlass);
            DestroyRuntimeMaterial(ref matCarbon);
            DestroyRuntimeMaterial(ref matHeadlight);
            DestroyRuntimeMaterial(ref matTaillight);
            DestroyRuntimeMaterial(ref matTire);
            DestroyRuntimeMaterial(ref matRim);
            DestroyRuntimeMaterial(ref matWheelBarrel);
            DestroyRuntimeMaterial(ref matBrakeRotor);
            DestroyRuntimeMaterial(ref matCaliper);
            CleanupVehicleLightingRig();
            Shader.SetGlobalFloat(ShaderIds.RoadsterCockpitViewPropId, 0f);

            if (wasInstance && tireNormalMapCache != null)
            {
                SafeDestroy(tireNormalMapCache);
                tireNormalMapCache = null;
            }
        }

        private static void DestroyRuntimeMaterial(ref Material mat)
        {
            if (mat == null) return;
            SafeDestroy(mat);
            mat = null;
        }

        /// <summary>
        /// Khởi tạo 8 Materials PBR tiêu chuẩn xe hơi thực tế:
        /// - matBodyPaint: Sơn ngoại thất đa lớp phủ bóng
        /// - matGlass: Kính siêu bóng phản chiếu với độ trong suốt và chống chói UV
        /// - matCarbon: Sợi carbon siêu nhẹ mờ nhám trên cản trước cản sau
        /// - matHeadlight: Đèn pha pha lê Matrix LED siêu sáng
        /// - matTaillight: Dải LED hậu OLED đỏ nguyên khối phát sáng
        /// - matTire: Lốp cao su thể thao bám đường Michelin Pilot Sport Cup 2
        /// - matRim: Mâm hợp kim Turbine Aero 20-inch
        /// - matCaliper: Cùm phanh thể thao Brembo Carbon-Ceramic
        /// </summary>
        public static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }

        private static void SetupGlassBlendMode(Material mat)
        {
            if (mat == null) return;
            if (mat.shader != null && mat.shader.name == "Metropolis/AutomotiveGlass")
            {
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.DisableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                if (mat.HasProperty(ShaderIds.InteriorClarityPropId) && mat.GetFloat(ShaderIds.InteriorClarityPropId) < 0.5f)
                {
                    mat.SetFloat(ShaderIds.InteriorClarityPropId, 0.93f);
                }
                mat.renderQueue = -1;
                return;
            }
            mat.SetFloat(ShaderIds.ModePropId, 3f); // Transparent fallback for Standard shader
            mat.SetInt(ShaderIds.SrcBlendPropId, (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt(ShaderIds.DstBlendPropId, (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt(ShaderIds.ZWritePropId, 0);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3010;
            mat.SetInt(ShaderIds.CullPropId, (int)UnityEngine.Rendering.CullMode.Off);
        }

        public static Mesh LoadMeshFromModel(string path)
        {
#if UNITY_EDITOR
            var assets = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path);
            if (assets != null)
            {
                foreach (var a in assets)
                {
                    if (a is Mesh m && !string.IsNullOrEmpty(m.name)) return m;
                }
            }
            var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null)
            {
                var mf = go.GetComponentInChildren<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) return mf.sharedMesh;
            }
#endif
            return null;
        }

        private void InitializeMaterials()
        {
            EnsureCachedShaders();
            Shader standardShader = cachedStandardShader;
            Shader carBodyShader = currentCarModelIndex == 1 ? cachedCoachworkShader : cachedCarBodyShader;
            Shader wheelShader = cachedWheelShader;
            Shader glassShader = cachedGlassShader;

            if (matBodyPaint == null)
            {
                matBodyPaint = new Material(carBodyShader) { name = "Mat_Roadster_BodyPaint", hideFlags = HideFlags.DontSave };
                matBodyPaint.SetFloat(ShaderIds.GlossyReflectionsPropId, 1.0f);
                matBodyPaint.SetFloat(ShaderIds.SpecularHighlightsPropId, 1.0f);
            }
            if (matBodyPaint.shader != carBodyShader)
            {
                matBodyPaint.shader = carBodyShader;
                matBodyPaint.SetFloat(ShaderIds.GlossyReflectionsPropId, 1f);
                matBodyPaint.SetFloat(ShaderIds.SpecularHighlightsPropId, 1f);
            }
            if (matGlass == null)
            {
                matGlass = new Material(glassShader) { name = "Mat_Roadster_Glass", hideFlags = HideFlags.DontSave };
                matGlass.color = new Color(0.04f, 0.05f, 0.07f, 0.55f);
                matGlass.SetFloat(ShaderIds.GlossinessPropId, 0.98f);
                matGlass.SetFloat(ShaderIds.MetallicPropId, 0.25f);
                SetupGlassBlendMode(matGlass);
            }
            if (matCarbon == null)
            {
                matCarbon = new Material(wheelShader) { name = "Mat_Roadster_Carbon", hideFlags = HideFlags.DontSave };
                matCarbon.color = new Color(0.11f, 0.11f, 0.12f);
                matCarbon.SetFloat(ShaderIds.MetallicPropId, 0.20f);
                matCarbon.SetFloat(ShaderIds.GlossinessPropId, 0.65f);
            }
            if (matHeadlight == null)
            {
                matHeadlight = new Material(standardShader) { name = "Mat_Roadster_Headlight", hideFlags = HideFlags.DontSave };
            }
            matHeadlight.color = new Color(0.26f, 0.30f, 0.36f);
            matHeadlight.SetFloat(ShaderIds.MetallicPropId, 0.25f);
            matHeadlight.SetFloat(ShaderIds.GlossinessPropId, 0.96f);
            matHeadlight.EnableKeyword("_EMISSION");
            matHeadlight.SetColor(ShaderIds.EmissionColorPropId, new Color(0.84f, 0.92f, 1.0f) * 0.85f);

            if (matTaillight == null)
            {
                matTaillight = new Material(standardShader) { name = "Mat_Roadster_Taillight", hideFlags = HideFlags.DontSave };
            }
            matTaillight.color = new Color(0.35f, 0.015f, 0.025f);
            matTaillight.SetFloat(ShaderIds.MetallicPropId, 0.15f);
            matTaillight.SetFloat(ShaderIds.GlossinessPropId, 0.94f);
            matTaillight.EnableKeyword("_EMISSION");
            matTaillight.SetColor(ShaderIds.EmissionColorPropId, new Color(0.95f, 0.03f, 0.045f) * 0.95f);
            if (matTire == null)
            {
                matTire = new Material(wheelShader) { name = "Mat_Roadster_Tire", hideFlags = HideFlags.DontSave };
                matTire.color = new Color(0.10f, 0.10f, 0.11f);
                matTire.SetFloat(ShaderIds.MetallicPropId, 0.02f);
                matTire.SetFloat(ShaderIds.GlossinessPropId, 0.25f);
                matTire.SetTexture(ShaderIds.BumpMapPropId, CreateTireNormalMap());
                matTire.SetFloat(ShaderIds.BumpScalePropId, 0.6f);
            }
            if (matRim == null) matRim = new Material(wheelShader) { name = "Mat_Roadster_Rim", hideFlags = HideFlags.DontSave };
            if (matWheelBarrel == null)
            {
                matWheelBarrel = new Material(wheelShader) { name = "Mat_Roadster_WheelBarrel", hideFlags = HideFlags.DontSave };
                matWheelBarrel.color = new Color(0.05f, 0.05f, 0.06f);
                matWheelBarrel.SetFloat(ShaderIds.MetallicPropId, 0.55f);
                matWheelBarrel.SetFloat(ShaderIds.GlossinessPropId, 0.45f);
            }
            if (matBrakeRotor == null)
            {
                matBrakeRotor = new Material(wheelShader) { name = "Mat_Roadster_BrakeRotor", hideFlags = HideFlags.DontSave };
                matBrakeRotor.color = new Color(0.45f, 0.47f, 0.50f);
                matBrakeRotor.SetFloat(ShaderIds.MetallicPropId, 0.85f);
                matBrakeRotor.SetFloat(ShaderIds.GlossinessPropId, 0.72f);
            }
            if (matCaliper == null)
            {
                matCaliper = new Material(wheelShader) { name = "Mat_Roadster_Caliper", hideFlags = HideFlags.DontSave };
                matCaliper.color = new Color(0.88f, 0.05f, 0.08f);
                matCaliper.SetFloat(ShaderIds.MetallicPropId, 0.70f);
                matCaliper.SetFloat(ShaderIds.GlossinessPropId, 0.85f);
            }
            // Detail normals stay microscopic; body paint retains the imported
            // geometry and its existing dual-stage clearcoat shader.
            RoadsterCabinDetail.ConfigureCarbonMaterial(matCarbon);
            bool thrust = currentCarModelIndex == 1;
            matCarbon.color = thrust ? new Color(.039f, .043f, .049f) : new Color(.11f, .11f, .12f);
            matCarbon.SetFloat(ShaderIds.MetallicPropId, thrust ? .10f : .20f);
            matCarbon.SetFloat(ShaderIds.GlossinessPropId, thrust ? .35f : .65f);
            if (thrust) matCarbon.SetFloat(ShaderIds.BumpScalePropId, .13f);
            RoadsterCabinDetail.ConfigureBrushedMaterial(matRim, .12f);
            RoadsterCabinDetail.ConfigureBrushedMaterial(matBrakeRotor, .24f);
            RoadsterCabinDetail.ConfigureLampMaterial(matHeadlight, false);
            RoadsterCabinDetail.ConfigureLampMaterial(matTaillight, true);
            if (currentCarModelIndex == 1)
            {
                // These emitters already have individual modeled optical cells.
                // A second repeating mask would break the narrow continuous bars.
                foreach (Material lamp in new[] { matHeadlight, matTaillight })
                {
                    if (lamp == null) continue;
                    lamp.mainTexture = Texture2D.whiteTexture;
                    lamp.SetTexture("_EmissionMap", Texture2D.whiteTexture);
                    lamp.SetFloat(ShaderIds.BumpScalePropId, .04f);
                }
            }
            if (matWheelBarrel != null)
            {
                matWheelBarrel.color = new Color(.058f, .066f, .077f);
                matWheelBarrel.SetFloat(ShaderIds.MetallicPropId, .73f);
                matWheelBarrel.SetFloat(ShaderIds.GlossinessPropId, .48f);
            }
            if (matBrakeRotor != null)
            {
                matBrakeRotor.color = new Color(.39f, .42f, .46f);
                matBrakeRotor.SetFloat(ShaderIds.MetallicPropId, .86f);
                matBrakeRotor.SetFloat(ShaderIds.GlossinessPropId, .62f);
            }
            if (matTire != null)
            {
                matTire.color = currentCarModelIndex == 1 ? new Color(.019f, .022f, .027f) : TireBaseColor;
                matTire.SetFloat(ShaderIds.MetallicPropId, .015f);
                matTire.SetFloat(ShaderIds.GlossinessPropId, .24f);
                matTire.SetTexture(ShaderIds.BumpMapPropId, CreateTireNormalMap());
                matTire.SetFloat(ShaderIds.BumpScalePropId, currentCarModelIndex == 1 ? .20f : .60f);
                matTire.EnableKeyword("_NORMALMAP");
            }
            foreach (Material material in new[] { matBodyPaint, matGlass, matCarbon, matRim, matWheelBarrel, matBrakeRotor, matCaliper })
                if (material != null) material.enableInstancing = true;

        }

        /// <summary>
        /// Thu thập và gán chính xác vật liệu PBR cho toàn bộ vỏ xe và 4 bánh xe:
        /// - Thân xe (5 submeshes): [BodyPaint, Glass, Carbon, Headlight, Taillight]
        /// - Bánh xe (3 submeshes): [Tire, Rim, Caliper]
        /// - TUYỆT ĐỐI KHÔNG xóa bỏ hay phá hủy các bánh xe Wheel_FL, Wheel_FR, Wheel_RL, Wheel_RR.
        /// - Giữ vật liệu riêng của nội thất buồng lái và khung gầm.
        /// </summary>
        public void CollectRenderers()
        {
            EnsureCachedShaders();
            Shader expectedBodyShader = currentCarModelIndex == 1 ? cachedCoachworkShader : cachedCarBodyShader;
            bool bodyShaderMismatch = expectedBodyShader != null &&
                                      (matBodyPaint == null || matBodyPaint.shader != expectedBodyShader);
            bool glassShaderMismatch = cachedGlassShader != null &&
                                       (matGlass == null || matGlass.shader != cachedGlassShader);
            bool wheelShaderMismatch = cachedWheelShader != null &&
                                       (matCarbon == null || matCarbon.shader != cachedWheelShader);

            if (matBodyPaint == null || bodyShaderMismatch || matGlass == null || glassShaderMismatch ||
                matCarbon == null || wheelShaderMismatch)
            {
                InitializeMaterials();
            }

            EnsureUpgradedCockpit();

            bodyRenderers.Clear();
            multiSubmeshBodyRenderers.Clear();
            wheelRenderers.Clear();

            Transform cockpitRoot = transform.Find("Tesla_Cockpit_Interior");
            tempRendererList.Clear();
            GetComponentsInChildren(true, tempRendererList);
            for (int i = 0; i < tempRendererList.Count; i++)
            {
                var r = tempRendererList[i];
                if (r == null || !(r is MeshRenderer)) continue;
                if (IsActiveAeroRenderer(r.transform)) continue;

                string objName = r.gameObject.name;
                if (ContainsIgnoreCase(objName, "titanium") ||
                    ContainsIgnoreCase(objName, "ceramic") || ContainsIgnoreCase(objName, "monocoque") ||
                    ContainsIgnoreCase(objName, "underbody") || ContainsIgnoreCase(objName, "turnsignal"))
                {
                    continue;
                }

                if (cockpitRoot != null && r.transform.IsChildOf(cockpitRoot)) continue;
                if (vehicleLightingRig != null && r.transform.IsChildOf(vehicleLightingRig.transform)) continue;

                if (ContainsIgnoreCase(objName, "headlight") || ContainsIgnoreCase(objName, "taillight") || ContainsIgnoreCase(objName, "glow"))
                {
                    if (r.GetComponent<Light>() != null) continue;
                }

                // 5. Kiểm tra nếu đây là Renderer thuộc về bánh xe (Wheel_FL, Wheel_FR, Wheel_RL, Wheel_RR, Drum, Caliper...)
                bool isWheel = false;
                Transform p = r.transform;
                while (p != null && p != transform)
                {
                    string pName = p.name;
                    if (ContainsIgnoreCase(pName, "wheel") || ContainsIgnoreCase(pName, "tire") ||
                        ContainsIgnoreCase(pName, "rim") || ContainsIgnoreCase(pName, "spinroot") ||
                        ContainsIgnoreCase(pName, "drum") || ContainsIgnoreCase(pName, "caliper"))
                    {
                        isWheel = true;
                        break;
                    }
                    p = p.parent;
                }

                r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;

                if (isWheel)
                {
                    wheelRenderers.Add(r);
                    ApplyWheelMaterialsToRenderer(r);
                }
                else
                {
                    if (ApplyBodyMaterialsToRenderer(r))
                        multiSubmeshBodyRenderers.Add(r);
                    else
                        bodyRenderers.Add(r);
                }
            }
        }

        private bool ApplyBodyMaterialsToRenderer(Renderer r)
        {
            if (r == null) return false;
            if (IsActiveAeroRenderer(r.transform)) return false;
            string rName = r.name;
            if (ContainsIgnoreCase(rName, "glass") || ContainsIgnoreCase(rName, "windshield") ||
                ContainsIgnoreCase(rName, "window") || ContainsIgnoreCase(rName, "canopy"))
            {
                r.sharedMaterial = matGlass;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return false;
            }
            if (ContainsIgnoreCase(rName, "carbon") || ContainsIgnoreCase(rName, "splitter") ||
                ContainsIgnoreCase(rName, "diffuser") || ContainsIgnoreCase(rName, "skirt"))
            {
                r.sharedMaterial = matCarbon;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
                r.receiveShadows = true;
                return false;
            }
            if (ContainsIgnoreCase(rName, "headlight"))
            {
                r.sharedMaterial = matHeadlight;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return false;
            }
            if (ContainsIgnoreCase(rName, "taillight"))
            {
                r.sharedMaterial = matTaillight;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return false;
            }

            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh == null)
            {
                EnsureMeshAssigned(mf, rName);
            }

            int submeshCount = (mf != null && mf.sharedMesh != null && mf.sharedMesh.subMeshCount > 0)
                ? mf.sharedMesh.subMeshCount
                : (r.sharedMaterials != null ? r.sharedMaterials.Length : 1);

            if (submeshCount >= 5)
            {
                Material[] mats = new Material[submeshCount];
                mats[0] = matBodyPaint;
                mats[1] = matGlass;
                mats[2] = matCarbon;
                mats[3] = matHeadlight;
                mats[4] = matTaillight;
                for (int i = 5; i < submeshCount; i++) mats[i] = matCarbon;
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
                r.receiveShadows = true;
                return true;
            }

            r.sharedMaterial = matBodyPaint;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
            r.receiveShadows = true;
            return false;
        }

        private static bool IsActiveAeroRenderer(Transform part)
        {
            for (Transform p = part; p != null; p = p.parent)
                if (p.name == RoadsterActiveAero.RootName) return true;
            return false;
        }

        private void EnsureMeshAssigned(MeshFilter mf, string hint = "")
        {
            if (mf == null || mf.sharedMesh != null) return;

#if UNITY_EDITOR
            string prefix = (currentCarModelIndex == 1) ? "TeslaRoadsterClassic" : "TeslaRoadster";
            string folder = (currentCarModelIndex == 1) ? "Assets/03_Xe/TeslaRoadsterClassic" : "Assets/03_Xe/TeslaRoadster2026";

            string objName = $"{prefix}_Body.obj";
            if (ContainsIgnoreCase(hint, "glass") || ContainsIgnoreCase(hint, "windshield") || ContainsIgnoreCase(hint, "window")) objName = $"{prefix}_Glass.obj";
            else if (ContainsIgnoreCase(hint, "carbon") || ContainsIgnoreCase(hint, "splitter") || ContainsIgnoreCase(hint, "diffuser")) objName = $"{prefix}_Carbon.obj";
            else if (ContainsIgnoreCase(hint, "headlight")) objName = $"{prefix}_Headlight.obj";
            else if (ContainsIgnoreCase(hint, "taillight")) objName = $"{prefix}_Taillight.obj";

            string path = $"{folder}/{objName}";
            Mesh m = LoadMeshFromModel(path);
            if (m != null)
            {
                mf.sharedMesh = m;
            }
#endif
        }

        public void EnsureSubmeshObjects(Transform meshRoot)
        {
            if (meshRoot == null) return;

            // 1. Nếu còn đối tượng 'default' cũ (mesh gộp toàn bộ xe) thì xóa bỏ để tránh đè lên các submeshes bóc tách
            Transform oldDef = meshRoot.Find("default");
            if (oldDef != null)
            {
                SafeDestroy(oldDef.gameObject);
            }

            Mesh[] activeCache = ModelParts(currentCarModelIndex);

            var parts = new (string childName, Material defaultMat)[]
            {
                ("TeslaRoadster_Body", matBodyPaint),
                ("TeslaRoadster_Glass", matGlass),
                ("TeslaRoadster_Carbon", matCarbon),
                ("TeslaRoadster_Headlight", matHeadlight),
                ("TeslaRoadster_Taillight", matTaillight)
            };

            for (int i = 0; i < parts.Length; i++)
            {
                var (childName, defaultMat) = parts[i];
                Transform child = meshRoot.Find(childName);
                if (child == null)
                {
                    GameObject go = new GameObject(childName);
                    go.transform.SetParent(meshRoot, false);
                    child = go.transform;
                }

                MeshFilter mf = child.GetComponent<MeshFilter>();
                if (mf == null) mf = child.gameObject.AddComponent<MeshFilter>();

                Mesh meshAsset = (activeCache != null && i < activeCache.Length) ? activeCache[i] : null;
                mf.sharedMesh = meshAsset;

                MeshRenderer mr = child.GetComponent<MeshRenderer>();
                if (mr == null) mr = child.gameObject.AddComponent<MeshRenderer>();
                if (defaultMat != null)
                {
                    mr.sharedMaterial = defaultMat;
                }
                if (childName == "TeslaRoadster_Glass")
                {
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        }

        private void EnsureUpgradedCockpit()
        {
            if (RoadsterQuickSetup.NeedsCockpitOrUnderbodyUpgrade(transform))
            {
                RoadsterQuickSetup.CreateCockpitInterior(transform);
            }

            Transform cockpitRoot = transform.Find("Tesla_Cockpit_Interior");
            if (cockpitRoot != null)
            {
                if (cabinDetail == null) cabinDetail = RoadsterCabinDetail.EnsureDetails(transform);
                RoadsterDriverAvatar.Ensure(transform);
                RemoveObsoleteMirrorChild(cockpitRoot, "Wing_Mirror_Left");
                RemoveObsoleteMirrorChild(cockpitRoot, "Wing_Mirror_Right");
            }
        }

        private static void RemoveObsoleteMirrorChild(Transform cockpitRoot, string mirrorName)
        {
            Transform mirror;
            int guard = 0;
            while ((mirror = cockpitRoot.Find(mirrorName)) != null && guard++ < 4)
            {
                mirror.name = mirrorName + "_Obsolete";
                mirror.gameObject.SetActive(false);
                SafeDestroy(mirror.gameObject);
            }
        }

        [ContextMenu("Khôi Phục Vỏ Ngoài Xe (Restore Body Shell)")]
        public void RestoreBodyShell()
        {
#if UNITY_EDITOR
            EnsureSerializedMeshCache();
#endif
            BodyShellRestored?.Invoke();
            InitializeMaterials();
            EnsureUpgradedCockpit();
            AuroraPlayerCar model = AuroraPlayerCars.Get(currentCarModelIndex);
            Transform cockpit = transform.Find("Tesla_Cockpit_Interior");
            if (cockpit != null)
            {
                cockpit.localPosition = model.CabinPosition;
                Transform tub = cockpit.Find(RoadsterQuickSetup.MONOCOQUE_CHASSIS_NAME);
                if (tub != null) tub.gameObject.SetActive(!model.OffRoad);
            }
            Transform meshRoot = transform.Find("TeslaRoadster_3D_Mesh");
            if (meshRoot != null) EnsureSubmeshObjects(meshRoot);
            RoadsterWheelVisuals.Ensure(transform, currentCarModelIndex);
            CollectRenderers();
            ApplyAllCustomizations();
            AlignVehicleLightingRigForModel();
            lastHeadlightEmission = -1f;
            lastTaillightEmission = -1f;
            dynamicLightStateInitialized = false;
            UpdateDynamicLightStates(lastHeadlightsOn, lastBrakingState, lastReversingState, lastBrakeIntensity, lastHighBeam);
            hasTurnSignalState = false;
            UpdateTurnSignals(lastLeftSignalLit, lastRightSignalLit);
            RoadsterActiveAero.Ensure(transform);
            if (TryGetComponent(out RoadsterDoor door))
            {
                bool supportsDoorMechanism = currentCarModelIndex < 2;
                door.Initialize();
                door.enabled = supportsDoorMechanism;
            }
            if (TryGetComponent(out RoadsterIslandDrive drive)) drive.RefreshVehicleModel();
        }

        private void ApplyWheelMaterialsToRenderer(Renderer r)
        {
            if (r == null) return;
            string objName = r.gameObject.name;
            if (ContainsIgnoreCase(objName, "caliper"))
            {
                r.sharedMaterial = matCaliper;
                return;
            }
            if (ContainsIgnoreCase(objName, "drum"))
            {
                r.sharedMaterial = matWheelBarrel;
                return;
            }
            if (ContainsIgnoreCase(objName, "rotor"))
            {
                r.sharedMaterial = matBrakeRotor;
                return;
            }
            if (ContainsIgnoreCase(objName, "hose"))
            {
                r.sharedMaterial = matTire;
                return;
            }

            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh == null)
            {
                EnsureMeshAssigned(mf);
            }

            int submeshCount = (mf != null && mf.sharedMesh != null && mf.sharedMesh.subMeshCount > 0)
                ? mf.sharedMesh.subMeshCount
                : (r.sharedMaterials != null ? r.sharedMaterials.Length : 1);

            // Bánh xe 4 submesh PBR chuẩn siêu xe ngoài đời thực:
            // 0: Lốp cao su Michelin đen, 1: Mâm đúc đa chấu 3D, 2: Lòng vành tối màu kín đặc, 3: Đĩa phanh thép phay xước
            if (submeshCount >= 4)
            {
                Material[] mats = new Material[submeshCount];
                mats[0] = matTire;
                mats[1] = matRim;
                mats[2] = matWheelBarrel;
                mats[3] = matBrakeRotor;
                for (int i = 4; i < submeshCount; i++) mats[i] = matWheelBarrel;
                r.sharedMaterials = mats;
            }
            else if (submeshCount >= 2)
            {
                Material[] mats = new Material[submeshCount];
                mats[0] = matTire;
                mats[1] = matRim;
                for (int i = 2; i < submeshCount; i++) mats[i] = matWheelBarrel;
                r.sharedMaterials = mats;
            }
            else
            {
                r.sharedMaterial = ContainsIgnoreCase(objName, "tire") || ContainsIgnoreCase(objName, "tyre")
                    ? matTire : matRim;
            }
        }

        private static Texture2D tireNormalMapCache;
        private static Texture2D CreateTireNormalMap()
        {
            if (tireNormalMapCache != null) return tireNormalMapCache;

            int size = 256;
            tireNormalMapCache = new Texture2D(size, size, TextureFormat.RGBA32, true, true);
            tireNormalMapCache.name = "Tex_TireTread_Normal";
            tireNormalMapCache.wrapMode = TextureWrapMode.Repeat;
            tireNormalMapCache.filterMode = FilterMode.Trilinear;
            tireNormalMapCache.anisoLevel = 4;

            Color[] cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;

                    // 1. Rãnh thoát nước dọc trung tâm (4 dải rãnh lốp Michelin thể thao)
                    float groove = 0f;
                    for (int cIdx = 0; cIdx < TireGrooveChannels.Length; cIdx++)
                    {
                        float d = Mathf.Abs(u - TireGrooveChannels[cIdx]);
                        if (d < 0.038f)
                        {
                            float g = Mathf.Cos(d / 0.038f * Mathf.PI * 0.5f);
                            groove = Mathf.Max(groove, g);
                        }
                    }

                    // 2. Gai lốp cắt xéo vai lốp (Lateral Shoulder Sipes)
                    float sipeWave = Mathf.Sin((v * 16f + Mathf.Abs(u - 0.5f) * 6f) * Mathf.PI * 2f);

                    // 3. Vân nhám cao su lưu hóa (Rubber micro-grain)
                    float noise = (Mathf.PerlinNoise(u * 60f, v * 60f) - 0.5f) * 0.12f;

                    float dhdu = -groove * (u < 0.5f ? 1f : -1f) * 0.45f + noise;
                    float dhdv = (sipeWave > 0.8f ? 0.35f : 0f) + noise;

                    Vector3 normal = new Vector3(-dhdu * 2.5f, -dhdv * 2.5f, 1f).normalized;
                    cols[y * size + x] = new Color(1f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, normal.x * 0.5f + 0.5f);
                }
            }

            tireNormalMapCache.SetPixels(cols);
            tireNormalMapCache.Apply(true, false);
            return tireNormalMapCache;
        }

        private void SetupUnderglowLights()
        {
            underglowLights.Clear();
            Transform existingGlow = transform.Find("Underglow_Lights_Root");
            if (existingGlow != null) SafeDestroy(existingGlow.gameObject);

            GameObject glowRoot = new GameObject("Underglow_Lights_Root") { hideFlags = HideFlags.DontSave };
            glowRoot.transform.SetParent(transform, false);
            glowRoot.transform.localPosition = new Vector3(0f, 0.12f, 0f);
            underglowRoot = glowRoot.transform;

            // 4 đèn LED gầm đặt dọc lườn gầm giữa xe (Side Skirts), tuyệt đối không đặt trong hốc bánh xe
            for (int i = 0; i < UnderglowLightPositions.Length; i++)
            {
                GameObject lObj = new GameObject($"GlowLight_{i}") { hideFlags = HideFlags.DontSave };
                lObj.transform.SetParent(glowRoot.transform, false);
                lObj.transform.localPosition = UnderglowLightPositions[i];

                Light lt = lObj.AddComponent<Light>();
                lt.type = LightType.Point;
                lt.range = 1.65f;
                lt.intensity = 0.55f;
                lt.shadows = LightShadows.None;
                lt.renderMode = LightRenderMode.Auto;
                underglowLights.Add(lt);
            }
        }

        public void ApplyAllCustomizations()
        {
            EnsureUpgradedCockpit();
            bool prevSuppress = suppressPreferenceSave;
            suppressPreferenceSave = true;
            try
            {
                ApplyColor(currentColorIndex);
                ApplyFinish(currentFinishIndex);
                ApplyWheelColor(currentWheelIndex);
                ApplyCaliperColor(currentCaliperIndex);
                ApplyWindowTint(currentTintIndex);
                ApplyUnderglow(currentUnderglowIndex);
            }
            finally
            {
                suppressPreferenceSave = prevSuppress;
            }
            SaveCustomizationPreferences();
        }

        /// <summary>
        /// Đổi màu sơn ngoại thất kim loại của xe (Authentic Car Body Recolor).
        /// Đổi trực tiếp trên Material sơn vỏ xe mà không đè lên kính hay carbon.
        /// </summary>
        public void ApplyColor(int index)
        {
            currentColorIndex = Mathf.Clamp(index, 0, ColorPresets.Length - 1);
            Color col = ColorPresets[currentColorIndex].color;

            if (matBodyPaint == null || (bodyRenderers.Count == 0 && multiSubmeshBodyRenderers.Count == 0))
            {
                CollectRenderers();
            }

            if (matBodyPaint != null)
            {
                matBodyPaint.mainTexture = null;
                matBodyPaint.color = col;
                matBodyPaint.SetColor(ShaderIds.ColorPropId, col);
            }

            EnsureBodyPaintMaterialAssigned();

            if (currentWheelIndex == 4) // Nếu mâm đang chọn màu thân xe
            {
                ApplyWheelColor(4);
            }

            if (cabinDetail != null) cabinDetail.ApplyCustomization(this);

            SaveCustomizationPreferences();
        }

        private void EnsureBodyPaintMaterialAssigned()
        {
            if (matBodyPaint == null) return;
            for (int i = 0; i < bodyRenderers.Count; i++)
            {
                var r = bodyRenderers[i];
                if (r == null) continue;
                string rName = r.name;
                // Bảo vệ tuyệt đối: Kính xe, Carbon và Hệ thống đèn không bao giờ bị đổi đè màu sơn ngoại thất
                if (ContainsIgnoreCase(rName, "glass") || ContainsIgnoreCase(rName, "windshield") ||
                    ContainsIgnoreCase(rName, "window") || ContainsIgnoreCase(rName, "canopy") ||
                    ContainsIgnoreCase(rName, "carbon") || ContainsIgnoreCase(rName, "splitter") ||
                    ContainsIgnoreCase(rName, "diffuser") || ContainsIgnoreCase(rName, "skirt") ||
                    ContainsIgnoreCase(rName, "headlight") || ContainsIgnoreCase(rName, "taillight") ||
                    ContainsIgnoreCase(rName, "light"))
                {
                    continue;
                }

                if (r.sharedMaterial != matBodyPaint)
                {
                    r.sharedMaterial = matBodyPaint;
                }
            }
            for (int i = 0; i < multiSubmeshBodyRenderers.Count; i++)
            {
                var r = multiSubmeshBodyRenderers[i];
                if (r == null) continue;
                if (r.sharedMaterial != matBodyPaint)
                {
                    Material[] mats = r.sharedMaterials;
                    if (mats != null && mats.Length > 0 && mats[0] != matBodyPaint)
                    {
                        mats[0] = matBodyPaint;
                        r.sharedMaterials = mats;
                    }
                }
            }
        }

        /// <summary>
        /// Đổi độ bóng nước sơn xe (Metallic bóng gương / Matte nhám mờ / Chrome tráng bạc)
        /// </summary>
        public void ApplyFinish(int index)
        {
            currentFinishIndex = Mathf.Clamp(index, 0, 2);

            if (matBodyPaint == null || (bodyRenderers.Count == 0 && multiSubmeshBodyRenderers.Count == 0))
            {
                CollectRenderers();
            }

            float metallic = 0.30f;
            float smoothness = 0.94f;

            switch (currentFinishIndex)
            {
                case 0: // Sơn bóng kim loại (Metallic Clearcoat 2 lớp tiêu chuẩn siêu xe)
                    metallic = currentCarModelIndex == 1 ? .23f : 0.30f;
                    smoothness = currentCarModelIndex == 1 ? .87f : 0.94f;
                    break;
                case 1: // Sơn dán decal mờ nhám thể thao (Matte Satin Stealth)
                    metallic = 0.04f;
                    smoothness = 0.30f;
                    break;
                case 2: // Siêu gương Chrome (Liquid Chrome Mirror)
                    metallic = 0.96f;
                    smoothness = 0.96f;
                    break;
            }

            if (matBodyPaint != null)
            {
                matBodyPaint.SetFloat(ShaderIds.MetallicPropId, metallic);
                matBodyPaint.SetFloat(ShaderIds.GlossinessPropId, smoothness);
            }

            EnsureBodyPaintMaterialAssigned();

            if (currentWheelIndex == 4) // Nếu mâm đồng màu thân xe, cập nhật cả độ bóng
            {
                ApplyWheelColor(4);
            }

            SaveCustomizationPreferences();
        }

        /// <summary>
        /// Đổi màu mâm vành khí động học Aero Rims (5 Lựa chọn)
        /// </summary>
        public void ApplyWheelColor(int index)
        {
            currentWheelIndex = Mathf.Clamp(index, 0, 4);
            Color wCol = new Color(0.10f, 0.10f, 0.11f);
            float metallic = 0.45f;
            float smoothness = 0.45f;

            switch (currentWheelIndex)
            {
                case 0: // Đen Ánh Kim Gunmetal Satin (tương phản rõ nét với lốp cao su đen)
                    wCol = new Color(0.19f, 0.215f, 0.25f);
                    metallic = 0.82f;
                    smoothness = 0.65f;
                    break;
                case 1: // Bạc Cyber Diamond Cut
                    wCol = currentCarModelIndex == 1 ? new Color(.25f, .28f, .32f) : new Color(0.80f, 0.84f, 0.89f);
                    metallic = currentCarModelIndex == 1 ? .84f : 0.95f;
                    smoothness = currentCarModelIndex == 1 ? .61f : 0.86f;
                    break;
                case 2: // Xám Titan Hợp Kim (Titanium Grey)
                    wCol = new Color(0.45f, 0.48f, 0.52f);
                    metallic = 0.90f;
                    smoothness = 0.82f;
                    break;
                case 3: // Vàng Gold Kim Loại (Electric Gold)
                    wCol = new Color(0.92f, 0.75f, 0.22f);
                    metallic = 0.95f;
                    smoothness = 0.92f;
                    break;
                case 4: // Đồng màu thân xe (Body Match)
                    wCol = CurrentBodyColor;
                    metallic = (currentFinishIndex == 1) ? 0.35f : 0.88f;
                    smoothness = (currentFinishIndex == 1) ? 0.30f : 0.90f;
                    break;
            }

            if (matRim != null)
            {
                matRim.color = wCol;
                matRim.SetColor(ShaderIds.ColorPropId, wCol);
                matRim.SetFloat(ShaderIds.MetallicPropId, metallic);
                matRim.SetFloat(ShaderIds.GlossinessPropId, smoothness);
            }
            if (matTire != null)
            {
                Color rubber = currentCarModelIndex == 1 ? new Color(.019f, .022f, .027f) : TireBaseColor;
                matTire.color = rubber;
                matTire.SetColor(ShaderIds.ColorPropId, rubber);
            }

            if (wheelRenderers.Count == 0) CollectRenderers();
            foreach (Renderer renderer in wheelRenderers)
            {
                if (renderer != null) ApplyWheelMaterialsToRenderer(renderer);
            }

            SaveCustomizationPreferences();
        }

        /// <summary>
        /// Đổi màu cùm phanh thể thao Brembo (5 Lựa chọn)
        /// </summary>
        public void ApplyCaliperColor(int index)
        {
            currentCaliperIndex = Mathf.Clamp(index, 0, 4);
            Color calCol = new Color(0.85f, 0.06f, 0.09f);

            switch (currentCaliperIndex)
            {
                case 0: // Đỏ Thể Thao Tesla Red
                    calCol = new Color(0.88f, 0.05f, 0.08f);
                    break;
                case 1: // Cam Neon SpaceX
                    calCol = new Color(1.0f, 0.35f, 0.0f);
                    break;
                case 2: // Xanh Axit Acid Green
                    calCol = new Color(0.15f, 0.92f, 0.10f);
                    break;
                case 3: // Vàng Gốm Ceramic Brembo
                    calCol = new Color(1.0f, 0.78f, 0.02f);
                    break;
                case 4: // Đen Nhám Stealth Caliper
                    calCol = new Color(0.12f, 0.12f, 0.14f);
                    break;
            }

            if (matCaliper == null || wheelRenderers == null || wheelRenderers.Count == 0)
            {
                CollectRenderers();
            }

            if (matCaliper != null)
            {
                matCaliper.color = calCol;
                matCaliper.SetColor(ShaderIds.ColorPropId, calCol);
            }

            if (wheelRenderers != null)
            {
                for (int i = 0; i < wheelRenderers.Count; i++)
                {
                    var r = wheelRenderers[i];
                    if (r == null) continue;
                    if (ContainsIgnoreCase(r.gameObject.name, "caliper"))
                    {
                        if (matCaliper != null && r.sharedMaterial != matCaliper) r.sharedMaterial = matCaliper;
                    }
                }
            }

            SaveCustomizationPreferences();
        }

        /// <summary>
        /// Đổi độ tối & sắc thái kính xe (Window Tint - 3 Lựa chọn)
        /// </summary>
        public void ApplyWindowTint(int index)
        {
            ApplyWindowTintInternal(index, savePrefs: true);
        }

        /// <summary>
        /// Chuyển đổi quang học kính lái khi nhìn từ bên trong buồng lái (Trong xe):
        /// kính trở nên trong suốt hoàn toàn để không chắn tầm nhìn, và tự động khôi phục
        /// đúng độ tối kính người chơi đã chọn khi thoát góc nhìn buồng lái.
        /// </summary>
        public void SetCockpitInteriorView(bool inside)
        {
            if (cockpitInteriorView == inside && matGlass != null) return;
            cockpitInteriorView = inside;
            Shader.SetGlobalFloat(ShaderIds.RoadsterCockpitViewPropId, inside ? 1f : 0f);
            ApplyWindowTintInternal(currentTintIndex, savePrefs: false);
        }

        private void ApplyWindowTintInternal(int index, bool savePrefs)
        {
            currentTintIndex = Mathf.Clamp(index, 0, 2);

            if (matGlass == null || bodyRenderers == null || bodyRenderers.Count == 0)
            {
                CollectRenderers();
            }

            Color glassCol = new Color(0.05f, 0.06f, 0.08f, 0.42f);

            switch (currentTintIndex)
            {
                case 0: // Kính Khói Thể Thao
                    glassCol = new Color(0.05f, 0.06f, 0.08f, 0.42f);
                    break;
                case 1: // Kính Đen Limo Riêng Tư
                    glassCol = new Color(0.015f, 0.018f, 0.022f, 0.78f);
                    break;
                case 2: // Kính Trong Xanh Suốt
                    glassCol = new Color(0.06f, 0.15f, 0.25f, 0.26f);
                    break;
            }

            // The 2026 reveal's visor has a warm metallic coating. Keep the
            // user's dark/clear alternatives and the existing inside-out optics.
            bool goldVisor = currentCarModelIndex == 1 && currentTintIndex == 0;
            if (goldVisor) glassCol = new Color(.033f, .025f, .018f, .98f);

            if (matGlass != null)
            {
                AuroraPlayerCar activeModel = AuroraPlayerCars.Get(currentCarModelIndex);
                if (matGlass.HasProperty(ShaderIds.CabinBoxCenterPropId))
                    matGlass.SetVector(ShaderIds.CabinBoxCenterPropId, activeModel.CabinBoxCenter);
                if (matGlass.HasProperty(ShaderIds.CabinBoxHalfPropId))
                    matGlass.SetVector(ShaderIds.CabinBoxHalfPropId, activeModel.CabinBoxHalf);
                if (cockpitInteriorView)
                {
                    Color clearInside = new Color(0.06f, 0.10f, 0.14f, 0.06f);
                    matGlass.color = clearInside;
                    matGlass.SetColor(ShaderIds.ColorPropId, clearInside);
                    if (matGlass.HasProperty(ShaderIds.FresnelColorPropId))
                        matGlass.SetColor(ShaderIds.FresnelColorPropId, new Color(0.85f, 0.92f, 1f));
                    if (matGlass.HasProperty(ShaderIds.ExteriorOpacityPropId))
                        matGlass.SetFloat(ShaderIds.ExteriorOpacityPropId, 0f);
                    if (matGlass.HasProperty(ShaderIds.InteriorClarityPropId))
                        matGlass.SetFloat(ShaderIds.InteriorClarityPropId, 0.985f);
                }
                else
                {
                    matGlass.color = glassCol;
                    matGlass.SetColor(ShaderIds.ColorPropId, glassCol);
                    if (matGlass.HasProperty(ShaderIds.FresnelColorPropId))
                        matGlass.SetColor(ShaderIds.FresnelColorPropId, goldVisor ? new Color(.62f, .46f, .27f) : new Color(.92f, .96f, 1f));
                    if (matGlass.HasProperty(ShaderIds.ExteriorOpacityPropId))
                        matGlass.SetFloat(ShaderIds.ExteriorOpacityPropId, currentCarModelIndex == 1 ? (goldVisor ? .995f : currentTintIndex == 1 ? .995f : .35f) : 0f);
                    if (matGlass.HasProperty(ShaderIds.InteriorClarityPropId))
                        matGlass.SetFloat(ShaderIds.InteriorClarityPropId, 0.93f);
                }
            }

            if (bodyRenderers != null)
            {
                for (int i = 0; i < bodyRenderers.Count; i++)
                {
                    var r = bodyRenderers[i];
                    if (r == null) continue;
                    string rName = r.name;
                    if (ContainsIgnoreCase(rName, "glass") || ContainsIgnoreCase(rName, "windshield") ||
                        ContainsIgnoreCase(rName, "window") || ContainsIgnoreCase(rName, "canopy"))
                    {
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        if (matGlass != null && r.sharedMaterial != matGlass)
                        {
                            r.sharedMaterial = matGlass;
                        }
                    }
                }
            }

            if (savePrefs) SaveCustomizationPreferences();
        }

        private void RefreshVehicleReflectionProbeIfNeeded()
        {
            if (vehicleReflectionProbe == null || !vehicleReflectionProbe.enabled || !Application.isPlaying) return;
            float now = Time.unscaledTime;
            if (now < nextProbeRenderTime) return;
            if (probeRenderId >= 0 && !vehicleReflectionProbe.IsFinishedRendering(probeRenderId)) return;

            TeslaRoadster.UI.AuroraGameSettings settings = TeslaRoadster.UI.AuroraGameSettings.HasInstance
                ? TeslaRoadster.UI.AuroraGameSettings.Instance : null;
            if (settings != null)
            {
                int weather = (int)settings.Weather;
                float tod = settings.TimeOfDayHours;
                float todDelta = Mathf.Abs(Mathf.DeltaAngle(tod * 15f, lastProbeTimeHours * 15f)) / 15f;
                if (weather != lastProbeWeather || lastProbeTimeHours < 0f || todDelta >= 0.40f)
                {
                    probeDirty = true;
                    lastProbeWeather = weather;
                    lastProbeTimeHours = tod;
                }
            }

            Vector3 pos = transform.position;
            if (!probeDirty && (pos - lastProbeRenderPosition).sqrMagnitude < 144f) return;
            probeDirty = false;
            lastProbeRenderPosition = pos;
            nextProbeRenderTime = now + 1.25f;
            probeRenderId = vehicleReflectionProbe.RenderProbe();
        }

        public void UpdateDynamicLightStates(bool headlightsOn, bool isBraking, bool isReversing, float brakeIntensity01 = 1f, bool highBeam = false)
        {
            if (vehicleLightingRig == null) SetupVehicleLightingRig();
            RefreshVehicleReflectionProbeIfNeeded();

            float clampedBrake = Mathf.Clamp01(brakeIntensity01);
            if (dynamicLightStateInitialized &&
                headlightsOn == lastHeadlightsOn &&
                highBeam == lastHighBeam &&
                isBraking == lastBrakingState &&
                isReversing == lastReversingState &&
                Mathf.Abs(clampedBrake - lastBrakeIntensity) < 0.015f)
            {
                return;
            }

            dynamicLightStateInitialized = true;
            lastHeadlightsOn = headlightsOn;
            lastHighBeam = highBeam;
            lastBrakingState = isBraking;
            lastReversingState = isReversing;
            lastBrakeIntensity = clampedBrake;

            if (cabinDetail != null) cabinDetail.UpdateVehicleLightState(headlightsOn, isBraking, clampedBrake, highBeam);

            // 1. Headlight emissive lens + 2-level Cos (LowBeam) / Pha (HighBeam) spotlights
            float targetHeadlight = !headlightsOn
                ? 0.18f
                : (highBeam ? (currentCarModelIndex == 1 ? 4.4f : 4.1f) : (currentCarModelIndex == 1 ? 2.8f : 2.5f));
            if (matHeadlight != null && Mathf.Abs(targetHeadlight - lastHeadlightEmission) > 0.02f)
            {
                lastHeadlightEmission = targetHeadlight;
                Color hlCol = headlightsOn
                    ? (highBeam ? new Color(0.92f, 0.97f, 1.0f) : new Color(0.95f, 0.96f, 0.99f))
                    : new Color(0.76f, 0.84f, 0.94f);
                matHeadlight.SetColor(ShaderIds.EmissionColorPropId, hlCol * targetHeadlight);
            }

            float beamPitch = highBeam ? Mathf.Max(3.5f, baseHeadlightPitch - 4.5f) : (baseHeadlightPitch + 3.5f);
            float beamRange = highBeam ? 120f : 56f;
            float beamAngle = highBeam ? 48f : 64f;
            float beamInner = highBeam ? 22f : 30f;
            float beamIntensity = highBeam ? 2.65f : 1.45f;

            if (headlightSpotLeft != null)
            {
                headlightSpotLeft.enabled = headlightsOn;
                if (headlightsOn)
                {
                    headlightSpotLeft.range = beamRange;
                    headlightSpotLeft.spotAngle = beamAngle;
                    headlightSpotLeft.innerSpotAngle = beamInner;
                    headlightSpotLeft.intensity = beamIntensity;
                    headlightSpotLeft.transform.localRotation = Quaternion.Euler(beamPitch, -2.5f, 0f);
                }
            }
            if (headlightSpotRight != null)
            {
                headlightSpotRight.enabled = headlightsOn;
                if (headlightsOn)
                {
                    headlightSpotRight.range = beamRange;
                    headlightSpotRight.spotAngle = beamAngle;
                    headlightSpotRight.innerSpotAngle = beamInner;
                    headlightSpotRight.intensity = beamIntensity;
                    headlightSpotRight.transform.localRotation = Quaternion.Euler(beamPitch, 2.5f, 0f);
                }
            }
            if (headlightLowBeamFill != null)
            {
                headlightLowBeamFill.enabled = headlightsOn;
                if (headlightsOn)
                {
                    headlightLowBeamFill.range = highBeam ? 42f : 24f;
                    headlightLowBeamFill.spotAngle = highBeam ? 114f : 108f;
                    headlightLowBeamFill.innerSpotAngle = highBeam ? 58f : 52f;
                    headlightLowBeamFill.intensity = highBeam ? 0.95f : 0.62f;
                }
            }
            if (headlightFlareLeft != null && headlightFlareLeft.gameObject.activeSelf != headlightsOn)
            {
                headlightFlareLeft.gameObject.SetActive(headlightsOn);
            }
            if (headlightFlareRight != null && headlightFlareRight.gameObject.activeSelf != headlightsOn)
            {
                headlightFlareRight.gameObject.SetActive(headlightsOn);
            }
            Vector3 flareScale = highBeam ? new Vector3(1.18f, 1.18f, 1f) : Vector3.one;
            if (headlightFlareLeft != null && headlightsOn) headlightFlareLeft.localScale = Vector3.Scale(baseHeadlightFlareScale, flareScale);
            if (headlightFlareRight != null && headlightsOn) headlightFlareRight.localScale = Vector3.Scale(baseHeadlightFlareScale, flareScale);

            // 2. Taillight & Brake emissive + shadowed rearward SpotLight (zero cabin light bleed)
            float brakeBoost = isBraking
                ? Mathf.Lerp(2.8f, 4.0f, clampedBrake)
                : (headlightsOn ? 1.45f : 0.25f);
            if (matTaillight != null && Mathf.Abs(brakeBoost - lastTaillightEmission) > 0.03f)
            {
                lastTaillightEmission = brakeBoost;
                matTaillight.SetColor(ShaderIds.EmissionColorPropId, new Color(0.98f, 0.04f, 0.05f) * brakeBoost);
            }

            if (rearBrakePointLight != null)
            {
                bool rearActive = isBraking || headlightsOn;
                rearBrakePointLight.enabled = rearActive;
                if (rearActive)
                {
                    rearBrakePointLight.intensity = isBraking ? Mathf.Lerp(2.1f, 2.75f, clampedBrake) : 0.95f;
                    rearBrakePointLight.range = isBraking ? 11.5f : 7.5f;
                }
            }

            // 3. White Reverse SpotLight + crisp twin white reverse LED lenses
            if (reverseSpotLight != null)
            {
                reverseSpotLight.enabled = isReversing;
                if (isReversing) reverseSpotLight.intensity = 2.05f;
            }
            if (matReverseLens != null)
            {
                matReverseLens.SetColor(ShaderIds.EmissionColorPropId,
                    isReversing ? new Color(0.95f, 0.98f, 1.0f) * 3.6f : Color.black);
            }
            if (reverseLensLeft != null && reverseLensLeft.gameObject.activeSelf != isReversing)
            {
                reverseLensLeft.gameObject.SetActive(isReversing);
            }
            if (reverseLensRight != null && reverseLensRight.gameObject.activeSelf != isReversing)
            {
                reverseLensRight.gameObject.SetActive(isReversing);
            }
        }

        public void UpdateTurnSignals(bool leftLit, bool rightLit)
        {
            if (vehicleLightingRig == null) SetupVehicleLightingRig();
            RefreshVehicleReflectionProbeIfNeeded();

            float darkness = ComputeTurnLightDarknessFactor();
            float pointIntensity = Mathf.Lerp(0.70f, 1.85f, darkness);
            float pointRange = Mathf.Lerp(4.2f, 7.2f, darkness);

            bool intensityChanged = Mathf.Abs(pointIntensity - lastTurnPointIntensity) > 0.05f;
            bool stateChanged = !hasTurnSignalState || leftLit != lastLeftSignalLit || rightLit != lastRightSignalLit;
            if (!stateChanged && !intensityChanged) return;

            lastTurnPointIntensity = pointIntensity;
            ApplyTurnPointLightAttenuation(turnLightFL, pointIntensity, pointRange);
            ApplyTurnPointLightAttenuation(turnLightFR, pointIntensity, pointRange);
            ApplyTurnPointLightAttenuation(turnLightRL, pointIntensity, pointRange);
            ApplyTurnPointLightAttenuation(turnLightRR, pointIntensity, pointRange);

            if (!stateChanged) return;

            hasTurnSignalState = true;
            lastLeftSignalLit = leftLit;
            lastRightSignalLit = rightLit;

            Color amberBaseLit = new Color(1.0f, 0.58f, 0.0f);
            Color amberBaseOff = new Color(0.22f, 0.11f, 0.02f);
            Color amberEmissionLit = new Color(1.0f, 0.54f, 0.0f) * 4.2f;

            if (matTurnLeft != null)
            {
                matTurnLeft.color = leftLit ? amberBaseLit : amberBaseOff;
                matTurnLeft.SetColor(ShaderIds.EmissionColorPropId, leftLit ? amberEmissionLit : Color.black);
            }
            if (matTurnRight != null)
            {
                matTurnRight.color = rightLit ? amberBaseLit : amberBaseOff;
                matTurnRight.SetColor(ShaderIds.EmissionColorPropId, rightLit ? amberEmissionLit : Color.black);
            }

            if (turnLightFL != null) turnLightFL.enabled = leftLit;
            if (turnLightRL != null) turnLightRL.enabled = leftLit;
            if (turnLightFR != null) turnLightFR.enabled = rightLit;
            if (turnLightRR != null) turnLightRR.enabled = rightLit;

            if (turnFlareFL != null && turnFlareFL.gameObject.activeSelf != leftLit) turnFlareFL.gameObject.SetActive(leftLit);
            if (turnFlareRL != null && turnFlareRL.gameObject.activeSelf != leftLit) turnFlareRL.gameObject.SetActive(leftLit);
            if (turnFlareFR != null && turnFlareFR.gameObject.activeSelf != rightLit) turnFlareFR.gameObject.SetActive(rightLit);
            if (turnFlareRR != null && turnFlareRR.gameObject.activeSelf != rightLit) turnFlareRR.gameObject.SetActive(rightLit);
        }

        private float ComputeTurnLightDarknessFactor()
        {
            TeslaRoadster.UI.AuroraEnvironmentController env = TeslaRoadster.UI.AuroraEnvironmentController.Current;
            if (env != null) return Mathf.Clamp01(env.StreetLampFactor);
            return lastHeadlightsOn ? 1f : 0f;
        }

        private static void ApplyTurnPointLightAttenuation(Light lt, float intensity, float range)
        {
            if (lt == null) return;
            lt.intensity = intensity;
            lt.range = range;
        }

        private void SetupVehicleLightingRig()
        {
            if (vehicleLightingRig != null) return;
            EnsureCachedShaders();

            Transform stale = transform.Find(LightingRigRootName);
            if (stale != null) SafeDestroy(stale.gameObject);

            vehicleLightingRig = new GameObject(LightingRigRootName)
            {
                hideFlags = HideFlags.DontSave
            };
            vehicleLightingRig.transform.SetParent(transform, false);
            vehicleLightingRig.transform.localPosition = Vector3.zero;
            vehicleLightingRig.transform.localRotation = Quaternion.identity;
            vehicleLightingRig.transform.localScale = Vector3.one;

            runtimeGlowTexture = BuildLightGlowTexture(64);
            runtimeLensBarMesh = BuildRoundedLampBarMesh();
            runtimeFlareQuadMesh = BuildDoubleSidedQuadMesh();

            Shader standardShader = cachedStandardShader ?? Shader.Find("Standard") ?? Shader.Find("Diffuse");
            Shader additiveShader = Shader.Find("Legacy Shaders/Particles/Additive")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default")
                ?? standardShader;

            matHeadlightFlare = CreateFlareMaterial(additiveShader, "Mat_Underbody_HeadlightFlare", new Color(0.86f, 0.94f, 1.0f, 0.78f));
            matTurnFlare = CreateFlareMaterial(additiveShader, "Mat_Underbody_TurnSignalFlare", new Color(1.0f, 0.60f, 0.05f, 0.85f));
            matTurnLeft = CreateSignalLensMaterial(standardShader, "Mat_Underbody_TurnSignal_L", new Color(0.22f, 0.11f, 0.02f));
            matTurnRight = CreateSignalLensMaterial(standardShader, "Mat_Underbody_TurnSignal_R", new Color(0.22f, 0.11f, 0.02f));
            matReverseLens = CreateSignalLensMaterial(standardShader, "Mat_Underbody_ReverseLens", new Color(0.86f, 0.90f, 0.96f));

            Color xenonColor = new Color(0.949f, 0.973f, 1.0f); // #F2F8FF
            Color brakeRed = new Color(1.0f, 0.11f, 0.11f);     // #FF1C1C
            Color reverseWhite = new Color(0.96f, 0.98f, 1.0f);
            Color amberSignal = new Color(1.0f, 0.58f, 0.0f);   // #FF9400

            headlightSpotLeft = CreateRigSpotLight("Headlight_Underbody_Spot_L", xenonColor, 56f, 64f, 30f, 1.45f);
            headlightSpotRight = CreateRigSpotLight("Headlight_Underbody_Spot_R", xenonColor, 56f, 64f, 30f, 1.45f);
            headlightLowBeamFill = CreateRigSpotLight("Headlight_Underbody_LowBeamFill", xenonColor, 24f, 108f, 52f, 0.62f);
            rearBrakePointLight = CreateRigSpotLight("Taillight_Underbody_BrakePoint", brakeRed, 11.5f, 108f, 48f, 0.95f);
            reverseSpotLight = CreateRigSpotLight("Reverse_Underbody_Spot", reverseWhite, 16f, 92f, 50f, 2.05f);

            turnLightFL = CreateRigSpotLight("TurnSignal_Underbody_Light_FL", amberSignal, 7.2f, 92f, 40f, 1.85f);
            turnLightFR = CreateRigSpotLight("TurnSignal_Underbody_Light_FR", amberSignal, 7.2f, 92f, 40f, 1.85f);
            turnLightRL = CreateRigSpotLight("TurnSignal_Underbody_Light_RL", amberSignal, 7.2f, 92f, 40f, 1.85f);
            turnLightRR = CreateRigSpotLight("TurnSignal_Underbody_Light_RR", amberSignal, 7.2f, 92f, 40f, 1.85f);

            var probeGo = new GameObject("Vehicle_Underbody_ReflectionProbe") { hideFlags = HideFlags.DontSave };
            probeGo.transform.SetParent(vehicleLightingRig.transform, false);
            probeGo.transform.localPosition = new Vector3(0f, 1.35f, 0f);
            vehicleReflectionProbe = probeGo.AddComponent<ReflectionProbe>();
            vehicleReflectionProbe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
            vehicleReflectionProbe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
            vehicleReflectionProbe.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.IndividualFaces;
            vehicleReflectionProbe.resolution = 64;
            vehicleReflectionProbe.size = new Vector3(14f, 8f, 14f);
            vehicleReflectionProbe.nearClipPlane = 2.65f;
            vehicleReflectionProbe.farClipPlane = 110f;
            vehicleReflectionProbe.intensity = 1.05f;
            vehicleReflectionProbe.cullingMask = gameObject.layer == TeslaRoadster.UI.AuroraGarageStage.PreviewLayer
                ? (1 << TeslaRoadster.UI.AuroraGarageStage.PreviewLayer)
                : ~((1 << TeslaRoadster.UI.AuroraGarageStage.PreviewLayer) | (1 << 5));

            headlightFlareLeft = CreateRigVisual("Headlight_Underbody_Flare_L", runtimeFlareQuadMesh, matHeadlightFlare);
            headlightFlareRight = CreateRigVisual("Headlight_Underbody_Flare_R", runtimeFlareQuadMesh, matHeadlightFlare);
            reverseLensLeft = CreateRigVisual("Reverse_Underbody_Lens_L", runtimeLensBarMesh, matReverseLens);
            reverseLensRight = CreateRigVisual("Reverse_Underbody_Lens_R", runtimeLensBarMesh, matReverseLens);

            turnLensFL = CreateRigVisual("TurnSignal_Underbody_Lens_FL", runtimeLensBarMesh, matTurnLeft);
            turnLensFR = CreateRigVisual("TurnSignal_Underbody_Lens_FR", runtimeLensBarMesh, matTurnRight);
            turnLensRL = CreateRigVisual("TurnSignal_Underbody_Lens_RL", runtimeLensBarMesh, matTurnLeft);
            turnLensRR = CreateRigVisual("TurnSignal_Underbody_Lens_RR", runtimeLensBarMesh, matTurnRight);

            turnFlareFL = CreateRigVisual("TurnSignal_Underbody_Flare_FL", runtimeFlareQuadMesh, matTurnFlare);
            turnFlareFR = CreateRigVisual("TurnSignal_Underbody_Flare_FR", runtimeFlareQuadMesh, matTurnFlare);
            turnFlareRL = CreateRigVisual("TurnSignal_Underbody_Flare_RL", runtimeFlareQuadMesh, matTurnFlare);
            turnFlareRR = CreateRigVisual("TurnSignal_Underbody_Flare_RR", runtimeFlareQuadMesh, matTurnFlare);

            AlignVehicleLightingRigForModel();
            ApplyVehicleLightShadowsAndProbe();
        }

        private void HandleSettingsChanged()
        {
            ApplyVehicleLightShadowsAndProbe();
        }

        private void ApplyVehicleLightShadowsAndProbe()
        {
            bool hasSettings = TeslaRoadster.UI.AuroraGameSettings.HasInstance && TeslaRoadster.UI.AuroraGameSettings.Instance != null;
            int shadowQ = hasSettings ? TeslaRoadster.UI.AuroraGameSettings.Instance.ShadowQuality : 2;
            int reflectionQ = hasSettings ? TeslaRoadster.UI.AuroraGameSettings.Instance.ReflectionQuality : 1;

            // Scale headlight shadow casters cleanly (<=1: 0, 2: 1 primary soft caster, >=3: 2 soft casters)
            // and disable real-time shadows on all 6 trim/signal/brake/reverse lights to avoid forward shadow storms.
            LightShadows primaryHeadlightShadow = shadowQ >= 2 ? LightShadows.Soft : LightShadows.None;
            LightShadows secondaryHeadlightShadow = shadowQ >= 3 ? LightShadows.Soft : LightShadows.None;

            ConfigureShadow(headlightSpotLeft, primaryHeadlightShadow, 0.92f, 0.03f, 0.25f);
            ConfigureShadow(headlightSpotRight, secondaryHeadlightShadow, 0.92f, 0.03f, 0.25f);
            ConfigureShadow(rearBrakePointLight, LightShadows.None, 0.92f, 0.035f, 0.30f);
            ConfigureShadow(reverseSpotLight, LightShadows.None, 0.90f, 0.035f, 0.30f);
            ConfigureShadow(turnLightFL, LightShadows.None, 0.85f, 0.035f, 0.30f);
            ConfigureShadow(turnLightFR, LightShadows.None, 0.85f, 0.035f, 0.30f);
            ConfigureShadow(turnLightRL, LightShadows.None, 0.85f, 0.035f, 0.30f);
            ConfigureShadow(turnLightRR, LightShadows.None, 0.85f, 0.035f, 0.30f);

            if (vehicleReflectionProbe == null) return;
            bool ultra = reflectionQ >= 2 && hasSettings && TeslaRoadster.UI.AuroraGameSettings.Instance.EffectiveQualityPreset == 4;
            int resolution = ultra ? 256 : reflectionQ >= 2 ? 128 : 64;
            float range = resolution >= 256 ? 160f : resolution >= 128 ? 110f : 80f;
            bool probeEnabled = reflectionQ > 0;
            if (vehicleReflectionProbe.enabled == probeEnabled && vehicleReflectionProbe.resolution == resolution &&
                Mathf.Approximately(vehicleReflectionProbe.farClipPlane, range))
                return;
            vehicleReflectionProbe.enabled = probeEnabled;
            vehicleReflectionProbe.resolution = resolution;
            vehicleReflectionProbe.farClipPlane = range;
            probeDirty = true;
            probeRenderId = -1;
        }

        private static void ConfigureShadow(Light lt, LightShadows mode, float strength, float bias, float normalBias)
        {
            if (lt == null) return;
            lt.shadows = mode;
            if (mode != LightShadows.None)
            {
                lt.shadowStrength = strength;
                lt.shadowBias = bias;
                lt.shadowNormalBias = normalBias;
                lt.shadowNearPlane = 0.25f;
            }
        }

        private void AlignVehicleLightingRigForModel()
        {
            if (vehicleLightingRig == null) return;
            AuroraPlayerCar model = AuroraPlayerCars.Get(currentCarModelIndex);
            AlignUnderglowAndProbeForModel(model);
            if (matGlass != null)
            {
                if (matGlass.HasProperty(ShaderIds.CabinBoxCenterPropId))
                    matGlass.SetVector(ShaderIds.CabinBoxCenterPropId, model.CabinBoxCenter);
                if (matGlass.HasProperty(ShaderIds.CabinBoxHalfPropId))
                    matGlass.SetVector(ShaderIds.CabinBoxHalfPropId, model.CabinBoxHalf);
            }
            dynamicLightStateInitialized = false;
            if (model.OffRoad)
            {
                AlignOffRoadLighting(model);
                return;
            }
            bool thrust = currentCarModelIndex == 1;
            baseHeadlightPitch = thrust ? 6.5f : 7.0f;
            baseHeadlightFlareScale = thrust ? new Vector3(0.42f, 0.11f, 1f) : new Vector3(0.34f, 0.14f, 1f);

            // Dual Headlights + wide low-beam fill positioned at exact measured OBJ lamp housings
            float pitch = lastHighBeam ? Mathf.Max(3.5f, baseHeadlightPitch - 4.5f) : (baseHeadlightPitch + 3.5f);
            SetLocalPose(headlightSpotLeft != null ? headlightSpotLeft.transform : null,
                thrust ? new Vector3(-0.66f, 0.58f, 2.26f) : new Vector3(-0.54f, 0.56f, 2.08f),
                Quaternion.Euler(pitch, -2.5f, 0f));
            SetLocalPose(headlightSpotRight != null ? headlightSpotRight.transform : null,
                thrust ? new Vector3(0.66f, 0.58f, 2.26f) : new Vector3(0.54f, 0.56f, 2.08f),
                Quaternion.Euler(pitch, 2.5f, 0f));
            SetLocalPose(headlightLowBeamFill != null ? headlightLowBeamFill.transform : null,
                thrust ? new Vector3(0f, 0.58f, 2.24f) : new Vector3(0f, 0.56f, 2.05f),
                Quaternion.Euler(14f, 0f, 0f));

            // Headlight bloom lens flare discs
            SetLocalPose(headlightFlareLeft,
                thrust ? new Vector3(-0.56f, 0.565f, 2.245f) : new Vector3(-0.52f, 0.540f, 2.050f),
                thrust ? Quaternion.Euler(0f, -8f, 0f) : Quaternion.Euler(-8f, -24f, 0f),
                baseHeadlightFlareScale);
            SetLocalPose(headlightFlareRight,
                thrust ? new Vector3(0.56f, 0.565f, 2.245f) : new Vector3(0.52f, 0.540f, 2.050f),
                thrust ? Quaternion.Euler(0f, 8f, 0f) : Quaternion.Euler(-8f, 24f, 0f),
                baseHeadlightFlareScale);

            // Rear Brake (outward SpotLight) & Reverse lights
            SetLocalPose(rearBrakePointLight != null ? rearBrakePointLight.transform : null,
                thrust ? new Vector3(0f, 0.79f, -2.29f) : new Vector3(0f, 0.66f, -2.23f),
                Quaternion.Euler(14f, 180f, 0f));
            SetLocalPose(reverseSpotLight != null ? reverseSpotLight.transform : null,
                thrust ? new Vector3(0f, 0.78f, -2.27f) : new Vector3(0f, 0.65f, -2.21f),
                Quaternion.Euler(15f, 180f, 0f));
            SetLocalPose(reverseLensLeft,
                thrust ? new Vector3(-0.28f, 0.788f, -2.242f) : new Vector3(-0.24f, 0.656f, -2.185f),
                Quaternion.identity, new Vector3(0.11f, 0.020f, 0.018f));
            SetLocalPose(reverseLensRight,
                thrust ? new Vector3(0.28f, 0.788f, -2.242f) : new Vector3(0.24f, 0.656f, -2.185f),
                Quaternion.identity, new Vector3(0.11f, 0.020f, 0.018f));

            // Front Turn Signals (sculpted flush amber LED strips + glow discs + outward shadowed SpotLights)
            SetLocalPose(turnLensFL,
                thrust ? new Vector3(-0.76f, 0.55f, 2.18f) : new Vector3(-0.66f, 0.52f, 1.89f),
                thrust ? Quaternion.Euler(0f, -10f, 0f) : Quaternion.Euler(-16f, -34f, -14f),
                thrust ? new Vector3(0.165f, 0.024f, 0.020f) : new Vector3(0.155f, 0.024f, 0.022f));
            SetLocalPose(turnLensFR,
                thrust ? new Vector3(0.76f, 0.55f, 2.18f) : new Vector3(0.66f, 0.52f, 1.89f),
                thrust ? Quaternion.Euler(0f, 10f, 0f) : Quaternion.Euler(-16f, 34f, 14f),
                thrust ? new Vector3(0.165f, 0.024f, 0.020f) : new Vector3(0.155f, 0.024f, 0.022f));

            SetLocalPose(turnFlareFL,
                thrust ? new Vector3(-0.765f, 0.552f, 2.195f) : new Vector3(-0.665f, 0.524f, 1.905f),
                thrust ? Quaternion.Euler(0f, -10f, 0f) : Quaternion.Euler(-14f, -34f, 0f),
                thrust ? new Vector3(0.28f, 0.12f, 1f) : new Vector3(0.26f, 0.12f, 1f));
            SetLocalPose(turnFlareFR,
                thrust ? new Vector3(0.765f, 0.552f, 2.195f) : new Vector3(0.665f, 0.524f, 1.905f),
                thrust ? Quaternion.Euler(0f, 10f, 0f) : Quaternion.Euler(-14f, 34f, 0f),
                thrust ? new Vector3(0.28f, 0.12f, 1f) : new Vector3(0.26f, 0.12f, 1f));

            SetLocalPose(turnLightFL != null ? turnLightFL.transform : null,
                thrust ? new Vector3(-0.84f, 0.56f, 2.24f) : new Vector3(-0.74f, 0.53f, 1.94f),
                Quaternion.Euler(16f, -38f, 0f));
            SetLocalPose(turnLightFR != null ? turnLightFR.transform : null,
                thrust ? new Vector3(0.84f, 0.56f, 2.24f) : new Vector3(0.74f, 0.53f, 1.94f),
                Quaternion.Euler(16f, 38f, 0f));

            // Rear Turn Signals
            SetLocalPose(turnLensRL,
                thrust ? new Vector3(-0.84f, 0.790f, -2.19f) : new Vector3(-0.73f, 0.660f, -2.14f),
                thrust ? Quaternion.Euler(0f, 12f, 0f) : Quaternion.Euler(0f, 12f, -12f),
                thrust ? new Vector3(0.175f, 0.026f, 0.020f) : new Vector3(0.165f, 0.028f, 0.022f));
            SetLocalPose(turnLensRR,
                thrust ? new Vector3(0.84f, 0.790f, -2.19f) : new Vector3(0.73f, 0.660f, -2.14f),
                thrust ? Quaternion.Euler(0f, -12f, 0f) : Quaternion.Euler(0f, -12f, 12f),
                thrust ? new Vector3(0.175f, 0.026f, 0.020f) : new Vector3(0.165f, 0.028f, 0.022f));

            SetLocalPose(turnFlareRL,
                thrust ? new Vector3(-0.845f, 0.792f, -2.208f) : new Vector3(-0.736f, 0.662f, -2.158f),
                Quaternion.Euler(0f, 12f, 0f),
                thrust ? new Vector3(0.30f, 0.13f, 1f) : new Vector3(0.28f, 0.13f, 1f));
            SetLocalPose(turnFlareRR,
                thrust ? new Vector3(0.845f, 0.792f, -2.208f) : new Vector3(0.736f, 0.662f, -2.158f),
                Quaternion.Euler(0f, -12f, 0f),
                thrust ? new Vector3(0.30f, 0.13f, 1f) : new Vector3(0.28f, 0.13f, 1f));

            SetLocalPose(turnLightRL != null ? turnLightRL.transform : null,
                thrust ? new Vector3(-0.92f, 0.795f, -2.25f) : new Vector3(-0.81f, 0.66f, -2.20f),
                Quaternion.Euler(16f, -142f, 0f));
            SetLocalPose(turnLightRR != null ? turnLightRR.transform : null,
                thrust ? new Vector3(0.92f, 0.795f, -2.25f) : new Vector3(0.81f, 0.66f, -2.20f),
                Quaternion.Euler(16f, 142f, 0f));
        }

        private void AlignOffRoadLighting(AuroraPlayerCar model)
        {
            bool buggy = model.Asset == "Buggy";
            bool monster = model.Asset == "Monster";
            baseHeadlightPitch = monster ? 11.0f : (buggy ? 7.5f : 9.0f);
            baseHeadlightFlareScale = new Vector3(.28f, .16f, 1f);

            float x = buggy ? .435f : monster ? .795f : .660f;
            float y = buggy ? .805f : monster ? 1.660f : 1.080f;
            float front = buggy ? 1.995f : monster ? 2.725f : 2.185f;
            float rear = buggy ? -2.045f : monster ? -2.578f : -2.085f;
            float tailX = buggy ? .440f : monster ? .920f : .757f;
            float tailY = buggy ? .842f : monster ? 1.655f : 1.075f;

            Vector3 headLeft = new Vector3(-x, y, front + 0.025f);
            Vector3 headRight = new Vector3(x, y, front + 0.025f);
            Quaternion forward = Quaternion.identity;
            Quaternion back = Quaternion.Euler(14f, 180f, 0f);
            float pitch = lastHighBeam ? Mathf.Max(3.5f, baseHeadlightPitch - 4.5f) : (baseHeadlightPitch + 3.5f);

            SetLocalPose(headlightSpotLeft != null ? headlightSpotLeft.transform : null, headLeft, Quaternion.Euler(pitch, -2.5f, 0f));
            SetLocalPose(headlightSpotRight != null ? headlightSpotRight.transform : null, headRight, Quaternion.Euler(pitch, 2.5f, 0f));
            SetLocalPose(headlightLowBeamFill != null ? headlightLowBeamFill.transform : null,
                new Vector3(0f, y, front + 0.01f), Quaternion.Euler(16f, 0f, 0f));
            SetLocalPose(headlightFlareLeft, new Vector3(-x, y, front + 0.015f), forward, baseHeadlightFlareScale);
            SetLocalPose(headlightFlareRight, new Vector3(x, y, front + 0.015f), forward, baseHeadlightFlareScale);

            SetLocalPose(rearBrakePointLight != null ? rearBrakePointLight.transform : null,
                new Vector3(0f, tailY, rear - .08f), back);
            SetLocalPose(reverseSpotLight != null ? reverseSpotLight.transform : null,
                new Vector3(0f, tailY, rear - .02f), Quaternion.Euler(15f, 180f, 0f));

            var reverseSize = new Vector3(.11f, .026f, .027f);
            float revX = buggy ? .365f : tailX;
            float revY = buggy ? .822f : monster ? 1.575f : 1.005f;
            float revZ = buggy ? -2.046f : monster ? -2.580f : -2.088f;
            SetLocalPose(reverseLensLeft, new Vector3(-revX, revY, revZ), Quaternion.Euler(0f, 180f, 0f), reverseSize);
            SetLocalPose(reverseLensRight, new Vector3(revX, revY, revZ), Quaternion.Euler(0f, 180f, 0f), reverseSize);

            Vector3 flPos = buggy ? new Vector3(-0.525f, 0.775f, 1.975f) : monster ? new Vector3(-0.910f, 1.620f, 2.695f) : new Vector3(-0.750f, 0.985f, 2.178f);
            Vector3 frPos = new Vector3(-flPos.x, flPos.y, flPos.z);
            Vector3 rlPos = buggy ? new Vector3(-0.515f, 0.842f, -2.038f) : monster ? new Vector3(-0.920f, 1.725f, -2.572f) : new Vector3(-0.757f, 1.155f, -2.085f);
            Vector3 rrPos = new Vector3(-rlPos.x, rlPos.y, rlPos.z);

            SetSignal(turnLensFL, turnFlareFL, turnLightFL, flPos, forward, Quaternion.Euler(16f, -38f, 0f), new Vector3(-0.06f, 0f, 0.04f));
            SetSignal(turnLensFR, turnFlareFR, turnLightFR, frPos, forward, Quaternion.Euler(16f, 38f, 0f), new Vector3(0.06f, 0f, 0.04f));
            SetSignal(turnLensRL, turnFlareRL, turnLightRL, rlPos, Quaternion.Euler(0f, 180f, 0f), Quaternion.Euler(16f, -142f, 0f), new Vector3(-0.06f, 0f, -0.05f));
            SetSignal(turnLensRR, turnFlareRR, turnLightRR, rrPos, Quaternion.Euler(0f, 180f, 0f), Quaternion.Euler(16f, 142f, 0f), new Vector3(0.06f, 0f, -0.05f));
        }

        private static void SetSignal(Transform lens, Transform flare, Light light, Vector3 position, Quaternion visualRot, Quaternion lightRot, Vector3 lightOffset)
        {
            SetLocalPose(lens, position, visualRot, new Vector3(.158f, .033f, .027f));
            SetLocalPose(flare, position, visualRot, new Vector3(.28f, .12f, 1f));
            SetLocalPose(light != null ? light.transform : null, position + lightOffset, lightRot);
        }

        private void AlignUnderglowAndProbeForModel(AuroraPlayerCar model)
        {
            if (vehicleReflectionProbe != null)
            {
                vehicleReflectionProbe.transform.localPosition = new Vector3(0f, model.ProbeLocalY, 0f);
                vehicleReflectionProbe.nearClipPlane = model.ProbeNearClip;
                probeDirty = true;
            }

            if (underglowRoot != null)
            {
                float rootY = model.OffRoad ? 0.14f + model.RideLift * 0.65f : 0.12f;
                underglowRoot.localPosition = new Vector3(0f, rootY, 0f);
                float spreadX = model.OffRoad ? Mathf.Max(0.52f, model.Track * 0.62f) : 0.52f;
                float spreadZ = model.OffRoad ? Mathf.Max(0.42f, model.Size.z * 0.12f) : 0.42f;
                float range = model.OffRoad ? 1.65f + model.RideLift * 1.15f : 1.65f;
                for (int i = 0; i < underglowLights.Count && i < 4; i++)
                {
                    Light lt = underglowLights[i];
                    if (lt == null) continue;
                    float sx = (i % 2 == 0) ? -spreadX : spreadX;
                    float sz = (i < 2) ? spreadZ : -spreadZ;
                    lt.transform.localPosition = new Vector3(sx, 0.08f, sz);
                    lt.range = range;
                }
            }
        }

        private Light CreateRigSpotLight(string objName, Color color, float range, float spotAngle, float innerSpotAngle, float intensity)
        {
            var go = new GameObject(objName) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(vehicleLightingRig.transform, false);
            var lt = go.AddComponent<Light>();
            lt.type = LightType.Spot;
            lt.color = color;
            lt.range = range;
            lt.spotAngle = spotAngle;
            lt.innerSpotAngle = innerSpotAngle;
            lt.intensity = intensity;
            lt.shadows = LightShadows.None;
            lt.renderMode = LightRenderMode.ForcePixel;
            lt.enabled = false;
            return lt;
        }

        private Transform CreateRigVisual(string objName, Mesh mesh, Material mat)
        {
            var go = new GameObject(objName) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(vehicleLightingRig.transform, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return go.transform;
        }

        private static void SetLocalPose(Transform t, Vector3 pos, Quaternion rot, Vector3? scale = null)
        {
            if (t == null) return;
            t.localPosition = pos;
            t.localRotation = rot;
            if (scale.HasValue) t.localScale = scale.Value;
        }

        private static Material CreateSignalLensMaterial(Shader shader, string matName, Color baseColor)
        {
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.DontSave,
                color = baseColor
            };
            if (mat.HasProperty(ShaderIds.MetallicPropId)) mat.SetFloat(ShaderIds.MetallicPropId, 0.18f);
            if (mat.HasProperty(ShaderIds.GlossinessPropId)) mat.SetFloat(ShaderIds.GlossinessPropId, 0.94f);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor(ShaderIds.EmissionColorPropId, Color.black);
            return mat;
        }

        private Material CreateFlareMaterial(Shader shader, string matName, Color tint)
        {
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.DontSave
            };
            if (mat.HasProperty("_MainTex")) mat.mainTexture = runtimeGlowTexture;
            if (mat.HasProperty(ShaderIds.ColorPropId)) mat.SetColor(ShaderIds.ColorPropId, tint);
            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", tint * 0.5f);
            if (mat.HasProperty(ShaderIds.SrcBlendPropId)) mat.SetInt(ShaderIds.SrcBlendPropId, (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty(ShaderIds.DstBlendPropId)) mat.SetInt(ShaderIds.DstBlendPropId, (int)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty(ShaderIds.ZWritePropId)) mat.SetInt(ShaderIds.ZWritePropId, 0);
            if (mat.HasProperty(ShaderIds.CullPropId)) mat.SetInt(ShaderIds.CullPropId, (int)UnityEngine.Rendering.CullMode.Off);
            mat.renderQueue = 3025;
            return mat;
        }

        private void CleanupVehicleLightingRig()
        {
            if (vehicleLightingRig != null)
            {
                SafeDestroy(vehicleLightingRig);
                vehicleLightingRig = null;
            }
            vehicleReflectionProbe = null;
            probeRenderId = -1;
            headlightSpotLeft = null;
            headlightSpotRight = null;
            headlightLowBeamFill = null;
            rearBrakePointLight = null;
            reverseSpotLight = null;
            turnLightFL = null;
            turnLightFR = null;
            turnLightRL = null;
            turnLightRR = null;
            headlightFlareLeft = null;
            headlightFlareRight = null;
            reverseLensLeft = null;
            reverseLensRight = null;
            turnLensFL = null;
            turnLensFR = null;
            turnLensRL = null;
            turnLensRR = null;
            turnFlareFL = null;
            turnFlareFR = null;
            turnFlareRL = null;
            turnFlareRR = null;

            DestroyRuntimeMaterial(ref matHeadlightFlare);
            DestroyRuntimeMaterial(ref matReverseLens);
            DestroyRuntimeMaterial(ref matTurnLeft);
            DestroyRuntimeMaterial(ref matTurnRight);
            DestroyRuntimeMaterial(ref matTurnFlare);
            if (runtimeLensBarMesh != null) { SafeDestroy(runtimeLensBarMesh); runtimeLensBarMesh = null; }
            if (runtimeFlareQuadMesh != null) { SafeDestroy(runtimeFlareQuadMesh); runtimeFlareQuadMesh = null; }
            if (runtimeGlowTexture != null) { SafeDestroy(runtimeGlowTexture); runtimeGlowTexture = null; }
        }

        private static Texture2D BuildLightGlowTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Tex_Underbody_LampGlow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            Color[] pixels = new Color[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float core = Mathf.Exp(-dist * dist * 6.5f);
                    float halo = Mathf.Pow(Mathf.Clamp01(1f - dist), 2.4f) * 0.55f;
                    float a = Mathf.Clamp01(core + halo);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private static Mesh BuildDoubleSidedQuadMesh()
        {
            var mesh = new Mesh { name = "Mesh_Underbody_GlowQuad", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f)
            });
            mesh.SetNormals(new[]
            {
                Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
                Vector3.back, Vector3.back, Vector3.back, Vector3.back
            });
            mesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f)
            });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6 }, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildRoundedLampBarMesh()
        {
            // Unit-sized smooth rounded pill/bar mesh scaled per corner for sleek automotive LED signal strips
            const int lonSegs = 12;
            const int latSegs = 8;
            var verts = new List<Vector3>((lonSegs + 1) * (latSegs + 1));
            var norms = new List<Vector3>((lonSegs + 1) * (latSegs + 1));
            var uvs = new List<Vector2>((lonSegs + 1) * (latSegs + 1));
            var tris = new List<int>(lonSegs * latSegs * 6);

            for (int lat = 0; lat <= latSegs; lat++)
            {
                float v = lat / (float)latSegs;
                float theta = v * Mathf.PI;
                float sinT = Mathf.Sin(theta);
                float cosT = Mathf.Cos(theta);
                for (int lon = 0; lon <= lonSegs; lon++)
                {
                    float u = lon / (float)lonSegs;
                    float phi = u * Mathf.PI * 2f;
                    float x = sinT * Mathf.Cos(phi);
                    float y = cosT;
                    float z = sinT * Mathf.Sin(phi);
                    // Superellipsoid shaping for crisp sleek LED light-bar profile
                    Vector3 p = new Vector3(
                        Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.65f) * 0.5f,
                        Mathf.Sign(y) * Mathf.Pow(Mathf.Abs(y), 0.72f) * 0.5f,
                        Mathf.Sign(z) * Mathf.Pow(Mathf.Abs(z), 0.72f) * 0.5f);
                    verts.Add(p);
                    norms.Add(new Vector3(x, y, z).normalized);
                    uvs.Add(new Vector2(u, v));
                }
            }
            int stride = lonSegs + 1;
            for (int lat = 0; lat < latSegs; lat++)
            {
                for (int lon = 0; lon < lonSegs; lon++)
                {
                    int a = lat * stride + lon;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }
            var mesh = new Mesh { name = "Mesh_Underbody_SignalBar", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public void ApplyUnderglow(int index)
        {
            currentUnderglowIndex = Mathf.Clamp(index, 0, UnderglowColors.Length - 1);
            bool enableGlow = (currentUnderglowIndex > 0);
            Color glowCol = UnderglowColors[currentUnderglowIndex];

            foreach (var lt in underglowLights)
            {
                if (lt != null)
                {
                    lt.enabled = enableGlow;
                    if (enableGlow)
                    {
                        lt.color = glowCol;
                        lt.intensity = .55f;
                    }
                }
            }

            SaveCustomizationPreferences();
        }

        private void SaveCustomizationPreferences()
        {
            if (suppressPreferenceSave) return;
            PlayerPrefs.SetInt("Metropolis_CarModel_Idx", currentCarModelIndex);
            PlayerPrefs.SetInt(CustomizationKey(currentCarModelIndex, "Color"), currentColorIndex);
            PlayerPrefs.SetInt(CustomizationKey(currentCarModelIndex, "Finish"), currentFinishIndex);
            PlayerPrefs.SetInt(CustomizationKey(currentCarModelIndex, "Wheel"), currentWheelIndex);
            PlayerPrefs.SetInt(CustomizationKey(currentCarModelIndex, "Caliper"), currentCaliperIndex);
            PlayerPrefs.SetInt(CustomizationKey(currentCarModelIndex, "Tint"), currentTintIndex);
            PlayerPrefs.SetInt(CustomizationKey(currentCarModelIndex, "Glow"), currentUnderglowIndex);
            PlayerPrefs.Save();
        }

        private void LoadCustomizationPreferences()
        {
            currentCarModelIndex = Mathf.Clamp(PlayerPrefs.GetInt("Metropolis_CarModel_Idx", 0), 0, CarModelNames.Length - 1);
            LoadModelCustomization(currentCarModelIndex);
        }

        private void LoadModelCustomization(int model)
        {
            currentColorIndex = ReadCustomization(model, "Color", AuroraPlayerCars.Get(model).DefaultColor, ColorPresets.Length);
            currentFinishIndex = ReadCustomization(model, "Finish", 0, FinishNames.Length);
            currentWheelIndex = ReadCustomization(model, "Wheel", model < 2 ? 0 : 1, WheelColorNames.Length);
            currentCaliperIndex = ReadCustomization(model, "Caliper", 0, CaliperNames.Length);
            currentTintIndex = ReadCustomization(model, "Tint", 0, WindowTintNames.Length);
            currentUnderglowIndex = ReadCustomization(model, "Glow", model < 2 ? 1 : 0, UnderglowColors.Length);
        }

        private static string CustomizationKey(int model, string option) =>
            $"Aurora_{AuroraPlayerCars.Get(model).Asset}_{option}";

        private static int ReadCustomization(int model, string option, int fallback, int count)
        {
            if (model < 2)
                fallback = PlayerPrefs.GetInt($"Metropolis_Car{option}_Idx", fallback);
            return Mathf.Clamp(PlayerPrefs.GetInt(CustomizationKey(model, option), fallback), 0, count - 1);
        }
    }
}
