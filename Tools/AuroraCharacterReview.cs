#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    // Installed only into the disposable fixture by Run-AuroraCharacterReview.ps1.
    public static class AuroraCharacterReview
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly string[] Names = { "Driver_Minh", "Driver_Linh", "Driver_Khai", "NPC_Duy", "NPC_Lan", "NPC_Khoa" };
        private static readonly string[] Bones = {
            "Hips", "Spine", "Chest", "Neck", "Head",
            "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand",
            "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand",
            "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes",
            "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes"
        };
        private static readonly StringBuilder Report = new StringBuilder();
        private static readonly List<string> Failures = new List<string>();
        private static readonly List<Object> Owned = new List<Object>();
        private static string output, label;
        private static GameObject root;
        private static Camera camera;
        private static Renderer floorRenderer;
        private const string PlayReviewKey = "Aurora.CharacterReview.Play";
        private static readonly List<GameObject> PlayActors = new List<GameObject>();
        private static readonly List<object> PlayWalkers = new List<object>();
        private static RoadsterDriverAvatar playAvatar;
        private static RoadsterCabinDetail playCabin;
        private static GameObject playVehicle;
        private static int playDriver, playFrame, playLastFrame = -1;
        private static float playClock, playMinimumGrip;

        [InitializeOnLoadMethod]
        private static void RegisterPlayReview()
        {
            EditorApplication.playModeStateChanged -= OnPlayState;
            EditorApplication.playModeStateChanged += OnPlayState;
        }

        public static void RunPlayModeBatch()
        {
            Require(Application.isBatchMode && File.Exists(Path.Combine(Directory.GetCurrentDirectory(), ".aurora-character-fixture")),
                "Run only through the disposable fixture runner.");
            SessionState.SetString(PlayReviewKey + ".output", Path.GetFullPath(Argument("-auroraCharacterOutput")));
            SessionState.SetString(PlayReviewKey + ".label", Argument("-auroraCharacterLabel") ?? "PlayMode");
            SessionState.SetBool(PlayReviewKey, true);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // Let Unity's queued startup callbacks create its default Search
            // database before isPlayingOrWillChangePlaymode prevents creation.
            EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }

        private static void OnPlayState(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(PlayReviewKey, false) || state != PlayModeStateChange.EnteredPlayMode) return;
            output = SessionState.GetString(PlayReviewKey + ".output", "");
            label = SessionState.GetString(PlayReviewKey + ".label", "PlayMode");
            Directory.CreateDirectory(output);
            Report.Clear(); Failures.Clear(); PlayActors.Clear(); PlayWalkers.Clear(); Owned.Clear();
            Report.AppendLine("Aurora character runtime smoke review: " + label);
            Report.AppendLine("Application.isPlaying=" + Application.isPlaying + "; Unity " + Application.unityVersion);
            Report.AppendLine("Isolated runtime fixture: production walking, cabin and driver IK driven across real Unity frames; source island scene is not modified.");
            Application.logMessageReceived += OnLog;
            try
            {
                Require(Application.isPlaying, "Unity did not enter Play Mode.");
                Application.runInBackground = true;
                root = new GameObject("Runtime character review");
                SetupStudio();
                foreach (string name in Names)
                {
                    var actor = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(AssetPath(name)), root.transform, false);
                    actor.name = name;
                    actor.transform.position = new Vector3(8f + PlayActors.Count * 1.1f, 0f, 0f);
                    foreach (var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.updateWhenOffscreen = true;
                    ValidateActor(actor, name.StartsWith("Driver_", StringComparison.Ordinal));
                    PlayActors.Add(actor); PlayWalkers.Add(Walking(actor.transform));
                }
                playVehicle = new GameObject("Production runtime cabin");
                playVehicle.transform.SetParent(root.transform, false);
                playVehicle.SetActive(false);
                var appearance = playVehicle.AddComponent<RoadsterColorCustomizer>();
                appearance.enabled = false;
                typeof(RoadsterColorCustomizer).GetField("currentCarModelIndex", AnyInstance).SetValue(appearance, 1);
                new GameObject("Tesla_Cockpit_Interior").transform.SetParent(playVehicle.transform, false);
                playCabin = RoadsterCabinDetail.EnsureDetails(playVehicle.transform);
                playAvatar = RoadsterDriverAvatar.Ensure(playVehicle.transform);
                playVehicle.SetActive(true);
                playDriver = 0; playFrame = 0; playClock = 0f; playLastFrame = -1; playMinimumGrip = 100f;
                Require(SelectRuntimeDriver(playDriver), "Runtime driver selection failed.");
                EditorApplication.update += OnPlayFrame;
            }
            catch (Exception error) { Failures.Add(error.ToString()); FinishPlayReview(); }
        }

        private static void OnPlayFrame()
        {
            if (!Application.isPlaying || Time.frameCount == playLastFrame) return;
            playLastFrame = Time.frameCount;
            try
            {
                float dt = Time.deltaTime;
                Require(Finite(dt) && dt > 0f, "Runtime frame must have a positive finite deltaTime.");
                playClock += Mathf.Min(dt, .05f); playFrame++;
                for (int i = 0; i < PlayActors.Count; i++) Step(PlayWalkers[i], 1.25f * dt, 1.25f, dt);
                string gear = playClock < .30f ? "P" : playClock < 1.30f ? "D" : "R";
                float steer = Mathf.Sin(playClock * 3f);
                playAvatar.UpdatePose(steer, 45f, .7f, playClock > 1.8f, gear);
                bool firstPerson = playClock > .72f && playClock < .95f;
                playAvatar.SetFirstPersonMode(firstPerson);
                var skins = playAvatar.GetComponentsInChildren<SkinnedMeshRenderer>();
                var headSkin = skins.Single(s => s.name.EndsWith("_Head", StringComparison.Ordinal));
                var bodySkin = skins.Single(s => s.name.EndsWith("_Body", StringComparison.Ordinal));
                Require(headSkin.enabled != firstPerson && bodySkin.enabled, "Runtime head hiding changed body visibility.");
                for (int i = 0; i < bodySkin.sharedMesh.blendShapeCount; i++)
                {
                    float weight = bodySkin.GetBlendShapeWeight(i);
                    Require(Finite(weight) && weight >= 0f && weight <= 100f, "Invalid runtime finger grip.");
                    playMinimumGrip = Mathf.Min(playMinimumGrip, weight);
                }
                if (playFrame % 20 == 0)
                {
                    foreach (var skin in skins) ValidateBaked(skin, "Runtime driver frame " + playFrame);
                    foreach (var actor in PlayActors)
                        foreach (var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>()) ValidateBaked(skin, actor.name + " runtime walk");
                }
                if (playClock < 2.25f) return;
                Require(playMinimumGrip < 75f, "Right hand never released its steering grip while changing gear in runtime.");
                playAvatar.SetFirstPersonMode(false);
                Capture(new Vector3(-1.55f, 1.25f, 1.35f), new Vector3(-.30f, .86f, .02f), 39f,
                    Names[playDriver] + "-RuntimeCockpit", 1920, 1440);
                Report.AppendLine("PASS runtime: " + Names[playDriver] + "; live frames=" + playFrame +
                    "; simulated seconds=" + playClock.ToString("F3") + "; gears=P,D,R; changing steer; throttle/brake; head hiding; minimum grip=" + playMinimumGrip.ToString("F2"));
                playDriver++;
                if (playDriver >= 3)
                {
                    Report.AppendLine("PASS runtime walking: all six actors stepped and baked across live Unity frames.");
                    FinishPlayReview(); return;
                }
                Require(SelectRuntimeDriver(playDriver), "Runtime driver swap failed.");
                playClock = 0f; playFrame = 0; playMinimumGrip = 100f;
            }
            catch (Exception error) { Failures.Add(error.ToString()); FinishPlayReview(); }
        }

        private static void FinishPlayReview()
        {
            EditorApplication.update -= OnPlayFrame;
            Application.logMessageReceived -= OnLog;
            SessionState.EraseBool(PlayReviewKey);
            Report.AppendLine("RESULT: " + (Failures.Count == 0 ? "PASS" : "FAIL") + "; failures=" + Failures.Count);
            foreach (string failure in Failures) Report.AppendLine("FAIL: " + failure);
            File.WriteAllText(Path.Combine(output, label + "-Review.txt"), Report.ToString());
            EditorApplication.Exit(Failures.Count == 0 ? 0 : 1);
        }

        private static bool SelectRuntimeDriver(int index) => (bool)typeof(RoadsterDriverAvatar)
            .GetMethod("TrySelectDriver", AnyInstance, null, new[] { typeof(int) }, null)
            .Invoke(playAvatar, new object[] { index });

        public static void RunBatch()
        {
            int exit = 1;
            try
            {
                output = Path.GetFullPath(Argument("-auroraCharacterOutput") ?? "Library/AuroraCharacterReview");
                label = Argument("-auroraCharacterLabel") ?? "After";
                Directory.CreateDirectory(output);
                Require(Application.isBatchMode && File.Exists(Path.Combine(Directory.GetCurrentDirectory(), ".aurora-character-fixture")),
                    "Run only through the disposable fixture runner.");
                Report.AppendLine("Aurora character review: " + label);
                Report.AppendLine("Unity " + Application.unityVersion + "; " + SystemInfo.graphicsDeviceName + "; " + QualitySettings.activeColorSpace);
                Report.AppendLine("Actual imported FBX assets; production walking and cockpit code; fixed cameras and lighting for Before/After.");
                Report.AppendLine("Edit-mode regression: walking uses explicit dt; cockpit tests call production UpdatePose (Time.deltaTime may be zero).");
                Application.logMessageReceived += OnLog;
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                root = new GameObject("Aurora character review studio");
                SetupStudio();
                var actors = new List<GameObject>();
                foreach (string name in Names)
                {
                    string path = AssetPath(name);
                    // Editor-only read access is changed exclusively in the disposable fixture.
                    // Vertex weights, bind poses and production material import remain unchanged.
                    var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                    Require(importer != null, "Missing model importer: " + path);
                    if (!importer.isReadable) { importer.isReadable = true; importer.SaveAndReimport(); }
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    Require(asset != null, "Missing actor: " + path);
                    var actor = Object.Instantiate(asset, root.transform, false);
                    actor.name = name;
                    foreach (Transform t in actor.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;
                    foreach (var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true)) skin.updateWhenOffscreen = true;
                    actors.Add(actor);
                    RunCheck(name + " import", () => ValidateActor(actor, name.StartsWith("Driver_", StringComparison.Ordinal)));
                    actor.SetActive(false);
                }

                foreach (var actor in actors)
                {
                    actor.SetActive(true);
                    actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    object walking = Walking(actor.transform);
                    // The same arm relaxation used in the real driver cards / street pedestrians.
                    Step(walking, 0f, 0f, 0f);
                    // Anchor framing to the retained skeleton, so each role's shorter/taller
                    // scale gets the same facial framing before and after the geometry update.
                    Transform head = actor.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Head");
                    Vector3 portraitTarget = head.position + Vector3.up * .09f;
                    Capture(portraitTarget + new Vector3(.105f, .035f, 1.10f), portraitTarget, 26f,
                        actor.name + "-Portrait", 1440, 1800);
                    Capture(new Vector3(1.40f, 1.07f, 3.7f), new Vector3(0f, .88f, 0f), 31f,
                        actor.name + "-FullBody", 1440, 1800);
                    Transform hand = actor.GetComponentsInChildren<Transform>(true).Single(t => t.name == "LeftHand");
                    Vector3 handTarget = hand.position + Vector3.down * .065f;
                    Capture(handTarget + new Vector3(.17f, .06f, .43f), handTarget, 33f,
                        actor.name + "-HandDetail", 1440, 1440);
                    Capture(new Vector3(.43f, .31f, .75f), new Vector3(0f, .09f, .04f), 35f,
                        actor.name + "-ShoeDetail", 1440, 1100);
                    RunCheck(actor.name + " walking", () => ValidateWalking(actor, walking));
                    actor.SetActive(false);
                }
                CaptureLineup(actors.Take(3).ToArray(), "Drivers", false);
                CaptureLineup(actors.Skip(3).ToArray(), "NPCs", false);
                CaptureLineup(actors.Take(3).ToArray(), "Drivers-Walking", true);
                CaptureLineup(actors.Skip(3).ToArray(), "NPCs-Walking", true);
                RunCheck("Production roster and seated cockpit", ValidateCockpit);
                Report.AppendLine("RESULT: " + (Failures.Count == 0 ? "PASS" : "FAIL") + "; failures=" + Failures.Count);
                foreach (string failure in Failures) Report.AppendLine("FAIL: " + failure);
                exit = Failures.Count == 0 ? 0 : 1;
            }
            catch (Exception error)
            {
                Report.AppendLine("FATAL: " + error);
                Debug.LogException(error);
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                if (output != null)
                {
                    Directory.CreateDirectory(output);
                    File.WriteAllText(Path.Combine(output, label + "-Review.txt"), Report.ToString());
                }
                Debug.Log(Report.ToString());
                if (root != null) Object.DestroyImmediate(root);
                RenderSettings.customReflectionTexture = null;
                foreach (var owned in Owned) if (owned != null) Object.DestroyImmediate(owned);
                EditorApplication.Exit(exit);
            }
        }

        private static string AssetPath(string name) => name.StartsWith("Driver_", StringComparison.Ordinal)
            ? "Assets/04_NhanVat/Resources/AuroraDrivers/" + name + ".fbx"
            : "Assets/04_NhanVat/" + name + ".fbx";

        private static void ValidateActor(GameObject actor, bool driver)
        {
            Transform[] parts = actor.GetComponentsInChildren<Transform>(true);
            foreach (string name in Bones)
                Require(parts.Count(t => t.name == name) == 1, actor.name + ": expected exactly one bone named " + name);
            var hips = parts.Single(t => t.name == "Hips");
            string[] actual = hips.GetComponentsInChildren<Transform>(true).Select(t => t.name).OrderBy(n => n).ToArray();
            Require(actual.SequenceEqual(Bones.OrderBy(n => n)), actor.name + ": Hips hierarchy must contain exactly the expected 21 bones; got " + string.Join(",", actual));
            var skins = actor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Require(skins.Length == (driver ? 2 : 1), actor.name + ": expected " + (driver ? "Body + Head (2)" : "one") + " skinned renderer(s), got " + skins.Length);
            if (driver)
            {
                Require(skins.Count(s => s.name == actor.name + "_Body") == 1, "Exact driver Body renderer name missing: " + actor.name + "_Body");
                Require(skins.Count(s => s.name == actor.name + "_Head") == 1, "Exact driver Head renderer name missing: " + actor.name + "_Head");
                var body = skins.Single(s => s.name == actor.name + "_Body");
                foreach (string suffix in new[] { "LeftGrip", "RightGrip" })
                    Require(Enumerable.Range(0, body.sharedMesh.blendShapeCount).Count(i =>
                        body.sharedMesh.GetBlendShapeName(i).EndsWith(suffix, StringComparison.Ordinal)) == 1,
                        actor.name + ": missing separate grip morph " + suffix);
                for (int i = 0; i < body.sharedMesh.blendShapeCount; i++)
                    Require(Mathf.Abs(body.GetBlendShapeWeight(i)) < .001f,
                        actor.name + ": standing driver must start with an open hand.");
            }
            Require(actor.GetComponentsInChildren<MeshRenderer>(true).Length == 0, actor.name + ": unskinned geometry would be lost during posing/head hiding.");
            Bounds bounds = default;
            bool first = true;
            var materials = new HashSet<Material>();
            int totalVertices = 0;
            foreach (var skin in skins)
            {
                Require(skin.enabled && skin.gameObject.activeInHierarchy, skin.name + ": missing/disabled skin.");
                Mesh mesh = skin.sharedMesh;
                Require(mesh != null && mesh.vertexCount > 0, skin.name + ": empty mesh.");
                Require(skin.rootBone != null, skin.name + ": missing root bone.");
                var bones = skin.bones;
                Require(bones.Length > 0 && mesh.bindposes.Length == bones.Length, skin.name + ": bones/bind poses mismatch.");
                foreach (var bone in bones) Require(bone != null && Bones.Contains(bone.name), skin.name + ": null or unexpected bound bone.");
                foreach (var bind in mesh.bindposes) for (int i = 0; i < 16; i++) Require(Finite(bind[i]), skin.name + ": non-finite bind pose.");
                foreach (var vertex in mesh.vertices) Require(Finite(vertex), skin.name + ": NaN/Infinity imported vertex.");
                Vector3[] normals = mesh.normals;
                Require(normals.Length == mesh.vertexCount, skin.name + ": normals missing.");
                foreach (var normal in normals) Require(Finite(normal) && normal.sqrMagnitude > .25f && normal.sqrMagnitude < 2.25f,
                    skin.name + ": invalid imported normal.");
                float worst = 0f;
                using (var counts = mesh.GetBonesPerVertex())
                using (var weights = mesh.GetAllBoneWeights())
                {
                    Require(counts.Length == mesh.vertexCount, skin.name + ": lost per-vertex skin weights.");
                    int cursor = 0;
                    for (int i = 0; i < counts.Length; i++)
                    {
                        Require(counts[i] > 0 && counts[i] <= 4, skin.name + ": vertex " + i + " needs 1-4 influences.");
                        float sum = 0f;
                        for (int j = 0; j < counts[i]; j++)
                        {
                            Require(cursor < weights.Length, skin.name + ": truncated skin weights.");
                            var weight = weights[cursor++];
                            Require(Finite(weight.weight) && weight.weight > 0f && weight.boneIndex >= 0 && weight.boneIndex < bones.Length,
                                skin.name + ": invalid skin influence.");
                            sum += weight.weight;
                        }
                        worst = Mathf.Max(worst, Mathf.Abs(1f - sum));
                    }
                    Require(cursor == weights.Length && worst <= .0025f, skin.name + ": non-normalized skin weights; max sum error=" + worst);
                }
                Require(skin.sharedMaterials.Length == mesh.subMeshCount, skin.name + ": material slots/submeshes mismatch.");
                foreach (var material in skin.sharedMaterials) { Require(material != null, skin.name + ": missing material."); materials.Add(material); }
                Bounds baked = ValidateBaked(skin, actor.name + " rest");
                if (first) { bounds = baked; first = false; } else bounds.Encapsulate(baked);
                totalVertices += mesh.vertexCount;
                Report.AppendLine("  " + skin.name + ": vertices=" + mesh.vertexCount + ", bones=" + bones.Length + ", slots=" + mesh.subMeshCount + ", max weight error=" + worst.ToString("G5", CultureInfo.InvariantCulture));
                if (driver && skin.name.EndsWith("_Head", StringComparison.Ordinal))
                    Require(baked.size.y > .15f && baked.size.y < .65f, skin.name + ": detached/oversized head bounds " + baked);
            }
            Require(Finite(bounds.center) && bounds.size.y > 1.4f && bounds.size.y < 2.05f && bounds.size.x < 1.6f && bounds.size.z < .8f,
                actor.name + ": implausible human bounds " + bounds);
            Report.AppendLine(actor.name + ": exact 21-bone hierarchy; vertices=" + totalVertices + "; world bounds=" + bounds);
            foreach (var material in materials.OrderBy(m => m.name)) ValidateMaterial(material);
        }

        private static void ValidateMaterial(Material material)
        {
            Require(material.shader != null && material.shader.isSupported && !ShaderUtil.ShaderHasError(material.shader), "Broken/unsupported shader: " + material.name);
            Require(material.HasProperty("_Color"), "PBR material has no base color: " + material.name);
            string name = Fold(material.name);
            bool skin = name.Contains("skin") || (name.StartsWith("da ", StringComparison.Ordinal) && !name.Contains("giay"));
            bool hair = name.Contains("hair") || name.Contains("toc ");
            bool eye = name.Contains("eye") || name.Contains("iris") || name.Contains("cornea") || name.Contains("mat ") || name.Contains("long trang");
            Color color = material.color;
            Require(Finite(color.r) && Finite(color.g) && Finite(color.b) && Finite(color.a) && color.a >= 0f && color.a <= 1f && (eye || color.a > .95f),
                "Invalid/transparent character color: " + material.name);
            float metallic = material.HasProperty("_Metallic") ? material.GetFloat("_Metallic") : 0f;
            float gloss = material.HasProperty("_Glossiness") ? material.GetFloat("_Glossiness") : 0f;
            Require(Finite(metallic) && metallic >= 0f && metallic <= 1f && Finite(gloss) && gloss >= 0f && gloss <= 1f, "PBR parameters outside [0,1]: " + material.name);
            if (skin || hair || eye)
            {
                Require(metallic <= .15f, "Skin/eye/hair must be dielectric: " + material.name);
                if (skin) Require(gloss <= .78f && color.maxColorComponent < .99f, "Skin is mirror-like or uncolored white: " + material.name);
                if (hair) Require(gloss <= .82f, "Hair is mirror-like: " + material.name);
            }
            Report.AppendLine("    Material " + material.name + "; shader=" + material.shader.name + "; rgba=" + color.ToString("F4") +
                "; metallic=" + metallic.ToString("F4") + "; smoothness=" + gloss.ToString("F4") + "; type=" + (skin ? "skin" : hair ? "hair" : eye ? "eye" : "outfit/other") +
                "; specular=" + (material.HasProperty("_SpecColor") ? material.GetColor("_SpecColor").ToString("F4") : "metallic-workflow F0=0.04") +
                "; texture=" + (material.mainTexture != null ? AssetDatabase.GetAssetPath(material.mainTexture) : "none"));
        }

        private static Bounds ValidateBaked(SkinnedMeshRenderer skin, string context)
        {
            var baked = new Mesh();
            try
            {
                skin.BakeMesh(baked);
                Require(baked.vertexCount == skin.sharedMesh.vertexCount && baked.vertexCount > 0, context + ": baked mesh lost vertices.");
                Vector3[] vertices = baked.vertices;
                Bounds bounds = new Bounds(skin.transform.TransformPoint(vertices[0]), Vector3.zero);
                foreach (Vector3 vertex in vertices)
                {
                    Vector3 point = skin.transform.TransformPoint(vertex);
                    Require(Finite(point), context + ": NaN/Infinity posed vertex.");
                    bounds.Encapsulate(point);
                }
                foreach (Vector3 normal in baked.normals) Require(Finite(normal), context + ": NaN/Infinity posed normal.");
                Require(Finite(bounds.size) && bounds.size.sqrMagnitude > .0001f && bounds.size.magnitude < 4f, context + ": collapsed/exploded skin " + bounds);
                return bounds;
            }
            finally { Object.DestroyImmediate(baked); }
        }

        private static object Walking(Transform actor)
        {
            Type type = typeof(RoadsterDriverAvatar).Assembly.GetType("TeslaRoadster.UI.AuroraTravellerVisuals", true);
            var constructor = type.GetConstructor(AnyInstance, null, new[] { typeof(Transform), typeof(Transform), typeof(bool) }, null);
            Require(constructor != null, "Production walking constructor not found.");
            return constructor.Invoke(new object[] { actor, actor, true });
        }

        private static void Step(object walking, float metres, float speed, float dt)
        {
            var method = walking.GetType().GetMethod("Step", AnyInstance, null, new[] { typeof(float), typeof(float), typeof(float), typeof(float) }, null);
            Require(method != null, "Production walking Step not found.");
            method.Invoke(walking, new object[] { metres, speed, dt, 0f });
        }

        private static void ValidateWalking(GameObject actor, object walking)
        {
            var bones = actor.GetComponentsInChildren<Transform>(true).Where(t => Bones.Contains(t.name)).ToArray();
            var rest = bones.Select(t => t.localRotation).ToArray();
            float maximumMotion = 0f;
            for (int frame = 0; frame < 70; frame++)
            {
                Step(walking, .025f, 1.25f, .02f);
                for (int i = 0; i < bones.Length; i++)
                {
                    Quaternion q = bones[i].localRotation;
                    Require(Finite(q.x) && Finite(q.y) && Finite(q.z) && Finite(q.w), actor.name + ": non-finite animated bone.");
                    maximumMotion = Mathf.Max(maximumMotion, Quaternion.Angle(rest[i], q));
                }
                if (frame % 14 == 0)
                    foreach (var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>()) ValidateBaked(skin, actor.name + " walk frame " + frame);
            }
            Require(maximumMotion > 15f, actor.name + ": production walking did not move the skeleton.");
            for (int i = 0; i < bones.Length; i++) bones[i].localRotation = rest[i];
            Report.AppendLine("  PASS walking: " + actor.name + "; 70 explicit-dt steps, 5 baked poses/skin, motion=" + maximumMotion.ToString("F2") + " degrees.");
        }

        private static void CaptureLineup(GameObject[] actors, string name, bool walking)
        {
            for (int i = 0; i < actors.Length; i++)
            {
                var actor = actors[i];
                actor.SetActive(true);
                actor.transform.SetPositionAndRotation(new Vector3((1 - i) * 1.12f, 0f, 0f), Quaternion.Euler(0f, -7f, 0f));
                if (walking)
                {
                    object motion = Walking(actor.transform);
                    for (int frame = 0; frame < 18 + i * 8; frame++) Step(motion, .025f, 1.25f, .02f);
                }
            }
            Capture(new Vector3(.1f, 1.12f, 5.3f), new Vector3(0f, .88f, 0f), 31f, name + "-Lineup", 2400, 1500);
            foreach (var actor in actors) actor.SetActive(false);
        }

        private static void ValidateCockpit()
        {
            Type roster = typeof(RoadsterDriverAvatar).Assembly.GetType("TeslaRoadster.Vehicle.AuroraDriverRoster", true);
            var field = roster.GetField("Drivers", AnyStatic);
            Require(field != null, "Production driver roster field missing.");
            var drivers = field.GetValue(null) as Array;
            Require(drivers != null && drivers.Length == 3, "Production roster must contain exactly three drivers.");
            var select = typeof(RoadsterDriverAvatar).GetMethod("TrySelectDriver", AnyInstance, null, new[] { typeof(int) }, null);
            Require(select != null, "Production TrySelectDriver method missing.");
            var vehicle = new GameObject("Production cabin for seated driver review");
            vehicle.transform.SetParent(root.transform, false);
            vehicle.SetActive(false);
            var appearance = vehicle.AddComponent<RoadsterColorCustomizer>();
            appearance.enabled = false;
            var modelIndex = typeof(RoadsterColorCustomizer).GetField("currentCarModelIndex", AnyInstance);
            Require(modelIndex != null, "Production car model selection field changed.");
            modelIndex.SetValue(appearance, 1);
            var cockpit = new GameObject("Tesla_Cockpit_Interior");
            cockpit.transform.SetParent(vehicle.transform, false);
            var detail = RoadsterCabinDetail.EnsureDetails(vehicle.transform);
            var avatar = RoadsterDriverAvatar.Ensure(vehicle.transform);
            Require(detail != null && detail.SteeringYoke != null && avatar != null, "Production cabin/yoke/avatar failed to initialize.");
            vehicle.SetActive(true);
            Report.AppendLine("Cockpit captures instantiate the production RoadsterCabinDetail (Thrust selection); exterior shell omitted to show the actor.");
            for (int i = 0; i < drivers.Length; i++)
            {
                object driver = drivers.GetValue(i);
                string model = (string)driver.GetType().GetField("Model").GetValue(driver);
                Require(model == Names[i], "Roster model order changed: " + model);
                Require((bool)select.Invoke(avatar, new object[] { i }), "Cannot select production driver " + model);
                Require((bool)select.Invoke(avatar, new object[] { i }), "Repeated driver selection failed for " + model);
                var skins = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                Require(skins.Length == 2, model + ": cockpit retained stale or lost skins.");
                var head = skins.SingleOrDefault(s => s.name == model + "_Head");
                var body = skins.SingleOrDefault(s => s.name == model + "_Body");
                Require(head != null && body != null, model + ": cockpit Body/Head names changed.");
                avatar.SetFirstPersonMode(true);
                Require(!head.enabled && body.enabled, model + ": first-person view must hide exactly the head skin.");
                avatar.SetFirstPersonMode(false);
                Require(head.enabled && body.enabled, model + ": third-person view did not restore head/body.");
                Transform hips = avatar.GetComponentsInChildren<Transform>().Single(t => t.name == "Hips");
                Require(Vector3.Distance(avatar.transform.InverseTransformPoint(hips.position), new Vector3(RoadsterDriverAvatar.SeatCenterX, .463f, .062f)) < .004f,
                    model + ": seated hips lost seat anchor.");
                foreach (string gear in new[] { "P", "D", "R" })
                    foreach (float steer in new[] { -1f, 0f, 1f })
                    {
                        Quaternion beforeYoke = detail.SteeringYoke.localRotation;
                        detail.SteeringYoke.localRotation = beforeYoke * Quaternion.Euler(0f, 0f, -steer * 65f);
                        avatar.UpdatePose(steer, gear == "P" ? 0f : 65f, .75f, steer < 0f, gear);
                        foreach (var skin in skins) ValidateBaked(skin, model + " cockpit " + gear + "/" + steer);
                        detail.SteeringYoke.localRotation = beforeYoke;
                    }
                // Time.deltaTime is not a controllable clock in edit mode. Sample the
                // actual selector-reach code at its runtime timeline positions instead.
                var gearClock = typeof(RoadsterDriverAvatar).GetField("gearTime", AnyInstance);
                var gearName = typeof(RoadsterDriverAvatar).GetField("currentGear", AnyInstance);
                Require(gearClock != null && gearName != null, "Production shift timeline fields changed.");
                foreach (float time in new[] { .12f, .36f, .60f })
                {
                    gearName.SetValue(avatar, "D");
                    gearClock.SetValue(avatar, time);
                    avatar.UpdatePose(0f, 10f, .3f, false, "D");
                    foreach (var skin in skins) ValidateBaked(skin, model + " selector reach " + time);
                }
                gearClock.SetValue(avatar, .82f);
                gearName.SetValue(avatar, "P");
                avatar.UpdatePose(0f, 0f, 0f, false, "P");
                Require(body.sharedMesh.blendShapeCount == 2, model + ": expected two independent hand grip morphs.");
                for (int morph = 0; morph < body.sharedMesh.blendShapeCount; morph++)
                    Require(body.GetBlendShapeWeight(morph) > 99f, model + ": fingers did not close on the steering yoke.");
                Capture(new Vector3(-1.55f, 1.25f, 1.35f), new Vector3(-.30f, .86f, .02f), 39f,
                    model + "-SeatedCockpit", 1920, 1440);
                Capture(new Vector3(-.96f, 1.12f, .96f), new Vector3(-.36f, .87f, .38f), 40f,
                    model + "-SteeringHands", 1920, 1440);
                avatar.SetFirstPersonMode(true);
                Require(!head.enabled && body.enabled, model + ": head hiding failed after pose updates.");
                if (i == 0)
                {
                    Vector3 eye = vehicle.transform.TransformPoint(RoadsterDriverAvatar.DriverEyeLocalPosition);
                    Capture(eye, eye + vehicle.transform.forward * 3f - vehicle.transform.up * .24f, 73f,
                        "Driver-FirstPerson-HeadHidden", 1920, 1200);
                }
                // Swap while head is hidden: the incoming driver's head must stay hidden.
                if (i + 1 < drivers.Length)
                {
                    Require((bool)select.Invoke(avatar, new object[] { i + 1 }), "First-person driver swap failed.");
                    var incoming = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                    Require(incoming.Length == 2 && incoming.Count(s => !s.enabled && s.name.EndsWith("_Head", StringComparison.Ordinal)) == 1,
                        "Switching driver in first person exposed a head or removed the body.");
                }
                avatar.SetFirstPersonMode(false);
                Report.AppendLine("  PASS cockpit: " + model + "; select/reselect, seat anchor, 9 steering/gear + 3 selector-reach poses, head hide/restore and hidden-head swap.");
            }
            Object.DestroyImmediate(vehicle);
        }

        private static void SetupStudio()
        {
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.58f, .64f, .72f);
            RenderSettings.ambientEquatorColor = new Color(.33f, .36f, .42f);
            RenderSettings.ambientGroundColor = new Color(.17f, .18f, .21f);
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.reflectionIntensity = .5f;
            var reflection = TeslaRoadster.UI.AuroraGarageStage.CreateStudioReflection();
            Owned.Add(reflection);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = reflection;
            Shader.SetGlobalFloat("_RoadsterCockpitView", 0f);
            Shader.SetGlobalVector("_MetropolisAerialParams", Vector4.zero);
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowDistance = 12f;
            QualitySettings.antiAliasing = 0;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Neutral studio floor";
            floor.transform.SetParent(root.transform, false);
            floor.transform.position = new Vector3(0f, -.035f, 0f);
            floor.transform.localScale = new Vector3(80f, .05f, 80f);
            var mat = new Material(Shader.Find("Standard")) { color = new Color(.23f, .26f, .30f) };
            mat.SetFloat("_Glossiness", .16f);
            Owned.Add(mat);
            floorRenderer = floor.GetComponent<Renderer>();
            floorRenderer.sharedMaterial = mat;
            Light("Large warm key", new Vector3(28f, 155f, 0f), 1.25f, new Color(1f, .95f, .89f), true);
            Light("Soft frontal fill", new Vector3(16f, -140f, 0f), .60f, new Color(.83f, .91f, 1f), false);
            Light("Hair separation", new Vector3(25f, 38f, 0f), .65f, new Color(1f, .91f, .80f), false);
            var lens = new GameObject("Actual Unity model capture camera");
            lens.transform.SetParent(root.transform, false);
            camera = lens.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.18f, .215f, .27f);
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.renderingPath = RenderingPath.Forward;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.useOcclusionCulling = false;
            camera.cullingMask = ~0;
        }

        private static void Light(string name, Vector3 angles, float strength, Color color, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.rotation = Quaternion.Euler(angles);
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = strength;
            light.color = color;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            light.shadowBias = .015f;
            light.shadowNormalBias = .08f;
        }

        private static void Capture(Vector3 position, Vector3 target, float fov, string name, int width, int height)
        {
            camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(target - position));
            camera.fieldOfView = fov;
            camera.aspect = (float)width / height;
            var texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            bool floorWasEnabled = floorRenderer.enabled;
            try
            {
                if (name.EndsWith("-Portrait", StringComparison.Ordinal)) floorRenderer.enabled = false;
                texture.Create();
                camera.targetTexture = texture;
                camera.Render();
                RenderTexture.active = texture;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                string path = Path.Combine(output, label + "-" + name + ".png");
                File.WriteAllBytes(path, image.EncodeToPNG());
                Report.AppendLine("Capture: " + Path.GetFileName(path) + "; camera=" + position.ToString("F3") + "; target=" + target.ToString("F3") + "; fov=" + fov + "; " + width + "x" + height);
            }
            finally
            {
                camera.targetTexture = null;
                floorRenderer.enabled = floorWasEnabled;
                RenderTexture.active = previous;
                texture.Release();
                Object.DestroyImmediate(texture);
                Object.DestroyImmediate(image);
            }
        }

        private static string Fold(string value)
        {
            var normalized = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            return new string(normalized.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        }
        private static void RunCheck(string name, Action action)
        {
            try { action(); Report.AppendLine("PASS: " + name); }
            catch (Exception error) { Failures.Add(name + ": " + error.GetBaseException().Message); Report.AppendLine("FAIL: " + name + ": " + error); }
        }
        private static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception)
                Failures.Add("Unity " + type + ": " + message);
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
#endif
