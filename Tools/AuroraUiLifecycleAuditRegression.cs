// Copy into Assets/Editor of an isolated fixture. Invoke RunBatch or RunChecks in Edit Mode.
// No startup hook, scene load/save, Play Mode transition, or generated asset is required.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraUiLifecycleAuditRegression
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly List<string> Results = new List<string>();
        private static int failures;

        public static void RunBatch()
        {
            bool passed = RunChecks();
            File.WriteAllLines(Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                "AuroraUiLifecycleAuditRegression.txt"), Results);
            EditorApplication.Exit(passed ? 0 : 1);
        }

        public static bool RunChecks()
        {
            Results.Clear();
            failures = 0;
            Run("Registered sources do not transfer GameObject ownership", TestRegisteredSourceOwnership);
            Run("Disabled audio restores listeners and preserves listener pause", TestListenerRestoration);
            Run("Camera disable releases input and restores the exact time scale", TestCameraDisable);
            Run("Settings destruction restores the exact time scale", TestOverlayDestruction);
            Run("Legacy glass opacity migrates into persisted transparency", TestLegacyGlassMigration);
            Run("Preview disposal survives already-destroyed scene roots", TestDestroyedPreviews);
            Results.Insert(0, failures == 0 ? "Outcome: PASS" : "Outcome: FAILED");
            foreach (string result in Results) Debug.Log(result);
            return failures == 0;
        }

        private static void Run(string label, Action test)
        {
            try { test(); Results.Add("PASS: " + label); }
            catch (Exception error) { failures++; Results.Add("FAIL: " + label + ": " + error); }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void Write(object target, string field, object value) =>
            target.GetType().GetField(field, Members).SetValue(target, value);
        private static void WriteStatic(Type type, string field, object value) =>
            type.GetField(field, Members).SetValue(null, value);
        private static object ReadStatic(Type type, string field) => type.GetField(field, Members).GetValue(null);
        private static object Call(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, Members).Invoke(target, args);

        private static void TestRegisteredSourceOwnership()
        {
            var service = new GameObject("UI audit audio service");
            var caller = new GameObject("UI audit caller-owned audio host");
            try
            {
                var audio = service.AddComponent<AuroraAudioSystem>();
                var source = caller.AddComponent<AudioSource>();
                audio.RegisterWorldSource(source);
                Write(audio, "initialized", true);
                Call(audio, "Cleanup");
                Require(caller != null && source != null, "Cleanup must retain the registered component and its host.");

                var discarded = new GameObject("UI audit destroyed source");
                var stale = discarded.AddComponent<AudioSource>();
                audio.RegisterWorldSource(stale);
                Object.DestroyImmediate(discarded);
                audio.UnregisterWorldSource(stale);
                var registry = (HashSet<AudioSource>)typeof(AuroraAudioSystem).GetField("ownedSources", Members).GetValue(audio);
                Require(registry.Count == 0, "Destroyed Unity wrappers must still be removable from the managed registry.");
            }
            finally { Object.DestroyImmediate(service); Object.DestroyImmediate(caller); }
        }

        private static void TestListenerRestoration()
        {
            Camera[] existing = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include);
            var states = new bool[existing.Length];
            for (int i = 0; i < existing.Length; i++)
            {
                states[i] = existing[i].enabled;
                existing[i].enabled = false;
            }
            AudioListener[] existingListeners = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include);
            var listenerStates = new bool[existingListeners.Length];
            for (int i = 0; i < existingListeners.Length; i++)
            {
                listenerStates[i] = existingListeners[i].enabled;
                existingListeners[i].enabled = false;
            }
            bool paused = AudioListener.pause;
            var service = new GameObject("UI audit listener service");
            var cameraRoot = new GameObject("UI audit primary camera");
            var userRoot = new GameObject("UI audit caller listener");
            AuroraAudioSystem audio = null;
            try
            {
                audio = service.AddComponent<AuroraAudioSystem>();
                var camera = cameraRoot.AddComponent<Camera>();
                cameraRoot.tag = "MainCamera";
                var primary = cameraRoot.AddComponent<AudioListener>();
                primary.enabled = false;
                var user = userRoot.AddComponent<AudioListener>();
                AudioListener.pause = true;
                Write(audio, "initialized", true);
                Call(audio, "RefreshAudioListener");
                Require(primary.enabled && !user.enabled, "Active camera must listen exclusively while audio is managed.");
                audio.enabled = false;
                Call(audio, "OnDisable");
                Require(!primary.enabled && user.enabled, "Disabling must restore both original listener states.");
                Require(AudioListener.pause, "The pre-existing global listener pause must remain owned by its caller.");

                camera.enabled = false;
                Write(audio, "nextListenerScanTime", 0f);
                Call(audio, "RefreshAudioListener");
                Require(user.enabled && !primary.enabled, "A scene without an active camera must retain its caller listener.");
            }
            finally
            {
                if (audio != null) Call(audio, "Cleanup");
                Object.DestroyImmediate(service);
                Object.DestroyImmediate(cameraRoot);
                Object.DestroyImmediate(userRoot);
                AudioListener.pause = paused;
                for (int i = 0; i < existing.Length; i++) if (existing[i] != null) existing[i].enabled = states[i];
                for (int i = 0; i < existingListeners.Length; i++)
                    if (existingListeners[i] != null) existingListeners[i].enabled = listenerStates[i];
            }
        }

        private static void TestCameraDisable()
        {
            float scale = Time.timeScale;
            int hot = GUIUtility.hotControl;
            var root = new GameObject("UI audit island camera");
            try
            {
                var camera = root.AddComponent<AuroraIslandCamera>();
                Type navigationType = typeof(AuroraIslandCamera).Assembly.GetType("TeslaRoadster.UI.AuroraNavigationHud", true);
                object navigation = FormatterServices.GetUninitializedObject(navigationType);
                Write(camera, "navigation", navigation);
                Write(camera, "navigationOpen", true);
                Write(camera, "previousTimeScale", .35f);
                Write(navigation, "mapControl", 34567);
                Write(camera, "driveOrbitControl", 34567);
                GUIUtility.hotControl = 34567;
                Time.timeScale = 0f;
                Call(camera, "OnDisable");
                Require(Mathf.Approximately(Time.timeScale, .35f), "Map teardown must restore a non-default time scale.");
                Require(GUIUtility.hotControl == 0 && (int)navigationType.GetField("mapControl", Members).GetValue(navigation) == 0,
                    "Disabled cameras must release active navigation-map pointer capture.");

                Write(camera, "navigationOpen", true);
                Write(camera, "previousTimeScale", .65f);
                Write(navigation, "mapControl", 45678);
                GUIUtility.hotControl = 45678;
                Time.timeScale = 0f;
                Require((bool)Call(camera, "CloseNavigationMap"), "Closing the navigation map reports an active overview.");
                Require(GUIUtility.hotControl == 0 &&
                    (int)navigationType.GetField("mapControl", Members).GetValue(navigation) == 0 &&
                    Mathf.Approximately(Time.timeScale, .65f),
                    "Closing an overview releases its map pointer and restores the saved time scale.");
            }
            finally { Object.DestroyImmediate(root); Time.timeScale = scale; GUIUtility.hotControl = hot; }
        }

        private static void TestOverlayDestruction()
        {
            Type type = typeof(AuroraSettingsOverlay);
            object original = ReadStatic(type, "instance");
            object wasOpen = ReadStatic(type, "isOpen");
            object previous = ReadStatic(type, "previousTimeScale");
            float scale = Time.timeScale;
            int hot = GUIUtility.hotControl;
            var root = new GameObject("UI audit overlay");
            try
            {
                var overlay = root.AddComponent<AuroraSettingsOverlay>();
                WriteStatic(type, "instance", overlay);
                WriteStatic(type, "isOpen", true);
                WriteStatic(type, "previousTimeScale", .65f);
                Time.timeScale = 0f;
                GUIUtility.hotControl = 45678;
                Call(overlay, "OnDestroy");
                Require(!AuroraSettingsOverlay.IsOpen && Mathf.Approximately(Time.timeScale, .65f),
                    "Destroying the owner must close settings and restore the saved time scale.");
                Require(GUIUtility.hotControl == 0, "Closing a modal must release its abandoned input control.");
            }
            finally
            {
                Object.DestroyImmediate(root);
                WriteStatic(type, "instance", original);
                WriteStatic(type, "isOpen", wasOpen);
                WriteStatic(type, "previousTimeScale", previous);
                Time.timeScale = scale;
                GUIUtility.hotControl = hot;
            }
        }

        private static void TestLegacyGlassMigration()
        {
            const string transparency = "AuroraSettings.GlassTransparency";
            const string opacity = "AuroraSettings.GlassOpacity";
            bool hadTransparency = PlayerPrefs.HasKey(transparency), hadOpacity = PlayerPrefs.HasKey(opacity);
            float oldTransparency = PlayerPrefs.GetFloat(transparency), oldOpacity = PlayerPrefs.GetFloat(opacity);
            var root = new GameObject("UI audit settings migration");
            try
            {
                var settings = root.AddComponent<AuroraGameSettings>();
                PlayerPrefs.DeleteKey(transparency);
                PlayerPrefs.SetFloat(opacity, .79f);
                Call(settings, "LoadFromPrefs");
                Require(Mathf.Abs(settings.GlassTransparency - .2f) < .0001f, "Legacy opacity must initialize the transparency used by rendering.");
                PlayerPrefs.SetFloat(transparency, .61f);
                Call(settings, "LoadFromPrefs");
                Require(Mathf.Abs(settings.GlassTransparency - .61f) < .0001f, "The modern setting must take precedence over a legacy key.");
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (hadTransparency) PlayerPrefs.SetFloat(transparency, oldTransparency); else PlayerPrefs.DeleteKey(transparency);
                if (hadOpacity) PlayerPrefs.SetFloat(opacity, oldOpacity); else PlayerPrefs.DeleteKey(opacity);
                PlayerPrefs.Save();
            }
        }

        private static void TestDestroyedPreviews()
        {
            foreach (string name in new[] { "AuroraCarPreview", "AuroraDriverPreview" })
            {
                Type type = typeof(AuroraIslandCamera).Assembly.GetType("TeslaRoadster.UI." + name, true);
                object preview = FormatterServices.GetUninitializedObject(type);
                var root = new GameObject("UI audit destroyed preview");
                Write(preview, "root", root);
                Write(preview, "camera", root.AddComponent<Camera>());
                if (name == "AuroraCarPreview")
                {
                    Write(preview, "frames", Array.Empty<RenderTexture>());
                    Write(preview, "materials", new List<Material>());
                }
                else Write(preview, "portraits", Array.Empty<RenderTexture>());
                Object.DestroyImmediate(root);
                ((IDisposable)preview).Dispose();
                ((IDisposable)preview).Dispose();
                Call(preview, "Render");
            }
        }
    }
}
