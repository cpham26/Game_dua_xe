#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.EditorTools
{
    /// <summary>
    /// Configures PBR character textures (including Cutout alpha-card hair/brows/lashes)
    /// and binds Albedo, Normal, and Metallic/Smoothness maps onto Aurora drivers and street NPCs.
    /// </summary>
    public sealed class AuroraCharacterImporter : AssetPostprocessor
    {
#pragma warning disable CS0649 // Populated via UnityEngine.JsonUtility.FromJson
        [Serializable]
        private sealed class ManifestWrapper
        {
            public ManifestEntry[] materials;
        }

        [Serializable]
        private sealed class ManifestEntry
        {
            public string name;
            public string albedo;
            public string normal;
            public string mode;
            public float cutoff;
            public float[] color;
            public float metallic;
            public float smoothness;
            public float bumpScale;
        }
#pragma warning restore CS0649

        private const string CharacterRoot = "Assets/04_NhanVat/";
        private const string TextureRoot = "Assets/04_NhanVat/Textures/";
        private const string ManifestPath = TextureRoot + "aurora_material_map.json";
        private const string StreetNpcRoot = "Assets/04_NhanVat/Resources/AuroraStreetNPCs/";

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int BumpScaleId = Shader.PropertyToID("_BumpScale");
        private static readonly int MetallicGlossMapId = Shader.PropertyToID("_MetallicGlossMap");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
        private static readonly int GlossMapScaleId = Shader.PropertyToID("_GlossMapScale");
        private static readonly int ModeId = Shader.PropertyToID("_Mode");
        private static readonly int CutoffId = Shader.PropertyToID("_Cutoff");

        private static Dictionary<string, ManifestEntry> manifestCache;

        public override uint GetVersion() => 4;
        public override int GetPostprocessOrder() => 50;

        private static Dictionary<string, ManifestEntry> GetManifest()
        {
            if (manifestCache != null) return manifestCache;
            var map = new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
            if (File.Exists(ManifestPath))
            {
                try
                {
                    string json = File.ReadAllText(ManifestPath);
                    var wrapper = JsonUtility.FromJson<ManifestWrapper>(json);
                    if (wrapper?.materials != null)
                    {
                        foreach (var entry in wrapper.materials)
                        {
                            if (entry != null && !string.IsNullOrEmpty(entry.name))
                                map[entry.name] = entry;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("Failed to parse Aurora character material manifest: " + ex.Message);
                }
            }
            manifestCache = map;
            return manifestCache;
        }

        private static int ResolveMaxTextureSize(string lowerPath)
        {
            if (lowerPath.Contains("_brow") || lowerPath.Contains("eyebrow") ||
                lowerPath.Contains("_lash") || lowerPath.Contains("eyelash") ||
                lowerPath.Contains("_eye_") || lowerPath.Contains("eye_") ||
                lowerPath.Contains("shoe") || lowerPath.Contains("boot") || lowerPath.Contains("flats") ||
                lowerPath.Contains("glasses") || lowerPath.Contains("opticals") || lowerPath.Contains("_acc"))
            {
                return 512;
            }
            return 1024;
        }

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(TextureRoot, StringComparison.Ordinal)) return;
            var importer = (TextureImporter)assetImporter;
            importer.mipmapEnabled = true;
            importer.anisoLevel = 4;

            string lower = assetPath.ToLowerInvariant();
            importer.maxTextureSize = ResolveMaxTextureSize(lower);
            if (assetPath.EndsWith("_Normal.png", StringComparison.Ordinal))
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
                importer.alphaIsTransparency = false;
            }
            else if (assetPath.EndsWith("_MetSmooth.png", StringComparison.Ordinal))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaIsTransparency = false;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
            }
            else
            {
                bool hasAlpha = lower.Contains("_hair") || lower.Contains("_brow") || lower.Contains("_lash") ||
                                lower.Contains("eyebrow") || lower.Contains("eyelash");
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaIsTransparency = hasAlpha;
            }
        }

        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(StreetNpcRoot, StringComparison.Ordinal)) return;
            var importer = (ModelImporter)assetImporter;
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.importAnimation = false;
            importer.generateMeshLods = true;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.useSRGBMaterialColor = true;
        }

        private void OnPostprocessMaterial(Material material) => ApplyCharacterMaterial(material);

        private void OnPreprocessMaterialDescription(MaterialDescription description, Material material, AnimationClip[] materialAnimation)
            => ApplyCharacterMaterial(material);

        private void ApplyCharacterMaterial(Material material)
        {
            if (material == null || !assetPath.StartsWith(CharacterRoot, StringComparison.Ordinal)) return;
            if (material.shader == null || !material.shader.name.Equals("Standard", StringComparison.Ordinal))
            {
                var standard = Shader.Find("Standard");
                if (standard != null) material.shader = standard;
            }

            string name = material.name;
            if (name.StartsWith("AuroraPBR_", StringComparison.Ordinal))
            {
                if (context != null && File.Exists(ManifestPath)) context.DependsOnSourceAsset(ManifestPath);
                var map = GetManifest();
                if (map.TryGetValue(name, out ManifestEntry entry))
                {
                    BindManifestEntry(material, entry);
                    return;
                }
            }

            if (name.StartsWith("AuroraMat_SkinFace_", StringComparison.Ordinal))
            {
                BindTriplet(material, "SkinFace_" + name.Substring("AuroraMat_SkinFace_".Length), Vector2.one, bumpScale: 0.45f);
                SetPbr(material, new Color(0.95f, 0.94f, 0.93f, 1f), metallic: 0f, smoothness: 0.50f, mapScale: 0.68f);
            }
            else if (name.StartsWith("AuroraMat_SkinBody_", StringComparison.Ordinal))
            {
                BindTriplet(material, "SkinBody_" + name.Substring("AuroraMat_SkinBody_".Length), Vector2.one, bumpScale: 0.42f);
                SetPbr(material, new Color(0.95f, 0.94f, 0.93f, 1f), metallic: 0f, smoothness: 0.50f, mapScale: 0.68f);
            }
            else if (name.StartsWith("AuroraMat_Eye_", StringComparison.Ordinal))
            {
                BindTriplet(material, "Eye_" + name.Substring("AuroraMat_Eye_".Length), Vector2.one, bumpScale: 0.25f);
                SetPbr(material, new Color(0.98f, 0.98f, 0.98f, 1f), metallic: 0f, smoothness: 0.78f, mapScale: 0.80f);
            }
            else if (name.StartsWith("AuroraMat_HairBrow_", StringComparison.Ordinal))
            {
                BindTriplet(material, "Hair_" + name.Substring("AuroraMat_HairBrow_".Length), Vector2.one, bumpScale: 0.60f);
                SetPbr(material, new Color(0.96f, 0.96f, 0.96f, 1f), metallic: 0f, smoothness: 0.46f, mapScale: 0.60f);
            }
            else if (name.StartsWith("AuroraMat_HairLash_", StringComparison.Ordinal))
            {
                SetPbr(material, ParseHex(name.Substring("AuroraMat_HairLash_".Length), new Color(0.10f, 0.08f, 0.08f, 1f)), metallic: 0f, smoothness: 0.28f, mapScale: 0.28f);
            }
            else if (name.StartsWith("AuroraMat_Hair_", StringComparison.Ordinal))
            {
                BindTriplet(material, "Hair_" + name.Substring("AuroraMat_Hair_".Length), Vector2.one, bumpScale: 0.70f);
                SetPbr(material, new Color(0.96f, 0.96f, 0.96f, 1f), metallic: 0f, smoothness: 0.50f, mapScale: 0.65f);
            }
            else if (name.StartsWith("AuroraCloth_", StringComparison.Ordinal))
            {
                ParseKindAndHex(name.Substring("AuroraCloth_".Length), out string fabric, out Color tint);
                BindTriplet(material, "Fabric_" + fabric, new Vector2(2.4f, 2.4f), bumpScale: 0.75f);
                SetPbr(material, tint, metallic: 0f, smoothness: 0.26f, mapScale: 0.70f);
            }
            else if (name.StartsWith("AuroraShoe_", StringComparison.Ordinal))
            {
                ParseKindAndHex(name.Substring("AuroraShoe_".Length), out string kind, out Color tint);
                BindTriplet(material, "Fabric_" + kind, new Vector2(3.0f, 3.0f), bumpScale: 0.70f);
                SetPbr(material, tint, metallic: 0f, smoothness: 0.46f, mapScale: 0.80f);
            }
            else if (name.StartsWith("AuroraAcc_", StringComparison.Ordinal))
            {
                ParseKindAndHex(name.Substring("AuroraAcc_".Length), out string kind, out Color tint);
                if (kind == "metal" || kind == "gold")
                    SetPbr(material, tint, metallic: 0.80f, smoothness: 0.72f, mapScale: 0.72f);
                else if (kind == "lens" || kind == "sunlens")
                    SetPbr(material, tint, metallic: 0.12f, smoothness: 0.86f, mapScale: 0.86f);
                else if (kind == "leather")
                {
                    BindTriplet(material, "Fabric_leather", new Vector2(2.2f, 2.2f), bumpScale: 0.70f);
                    SetPbr(material, tint, metallic: 0f, smoothness: 0.42f, mapScale: 0.78f);
                }
                else
                    SetPbr(material, tint, metallic: kind == "reflective" ? 0.25f : 0f, smoothness: 0.45f, mapScale: 0.45f);
            }
        }

        private void BindManifestEntry(Material material, ManifestEntry entry)
        {
            if (!string.IsNullOrEmpty(entry.albedo))
            {
                string albedoPath = TextureRoot + entry.albedo;
                if (context != null && File.Exists(albedoPath)) context.DependsOnSourceAsset(albedoPath);
                var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
                if (albedo != null && material.HasProperty(MainTexId))
                {
                    material.SetTexture(MainTexId, albedo);
                    material.SetTextureScale(MainTexId, Vector2.one);
                }
            }
            if (!string.IsNullOrEmpty(entry.normal))
            {
                string normalPath = TextureRoot + entry.normal;
                if (context != null && File.Exists(normalPath)) context.DependsOnSourceAsset(normalPath);
                var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
                if (normal != null && material.HasProperty(BumpMapId))
                {
                    material.SetTexture(BumpMapId, normal);
                    material.SetTextureScale(BumpMapId, Vector2.one);
                    if (material.HasProperty(BumpScaleId)) material.SetFloat(BumpScaleId, entry.bumpScale > 0f ? entry.bumpScale : 0.65f);
                    material.EnableKeyword("_NORMALMAP");
                }
            }

            Color col = (entry.color != null && entry.color.Length >= 3)
                ? new Color(entry.color[0], entry.color[1], entry.color[2], entry.color.Length >= 4 ? entry.color[3] : 1f)
                : new Color(0.95f, 0.95f, 0.95f, 1f);
            SetPbr(material, col, entry.metallic, entry.smoothness, entry.smoothness);

            if (string.Equals(entry.mode, "cutout", StringComparison.OrdinalIgnoreCase))
            {
                if (material.HasProperty(ModeId)) material.SetFloat(ModeId, 1f);
                if (material.HasProperty(CutoffId)) material.SetFloat(CutoffId, entry.cutoff > 0f ? entry.cutoff : 0.38f);
                material.SetOverrideTag("RenderType", "TransparentCutout");
                material.SetInt("_SrcBlend", (int)BlendMode.One);
                material.SetInt("_DstBlend", (int)BlendMode.Zero);
                material.SetInt("_ZWrite", 1);
                material.EnableKeyword("_ALPHATEST_ON");
                material.DisableKeyword("_ALPHABLEND_ON");
                material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                material.renderQueue = (int)RenderQueue.AlphaTest;
            }
            else
            {
                if (material.HasProperty(ModeId)) material.SetFloat(ModeId, 0f);
                material.SetOverrideTag("RenderType", "");
                material.SetInt("_SrcBlend", (int)BlendMode.One);
                material.SetInt("_DstBlend", (int)BlendMode.Zero);
                material.SetInt("_ZWrite", 1);
                material.DisableKeyword("_ALPHATEST_ON");
                material.DisableKeyword("_ALPHABLEND_ON");
                material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                material.renderQueue = -1;
            }
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            bool touchedTextures = false;
            for (int i = 0; i < importedAssets.Length; i++)
            {
                if (importedAssets[i].StartsWith(TextureRoot, StringComparison.Ordinal))
                {
                    touchedTextures = true;
                    break;
                }
            }
            if (!touchedTextures) return;
            manifestCache = null;

            string[] fbxGuids = AssetDatabase.FindAssets("t:Model", new[] { "Assets/04_NhanVat" });
            var pendingReimport = new List<string>();
            foreach (string guid in fbxGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) continue;
                var objects = AssetDatabase.LoadAllAssetsAtPath(path);
                bool needsRebind = false;
                for (int i = 0; i < objects.Length; i++)
                {
                    if (objects[i] is Material mat &&
                        (mat.name.StartsWith("AuroraMat_SkinFace_", StringComparison.Ordinal) ||
                         mat.name.StartsWith("AuroraPBR_Skin_", StringComparison.Ordinal)) &&
                        mat.GetTexture(MainTexId) == null)
                    {
                        needsRebind = true;
                        break;
                    }
                }
                if (needsRebind) pendingReimport.Add(path);
            }
            foreach (string path in pendingReimport)
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
        }

        private void BindTriplet(Material material, string texturePrefix, Vector2 tiling, float bumpScale)
        {
            string albedoPath = TextureRoot + texturePrefix + "_Albedo.png";
            string normalPath = TextureRoot + texturePrefix + "_Normal.png";
            string metPath = TextureRoot + texturePrefix + "_MetSmooth.png";
            if (context != null)
            {
                if (File.Exists(albedoPath)) context.DependsOnSourceAsset(albedoPath);
                if (File.Exists(normalPath)) context.DependsOnSourceAsset(normalPath);
                if (File.Exists(metPath)) context.DependsOnSourceAsset(metPath);
            }

            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(albedoPath);
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
            var metSmooth = AssetDatabase.LoadAssetAtPath<Texture2D>(metPath);

            if (albedo != null && material.HasProperty(MainTexId))
            {
                material.SetTexture(MainTexId, albedo);
                material.SetTextureScale(MainTexId, tiling);
            }
            if (normal != null && material.HasProperty(BumpMapId))
            {
                material.SetTexture(BumpMapId, normal);
                material.SetTextureScale(BumpMapId, tiling);
                if (material.HasProperty(BumpScaleId)) material.SetFloat(BumpScaleId, bumpScale);
                material.EnableKeyword("_NORMALMAP");
            }
            if (metSmooth != null && material.HasProperty(MetallicGlossMapId))
            {
                material.SetTexture(MetallicGlossMapId, metSmooth);
                material.SetTextureScale(MetallicGlossMapId, tiling);
                material.EnableKeyword("_METALLICGLOSSMAP");
            }
        }

        private static void SetPbr(Material material, Color color, float metallic, float smoothness, float mapScale)
        {
            if (material.HasProperty(ColorId)) material.SetColor(ColorId, color);
            if (material.HasProperty(MetallicId)) material.SetFloat(MetallicId, metallic);
            if (material.HasProperty(GlossinessId)) material.SetFloat(GlossinessId, smoothness);
            if (material.HasProperty(GlossMapScaleId)) material.SetFloat(GlossMapScaleId, mapScale);
        }

        private static void ParseKindAndHex(string suffix, out string kind, out Color color)
        {
            int sep = suffix.LastIndexOf('_');
            if (sep <= 0 || sep + 1 >= suffix.Length)
            {
                kind = suffix;
                color = Color.white;
                return;
            }
            kind = suffix.Substring(0, sep);
            color = ParseHex(suffix.Substring(sep + 1), Color.white);
        }

        private static Color ParseHex(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length < 6) return fallback;
            if (!byte.TryParse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)) return fallback;
            if (!byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)) return fallback;
            if (!byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b)) return fallback;
            return new Color32(r, g, b, 255);
        }
    }
}
#endif
