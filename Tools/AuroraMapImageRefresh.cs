using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraMapImageRefresh
    {
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";
        private const string ResourceDirectory = "Assets/09_HinhAnh/Resources/AuroraMap";
        private const string SourceSnapshotManifestName = "AuroraMapImageRefresh-SourceSnapshot.json";
        private static readonly string[] RenderedResourceNames =
        {
            "Town.png", "Pass.png", "Circuit.png", "Harbour.png", "Overview.png", "Airport.png"
        };

        [Serializable]
        private sealed class Manifest
        {
            public string tool = "AuroraMapImageRefresh";
            public string unityVersion;
            public string scenePath;
            public string sceneSha256;
            public string snapshotCapturedUtc;
            public string snapshotManifestSha256;
            public string renderHarnessSha256;
            public string renderedUtc;
            public InputFile[] inputSnapshot;
            public ImageRecord[] images;
        }

        [Serializable]
        private sealed class InputFile
        {
            public string path;
            public string sha256;
        }

        [Serializable]
        private sealed class SourceSnapshot
        {
            public string CapturedUtc;
            public string ScenePath;
            public string SceneSHA256;
            public SourceSnapshotFile[] Files;
        }

        [Serializable]
        private sealed class SourceSnapshotFile
        {
            public string Path;
            public string SHA256;
        }

        [Serializable]
        private sealed class ImageRecord
        {
            public string resourcePath;
            public string path;
            public string sha256;
            public string renderedUtc;
            public int width;
            public int height;
            public bool orthographic;
            public float fieldOfView;
            public float orthographicSize;
            public float nearClip;
            public float farClip;
            public string cameraPosition;
            public string cameraRotationEuler;
            public string cameraRotationQuaternion;
            public string lookAt;
        }

        public static void RunBatch()
        {
            try
            {
                Capture();
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static void Capture()
        {
            string outputDirectory = Environment.GetEnvironmentVariable("AURORA_MAP_IMAGE_OUTPUT");
            string sourceRoot = Environment.GetEnvironmentVariable("AURORA_MAP_SOURCE_ROOT");
            if (string.IsNullOrWhiteSpace(outputDirectory) || string.IsNullOrWhiteSpace(sourceRoot))
                throw new InvalidOperationException("The isolated runner must supply the output and source snapshot paths.");
            outputDirectory = Path.GetFullPath(outputDirectory);
            sourceRoot = Path.GetFullPath(sourceRoot);
            string fixtureRoot = Directory.GetParent(Application.dataPath).FullName;
            Directory.CreateDirectory(outputDirectory);

            string fixtureScene = Path.Combine(fixtureRoot, ScenePath.Replace('/', Path.DirectorySeparatorChar));
            string snapshotPath = Path.Combine(fixtureRoot, SourceSnapshotManifestName);
            SourceSnapshot sourceSnapshot = JsonUtility.FromJson<SourceSnapshot>(File.ReadAllText(snapshotPath));
            if (sourceSnapshot == null || sourceSnapshot.Files == null || sourceSnapshot.ScenePath != ScenePath)
                throw new InvalidDataException("The source snapshot manifest is missing or invalid.");
            string sceneHash = Sha256(fixtureScene);
            if (!string.Equals(sceneHash, sourceSnapshot.SceneSHA256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The isolated scene differs from the frozen saved-scene snapshot.");

            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid() || !scene.isLoaded || scene.rootCount == 0)
                throw new InvalidOperationException("The saved Aurora island scene did not load.");
            Physics.SyncTransforms();
            List<Route> routes = Routes();
            Route townRoute = ClosestRoute(routes, new Vector2(2620f, -210f), route => route.Walkway &&
                (route.Kind == Surface.Street || route.Kind == Surface.Avenue));
            Route passRoute = routes.Find(route => route.Kind == Surface.Dirt);
            Route circuitRoute = routes.Find(route => route.Kind == Surface.Pit);
            Route harbourRoute = ClosestRoute(routes, new Vector2(4290f, -226f),
                route => route.Kind == Surface.Highway && !route.Walkway);
            Route airportRoute = routes.Find(route => route.Name == AirportRoadName);
            if (townRoute == null || passRoute == null || circuitRoute == null || harbourRoute == null || airportRoute == null)
                throw new InvalidOperationException("One or more current authored map routes are unavailable.");

            InputFile[] snapshot = SnapshotInputs(fixtureRoot, sourceSnapshot);
            var manifest = new Manifest
            {
                unityVersion = Application.unityVersion,
                scenePath = ScenePath,
                sceneSha256 = sceneHash,
                snapshotCapturedUtc = sourceSnapshot.CapturedUtc,
                snapshotManifestSha256 = Sha256(snapshotPath),
                renderHarnessSha256 = Sha256(Path.Combine(sourceRoot, "Tools", "AuroraMapImageRefresh.cs")),
                renderedUtc = DateTime.UtcNow.ToString("O"),
                inputSnapshot = snapshot
            };

            var host = new GameObject("Isolated Aurora map image camera") { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = host.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = .3f;
            camera.farClipPlane = 50000f;
            camera.fieldOfView = 54f;
            camera.useOcclusionCulling = false;
            camera.allowHDR = true;
            camera.allowMSAA = true;
            camera.renderingPath = RenderingPath.UsePlayerSettings;
            var records = new List<ImageRecord>(RenderedResourceNames.Length);

            try
            {
                ShotOnRoute("Town.png", townRoute, townRoute.FindExactStation(new Vector2(2620f, -210f)) / townRoute.Distance);
                ShotOnRoute("Pass.png", passRoute, .42f);
                ShotOnRoute("Circuit.png", circuitRoute, .45f);
                ShotOnRoute("Harbour.png", harbourRoute, harbourRoute.FindExactStation(new Vector2(4290f, -226f)) / harbourRoute.Distance);

                camera.orthographic = true;
                camera.orthographicSize = 11200f;
                camera.aspect = 1400f / 900f;
                camera.transform.position = new Vector3(0f, 18000f, 0f);
                float overviewYaw = 25f * Mathf.Deg2Rad;
                Vector3 overviewUp = new Vector3(Mathf.Sin(overviewYaw), 0f, Mathf.Cos(overviewYaw));
                camera.transform.rotation = Quaternion.LookRotation(Vector3.down, overviewUp);
                Render("Overview.png", "Overview.png", 1400, 900, Vector3.zero, records);
                camera.orthographic = false;

                ShotOnRoute("Airport.png", airportRoute, .98f);

                manifest.images = records.ToArray();
                string manifestPath = Path.Combine(outputDirectory, "AuroraMapImageRefresh.json");
                File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, true));
                Debug.Log("Aurora map image manifest: " + manifestPath);
            }
            finally
            {
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(host);
            }

            void ShotOnRoute(string fileName, Route route, float fraction)
            {
                camera.orthographic = false;
                camera.fieldOfView = 64f;
                camera.aspect = 1400f / 900f;
                Vector3 point = route.At(route.Distance * fraction, out Vector3 right);
                Vector3 direction = Vector3.Cross(right, Vector3.up).normalized;
                Vector3 lookAt = point + direction * 30f + Vector3.up;
                camera.transform.position = point - direction * 32f + right * 14f + Vector3.up * 19f;
                camera.transform.LookAt(lookAt);
                Render(fileName, fileName, 1400, 900, lookAt, records);
            }

            void Render(string fileName, string resourceName, int width, int height, Vector3 target,
                List<ImageRecord> imageRecords)
            {
                RenderTexture renderTarget = RenderTexture.GetTemporary(width, height, 24,
                    RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                RenderTexture previous = RenderTexture.active;
                var image = new Texture2D(width, height, TextureFormat.RGB24, false);
                try
                {
                    camera.targetTexture = renderTarget;
                    camera.Render();
                    RenderTexture.active = renderTarget;
                    image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    image.Apply(false, false);
                    string path = Path.Combine(outputDirectory, fileName);
                    File.WriteAllBytes(path, image.EncodeToPNG());
                    imageRecords.Add(new ImageRecord
                    {
                        resourcePath = ResourceDirectory + "/" + resourceName,
                        path = path,
                        sha256 = Sha256(path),
                        renderedUtc = DateTime.UtcNow.ToString("O"),
                        width = width,
                        height = height,
                        orthographic = camera.orthographic,
                        fieldOfView = camera.fieldOfView,
                        orthographicSize = camera.orthographicSize,
                        nearClip = camera.nearClipPlane,
                        farClip = camera.farClipPlane,
                        cameraPosition = camera.transform.position.ToString("F4"),
                        cameraRotationEuler = camera.transform.eulerAngles.ToString("F4"),
                        cameraRotationQuaternion = camera.transform.rotation.ToString("F6"),
                        lookAt = target.ToString("F4")
                    });
                }
                finally
                {
                    camera.targetTexture = null;
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(renderTarget);
                    UnityEngine.Object.DestroyImmediate(image);
                }
            }
        }

        private static InputFile[] SnapshotInputs(string fixtureRoot, SourceSnapshot sourceSnapshot)
        {
            var files = new List<InputFile>();
            foreach (SourceSnapshotFile input in sourceSnapshot.Files)
            {
                string fixturePath = Path.Combine(fixtureRoot, input.Path.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fixturePath))
                    throw new FileNotFoundException("A production snapshot input is missing from the isolated project.", fixturePath);
                string fixtureHash = Sha256(fixturePath);
                if (!string.Equals(input.SHA256, fixtureHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The isolated input differs from the frozen source snapshot: " + input.Path);
                files.Add(new InputFile { path = input.Path, sha256 = fixtureHash });
            }
            return files.OrderBy(file => file.path, StringComparer.Ordinal).ToArray();
        }

        private static Route ClosestRoute(List<Route> routes, Vector2 point, Func<Route, bool> predicate)
        {
            Route closest = null;
            float closestDistance = float.PositiveInfinity;
            foreach (Route route in routes)
            {
                if (!predicate(route)) continue;
                Vector3 position = route.At(route.FindExactStation(point), out _);
                float distance = (new Vector2(position.x, position.z) - point).sqrMagnitude;
                if (distance >= closestDistance) continue;
                closest = route;
                closestDistance = distance;
            }
            return closest;
        }

        private static string Sha256(string path)
        {
            using (var stream = File.OpenRead(path))
            using (SHA256 algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty);
        }
    }
}
