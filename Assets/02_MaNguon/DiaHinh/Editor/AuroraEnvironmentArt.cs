using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.EditorTools
{
    // Shared materials are bound during import so every existing prefab instance uses
    // the new PBR maps. Source FBX GUIDs and mesh/hierarchy names are preserved.
    internal sealed class AuroraEnvironmentArtImporter : AssetPostprocessor
    {
        public override uint GetVersion() => 2;

        private Material OnAssignMaterialModel(Material source, Renderer renderer)
        {
            if (!AuroraEnvironmentArt.IsSceneryPath(assetPath) || !source.name.StartsWith("AR_", StringComparison.Ordinal)) return null;
            return AssetDatabase.LoadAssetAtPath<Material>(AuroraEnvironmentArt.Materials + "/" + source.name + ".mat");
        }

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(AuroraEnvironmentArt.Textures + "/", StringComparison.Ordinal)) return;
            var texture = (TextureImporter)assetImporter;
            texture.maxTextureSize = 2048;
            texture.mipmapEnabled = true;
            texture.anisoLevel = 8;
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.textureCompression = TextureImporterCompression.CompressedHQ;
            texture.sRGBTexture = assetPath.EndsWith("_BaseColor.png", StringComparison.Ordinal);
            if (assetPath.EndsWith("_Normal.png", StringComparison.Ordinal) || assetPath.EndsWith("_Normal.jpg", StringComparison.Ordinal)) texture.textureType = TextureImporterType.NormalMap;
        }
    }

    public static class AuroraEnvironmentArt
    {
        internal const string Materials = "Assets/07_VatLieu/AuroraEnvironmentRealism";
        internal const string Textures = "Assets/05_DiaHinh/Realism/Textures";
        private const string ManifestPath = "Assets/05_DiaHinh/Realism/Manifest.json";
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";
        private const string Review = "Art/AuroraIsland/Realism-Review";

#pragma warning disable CS0649 // Populated via UnityEngine.JsonUtility.FromJson
        [Serializable] private sealed class ModelRow { public string id, file, destination, sha256, oldSha256; public int triangles; }
        [Serializable] private sealed class MaterialRow
        {
            public string key, sourceName, legacyName, kind, albedo, normal, mask;
            public float[] color;
            public float metallic, roughness, emission, tileMetres;
        }
        [Serializable] private sealed class Manifest { public ModelRow[] models; public MaterialRow[] materials; public int schemaVersion; }
#pragma warning restore CS0649

        internal static bool IsSceneryPath(string path) =>
            path.StartsWith(AuroraIslandAuthoring.ArtFolder + "/", StringComparison.Ordinal) ||
            path.StartsWith(AuroraAirportImporter.Folder + "/Models/", StringComparison.Ordinal);

        internal static bool IsRealismMaterial(Material material) => material &&
            AssetDatabase.GetAssetPath(material).StartsWith(Materials + "/", StringComparison.Ordinal);

        [MenuItem("Tools/Aurora Island/Cài bộ cảnh quan chân thực")]
        public static void InstallPrepared()
        {
            Install();
            Debug.Log("Aurora: installed the Blender environment library and verified the saved island scene.");
        }

        public static void RunBatch()
        {
            try { Install(); EditorApplication.Exit(0); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        public static void VerifyBatch()
        {
            try
            {
                var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                string report = Verify(manifest, scene, 0);
                var expected = new HashSet<string>(manifest.models.Select(m => m.destination));
                int colliders = 0, probes = 0;
                foreach (var root in scene.GetRootGameObjects())
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (!filter.sharedMesh || !expected.Contains(AssetDatabase.GetAssetPath(filter.sharedMesh))) continue;
                    var beforePath = Review + "/Before-Integration/" + AssetDatabase.GetAssetPath(filter.sharedMesh) + ".meta";
                    string currentMeta = AssetDatabase.GetAssetPath(filter.sharedMesh) + ".meta";
                    if (File.Exists(beforePath))
                    {
                        string Guid(string file) => File.ReadLines(file).First(line => line.StartsWith("guid:", StringComparison.Ordinal));
                        if (Guid(beforePath) != Guid(currentMeta)) throw new InvalidOperationException("Scenery GUID changed: " + currentMeta);
                    }
                    if (!filter.TryGetComponent<MeshCollider>(out var collider)) continue;
                    colliders++;
                    // A direct collider ray verifies PhysX cooking on actual upgraded geometry.
                    var b = collider.bounds;
                    bool hit = false;
                    foreach (var direction in new[] { Vector3.down, Vector3.up, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
                    {
                        Vector3 origin = b.center - direction * (b.extents.magnitude + 2);
                        hit |= collider.Raycast(new Ray(origin, direction), out _, b.size.magnitude + 4);
                    }
                    if (hit) probes++;
                }
                if (colliders < 100 || probes < colliders * .8f) throw new InvalidOperationException($"Scenery collision probes failed: {probes}/{colliders}");
                report += $"Saved-scene collider checks: {probes}/{colliders}\n";
                File.WriteAllText(Review + "/Unity-SavedScene-Verification.txt", report, Encoding.UTF8);
                Debug.Log(report);
                EditorApplication.Exit(0);
            }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        private static string Hash(string path)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }

        private static void Backup(string path)
        {
            if (!File.Exists(path)) return;
            string destination = Review + "/Before-Integration/" + path;
            if (File.Exists(destination)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.Copy(path, destination);
        }

        private static void Install()
        {
            string stage = Review + "/Unity-Ready";
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(stage + "/Manifest.json"));
            if (manifest?.models?.Length != 68 || manifest.materials == null) throw new InvalidDataException("Incomplete scenery staging manifest.");
            foreach (var row in manifest.models)
            {
                if (!IsSceneryPath(row.destination) || !row.destination.EndsWith(".fbx", StringComparison.Ordinal)) throw new InvalidDataException(row.destination);
                if (Hash(stage + "/Models/" + row.file) != row.sha256) throw new InvalidDataException("Staged model changed: " + row.id);
                string current = Hash(row.destination);
                if (current != row.oldSha256 && current != row.sha256) throw new InvalidOperationException("Model edited since staging: " + row.destination);
                Backup(row.destination);
                Backup(row.destination + ".meta");
            }
            Backup(ScenePath);
            Directory.CreateDirectory(Textures);
            Directory.CreateDirectory(Materials);
            var textureFiles = new HashSet<string>(manifest.materials.SelectMany(m => new[] { m.albedo, m.normal, m.mask }).Where(f => !string.IsNullOrEmpty(f)));
            foreach (string file in textureFiles) File.Copy(stage + "/Textures/" + file, Textures + "/" + file, true);
            File.Copy(stage + "/Manifest.json", ManifestPath, true);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var row in manifest.materials) CreateMaterial(row);
            AssetDatabase.SaveAssets();
            AssetDatabase.StartAssetEditing();
            try { foreach (var row in manifest.models) File.Copy(stage + "/Models/" + row.file, row.destination, true); }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            foreach (var row in manifest.models)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(row.destination);
                if (!model || model.GetComponentsInChildren<MeshFilter>(true).Length == 0) throw new InvalidOperationException("Model import failed: " + row.id);
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                    if (r.sharedMaterials.Any(m => !IsRealismMaterial(m))) throw new InvalidOperationException("Unbound PBR material: " + row.id + "/" + r.name);
            }
            string airportPrefab = "Assets/05_DiaHinh/AuroraAirport/Prefabs/Aurora_Airport.prefab";
            Backup(airportPrefab);
            if (File.Exists(airportPrefab))
            {
                var contents = PrefabUtility.LoadPrefabContents(airportPrefab);
                try { Rebind(contents); PrefabUtility.SaveAsPrefabAsset(contents, airportPrefab); }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
            }
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            int changed = 0;
            foreach (var root in scene.GetRootGameObjects()) changed += Rebind(root);
            Physics.SyncTransforms();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save upgraded Aurora island.");
            var report = Verify(manifest, scene, changed);
            File.WriteAllText(Review + "/Unity-Integration-Report.txt", report, Encoding.UTF8);
            Capture(scene, manifest);
            CaptureCatalogue(manifest);
            AssetDatabase.SaveAssets();
        }

        private static void CreateMaterial(MaterialRow row)
        {
            string path = Materials + "/" + row.sourceName + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find(row.kind == "leaf" || row.kind == "needle" ? "Aurora/Environment/Foliage" : "Standard");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("Unsupported scenery shader: " + row.key);
            if (!mat) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = shader;
            // Preserve names used by the weather, street-lamp and traffic-signal systems.
            mat.name = row.legacyName;
            var color = new Color(row.color[0], row.color[1], row.color[2], 1);
            mat.color = color;
            mat.SetFloat("_Metallic", row.metallic);
            mat.SetFloat("_Glossiness", 1 - row.roughness);
            mat.enableInstancing = true;
            if (!string.IsNullOrEmpty(row.albedo))
            {
                mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Textures + "/" + row.albedo);
                mat.color = Color.white;
                float tiling = 1 / Mathf.Max(.01f, row.tileMetres);
                mat.mainTextureScale = Vector2.one * tiling;
                mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Textures + "/" + row.normal));
                mat.SetTextureScale("_BumpMap", Vector2.one * tiling);
                ApplySurfaceCavity(mat, row.normal);
                mat.SetFloat("_BumpScale", row.kind == "plaster" ? .5f : .72f);
                mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Textures + "/" + row.mask));
                mat.SetTextureScale("_MetallicGlossMap", Vector2.one * tiling);
                if (!string.IsNullOrEmpty(row.normal)) mat.EnableKeyword("_NORMALMAP");
                if (!string.IsNullOrEmpty(row.mask)) mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            if (row.kind == "glass" || row.kind == "water")
            {
                mat.SetFloat("_Mode", 3);
                mat.SetInt("_SrcBlend", (int)BlendMode.One);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = (int)RenderQueue.Transparent;
                mat.color = row.kind == "glass" ? new Color(.68f, .78f, .8f, .28f) : new Color(.17f, .46f, .46f, .7f);
                mat.SetFloat("_Metallic", 0);
                mat.SetFloat("_Glossiness", row.kind == "glass" ? .91f : .87f);
            }
            if (row.emission > 0 && mat.HasProperty("_EmissionColor"))
            {
                mat.SetColor("_EmissionColor", color * row.emission);
                mat.EnableKeyword("_EMISSION");
            }
            EditorUtility.SetDirty(mat);
        }

        internal static bool ApplySurfaceCavity(Material material, string normalFile)
        {
            if (string.IsNullOrEmpty(normalFile) || !normalFile.EndsWith("_Normal.jpg", StringComparison.Ordinal) ||
                !material.HasProperty("_OcclusionMap")) return false;
            string file = normalFile.Replace("_Normal.jpg", "_Cavity.png");
            var cavity = AssetDatabase.LoadAssetAtPath<Texture2D>(Textures + "/" + file);
            if (!cavity) return false;
            material.SetTexture("_OcclusionMap", cavity);
            material.SetTextureScale("_OcclusionMap", material.mainTextureScale);
            material.SetFloat("_OcclusionStrength", .68f);
            return true;
        }

        private static int Rebind(GameObject root)
        {
            int changed = 0;
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var original = PrefabUtility.GetCorrespondingObjectFromOriginalSource(filter);
                if (!original || !original.sharedMesh || !IsSceneryPath(AssetDatabase.GetAssetPath(original.sharedMesh))) continue;
                var canonical = original.GetComponent<Renderer>();
                var renderer = filter.GetComponent<Renderer>();
                if (!renderer || !canonical || !canonical.sharedMaterials.All(IsRealismMaterial)) continue;
                filter.sharedMesh = original.sharedMesh;
                renderer.sharedMaterials = canonical.sharedMaterials;
                if (filter.TryGetComponent<MeshCollider>(out var collider)) collider.sharedMesh = filter.sharedMesh;
                EditorUtility.SetDirty(filter);
                EditorUtility.SetDirty(renderer);
                changed++;
            }
            return changed;
        }

        private static string Verify(Manifest manifest, Scene scene, int changed)
        {
            var report = new StringBuilder("Aurora environment integration\n");
            report.AppendLine("Models: " + manifest.models.Length);
            report.AppendLine("Shared PBR materials: " + manifest.materials.Length);
            report.AppendLine("Rebound scene renderers: " + changed);
            var expected = new HashSet<string>(manifest.models.Select(r => r.destination));
            int instances = 0;
            foreach (var root in scene.GetRootGameObjects())
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh) throw new InvalidOperationException("Missing saved-scene mesh: " + filter.name);
                if (!expected.Contains(AssetDatabase.GetAssetPath(filter.sharedMesh))) continue;
                instances++;
                var r = filter.GetComponent<Renderer>();
                if (!r || r.sharedMaterials.Any(m => !m || !m.shader || !m.shader.isSupported)) throw new InvalidOperationException("Invalid scenery renderer: " + filter.name);
                if (r.sharedMaterials.Length != filter.sharedMesh.subMeshCount) throw new InvalidOperationException("Material/submesh mismatch: " + filter.name);
                if (!r.sharedMaterials.All(IsRealismMaterial)) throw new InvalidOperationException("Old scenery material remains: " + filter.name);
                if (filter.TryGetComponent<MeshCollider>(out var collider) && collider.sharedMesh != filter.sharedMesh) throw new InvalidOperationException("Stale collider: " + filter.name);
            }
            if (instances < 1000) throw new InvalidOperationException("Too few installed scenery instances: " + instances);
            report.AppendLine("Installed scene instances: " + instances);
            foreach (var row in manifest.models) report.AppendLine(row.id + ": " + Hash(row.destination));
            report.AppendLine("Outcome: PASS");
            return report.ToString();
        }

        private static void Capture(Scene scene, Manifest manifest)
        {
            string directory = Review + "/Unity-Preview";
            Directory.CreateDirectory(directory);
            var host = new GameObject("Temporary scenery review camera") { hideFlags = HideFlags.HideAndDontSave };
            var camera = host.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.fieldOfView = 60;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 1800;
            camera.allowHDR = true;
            camera.useOcclusionCulling = false;
            try
            {
                var routes = AuroraIslandPlan.Routes();
                var town = routes.Where(r => r.Walkway).OrderBy(r => Vector2.Distance(new Vector2(r.At(r.Distance * .5f, out _).x, r.At(r.Distance * .5f, out _).z), new Vector2(2620, -210))).First();
                Shot("01-Pho-ven-vinh.png", town, town.FindExactStation(new Vector2(2620, -210)) / town.Distance);
                Shot("02-Deo-rung-thong.png", routes.First(r => r.Kind == AuroraIslandPlan.Surface.Dirt), .42f);
                Shot("03-Truong-dua.png", routes.First(r => r.Kind == AuroraIslandPlan.Surface.Pit), .45f);
            }
            finally { UnityEngine.Object.DestroyImmediate(host); }

            void Shot(string name, AuroraIslandPlan.Route route, float fraction)
            {
                Vector3 point = route.At(route.Distance * fraction, out var right);
                Vector3 forward = Vector3.Cross(right, Vector3.up).normalized;
                camera.transform.position = point - forward * 22 + right * 5 + Vector3.up * 3;
                camera.transform.LookAt(point + forward * 30 + Vector3.up * 4);
                var rt = RenderTexture.GetTemporary(1600, 1000, 24, RenderTextureFormat.ARGB32);
                var previous = RenderTexture.active;
                var image = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
                try
                {
                    camera.targetTexture = rt;
                    camera.Render();
                    RenderTexture.active = rt;
                    image.ReadPixels(new Rect(0, 0, 1600, 1000), 0, 0);
                    image.Apply();
                    File.WriteAllBytes(directory + "/" + name, image.EncodeToPNG());
                }
                finally { camera.targetTexture = null; RenderTexture.active = previous; RenderTexture.ReleaseTemporary(rt); UnityEngine.Object.DestroyImmediate(image); }
            }
        }

        private static void CaptureCatalogue(Manifest manifest)
        {
            // These pictures use the installed FBX files, shared game materials and
            // Unity's renderer; they also expose missing bindings on every model.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.44f, .49f, .53f);
            RenderSettings.ambientEquatorColor = new Color(.33f, .35f, .32f);
            RenderSettings.ambientGroundColor = new Color(.19f, .19f, .17f);
            RenderSettings.ambientIntensity = 1;
            var light = new GameObject("Catalogue sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.35f;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(38, -35, 0);
            var camera = new GameObject("Catalogue camera").AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.77f, .80f, .78f);
            camera.fieldOfView = 38;
            camera.aspect = 4f / 3f;
            camera.nearClipPlane = .03f;
            camera.farClipPlane = 30000;
            camera.allowHDR = true;
            camera.useOcclusionCulling = false;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
            var floorMat = new Material(Shader.Find("Standard")) { color = new Color(.69f, .69f, .64f) };
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;
            QualitySettings.antiAliasing = 4;
            string directory = Review + "/Images";
            Directory.CreateDirectory(directory);
            foreach (var row in manifest.models)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(row.destination);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                try
                {
                    var renderers = instance.GetComponentsInChildren<Renderer>(true);
                    var bounds = renderers[0].bounds;
                    foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                    float span = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z, 1.3f);
                    floor.transform.position = new Vector3(bounds.center.x, bounds.min.y - .015f, bounds.center.z);
                    floor.transform.localScale = Vector3.one * span * 3;
                    foreach (string view in new[] { "front", "rear" })
                    {
                        Vector3 direction = view == "front" ? new Vector3(.9f, .65f, 1.4f) : new Vector3(-1, .7f, -1.35f);
                        if (row.id == "Airport_Terminal" || row.id == "Airport_Hangar" || row.id == "Airport_Service") direction = new Vector3(1.4f, .65f, view == "front" ? .9f : -.9f);
                        direction.Normalize();
                        float distance = span * 2.2f;
                        Vector3 target = bounds.center;
                        for (int attempt = 0; attempt < 12; attempt++)
                        {
                            camera.transform.position = target + direction * distance;
                            camera.transform.LookAt(target);
                            bool fits = true;
                            foreach (int x in new[] { -1, 1 }) foreach (int y in new[] { -1, 1 }) foreach (int z in new[] { -1, 1 })
                            {
                                Vector3 p = camera.WorldToViewportPoint(bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z)));
                                fits &= p.z > 0 && p.x > .06f && p.x < .94f && p.y > .06f && p.y < .94f;
                            }
                            if (fits) break;
                            distance *= 1.08f;
                        }
                        var descriptor = new RenderTextureDescriptor(1200, 900, RenderTextureFormat.ARGB32, 24) { msaaSamples = 4 };
                        var rt = RenderTexture.GetTemporary(descriptor);
                        var resolved = RenderTexture.GetTemporary(1200, 900, 0, RenderTextureFormat.ARGB32);
                        var previous = RenderTexture.active;
                        var image = new Texture2D(1200, 900, TextureFormat.RGB24, false);
                        try
                        {
                            camera.targetTexture = rt;
                            camera.Render();
                            Graphics.Blit(rt, resolved);
                            RenderTexture.active = resolved;
                            image.ReadPixels(new Rect(0, 0, 1200, 900), 0, 0);
                            image.Apply();
                            File.WriteAllBytes(directory + "/" + row.id + "-" + view + ".png", image.EncodeToPNG());
                        }
                        finally { camera.targetTexture = null; RenderTexture.active = previous; RenderTexture.ReleaseTemporary(rt); RenderTexture.ReleaseTemporary(resolved); UnityEngine.Object.DestroyImmediate(image); }
                    }
                    Debug.Log("ENVIRONMENT_CATALOGUE_IMAGE " + row.id);
                }
                finally { UnityEngine.Object.DestroyImmediate(instance); }
            }
            File.WriteAllText(Review + "/Catalogue-Renderer.txt", "Unity " + Application.unityVersion + "\n68 installed FBX models; front and rear; 1200 x 900; MSAA 4x.\n");
            UnityEngine.Object.DestroyImmediate(floorMat);
        }
    }
}
