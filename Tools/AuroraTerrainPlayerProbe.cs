// Copy into Assets of a disposable project before building a Windows player.
// Run the test player with -aurora-terrain-probe <output-directory> and a graphics device.
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.Validation
{
    internal sealed class AuroraTerrainPlayerProbe : MonoBehaviour
    {
        private const int TerrainLayer = 31;
        private string output;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartProbe()
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-aurora-terrain-probe");
            if (index < 0 || index + 1 >= args.Length) return;
            var host = new GameObject("Aurora terrain graphics audit");
            DontDestroyOnLoad(host);
            host.AddComponent<AuroraTerrainPlayerProbe>().output = args[index + 1];
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(output);
            Application.runInBackground = true;
            double deadline = Time.realtimeSinceStartupAsDouble + 40d;
            while ((AuroraGameModeController.Current == null || Terrain.activeTerrain == null ||
                Object.FindAnyObjectByType<RoadsterIslandDrive>() == null) && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;

            try
            {
                var game = AuroraGameModeController.Current;
                if (game == null || Terrain.activeTerrain == null) throw new InvalidOperationException("Island terrain did not load.");
                game.StartMode(AuroraPlayMode.RaceDirtPass);
                Time.timeScale = 0f;
            }
            catch (Exception error)
            {
                Finish(error.ToString(), false);
                yield break;
            }
            for (int i = 0; i < 4; i++) yield return null;

            try { InspectTerrain(); }
            catch (Exception error) { Finish(error.ToString(), false); }
        }

        private void InspectTerrain()
        {
            Terrain terrain = Terrain.activeTerrain;
            var driver = Object.FindAnyObjectByType<RoadsterIslandDrive>();
            var game = AuroraGameModeController.Current;
            object race = typeof(AuroraGameModeController).GetField("race", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game);
            object[] pose = { 25f, 0f, Vector3.zero, Quaternion.identity };
            race.GetType().GetMethod("Pose", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(race, pose);
            var position = (Vector3)pose[2];
            var rotation = (Quaternion)pose[3];
            driver.TeleportToPose(position, rotation * Vector3.forward);
            var island = Camera.main.GetComponent<AuroraIslandCamera>();
            typeof(AuroraIslandCamera).GetMethod("FollowCar", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(island, new object[] { true });
            ReadCamera(Camera.main, 1280, 720, "RaceDirtPass.png");

            var settings = AuroraGameSettings.Instance;
            string report = $"Graphics API: {SystemInfo.graphicsDeviceType}\nTerrain shader: {terrain.materialTemplate?.shader?.name}\n";
            bool visible = true;
            Vector3 sample = position + rotation * Vector3.right * 46f;
            sample.y = terrain.SampleHeight(sample) + terrain.transform.position.y;
            int previousLayer = terrain.gameObject.layer;
            bool previousTrees = terrain.drawTreesAndFoliage;
            var camera = new GameObject("Terrain-only camera").AddComponent<Camera>();
            try
            {
                terrain.gameObject.layer = TerrainLayer;
                terrain.drawTreesAndFoliage = false;
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 12f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.92f, .01f, .87f, 1f);
                camera.cullingMask = 1 << TerrainLayer;
                camera.farClipPlane = 2400f;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                for (int detail = 0; detail <= 2; detail++)
                {
                    settings.TerrainDetail = detail;
                    settings.ApplyTerrainDetail();
                    camera.transform.position = sample + Vector3.up * 90f;
                    float near = ReadCamera(camera, 160, 160, $"Terrain-{detail}-near.png");
                    camera.transform.position = sample + Vector3.up * (terrain.basemapDistance + 120f);
                    float far = ReadCamera(camera, 160, 160, $"Terrain-{detail}-far.png");
                    report += $"Detail {detail}, instanced={terrain.drawInstanced}, near terrain={near:P1}, far terrain={far:P1}\n";
                    visible &= near > .9f && far > .9f;
                }
                bool instanced = terrain.drawInstanced;
                terrain.drawInstanced = false;
                camera.transform.position = sample + Vector3.up * 90f;
                float control = ReadCamera(camera, 160, 160, "Terrain-without-instancing.png");
                terrain.drawInstanced = instanced;
                report += $"Control without instancing: {control:P1} terrain\n";
            }
            finally
            {
                terrain.gameObject.layer = previousLayer;
                terrain.drawTreesAndFoliage = previousTrees;
                Destroy(camera.gameObject);
            }
            Finish(report, visible);
        }

        private float ReadCamera(Camera camera, int width, int height, string filename)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                File.WriteAllBytes(Path.Combine(output, filename), image.EncodeToPNG());
                Color32[] colors = image.GetPixels32();
                int terrainPixels = 0;
                foreach (Color32 color in colors)
                    if (color.r < 150 || color.g > 60 || color.b < 140) terrainPixels++;
                return (float)terrainPixels / colors.Length;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Destroy(image);
            }
        }

        private void Finish(string report, bool passed)
        {
            File.WriteAllText(Path.Combine(output, "TerrainPlayer.txt"), "Outcome: " + (passed ? "PASS" : "FAIL") + "\n" + report);
            Application.Quit(passed ? 0 : 1);
        }
    }
}
