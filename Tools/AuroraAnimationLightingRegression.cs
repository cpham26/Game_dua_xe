#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    public static class AuroraAnimationLightingRegression
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly List<string> Results = new List<string>();
        private static IEnumerator run;
        private static bool waitingForExit, passed, oldReload;
        private static EnterPlayModeOptions oldOptions;
        private static double deadline;
        private static string output;

        public static void RunBatch()
        {
            output = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "AuroraAnimationLightingReview");
            Directory.CreateDirectory(output);
            Results.Clear();
            oldReload = EditorSettings.enterPlayModeOptionsEnabled;
            oldOptions = EditorSettings.enterPlayModeOptions;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorSceneManager.OpenScene("Assets/01_Canh/MainScene.unity");
            run = Exercise();
            deadline = EditorApplication.timeSinceStartup + 240;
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
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Animation / lighting review timed out.");
                if (!run.MoveNext()) Finish(true);
            }
            catch (Exception error)
            {
                Results.Add("FAIL: " + error);
                if (waitingForExit) Complete(); else Finish(false);
            }
        }

        private static IEnumerator Exercise()
        {
            while (AuroraGameModeController.Current == null || Camera.main == null) yield return null;
            AuroraGameModeController.Current.StartMode(AuroraPlayMode.FreeRoam);
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            settings.ApplyQualityPreset(2);
            Require(settings.AmbientOcclusionQuality == 1 && settings.FootstepEffects, "High preset enables medium contact shading and footstep particles.");
            settings.AmbientOcclusionQuality = 2;
            settings.NaturalCharacterMotion = false;
            settings.FootstepEffects = false;
            settings.ApplyAndSave();
            settings.AmbientOcclusionQuality = 0;
            settings.NaturalCharacterMotion = true;
            settings.FootstepEffects = true;
            Call(settings, "LoadFromPrefsForPlatform", false);
            Require(settings.AmbientOcclusionQuality == 2 && !settings.NaturalCharacterMotion && !settings.FootstepEffects,
                "All new preferences survive a reload independently of their in-memory values.");
            foreach (string key in new[] { "AmbientOcclusionQuality", "NaturalCharacterMotion", "FootstepEffects" })
                PlayerPrefs.DeleteKey("AuroraSettings." + key);
            Call(settings, "LoadFromPrefsForPlatform", false);
            Require(settings.AmbientOcclusionQuality == 1 && settings.NaturalCharacterMotion && settings.FootstepEffects,
                "An older High/custom profile receives safe defaults for missing preferences.");
            settings.ResetToDefaults();
            Require(settings.AmbientOcclusionQuality == 1 && settings.NaturalCharacterMotion && settings.FootstepEffects,
                "Restoring desktop defaults restores all new options.");
            settings.ApplyQualityPreset(0);
            Require(settings.AmbientOcclusionQuality == 0 && !settings.FootstepEffects, "Low preset disables the additional GPU and particle work.");
            Call(settings, "ResetToDefaultsForPlatform", true);
            Require(settings.AmbientOcclusionQuality == 0 && settings.NaturalCharacterMotion && settings.FootstepEffects,
                "Mobile defaults keep natural animation while avoiding the SSAO depth pass.");
            settings.ApplyQualityPreset(2);
            settings.ShowSideMirrors = false;
            settings.ApplyAll();
            Results.Add("PASS: preset budgets, persistence, migration and restore defaults.");

            RoadsterIslandDrive driver = Object.FindAnyObjectByType<RoadsterIslandDrive>();
            Require(driver != null, "The production vehicle exists for driver-inertia tests.");
            Rigidbody vehicleBody = driver.GetComponent<Rigidbody>();
            bool wasKinematic = vehicleBody.isKinematic;
            Vector3 savedVelocity = vehicleBody.linearVelocity;
            vehicleBody.isKinematic = false;
            RoadsterDriverAvatar avatar = RoadsterDriverAvatar.Ensure(driver.transform);
            Require(avatar != null, "The production cockpit has its seated character.");
            for (int model = 0; model < 3; model++)
            {
                Require((bool)Call(avatar, "TrySelectDriver", model), "All three drivers bind their production cockpit skeleton.");
                vehicleBody.linearVelocity = Vector3.zero;
                Call(avatar, "UpdateBodyMotion", .02f);
                for (int n = 1; n <= 30; n++)
                {
                    vehicleBody.linearVelocity = driver.transform.forward * (n * .16f);
                    Call(avatar, "UpdateBodyMotion", .02f);
                }
                Vector3 accelerationPose = (Vector3)Read(avatar, "torsoAngles");
                Require(accelerationPose.x < -1f && accelerationPose.x >= -4.5f, "The driver leans back under forward acceleration.");
                Call(avatar, "UpdateBodyMotion", 0f);
                Require(((Vector3)Read(avatar, "torsoAngles") - accelerationPose).sqrMagnitude < 1e-10f,
                    "Pausing freezes the current seated pose instead of snapping the torso to rest.");
                for (int n = 1; n <= 30; n++)
                {
                    vehicleBody.linearVelocity = driver.transform.forward * ((30 - n) * .16f);
                    Call(avatar, "UpdateBodyMotion", .02f);
                }
                Require(((Vector3)Read(avatar, "torsoAngles")).x > 1f, "The driver leans forward under braking.");
                settings.NaturalCharacterMotion = false;
                for (int n = 0; n < 80; n++) Call(avatar, "UpdateBodyMotion", .02f);
                Require(((Vector3)Read(avatar, "torsoAngles")).magnitude < .01f, "Disabling natural motion smoothly releases seated inertia.");
                settings.NaturalCharacterMotion = true;
            }
            vehicleBody.linearVelocity = savedVelocity;
            vehicleBody.isKinematic = wasKinematic;
            Results.Add("PASS: all three seated drivers respond to actual velocity changes and the natural-motion switch.");

            Type visualType = typeof(AuroraIslandCamera).Assembly.GetType("TeslaRoadster.UI.AuroraTravellerVisuals", true);
            Vector3 origin = new Vector3(-40, 700, 40);
            GameObject floor = Box("Animation review floor", origin + Vector3.down * .5f, new Vector3(30, 1, 30), new Color(.40f, .43f, .46f));
            GameObject step = Box("Animation review 16cm kerb", origin + new Vector3(.48f, .08f, 0), new Vector3(.85f, .16f, 3), new Color(.49f, .46f, .40f));
            Physics.SyncTransforms();
            var rigs = new List<GameObject>();
            int index = 0;
            foreach (string name in new[] { "Driver_Minh", "Driver_Linh", "Driver_Khai" })
            {
                var root = new GameObject("Animation review " + name);
                root.transform.position = origin + Vector3.up * .025f;
                GameObject asset = Resources.Load<GameObject>("AuroraDrivers/" + name);
                Require(asset != null, name + " loads from the shipped resources.");
                GameObject model = Object.Instantiate(asset, root.transform, false);
                object visual = Activator.CreateInstance(visualType, Members, null, new object[] { root.transform, model.transform, true }, null);
                Transform Bone(string bone) => model.GetComponentsInChildren<Transform>().First(t => t.name == bone);
                Transform left = Bone("LeftFoot"), right = Bone("RightFoot");
                for (int n = 0; n < 50; n++) Call(visual, "StepHumanGrounded", 0f, 0f, .02f, true, true);
                float ankleDifference = Mathf.Abs(left.position.y - right.position.y);
                Require(ankleDifference > .085f && ankleDifference < .23f,
                    name + $" independently adapts the two ankles to a 16cm kerb ({ankleDifference:F3}m).");
                if (index == 0) CaptureRig(root.transform, "01-Foot-contact-kerb.png");
                step.SetActive(false);
                Physics.SyncTransforms();
                foreach (int fps in new[] { 30, 120 })
                {
                    root.transform.SetPositionAndRotation(origin + new Vector3(-4, .025f, -3), Quaternion.identity);
                    float dt = 1f / fps;
                    float maxSlide = 0;
                    Vector3 previousFoot = left.position;
                    bool previousStance = false;
                    for (int n = 0; n < fps * 3; n++)
                    {
                        root.transform.position += Vector3.forward * (1.25f * dt);
                        Call(visual, "StepHumanGrounded", 1.25f * dt, 1.25f, dt, true, true);
                        float phase = (float)Read(visual, "GaitPhase");
                        float cycle = Mathf.Repeat(phase / (2 * Mathf.PI) + .25f, 1f);
                        bool stance = cycle > .12f && cycle < .48f;
                        if (n > fps / 2 && stance && previousStance)
                            maxSlide = Mathf.Max(maxSlide, Vector3.ProjectOnPlane(left.position - previousFoot, Vector3.up).magnitude);
                        previousFoot = left.position;
                        previousStance = stance;
                        if (index == 0 && fps == 30 && n % 30 == 15)
                            CaptureRig(root.transform, "Walk-pose-" + n + ".png");
                        foreach (Transform bone in model.GetComponentsInChildren<Transform>())
                            Require(Finite(bone.position) && Finite(bone.rotation), name + " has finite joint transforms.");
                    }
                    Require(maxSlide < .035f, name + $" stance foot stays planted at {fps}fps (max frame slide {maxSlide:F4}m).");
                    Results.Add($"PASS: {name}, {fps}fps, stance foot max movement {maxSlide:F4}m/frame.");
                }
                root.transform.SetPositionAndRotation(origin + new Vector3(index * 1.35f - 1.35f, .025f, 0), Quaternion.identity);
                for (int n = 0; n < 30; n++) Call(visual, "StepHumanGrounded", .04f, 2f, .02f, true, true);
                float phaseBefore = (float)Read(visual, "GaitPhase");
                Call(visual, "SetVerticalMotion", 4f);
                for (int n = 0; n < 12; n++) Call(visual, "StepHumanGrounded", .06f, 3f, .02f, true, false);
                Require(Mathf.Approximately(phaseBefore, (float)Read(visual, "GaitPhase")), "A jump does not cycle the feet against invisible ground.");
                if (index == 0) CaptureRig(root.transform, "Jump-pose.png");
                Call(visual, "NotifyLanding", 8f);
                Require((float)Read(visual, "landingCompression") > .07f, "A hard landing produces bounded knee compression.");
                if (index == 0)
                {
                    Call(visual, "StepHumanGrounded", 0f, 0f, .02f, true, true);
                    CaptureRig(root.transform, "Landing-pose.png");
                }
                for (int n = 0; n < 100; n++) Call(visual, "StepHumanGrounded", 0f, 0f, .02f, true, true);
                Require((float)Read(visual, "landingCompression") < .002f, "Landing compression settles back to the standing pose.");
                Call(visual, "Dispose");
                rigs.Add(root);
                index++;
                step.SetActive(true);
                Physics.SyncTransforms();
            }
            step.SetActive(false);
            CaptureRig(rigs[1].transform, "02-Drivers-natural-stance.png", 5f);
            foreach (GameObject rig in rigs) { rig.SetActive(false); Object.Destroy(rig); }
            Results.Add("PASS: all three skeletons, asymmetric ground contact, jump state and landing recovery.");

            floor.transform.rotation = Quaternion.Euler(0, 0, 12f);
            Physics.SyncTransforms();
            foreach (string assetPath in new[] { "Assets/04_NhanVat/NPC_Duy.fbx", "Assets/04_NhanVat/NPC_Lan.fbx", "Assets/04_NhanVat/NPC_Khoa.fbx" })
            {
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                Require(asset != null, "The shipped NPC is available: " + assetPath);
                var root = new GameObject("Slope animation " + asset.name);
                root.transform.position = origin + Vector3.up * .025f;
                GameObject model = Object.Instantiate(asset, root.transform, false);
                object visual = Activator.CreateInstance(visualType, Members, null, new object[] { root.transform, model.transform, true }, null);
                var bones = model.GetComponentsInChildren<Transform>();
                Transform left = bones.First(t => t.name == "LeftFoot"), right = bones.First(t => t.name == "RightFoot");
                for (int n = 0; n < 70; n++) Call(visual, "StepHumanGrounded", 0f, 0f, .02f, true, true);
                Require(Mathf.Abs(left.position.y - right.position.y) > .018f,
                    asset.name + " adapts to an actual 12-degree cross slope.");
                Vector3 originalHip = bones.First(t => t.name == "Hips").localPosition;
                Call(visual, "StepHumanGrounded", 0f, 0f, 0f, true, true);
                Require((bones.First(t => t.name == "Hips").localPosition - originalHip).sqrMagnitude < 1e-10f,
                    "A paused simulation does not advance procedural animation.");
                CaptureRig(root.transform, "Slope-" + asset.name + ".png");
                settings.NaturalCharacterMotion = false;
                for (int n = 0; n < 40; n++) Call(visual, "StepHumanGrounded", .02f, 1f, .02f, true, true);
                Require((float)Read(visual, "footContactWeight") < .001f, "The natural-motion setting releases terrain IK.");
                settings.NaturalCharacterMotion = true;
                Call(visual, "Dispose");
                root.SetActive(false);
                Object.Destroy(root);
            }
            floor.transform.rotation = Quaternion.identity;
            Physics.SyncTransforms();
            Results.Add("PASS: three shipped NPC skeletons on a 12-degree slope, pause and the animation switch.");

            Type effectType = typeof(AuroraIslandCamera).Assembly.GetType("TeslaRoadster.UI.AuroraFootstepEffects", true);
            object effects = Activator.CreateInstance(effectType, Members, null, new object[] { floor.transform }, null);
            Vector3 impact = origin + Vector3.up * .03f;
            Call(effects, "Emit", impact, Vector3.up, false, 0f, false);
            Require(floor.GetComponentsInChildren<ParticleSystem>().Length == 0, "Dry paving does not create artificial dust.");
            Call(effects, "Emit", impact, Vector3.up, true, 0f, false);
            Require(floor.GetComponentsInChildren<ParticleSystem>().Length == 1, "Loose ground creates one reusable dust pool.");
            Call(effects, "Emit", impact, Vector3.up, false, .8f, true);
            Require(floor.GetComponentsInChildren<ParticleSystem>().Length == 2, "Wet ground creates a separate water pool.");
            for (int n = 0; n < 80; n++) Call(effects, "Emit", impact, Vector3.up, n % 2 == 0, n % 2 == 0 ? 0f : 1f, true);
            foreach (ParticleSystem particles in floor.GetComponentsInChildren<ParticleSystem>())
                Require(particles.particleCount <= 96, "A long run keeps the particle pool capped.");
            settings.FootstepEffects = false;
            Call(effects, "Clear");
            Call(effects, "Emit", impact, Vector3.up, true, 1f, true);
            Require(floor.GetComponentsInChildren<ParticleSystem>().All(p => p.particleCount == 0), "The footstep switch stops new emissions.");
            Call(effects, "Dispose");
            settings.FootstepEffects = true;
            Results.Add("PASS: surface-specific particle emissions, 96-particle caps and disabled setting.");

            foreach (string name in new[] { "AuroraAmbientOcclusion", "AuroraFootstepParticle" })
            {
                Shader shader = Resources.Load<Shader>("Shaders/" + name);
                Require(shader != null && shader.isSupported, name + " is supported on the current graphics device.");
                Require(!ShaderUtil.GetShaderMessages(shader).Any(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),
                    name + " compiles without shader errors.");
            }
            floor.SetActive(false);
            GameObject aoFloor = Box("AO review floor", origin + Vector3.down * .25f, new Vector3(10, .5f, 10), new Color(.58f, .58f, .58f));
            GameObject cube = Box("AO review cube", origin + new Vector3(0, .65f, 0), new Vector3(1.3f, 1.3f, 1.3f), new Color(.60f, .60f, .60f));
            GameObject wall = Box("AO review wall", origin + new Vector3(0, 1.1f, 1), new Vector3(5, 2.2f, .25f), new Color(.63f, .62f, .59f));
            var cameraRoot = new GameObject("AO review camera");
            Camera view = cameraRoot.AddComponent<Camera>();
            view.enabled = false;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(.21f, .31f, .42f);
            view.nearClipPlane = .05f;
            view.farClipPlane = 80f;
            view.allowMSAA = false;
            view.transform.position = origin + new Vector3(3.1f, 2.3f, -4.2f);
            view.transform.LookAt(origin + Vector3.up * .65f);
            AuroraAmbientOcclusion ao = cameraRoot.AddComponent<AuroraAmbientOcclusion>();
            settings.AmbientOcclusionQuality = 0;
            settings.ApplyAll();
            Color32[] before = Capture(view, "03-Contact-shadows-off.png");
            settings.AmbientOcclusionQuality = 2;
            settings.ApplyAll();
            Require((view.depthTextureMode & DepthTextureMode.Depth) != 0, "Contact shading requests actual scene depth.");
            Color32[] after = Capture(view, "04-Contact-shadows-high.png");
            double totalDarkening = 0;
            int changed = 0;
            for (int n = 0; n < before.Length; n++)
            {
                int difference = before[n].r + before[n].g + before[n].b - after[n].r - after[n].g - after[n].b;
                totalDarkening += difference / (3d * 255d);
                if (difference > 6) changed++;
            }
            double average = totalDarkening / before.Length;
            Require(average > .00015 && average < .12 && changed > 150, $"Contact shading visibly darkens contacts without crushing the scene ({average:F5}, {changed} pixels).");
            Results.Add($"PASS: opaque contact shading renders: average darkening {average:F5}, {changed} changed pixels at 960x540.");
            settings.AmbientOcclusionQuality = 0;
            settings.ApplyAll();
            Require((view.depthTextureMode & DepthTextureMode.Depth) == 0, "Disabling SSAO releases its owned depth pass.");
            Color32[] disabled = Capture(view, "05-Contact-shadows-disabled-again.png");
            Require(before.Zip(disabled, (a, b) => Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b)).Average() < .3,
                "Disabling SSAO restores the original image without a retained texture.");
            view.depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            settings.AmbientOcclusionQuality = 1;
            settings.ApplyAll();
            settings.AmbientOcclusionQuality = 0;
            settings.ApplyAll();
            Require(view.depthTextureMode == (DepthTextureMode.Depth | DepthTextureMode.MotionVectors),
                "SSAO preserves depth and motion-vector requests owned by another effect.");
            view.depthTextureMode = DepthTextureMode.None;
            var overlay = GameObject.CreatePrimitive(PrimitiveType.Cube);
            overlay.name = "Transparent queue overlay";
            overlay.transform.SetPositionAndRotation(view.transform.position + view.transform.forward * 1.2f,
                view.transform.rotation);
            overlay.transform.localScale = new Vector3(.82f, .56f, .10f);
            // Use a built-in unlit shader and an unmistakable, camera-facing
            // geometry control, then explicitly place it in the transparent
            // queue. This isolates pass ordering from scene lighting/materials.
            Shader overlayShader = Shader.Find("Unlit/Color") ?? Shader.Find("Unlit/Transparent");
            Require(overlayShader != null && overlayShader.isSupported, "A transparent-layer control shader is available.");
            var overlayMaterial = new Material(overlayShader)
            {
                color = new Color(.95f, .04f, .95f, 1f),
                renderQueue = (int)RenderQueue.Transparent
            };
            if (overlayMaterial.HasProperty("_ZWrite")) overlayMaterial.SetInt("_ZWrite", 0);
            if (overlayMaterial.HasProperty("_SrcBlend")) overlayMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (overlayMaterial.HasProperty("_DstBlend")) overlayMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            overlay.GetComponent<Renderer>().sharedMaterial = overlayMaterial;
            Color32[] transparentBefore = Capture(view, "08-Transparent-layer-off.png");
            settings.AmbientOcclusionQuality = 2;
            settings.ApplyAll();
            Color32[] transparentAfter = Capture(view, "09-Transparent-layer-on.png");
            int overlayPixels = 0;
            for (int n = 0; n < transparentBefore.Length; n++)
                if (transparentBefore[n].r > 180 && transparentBefore[n].b > 180 && transparentBefore[n].g < 110)
                {
                    overlayPixels++;
                    Require(Math.Abs(transparentBefore[n].g - transparentAfter[n].g) < 2,
                        "A transparent-queue surface renders after SSAO and is not darkened by geometry behind it.");
                }
            Require(overlayPixels > 300, "The transparent-queue control was actually visible in the render.");
            overlay.SetActive(false);
            Object.Destroy(overlay); Object.Destroy(overlayMaterial);
            Results.Add("PASS: external depth ownership and transparent-pass ordering.");
            settings.AntiAliasing = AuroraGameSettings.AntiAliasingMode.Msaa4x;
            settings.AmbientOcclusionQuality = 0;
            settings.ApplyAll();
            view.allowMSAA = true;
            Color32[] msaaBefore = Capture(view, "10-MSAA-contact-off.png", 4);
            settings.AmbientOcclusionQuality = 2;
            settings.ApplyAll();
            Color32[] msaaAfter = Capture(view, "11-MSAA-contact-on.png", 4);
            double msaaDarkening = msaaBefore.Zip(msaaAfter,
                (a, b) => (a.r + a.g + a.b - b.r - b.g - b.b) / (3d * 255d)).Average();
            Require(msaaDarkening > .00015 && msaaDarkening < .12, "SSAO remains valid on a resolved 4x MSAA source.");
            Results.Add($"PASS: MSAA render path, average contact darkening {msaaDarkening:F5}.");
            Object.Destroy(cameraRoot);
            Object.Destroy(aoFloor); Object.Destroy(cube); Object.Destroy(wall); Object.Destroy(floor);
            settings.ResetToDefaults();
            yield return null;
            Camera main = Camera.main;
            var gameplayAo = main.GetComponent<AuroraAmbientOcclusion>();
            Require(gameplayAo != null && gameplayAo.enabled, "The actual gameplay camera has contact shading enabled on High.");
            TestGraphicsTiers(settings, main);
            Capture(main, "06-Island-day.png");
            settings.TimeOfDayHours = 17.75f;
            settings.Weather = AuroraGameSettings.WeatherMode.Rain;
            settings.ApplyAll();
            for (int n = 0; n < 90; n++) yield return null;
            Capture(main, "07-Island-rain-sunset.png");
            settings.ResetToDefaults();
            Results.Add("PASS: actual gameplay camera, daylight and rainy sunset rendered for visual review.");
        }

        private static void TestGraphicsTiers(AuroraGameSettings settings, Camera main)
        {
            var driveView = main.GetComponent<AuroraIslandCamera>();
            var driver = Object.FindAnyObjectByType<RoadsterIslandDrive>();
            var mirrors = Read(driveView, "sideMirrors");
            var probe = driver.GetComponentsInChildren<ReflectionProbe>(true)
                .Single(candidate => candidate.name == "Vehicle_Underbody_ReflectionProbe");
            var gameplayAo = main.GetComponent<AuroraAmbientOcclusion>();
            void CheckMirrors(int preset, int width, float distance)
            {
                Call(mirrors, "Update", main, driver, preset);
                var target = (RenderTexture)Read(mirrors, "left");
                var mirrorCamera = (Camera)Read(mirrors, "camera");
                Require(target.IsCreated() && target.width == width && Mathf.Approximately(mirrorCamera.farClipPlane, distance),
                    "The mirror camera must use the expected budget for quality level " + preset + ".");
            }

            settings.ApplyQualityPreset(0);
            Require(!gameplayAo.enabled && (main.depthTextureMode & DepthTextureMode.Depth) == 0 && !probe.enabled,
                "Low skips the opaque effect and its depth pass, and turns off the dynamic car probe.");
            CheckMirrors(0, 160, 80f);
            settings.ApplyQualityPreset(4);
            Require(gameplayAo.enabled && probe.enabled && probe.resolution == 256,
                "Ultra restores contact shading and renders a sharper car reflection cubemap.");
            CheckMirrors(4, 480, 165f);
            Call(mirrors, "Dispose");
            settings.ResetToDefaults();
            Require(gameplayAo.enabled && probe.enabled && probe.resolution == 64,
                "Restoring High returns the live effects to their default budget.");
            Results.Add("PASS: gameplay AO, realtime car reflections and off-screen mirrors follow quality changes.");

            var water = GameObject.Find("Biển Aurora").GetComponent<MeshRenderer>().sharedMaterial;
            var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            var viewObject = new GameObject("Coastal water test camera");
            try
            {
                Require(water.shader.isSupported, "The production coastal water shader is supported.");
                plane.layer = 31;
                plane.transform.localScale = new Vector3(16f, 1f, 16f);
                plane.GetComponent<MeshRenderer>().sharedMaterial = water;
                var view = viewObject.AddComponent<Camera>();
                view.enabled = false;
                view.cullingMask = 1 << plane.layer;
                view.clearFlags = CameraClearFlags.SolidColor;
                view.backgroundColor = Color.gray;
                view.transform.SetPositionAndRotation(new Vector3(0f, 3.5f, -8f), Quaternion.Euler(25f, 15f, 0f));

                Color32[] RenderWater(AuroraGameSettings.WaterDetailMode detail)
                {
                    settings.WaterDetail = detail;
                    settings.ApplyAll();
                    return Capture(view, "12-Water-" + detail + ".png");
                }
                Color32[] standard = RenderWater(AuroraGameSettings.WaterDetailMode.Standard);
                var low = RenderWater(AuroraGameSettings.WaterDetailMode.Low);
                var ultra = RenderWater(AuroraGameSettings.WaterDetailMode.Ultra);
                double Difference(Color32[] frame) => standard.Zip(frame, (a, b) =>
                    Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b)).Average();
                Require(Difference(low) > .1 && Difference(ultra) > .1,
                    "Both water shader variants must produce distinct pixels on the production material.");
                Results.Add("PASS: Standard, Low and Ultra water shader variants render on the production material.");
            }
            finally
            {
                Object.Destroy(plane);
                Object.Destroy(viewObject);
                settings.ResetToDefaults();
            }
        }

        private static void CaptureRig(Transform rig, string file, float distance = 2.6f)
        {
            var go = new GameObject("Animation review portrait");
            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false;
            camera.nearClipPlane = .03f;
            camera.farClipPlane = 40f;
            camera.transform.position = rig.position + new Vector3(distance * .5f, 1.2f, distance);
            camera.transform.LookAt(rig.position + Vector3.up * .83f);
            Capture(camera, file);
            Object.Destroy(go);
        }

        private static Color32[] Capture(Camera camera, string file, int msaa = 1)
        {
            var previous = camera.targetTexture;
            var active = RenderTexture.active;
            var descriptor = new RenderTextureDescriptor(960, 540, RenderTextureFormat.ARGB32, 24) { msaaSamples = msaa };
            descriptor.msaaSamples = Mathf.Max(1, SystemInfo.GetRenderTextureSupportedMSAASampleCount(descriptor));
            var rt = RenderTexture.GetTemporary(descriptor);
            RenderTexture resolved = null;
            var texture = new Texture2D(960, 540, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = rt;
                camera.Render();
                if (rt.antiAliasing > 1)
                {
                    resolved = RenderTexture.GetTemporary(960, 540, 0, RenderTextureFormat.ARGB32);
                    Graphics.Blit(rt, resolved);
                }
                RenderTexture.active = resolved != null ? resolved : rt;
                texture.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                texture.Apply();
                File.WriteAllBytes(Path.Combine(output, file), texture.EncodeToPNG());
                return texture.GetPixels32();
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(rt);
                if (resolved != null) RenderTexture.ReleaseTemporary(resolved);
                Object.Destroy(texture);
            }
        }

        private static GameObject Box(string name, Vector3 position, Vector3 scale, Color color)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.position = position;
            box.transform.localScale = scale;
            box.GetComponent<Renderer>().material.color = color;
            return box;
        }

        private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        private static bool Finite(Quaternion v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z) && float.IsFinite(v.w);
        private static object Read(object target, string name) => target.GetType().GetField(name, Members)?.GetValue(target)
            ?? target.GetType().GetProperty(name, Members)?.GetValue(target)
            ?? throw new MissingMemberException(target.GetType().Name, name);
        private static object Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Members).Invoke(target, args);
        private static void Require(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
        private static void Finish(bool success)
        {
            passed = success;
            waitingForExit = true;
            EditorApplication.ExitPlaymode();
        }
        private static void Complete()
        {
            EditorApplication.update -= Tick;
            EditorSettings.enterPlayModeOptionsEnabled = oldReload;
            EditorSettings.enterPlayModeOptions = oldOptions;
            Results.Add("Outcome: " + (passed ? "PASS" : "FAIL"));
            string report = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "AuroraAnimationLightingRegression.txt");
            File.WriteAllLines(report, Results);
            EditorApplication.Exit(passed ? 0 : 1);
        }
    }
}
#endif
