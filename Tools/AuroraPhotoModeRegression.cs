#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    /// <summary>
    /// Isolated Play Mode checks for Photo Mode. Captures are written only below
    /// persistentDataPath/AuroraPhotoRegression and are deleted in finally.
    /// </summary>
    public static class AuroraPhotoModeRegression
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly List<string> Results = new List<string>();
        private static IEnumerator run;
        private static bool waitingForExit, succeeded, oldReload;
        private static EnterPlayModeOptions oldOptions;
        private static double deadline;

        public static void RunBatch()
        {
            oldReload = EditorSettings.enterPlayModeOptionsEnabled;
            oldOptions = EditorSettings.enterPlayModeOptions;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorSceneManager.OpenScene("Assets/01_Canh/MainScene.unity");
            Results.Clear();
            run = Exercise();
            deadline = EditorApplication.timeSinceStartup + 150d;
            waitingForExit = false;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        private static void Tick()
        {
            try
            {
                if (waitingForExit)
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode) Complete();
                    return;
                }
                EditorApplication.QueuePlayerLoopUpdate();
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Photo Mode regression timed out.");
                if (!run.MoveNext()) Finish(true);
            }
            catch (Exception error)
            {
                Results.Add("FAIL: " + error);
                if (waitingForExit) Complete();
                else Finish(false);
            }
        }

        private static IEnumerator Exercise()
        {
            AuroraGameModeController game = null;
            AuroraIslandCamera island = null;
            RoadsterIslandDrive driver = null;
            while (game == null || island == null || driver == null)
            {
                yield return null;
                game = AuroraGameModeController.Current;
                island = Object.FindAnyObjectByType<AuroraIslandCamera>();
                driver = Object.FindAnyObjectByType<RoadsterIslandDrive>();
            }

            game.StartMode(AuroraPlayMode.Lobby);
            yield return null;
            object photo = Read(island, "photoMode");
            Require(photo != null, "Island camera creates Photo Mode without a scene component.");
            Require(!(bool)Call(photo, "TryEnter"), "Photo Mode is gated in the lobby.");
            float idleYaw = (float)Read(island, "lobbyTargetYaw");
            double idleUntil = EditorApplication.timeSinceStartup + 2.25;
            while (EditorApplication.timeSinceStartup < idleUntil) yield return null;
            Require(Mathf.Approximately((float)Read(island, "lobbyTargetYaw"), idleYaw), "The main lobby holds its camera angle when idle.");

            AuroraGameSettings settings = AuroraGameSettings.Instance;
            string[] photoPrefKeys =
            {
                "AuroraSettings.PhotoResolution", "AuroraSettings.PhotoCameraSensitivity",
                "AuroraSettings.PhotoInvertY", "AuroraSettings.PhotoCompositionGrid", "AuroraSettings.PhotoFlightSpeed",
                "AuroraSettings.ReverseVehicleOrbitHorizontal"
            };
            for (int i = 0; i < photoPrefKeys.Length; i++) PlayerPrefs.DeleteKey(photoPrefKeys[i]);
            Call(settings, "LoadFromPrefsForPlatform", false);
            Require(settings.PhotoResolution == AuroraGameSettings.PhotoCaptureResolution.FullHd &&
                Mathf.Approximately(settings.PhotoCameraSensitivity, 1f) && !settings.PhotoInvertY && settings.PhotoCompositionGrid &&
                settings.PhotoFlightSpeed == 8f && settings.ReverseVehicleOrbitHorizontal,
                "A legacy profile without Photo preferences receives defaults.");
            settings.PhotoResolution = AuroraGameSettings.PhotoCaptureResolution.UltraHd;
            settings.PhotoCameraSensitivity = 1.75f;
            settings.PhotoInvertY = true;
            settings.PhotoCompositionGrid = false;
            settings.PhotoFlightSpeed = 16f;
            settings.ReverseVehicleOrbitHorizontal = false;
            settings.ApplyAndSave();
            Call(settings, "LoadFromPrefsForPlatform", false);
            Require(settings.PhotoResolution == AuroraGameSettings.PhotoCaptureResolution.UltraHd &&
                Mathf.Approximately(settings.PhotoCameraSensitivity, 1.75f) && settings.PhotoInvertY && !settings.PhotoCompositionGrid &&
                settings.PhotoFlightSpeed == 16f && !settings.ReverseVehicleOrbitHorizontal &&
                Mathf.Approximately((float)Call(settings, "VehicleOrbitYawDelta", 10f, .36f), -3.6f),
                "Photo preferences save and reload.");
            settings.ResetToDefaults();
            Require(settings.PhotoResolution == AuroraGameSettings.PhotoCaptureResolution.FullHd &&
                Mathf.Approximately(settings.PhotoCameraSensitivity, 1f) && !settings.PhotoInvertY && settings.PhotoCompositionGrid &&
                settings.PhotoFlightSpeed == 8f && settings.ReverseVehicleOrbitHorizontal &&
                Mathf.Approximately((float)Call(settings, "VehicleOrbitYawDelta", 10f, .36f), 3.6f),
                "Reset-to-defaults restores Photo preferences.");

            game.StartMode(AuroraPlayMode.FreeRoam);
            for (int i = 0; i < 8; i++) yield return null;
            Call(island, "OpenNavigationMap");
            Require(!(bool)Call(photo, "TryEnter"), "Photo Mode is gated while the map is open.");
            Call(island, "CloseNavigationMap");
            AuroraSettingsOverlay.Open();
            Require(!(bool)Call(photo, "TryEnter"), "Photo Mode is gated while Settings is open.");
            AuroraSettingsOverlay.Close();
            foreach (AuroraPlayMode mode in new[] { AuroraPlayMode.RaceCircuit, AuroraPlayMode.RaceDirtPass, AuroraPlayMode.RaceStreet })
            {
                game.StartMode(mode);
                float raceTimeScale = Time.timeScale;
                Require(!(bool)Call(photo, "TryEnter") && Mathf.Approximately(Time.timeScale, raceTimeScale),
                    "Photo Mode cannot pause the simulation during " + mode + ".");
            }
            game.StartMode(AuroraPlayMode.FreeRoam);
            for (int i = 0; i < 8; i++) yield return null;
            int savedHud = (int)settings.HudMode;
            int savedMirrors = (int)settings.SideMirrorMode;
            float savedDriveFov = settings.DriveFov;
            float savedSensitivity = settings.PhotoCameraSensitivity;
            string[] prefKeys = { "AuroraSettings.DriveFov", "AuroraSettings.HudMode", "AuroraSettings.SideMirrorMode" };
            var prefs = SnapshotPrefs(prefKeys);
            Camera camera = Camera.main;
            Vector3 beforePosition = camera.transform.position;
            Quaternion beforeRotation = camera.transform.rotation;
            float beforeFov = camera.fieldOfView;
            Rigidbody body = driver.GetComponent<Rigidbody>();
            Vector3 beforeVelocity = body.linearVelocity;
            Vector3 beforeAngularVelocity = body.angularVelocity;
            float oldTimeScale = .35f;
            Time.timeScale = oldTimeScale;

            Require((bool)Call(photo, "TryEnter"), "Photo Mode activates in Free Roam.");
            Require((bool)Read(photo, "IsActive"), "Photo Mode reports active state.");
            Require(Mathf.Approximately(Time.timeScale, 0f), "Photo Mode freezes simulation.");
            Require(Mathf.Approximately(settings.DriveFov, savedDriveFov) && (int)settings.HudMode == savedHud &&
                (int)settings.SideMirrorMode == savedMirrors && Mathf.Approximately(settings.PhotoCameraSensitivity, savedSensitivity),
                "Entering Photo Mode does not mutate gameplay or preference values.");

            yield return null;
            object mirrors = Read(island, "sideMirrors");
            Require(!(bool)Read(mirrors, "visible"), "Photo Mode hides side mirrors.");
            Require(camera.targetTexture == null, "Photo Mode does not leave a capture target attached between shots.");
            TestCollisionSafeMovement(photo);
            TestFlycamControls(photo, camera, driver, settings);

            string root = Path.Combine(Application.persistentDataPath, "AuroraPhotoRegression");
            Directory.CreateDirectory(root);
            string validPath = Path.Combine(root, "photo.png");
            string invalidPath = root;
            RenderTexture sentinel = new RenderTexture(32, 32, 0, RenderTextureFormat.ARGB32);
            sentinel.Create();
            try
            {
                float captureAspect = camera.aspect;
                float captureFov = camera.fieldOfView;
                Rect captureRect = camera.rect;
                Vector3 capturePosition = camera.transform.position;
                Quaternion captureRotation = camera.transform.rotation;
                camera.targetTexture = sentinel;
                RenderTexture.active = sentinel;
                bool captured = InvokeCapture(camera, camera.GetComponent<AuroraScreenFX>(),
                    AuroraPhotoMode.FullHdWidth, AuroraPhotoMode.FullHdHeight, validPath, out string error);
                Require(camera.targetTexture == sentinel && RenderTexture.active == sentinel &&
                    Mathf.Approximately(camera.aspect, captureAspect) && Mathf.Approximately(camera.fieldOfView, captureFov) &&
                    camera.rect == captureRect && (camera.transform.position - capturePosition).sqrMagnitude < .0001f &&
                    Quaternion.Angle(camera.transform.rotation, captureRotation) < .01f,
                    "Capture restores target, active RT, aspect, FOV, rect and camera pose.");
                camera.targetTexture = null;
                RenderTexture.active = null;
                if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                {
                    Results.Add("SKIP: PNG dimensions unavailable on the Null graphics device (" + error + ").");
                }
                else
                {
                    Require(captured && File.Exists(validPath), "Full HD capture writes a PNG: " + error);
                    var image = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    try
                    {
                        Require(image.LoadImage(File.ReadAllBytes(validPath), false), "Saved capture is a readable PNG.");
                        Require(image.width == AuroraPhotoMode.FullHdWidth && image.height == AuroraPhotoMode.FullHdHeight,
                            $"Saved PNG dimensions are {image.width}×{image.height}, expected 1920×1080.");
                        Results.Add($"PASS: PNG dimensions {image.width}×{image.height}; isolated RenderTexture cleanup verified.");
                    }
                    finally { Object.Destroy(image); }
                }

                bool rejected = InvokeCapture(camera, camera.GetComponent<AuroraScreenFX>(),
                    AuroraPhotoMode.FullHdWidth, AuroraPhotoMode.FullHdHeight, invalidPath, out error);
                Require(!rejected && camera.targetTexture == null && RenderTexture.active == null && error != null,
                    "A file-write failure is reported after rendering and all RT state is cleaned up.");

                bool canCapture4K = (bool)typeof(AuroraPhotoMode).GetMethod("CanCaptureResolution", Members)
                    .Invoke(null, new object[] { AuroraPhotoMode.UltraHdWidth, AuroraPhotoMode.UltraHdHeight });
                if (canCapture4K)
                {
                    string path4K = Path.Combine(root, "photo-4k.png");
                    bool captured4K = InvokeCapture(camera, camera.GetComponent<AuroraScreenFX>(),
                        AuroraPhotoMode.UltraHdWidth, AuroraPhotoMode.UltraHdHeight, path4K, out error);
                    Require(captured4K && File.Exists(path4K), "Supported 4K capture writes PNG: " + error);
                    byte[] png = File.ReadAllBytes(path4K);
                    int pngWidth = ReadBigEndianInt(png, 16), pngHeight = ReadBigEndianInt(png, 20);
                    Require(pngWidth == AuroraPhotoMode.UltraHdWidth && pngHeight == AuroraPhotoMode.UltraHdHeight,
                        $"Saved 4K PNG dimensions are {pngWidth}×{pngHeight}, expected 3840×2160.");
                    Results.Add($"PASS: PNG dimensions {pngWidth}×{pngHeight}; 4K RenderTexture cleanup verified.");
                }
                else
                {
                    Results.Add("SKIP: 4K capture is unsupported by the active test device; fallback remains 1920×1080.");
                }
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = null;
                sentinel.Release();
                Object.Destroy(sentinel);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }

            Call(photo, "Exit");
            Require(!AuroraPhotoMode.IsAnyActive && Mathf.Approximately(Time.timeScale, oldTimeScale),
                "Exit restores Photo Mode active state and the previous time scale.");
            Require((camera.transform.position - beforePosition).sqrMagnitude < .0001f &&
                Quaternion.Angle(camera.transform.rotation, beforeRotation) < .01f &&
                Mathf.Approximately(camera.fieldOfView, beforeFov), "Exit restores camera state.");
            Require(!driver.IsShowcaseParked && !body.isKinematic && body.linearVelocity == beforeVelocity &&
                body.angularVelocity == beforeAngularVelocity, "Exit restores normal drive controls and preserves vehicle physics state.");
            Require(PrefsEqual(prefKeys, prefs), "Photo Mode enter/exit does not rewrite persistent gameplay preferences.");
            Results.Add("PASS: activation gate, pause/restore, no preference mutation, mirror cleanup and capture error cleanup.");
        }

        private static void TestFlycamControls(object photo, Camera camera, RoadsterIslandDrive driver, AuroraGameSettings settings)
        {
            Require(float.IsFinite(Input.GetAxisRaw("Photo Mouse X")) && float.IsFinite(Input.GetAxisRaw("Photo Mouse Y")),
                "Both relative mouse axes are registered in the Unity project.");
            MethodInfo movement = typeof(AuroraPhotoMode).GetMethod("FlightDirection", Members);
            Vector3 Direction(Vector3 axes, float yaw) => (Vector3)movement.Invoke(null, new object[] { axes, yaw });
            Require(Vector3.Distance(Direction(Vector3.up, 138f), Vector3.up) < .001f &&
                Vector3.Distance(Direction(Vector3.down, -34f), Vector3.down) < .001f &&
                Vector3.Distance(Direction(Vector3.forward, 90f), Vector3.right) < .001f &&
                Mathf.Approximately(Direction(Vector3.one, 65f).magnitude, 1f),
                "Flycam ascends vertically, translates by heading and limits diagonal speed.");

            float pitchStart = (float)Read(photo, "pitch");
            float yawStart = (float)Read(photo, "yaw");
            Call(photo, "Look", new Vector2(4f, 3f), settings);
            Require(Mathf.DeltaAngle(yawStart, (float)Read(photo, "yaw")) > 0f && (float)Read(photo, "pitch") < pitchStart,
                "Relative flycam mouse movement looks right and up with the default Y setting.");
            settings.PhotoInvertY = true;
            Call(photo, "Look", new Vector2(0f, 3f), settings);
            settings.PhotoInvertY = false;
            Require(Mathf.Approximately((float)Read(photo, "pitch"), pitchStart), "Invert Y reverses only the vertical flycam look.");

            camera.transform.position = driver.transform.position + new Vector3(4f, 6f, -7f);
            Vector3 aimFrom = camera.transform.position;
            Call(photo, "AimAtSubject");
            var view = Quaternion.Euler((float)Read(photo, "pitch"), (float)Read(photo, "yaw"), (float)Read(photo, "roll"));
            Require(Vector3.Angle(view * Vector3.forward, driver.transform.position + Vector3.up - aimFrom) < .1f &&
                camera.transform.position == aimFrom,
                "Quick aim frames the vehicle from the existing camera position.");
            Call(photo, "ResetComposition");
            Results.Add("PASS: relative mouse axes and invert Y, world-up flight, heading translation, and quick aim.");
            Results.Add("PASS: main menu idle yaw and saved horizontal orbit direction.");
        }

        private static bool InvokeCapture(Camera camera, AuroraScreenFX fx, int width, int height, string path, out string error)
        {
            MethodInfo method = typeof(AuroraPhotoMode).GetMethod("TryCapture", Members);
            object[] args = { camera, fx, width, height, path, null, null };
            bool result = (bool)method.Invoke(null, args);
            error = args[6] as string;
            return result;
        }

        private static void TestCollisionSafeMovement(object photo)
        {
            Vector3 origin = new Vector3(10000f, 10000f, 10000f);
            GameObject wall = null, inside = null, vehicleRoot = null, walkerRoot = null;
            object buffer = Read(photo, "movementHits");
            try
            {
                wall = CreateBox("Photo collision wall fixture", origin + Vector3.forward * 4f, new Vector3(6f, 6f, .2f));
                Physics.SyncTransforms();
                Vector3 blocked = (Vector3)Call(photo, "ConstrainCameraMovement", origin,
                    Vector3.forward * 10f, null, null);
                Require(blocked.z > 3f && blocked.z < 4f,
                    $"Free camera stops before a wall (moved {blocked.z:0.00} m of 10 m).");

                wall.SetActive(false);
                inside = CreateBox("Photo camera entry-overlap fixture", origin, new Vector3(4f, 4f, 4f));
                Physics.SyncTransforms();
                Vector3 exitOverlap = (Vector3)Call(photo, "ConstrainCameraMovement", origin,
                    Vector3.left * 10f, null, null);
                Require(exitOverlap.x < -1.9f && exitOverlap.x > -2.1f,
                    "An entry camera already inside geometry is not teleported; movement is clamped at the nearest exit face.");
                Vector3 clearOverlap = (Vector3)Call(photo, "ConstrainCameraMovement", origin + exitOverlap,
                    Vector3.left * .6f, null, null);
                Require(clearOverlap.x < -.59f, "The camera can clear the remaining sphere overlap on the following step.");
                Vector3 intoOverlap = (Vector3)Call(photo, "ConstrainCameraMovement", origin + exitOverlap,
                    Vector3.right * .6f, null, null);
                Require(Mathf.Abs(intoOverlap.x) < .001f, "The camera cannot reverse back into the wall while clearing the overlap.");

                wall.SetActive(false);
                inside.SetActive(false);
                vehicleRoot = new GameObject("Photo collision ignored vehicle fixture");
                walkerRoot = new GameObject("Photo collision ignored walker fixture");
                CreateBox("Vehicle collider child", origin + Vector3.forward * 2f, new Vector3(2f, 2f, .3f), vehicleRoot.transform);
                CreateBox("Walker collider child", origin + Vector3.forward * 4f, new Vector3(2f, 2f, .3f), walkerRoot.transform);
                Physics.SyncTransforms();
                Vector3 throughPlayer = (Vector3)Call(photo, "ConstrainCameraMovement", origin,
                    Vector3.forward * 6f, vehicleRoot.transform, walkerRoot.transform);
                Require(Mathf.Abs(throughPlayer.z - 6f) < .001f,
                    "Vehicle and walker colliders do not obstruct free-camera movement.");
                Require(ReferenceEquals(buffer, Read(photo, "movementHits")),
                    "Repeated collision checks reuse the fixed NonAlloc hit buffer.");
                Results.Add("PASS: free camera collision clamp, ignored player/walker colliders, reusable query buffer.");
            }
            finally
            {
                if (wall != null) Object.Destroy(wall);
                if (inside != null) Object.Destroy(inside);
                if (vehicleRoot != null) Object.Destroy(vehicleRoot);
                if (walkerRoot != null) Object.Destroy(walkerRoot);
            }
        }

        private static GameObject CreateBox(string name, Vector3 position, Vector3 size, Transform parent = null)
        {
            GameObject item = GameObject.CreatePrimitive(PrimitiveType.Cube);
            item.name = name;
            item.transform.SetParent(parent, true);
            item.transform.position = position;
            item.transform.localScale = size;
            return item;
        }

        private static Dictionary<string, string> SnapshotPrefs(string[] keys)
        {
            var values = new Dictionary<string, string>();
            for (int i = 0; i < keys.Length; i++)
            {
                if (!PlayerPrefs.HasKey(keys[i])) values[keys[i]] = "<missing>";
                else if (keys[i] == "AuroraSettings.DriveFov") values[keys[i]] = "f:" + PlayerPrefs.GetFloat(keys[i]).ToString("R");
                else values[keys[i]] = "i:" + PlayerPrefs.GetInt(keys[i]).ToString();
            }
            return values;
        }

        private static bool PrefsEqual(string[] keys, Dictionary<string, string> before)
        {
            Dictionary<string, string> after = SnapshotPrefs(keys);
            for (int i = 0; i < keys.Length; i++) if (before[keys[i]] != after[keys[i]]) return false;
            return true;
        }

        private static int ReadBigEndianInt(byte[] bytes, int offset) =>
            (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];

        private static object Call(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, Members).Invoke(target, args);

        private static object Read(object target, string name)
        {
            PropertyInfo property = target.GetType().GetProperty(name, Members);
            return property != null ? property.GetValue(target) : target.GetType().GetField(name, Members).GetValue(target);
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        private static void Finish(bool result)
        {
            succeeded = result;
            waitingForExit = true;
            EditorApplication.ExitPlaymode();
        }

        private static void Complete()
        {
            EditorApplication.update -= Tick;
            EditorSettings.enterPlayModeOptionsEnabled = oldReload;
            EditorSettings.enterPlayModeOptions = oldOptions;
            Results.Add(succeeded ? "Outcome: PASS" : "Outcome: FAIL");
            File.WriteAllLines(Path.Combine(Application.dataPath, "..", "AuroraPhotoModeRegression.txt"), Results);
            EditorApplication.Exit(succeeded ? 0 : 1);
        }
    }
}
#endif
