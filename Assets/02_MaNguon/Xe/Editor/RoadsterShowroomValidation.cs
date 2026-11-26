#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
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
                Check(vehicle.GetComponent<Rigidbody>().isKinematic, "The preview car must stay parked.");
                GameObject[] roots = SceneManager.GetActiveScene().GetRootGameObjects();
                Check(Array.FindAll(roots, root => (root.hideFlags & HideFlags.DontSave) == 0).Length == 3,
                    "Unexpected persistent scene objects.");
                Check(Object.FindAnyObjectByType<AudioSource>() == null && Object.FindAnyObjectByType<AudioListener>() == null &&
                    Object.FindAnyObjectByType<CharacterController>() == null, "An old audio or character component is active.");
                foreach (GameObject root in roots)
                    foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                        Check(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject) == 0,
                            "Missing script on " + item.name);

                var input = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset")[0]);
                Check(input.FindProperty("m_Axes").arraySize == 0, "Legacy input bindings are still installed.");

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

                File.WriteAllText(report, "PASS: MainScene, five cars, paint and wheel materials, off-road tread, Thrust doors and wing, and no legacy audio or input bindings.\nRuntime errors: 0\n");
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

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
