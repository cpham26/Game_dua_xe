#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    [InitializeOnLoad]
    public static class RoadsterShowroomValidation
    {
        private const string ActiveKey = "RoadsterShowroomValidation.Active";
        private static readonly List<string> errors = new List<string>();
        private static double readyAfter;

        static RoadsterShowroomValidation()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(ActiveKey, false)) return;
                readyAfter = EditorApplication.timeSinceStartup + 2d;
                Application.logMessageReceived += RecordError;
                EditorApplication.update += Validate;
            };
        }

        public static void RunBatch()
        {
            Check(Application.isBatchMode, "Run validation in an isolated batch-mode project.");
            PlayerSettings.companyName = "RoadsterValidation";
            PlayerSettings.productName = "Showroom";
            EditorSceneManager.OpenScene("Assets/01_Canh/MainScene.unity");
            SessionState.SetBool(ActiveKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static void RecordError(string message, string stack, LogType type)
        {
            if ((type == LogType.Error || type == LogType.Assert || type == LogType.Exception) &&
                !stack.Contains("UnityEditor.Search.SearchDatabase")) errors.Add(message);
        }

        private static void Validate()
        {
            if (EditorApplication.timeSinceStartup < readyAfter) return;
            EditorApplication.update -= Validate;
            const string report = "Library/RoadsterShowroomValidation.txt";
            try
            {
                var vehicle = Object.FindAnyObjectByType<RoadsterColorCustomizer>();
                Check(vehicle != null && vehicle.GetComponent<RoadsterHUD>() != null, "MainScene did not load the retained Roadster.");
                Check(RoadsterColorCustomizer.CarModelNames.Length == 5, "The showroom must offer five models.");
                VerifyVehicleSteering();
                Check(vehicle.GetComponent<Rigidbody>().isKinematic, "The preview car must stay parked.");
                GameObject[] roots = SceneManager.GetActiveScene().GetRootGameObjects();
                Check(Array.FindAll(roots, root => (root.hideFlags & HideFlags.DontSave) == 0).Length == 3,
                    "Unexpected persistent scene objects.");
                // FindAnyObjectByType excludes the runtime service's DontSave host.
                // Current observes showroom boot without creating audio in the validator.
                var audio = AuroraAudioSystem.Current;
                Check(audio != null && AuroraAudioSystem.HasRuntimeClips, "Procedural game audio did not initialize its generated clips.");
                Check(AuroraAudioSystem.ActiveListenerCount == 1, "The active camera must have one audio listener, without duplicates.");
                AuroraGameSettings audioSettings = AuroraGameSettings.Instance;
                audioSettings.ApplyAndSave();
                Check(Mathf.Approximately(PlayerPrefs.GetFloat("AuroraSettings.AudioMaster", -1f), audioSettings.MasterVolume) &&
                    Mathf.Approximately(PlayerPrefs.GetFloat("AuroraSettings.AudioMusic", -1f), audioSettings.MusicVolume) &&
                    Mathf.Approximately(PlayerPrefs.GetFloat("AuroraSettings.AudioEffects", -1f), audioSettings.EffectsVolume) &&
                    Mathf.Approximately(PlayerPrefs.GetFloat("AuroraSettings.AudioEngine", -1f), audioSettings.EngineVolume) &&
                    Mathf.Approximately(PlayerPrefs.GetFloat("AuroraSettings.AudioAmbience", -1f), audioSettings.AmbienceVolume),
                    "Audio volume controls were not persisted.");
                MethodInfo contentHeight = typeof(AuroraSettingsOverlay).GetMethod("EstimateTabContentHeight",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Check(contentHeight != null, "Settings content-height validation hook exists.");
                if (contentHeight != null)
                {
                    float uiTabHeight = (float)contentHeight.Invoke(null, new object[] { 4 });
                    float audioTabHeight = (float)contentHeight.Invoke(null, new object[] { 5 });
                    Check(uiTabHeight >= 537f && audioTabHeight >= 322f,
                        "UI and audio settings content heights include their last controls.");
                }
                AudioSource[] audioSources = Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include);
                foreach (AudioSource source in audioSources)
                    Check(AuroraAudioSystem.IsManagedSource(source), "Unexpected unowned AudioSource: " + source.name);
                Check(Object.FindAnyObjectByType<CharacterController>() == null, "An old character component is active.");
                foreach (GameObject root in roots)
                    foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                        Check(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject) == 0,
                            "Missing script on " + item.name);

                var input = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset")[0]);
                SerializedProperty axes = input.FindProperty("m_Axes");
                Check(axes.arraySize == 2, "Only the flycam's two relative mouse axes belong in the Input Manager.");
                for (int i = 0; i < axes.arraySize; i++)
                {
                    SerializedProperty axis = axes.GetArrayElementAtIndex(i);
                    string expected = i == 0 ? "Photo Mouse X" : "Photo Mouse Y";
                    Check(axis.FindPropertyRelative("m_Name").stringValue == expected &&
                        axis.FindPropertyRelative("type").intValue == 1 && axis.FindPropertyRelative("axis").intValue == i,
                        "Expected only the two flycam mouse axes and no legacy driving bindings.");
                }

                var hud = vehicle.GetComponent<RoadsterHUD>();
                var yawField = typeof(RoadsterHUD).GetField("targetYaw", BindingFlags.Instance | BindingFlags.NonPublic);
                var defaultYawField = typeof(RoadsterHUD).GetField("DefaultYaw", BindingFlags.Static | BindingFlags.NonPublic);
                Check(Mathf.Approximately((float)yawField.GetValue(hud), (float)defaultYawField.GetRawConstantValue()),
                    "An idle showroom on the launch screen must keep its default angle.");

                var stage = AuroraGarageStage.Ensure(vehicle);
                Check(stage.IsVisible && stage.PreviewTexture is RenderTexture target && target.IsCreated(),
                    "The production showroom did not render.");
                var lighting = stage.transform.Find("Studio lighting");
                Check(lighting != null && lighting.GetComponentInChildren<Renderer>(true) == null,
                    "Old workshop scenery was generated.");

                vehicle.ApplyCarModel(0);
                VerifyWheels(vehicle, "SupercarWheel");
                VerifyPaint(vehicle, "Metropolis/CarBodyPBR");
                vehicle.ApplyCarModel(1);
                VerifyWheels(vehicle, "Roadster2026Aero");
                VerifyPaint(vehicle, "Metropolis/RoadsterCoachwork");
                if (!vehicle.TryGetComponent(out RoadsterDoor door)) door = vehicle.gameObject.AddComponent<RoadsterDoor>();
                door.Initialize();
                door.SetShowroomPreview(true);
                Check(vehicle.transform.Find("TeslaRoadster_3D_Mesh/DriverDoor_VisualHinge") != null &&
                    vehicle.transform.Find("TeslaRoadster_3D_Mesh/PassengerDoor_VisualHinge") != null,
                    "The Thrust door geometry did not initialize.");
                var wing = vehicle.GetComponent<RoadsterActiveAero>();
                wing.SetMode(RoadsterActiveAero.WingMode.Deployed);
                wing.TickMechanism(2f, 0f, false, false);
                Check(wing.IsDeployed, "The Thrust wing could not deploy.");
                door.ClearShowroomPreview();
                for (int i = 2; i < RoadsterColorCustomizer.CarModelNames.Length; i++)
                {
                    vehicle.ApplyCarModel(i);
                    VerifyWheels(vehicle, "SupercarWheel");
                    VerifyPaint(vehicle, "Metropolis/CarBodyPBR");
                    foreach (string part in new[] { "Body", "Glass", "Carbon", "Headlight", "Taillight" })
                    {
                        Transform visual = vehicle.transform.Find("TeslaRoadster_3D_Mesh/TeslaRoadster_" + part);
                        Check(visual != null && visual.GetComponent<MeshFilter>().sharedMesh != null,
                            RoadsterColorCustomizer.CarModelNames[i] + " is missing its " + part + " mesh.");
                    }
                    Check(vehicle.transform.Find("Wheel_FL/Wheel_SpinRoot/Tyre_Tread")?.gameObject.activeSelf == true,
                        "The selected off-road model has no visible tread.");
                }
                vehicle.ApplyCarModel(0);
                VerifyWheels(vehicle, "SupercarWheel");
                VerifyPaint(vehicle, "Metropolis/CarBodyPBR");
                Check(vehicle.transform.Find("Tesla_Cockpit_Interior/Cabin_Occupants_Root") == null,
                    "The old character still exists in the cabin.");
                Check(errors.Count == 0, string.Join("\n", errors));

                File.WriteAllText(report, "PASS: MainScene, stationary launch camera, five cars, paint and wheel materials, off-road tread, Thrust doors and wing, generated audio clips, one managed listener, no unowned audio sources, and dedicated flycam axes.\nRuntime errors: 0\n");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                File.WriteAllText(report, "FAIL: " + error + "\n" + string.Join("\n", errors));
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
            finally
            {
                SessionState.EraseBool(ActiveKey);
                Application.logMessageReceived -= RecordError;
            }
        }

        private static void VerifyWheels(RoadsterColorCustomizer vehicle, string prefix)
        {
            foreach (string wheel in new[] { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR" })
            {
                Transform spin = vehicle.transform.Find(wheel + "/Wheel_SpinRoot");
                Mesh mesh = spin != null && spin.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
                Check(mesh != null && mesh.subMeshCount == 4 && mesh.name.StartsWith(prefix, StringComparison.Ordinal),
                    "The selected model is missing its wheel geometry for " + wheel);
            }
        }

        private static void VerifyPaint(RoadsterColorCustomizer vehicle, string shaderName)
        {
            Transform body = vehicle.transform.Find("TeslaRoadster_3D_Mesh/TeslaRoadster_Body");
            Material paint = body != null && body.TryGetComponent(out MeshRenderer renderer) ? renderer.sharedMaterial : null;
            Check(paint != null && paint.shader.name == shaderName && !AssetDatabase.Contains(paint),
                "The selected model must use its own preview paint with shader " + shaderName);
        }

        private static void VerifyVehicleSteering()
        {
            // Geometry and curb masses mirror AuroraPlayerCars; verify the exact inputs now
            // supplied by RoadsterIslandDrive instead of the legacy one-size-fits-all axle set.
            (float wheelbase, float track, float mass, float grip)[] models =
            {
                (2.731f, 1.61f, 1680f, 1.40f),
                (2.731f, 1.61f, 1680f, 1.40f),
                (2.60f, 1.80f, 1930f, 1.20f),
                (2.68f, 2.00f, 940f, 1.20f),
                (3.19f, 2.52f, 3350f, 1.20f),
            };

            for (int i = 0; i < models.Length; i++)
            {
                var model = models[i];
                RoadsterTireDynamics.SteeringAngles left = RoadsterTireDynamics.Steering(
                    .72f, 62f, 1f, model.grip, wheelbase: model.wheelbase, track: model.track, massKg: model.mass);
                RoadsterTireDynamics.SteeringAngles right = RoadsterTireDynamics.Steering(
                    -.72f, 62f, 1f, model.grip, wheelbase: model.wheelbase, track: model.track, massKg: model.mass);
                RoadsterTireDynamics.SteeringAngles fast = RoadsterTireDynamics.Steering(
                    .72f, 180f, 1f, model.grip, wheelbase: model.wheelbase, track: model.track, massKg: model.mass);

                bool finite = IsFinite(left.FrontLeft) && IsFinite(left.FrontRight) &&
                    IsFinite(left.RearLeft) && IsFinite(left.RearRight) &&
                    IsFinite(fast.FrontLeft) && IsFinite(fast.FrontRight);
                Check(finite, RoadsterColorCustomizer.CarModelNames[i] + " produces finite steering angles");

                bool mirrored = Mathf.Abs(left.FrontLeft + right.FrontRight) < .001f &&
                    Mathf.Abs(left.FrontRight + right.FrontLeft) < .001f &&
                    Mathf.Abs(left.RearLeft + right.RearRight) < .001f &&
                    Mathf.Abs(left.RearRight + right.RearLeft) < .001f;
                Check(mirrored, RoadsterColorCustomizer.CarModelNames[i] + " keeps symmetric left/right four-wheel steering");

                bool ackermann = Mathf.Abs(left.FrontLeft - left.FrontRight) > .01f;
                bool speedSensitive = Mathf.Abs(fast.FrontLeft) < Mathf.Abs(left.FrontLeft) &&
                    Mathf.Abs(fast.FrontRight) < Mathf.Abs(left.FrontRight);
                Check(ackermann && speedSensitive,
                    RoadsterColorCustomizer.CarModelNames[i] + " uses its wheelbase/track and limits steering at speed");
            }
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
