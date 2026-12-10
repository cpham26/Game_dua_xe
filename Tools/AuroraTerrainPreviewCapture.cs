// Copy with AuroraHudVisualReview.cs and AuroraHudLayoutRegression.cs into an isolated fixture's Assets/Editor.
// Run CaptureAndReview with -aurora-terrain-review, graphics enabled, and no -quit.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraTerrainPreviewCapture
    {
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";
        private const string Output = "Assets/09_HinhAnh/Resources/AuroraTerrainPreview";

        [Serializable]
        private sealed class CaptureRecord
        {
            public string name, route, sceneSha256, imageSha256;
            public Vector3 position, eulerAngles, lookAt;
            public int width = 960, height = 540;
        }

        [Serializable]
        private sealed class CaptureReport
        {
            public string scene = ScenePath, capturedUtc;
            public List<CaptureRecord> photos = new List<CaptureRecord>();
        }

        public static void CaptureAndReview()
        {
            try
            {
                Capture();
                AuroraHudVisualReview.RunBatch();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static void Capture()
        {
            string fixture = Directory.GetParent(Application.dataPath).FullName;
            string marker = Path.Combine(fixture, "AuroraFullAudit.fixture");
            if (!File.Exists(marker) || string.Equals(Path.GetFullPath(File.ReadAllText(marker).Trim()),
                    Path.GetFullPath(fixture), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Capture only in a separate marked project fixture.");
            // Runtime selection checks must not write the player's actual preferences.
            PlayerSettings.companyName = "AuroraIsolatedReview";
            PlayerSettings.productName = "TerrainPickerReview";
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Physics.SyncTransforms();
            Directory.CreateDirectory(Output);
            var report = new CaptureReport { capturedUtc = DateTime.UtcNow.ToString("O") };
            string sceneHash = Hash(ScenePath);
            List<Route> routes = Routes();
            Route track = routes.Find(route => route.Kind == Surface.Track);
            Route pass = routes.Find(route => route.Kind == Surface.Dirt);
            Route street = ClosestStreet(routes, new Vector2(2620f, -210f));
            Route coast = routes.Find(route => route.Kind == Surface.CoastalRing);
            if (track == null || pass == null || street == null || coast == null)
                throw new InvalidOperationException("All four terrain routes must be present in the saved island.");

            var host = new GameObject("Terrain preview capture") { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = host.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = .3f;
            camera.farClipPlane = 18000f;
            camera.fieldOfView = 64f;
            camera.aspect = 16f / 9f;
            camera.useOcclusionCulling = false;
            camera.allowHDR = true;
            camera.allowMSAA = true;
            try
            {
                Shot("Circuit", track, .45f, 11f, 26f, 14f);
                Shot("Pass", pass, .42f, 19f, 32f, 14f);
                Shot("Street", street, street.FindExactStation(new Vector2(2620f, -210f)) / street.Distance, 14f, 28f, 10f);
                Shot("Explore", coast, coast.FindExactStation(new Vector2(4290f, -226f)) / coast.Distance, 10f, 34f, 18f);
                File.WriteAllText(Path.Combine(fixture, "AuroraTerrainPreviewCapture.json"), JsonUtility.ToJson(report, true));
            }
            finally { camera.targetTexture = null; Object.DestroyImmediate(host); }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (CaptureRecord photo in report.photos)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(Output + "/" + photo.name + ".png");
                importer.textureType = TextureImporterType.Default;
                importer.mipmapEnabled = false;
                importer.isReadable = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.maxTextureSize = 1024;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
            Debug.Log("Captured four actual terrain previews from saved scene " + sceneHash);

            void Shot(string name, Route route, float fraction, float altitude, float setback, float side)
            {
                Vector3 point = route.At(route.Distance * fraction, out Vector3 right);
                Vector3 direction = Vector3.Cross(right, Vector3.up).normalized;
                Vector3 target = point + direction * 30f + Vector3.up;
                camera.transform.position = point - direction * setback + right * side + Vector3.up * altitude;
                camera.transform.LookAt(target);
                RenderTexture renderTarget = RenderTexture.GetTemporary(960, 540, 24, RenderTextureFormat.ARGB32);
                RenderTexture previous = RenderTexture.active;
                var image = new Texture2D(960, 540, TextureFormat.RGB24, false);
                try
                {
                    camera.targetTexture = renderTarget;
                    camera.Render();
                    RenderTexture.active = renderTarget;
                    image.ReadPixels(new Rect(0f, 0f, 960f, 540f), 0, 0);
                    image.Apply(false, false);
                    string path = Output + "/" + name + ".png";
                    File.WriteAllBytes(path, image.EncodeToPNG());
                    report.photos.Add(new CaptureRecord
                    {
                        name = name, route = route.Name, sceneSha256 = sceneHash, imageSha256 = Hash(path),
                        position = camera.transform.position, eulerAngles = camera.transform.eulerAngles, lookAt = target
                    });
                }
                finally
                {
                    camera.targetTexture = null;
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(renderTarget);
                    Object.DestroyImmediate(image);
                }
            }
        }

        private static Route ClosestStreet(List<Route> routes, Vector2 target)
        {
            Route closest = null;
            float distance = float.PositiveInfinity;
            foreach (Route route in routes)
            {
                if (!route.Walkway || route.Kind != Surface.Street && route.Kind != Surface.Avenue) continue;
                Vector3 point = route.At(route.FindExactStation(target), out _);
                float candidate = (new Vector2(point.x, point.z) - target).sqrMagnitude;
                if (candidate >= distance) continue;
                closest = route;
                distance = candidate;
            }
            return closest;
        }

        private static string Hash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (SHA256 algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty);
        }
    }
}
#endif
