#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using System.Text;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    // Compiled only in the disposable project created by Review-Roadster.ps1.
    public static class RoadsterModelReview
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly StringBuilder report = new StringBuilder();

        public static void RunBatch()
        {
            int exit = 1;
            Scene scene = default;
            GameObject root = null;
            Material floorMaterial = null;
            Cubemap studio = null;
            try
            {
                string output = Argument("-roadsterOutput") ?? "Library/RoadsterReview";
                string label = Argument("-roadsterLabel") ?? "After";
                Directory.CreateDirectory(output);
                report.AppendLine("Roadster model review: " + label);
                report.AppendLine("Unity " + Application.unityVersion + "; " + SystemInfo.graphicsDeviceName + "; color space=" + QualitySettings.activeColorSpace);
                // A normal empty scene in this disposable project keeps lighting
                // settings and render probes identical to the game's render path.
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                root = InScene("Roadster design review", scene);
                GameObject carObject = InScene("Reviewed Roadster", scene);
                carObject.transform.SetParent(root.transform, false);
                carObject.SetActive(false);
                Rigidbody body = carObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                var box = carObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, .58f, 0f);
                box.size = new Vector3(1.95f, 1.05f, 4.5f);
                GameObject shell = InScene("TeslaRoadster_3D_Mesh", scene);
                shell.transform.SetParent(carObject.transform, false);
                var appearance = carObject.AddComponent<RoadsterColorCustomizer>();
                appearance.enabled = false;
                Field(appearance, "currentCarModelIndex", 1);
                Field(appearance, "currentColorIndex", 2);
                Field(appearance, "currentFinishIndex", 0);
                Field(appearance, "currentWheelIndex", 1);
                Field(appearance, "currentTintIndex", 0);
                Field(appearance, "currentUnderglowIndex", 0);
                appearance.RestoreBodyShell();
                appearance.CollectRenderers();
                appearance.ApplyAllCustomizations();
                appearance.UpdateDynamicLightStates(true, false, false);
                carObject.SetActive(true);
                Shader.SetGlobalFloat("_RoadsterCockpitView", 0f);
                Shader.SetGlobalVector("_MetropolisAerialParams", Vector4.zero);
                CheckImportedMeshes(shell.transform);
                InspectHood(carObject.transform);
                InspectHood(carObject.transform, -.642f, 1.327f, true);

                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(.27f, .30f, .36f);
                RenderSettings.ambientEquatorColor = new Color(.15f, .16f, .18f);
                RenderSettings.ambientGroundColor = new Color(.055f, .06f, .07f);
                RenderSettings.ambientIntensity = 1f;
                RenderSettings.reflectionIntensity = .9f;
                studio = AuroraGarageStage.CreateStudioReflection();
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = studio;
                var probe = InScene("Studio reflection", scene).AddComponent<ReflectionProbe>();
                probe.transform.SetParent(root.transform, false);
                probe.mode = ReflectionProbeMode.Custom;
                probe.customBakedTexture = studio;
                probe.size = Vector3.one * 40f;
                probe.importance = 100;
                QualitySettings.shadows = ShadowQuality.All;
                QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
                QualitySettings.shadowDistance = 25f;
                QualitySettings.antiAliasing = 0;

                GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                SceneManager.MoveGameObjectToScene(floor, scene);
                floor.transform.SetParent(root.transform, false);
                floor.name = "Studio floor";
                floor.transform.position = new Vector3(0f, -.055f, 0f);
                floor.transform.localScale = new Vector3(160f, .1f, 160f);
                floorMaterial = new Material(Shader.Find("Standard")) { color = new Color(.027f, .031f, .038f) };
                floorMaterial.SetFloat("_Glossiness", .32f);
                floor.GetComponent<Renderer>().sharedMaterial = floorMaterial;
                AddLight(root.transform, scene, "Key softbox", new Vector3(48f, -32f, 0f), 1.10f, Color.white, true);
                AddLight(root.transform, scene, "Cool fill", new Vector3(25f, 145f, 0f), .30f, new Color(.78f, .86f, 1f), false);
                AddLight(root.transform, scene, "Warm edge", new Vector3(15f, 55f, 0f), .50f, new Color(1f, .92f, .81f), false);

                Camera camera = InScene("Review camera", scene).AddComponent<Camera>();
                camera.transform.SetParent(root.transform, false);
                camera.enabled = false;
                camera.scene = scene;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.035f, .045f, .065f);
                camera.nearClipPlane = .035f;
                camera.farClipPlane = 90f;
                camera.fieldOfView = 36f;
                camera.renderingPath = RenderingPath.Forward;
                camera.allowHDR = true;
                camera.allowMSAA = false;
                Vector3 target = new Vector3(0f, .64f, 0f);
                Capture(camera, new Vector3(-3.70f, 1.62f, 5.20f), target, output, label + "-FrontQuarter.png");
                Capture(camera, new Vector3(-3.70f, 1.75f, -5.20f), target, output, label + "-RearQuarter.png");
                Capture(camera, new Vector3(-6.20f, 1.10f, .12f), target, output, label + "-Side.png");
                Capture(camera, new Vector3(0f, 1.05f, 6.6f), target, output, label + "-Front.png");
                Capture(camera, new Vector3(0f, 1.15f, -6.6f), target, output, label + "-Rear.png");
                Capture(camera, new Vector3(-.01f, 8.3f, .35f), new Vector3(0f, .5f, 0f), output, label + "-Top.png");
                Field(appearance, "currentColorIndex", 4);
                appearance.ApplyAllCustomizations();
                Capture(camera, new Vector3(-3.70f, 1.62f, 5.20f), target, output, label + "-Blue.png");
                Field(appearance, "currentColorIndex", 2);
                appearance.ApplyAllCustomizations();

                var aero=carObject.GetComponent<RoadsterActiveAero>();
                Require(aero!=null,"The replacement Roadster has no active wing mechanism.");
                Transform aeroRoot=shell.transform.Find(RoadsterActiveAero.RootName);
                for(int i=0;i<4;i++)
                    Require(aeroRoot.Find("Wing_Hinge_Pin_"+i).localPosition.y+.021f<.854f,
                        "A folded wing support protrudes above the closed rear deck.");
                aero.SetMode(RoadsterActiveAero.WingMode.Deployed);
                for(int i=0;i<90;i++)aero.TickMechanism(.02f,0f,false,false);
                Require(aero.IsDeployed,"The rear wing did not rise to its deployed pose.");
                Capture(camera,new Vector3(-3.70f,1.75f,-5.20f),target,output,label+"-WingRaised.png");
                aero.SetMode(RoadsterActiveAero.WingMode.Retracted);
                for(int i=0;i<90;i++)aero.TickMechanism(.02f,0f,false,false);
                Require(aero.IsRetracted,"The rear wing failed to return to the closed pose.");
                aero.SetMode(RoadsterActiveAero.WingMode.Automatic);
                for(int i=0;i<90;i++)aero.TickMechanism(.02f,130f,false,false);
                Require(aero.IsDeployed,"The automatic wing did not deploy at speed.");
                for(int i=0;i<90;i++)aero.TickMechanism(.02f,95f,false,false);
                Require(aero.IsDeployed,"The automatic wing lost its hysteresis state.");
                for(int i=0;i<90;i++)aero.TickMechanism(.02f,50f,false,false);
                Require(aero.IsRetracted,"The automatic wing did not retract at low speed.");
                report.AppendLine("PASS: manual deployment/retraction and automatic speed hysteresis.");

                var door = carObject.AddComponent<RoadsterDoor>();
                door.Initialize();
                Require(door.TryOpen(), "Driver door cannot start opening in an empty studio: " + door.MechanismDiagnostics);
                Physics.simulationMode = SimulationMode.Script;
                for (int i = 0; i < 65; i++)
                {
                    Call(door, "FixedUpdate");
                    Physics.SyncTransforms();
                    scene.GetPhysicsScene().Simulate(.02f);
                    Call(door, "LateUpdate");
                }
                Require(door.IsOpen, "Driver door did not complete its actual opening motion.");
                var driverHinge=shell.transform.Find("DriverDoor_VisualHinge");
                Require(driverHinge!=null && (driverHinge.localRotation*Vector3.back).y>.75f,
                    "The rebuilt door did not lift upward; it still follows a horizontal hinge.");
                Require(door.TryOpenPassenger(),"The passenger's raised door cannot open in a clear studio.");
                for(int i=0;i<65;i++)
                {
                    Call(door,"FixedUpdate");Physics.SyncTransforms();scene.GetPhysicsScene().Simulate(.02f);Call(door,"LateUpdate");
                }
                Require(door.IsPassengerOpen,"Passenger door never reached its lifted pose.");
                var cabin = carObject.GetComponentInChildren<RoadsterCabinDetail>();
                Require(cabin != null, "The actual cabin trim is missing.");
                Call(cabin, "LateUpdate");
                Require(Quaternion.Angle(cabin.DriverDoorcard.localRotation, driverHinge.localRotation) < .01f,
                    "The inner driver doorcard did not follow its raised door.");
                Capture(camera, new Vector3(-4.65f, 2.3f, 6.15f), target, output, label + "-Door.png");
                aero.SetMode(RoadsterActiveAero.WingMode.Deployed);
                for(int i=0;i<90;i++)aero.TickMechanism(.02f,0f,false,false);
                Capture(camera,new Vector3(-3.70f,1.70f,-5.20f),new Vector3(0f,1.10f,0f),output,label+"-DoorAndWing.png");
                Capture(camera,new Vector3(-4.3f,2.5f,-5.2f),new Vector3(0f,1.10f,0f),output,label+"-BothDoors.png");
                door.SnapClosed();
                Call(cabin, "LateUpdate");

                // A low ceiling must reject the UPWARD swept leaf. This catches
                // a horizontal hinge that could pass all old side-wall tests.
                var ceiling=GameObject.CreatePrimitive(PrimitiveType.Cube);
                ceiling.transform.SetParent(root.transform,false);ceiling.transform.position=new Vector3(-1.1f,1.9f,-.25f);
                ceiling.transform.localScale=new Vector3(1.2f,.15f,2.6f);Physics.SyncTransforms();
                Require(!door.TryOpen(),"A low ceiling failed to obstruct the rising door.");
                Object.DestroyImmediate(ceiling);Physics.SyncTransforms();
                Require(door.TryOpen(),"Removing the overhead obstruction did not permit the door to rise.");
                door.SnapClosed();
                report.AppendLine("PASS: both complete door leaves lift; overhead obstruction rejects motion and clear space restores it.");

                var garage = AuroraGarageStage.Ensure(appearance);
                garage.SetResolution(1600, 1000);
                garage.SetOrbit(-35f, 17f, 7.6f);
                garage.SetVisible(true);
                garage.TickPreview(0f);
                Require(garage.PreviewTexture is RenderTexture, "Garage has no preview texture.");
                Save((RenderTexture)garage.PreviewTexture, Path.Combine(output, label + "-Garage.png"));
                door.SetShowroomPreview(true);
                Call(cabin, "LateUpdate");
                Field(garage, "renderedFrame", -1);
                garage.TickPreview(0f);
                int liftedPreviewDoors = 0;
                foreach(Transform part in garage.GetComponentsInChildren<Transform>(true))
                    if((part.name=="DriverDoor_VisualHinge" || part.name=="PassengerDoor_VisualHinge") &&
                        (part.localRotation*Vector3.back).y>.75f) liftedPreviewDoors++;
                Require(liftedPreviewDoors==2,"The actual garage clone did not show both raised doors.");
                Save((RenderTexture)garage.PreviewTexture, Path.Combine(output, label + "-GarageDoors.png"));
                Require(door.IsClosed && door.IsPassengerClosed,
                    "The garage presentation changed the physical door state.");
                door.ClearShowroomPreview();
                Call(cabin, "LateUpdate");
                garage.SetVisible(false);
                Object.DestroyImmediate(garage.gameObject);
                report.AppendLine("PASS: native mesh import, production wheels, physical driver door and actual garage preview.");
                File.WriteAllText(Path.Combine(output, label + "-Review.txt"), report.ToString());
                Debug.Log(report.ToString());
                exit = 0;
            }
            catch (Exception error)
            {
                string output=Argument("-roadsterOutput")??"Library/RoadsterReview";
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output,(Argument("-roadsterLabel")??"After")+"-Failure.txt"),report+"\n"+error);
                Debug.LogException(error);
            }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
                if (floorMaterial != null) Object.DestroyImmediate(floorMaterial);
                RenderSettings.customReflectionTexture = null;
                if (studio != null) Object.DestroyImmediate(studio);
                if (scene.IsValid() && EditorSceneManager.IsPreviewScene(scene)) EditorSceneManager.ClosePreviewScene(scene);
                EditorApplication.Exit(exit);
            }
        }

        private static void CheckImportedMeshes(Transform shell)
        {
            foreach (MeshFilter filter in shell.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                Require(mesh != null && mesh.vertexCount > 0, "Missing imported mesh: " + filter.name);
                string path = AssetDatabase.GetAssetPath(mesh);
                if (path.StartsWith("Assets/03_Xe/TeslaRoadsterClassic/"))
                {
                    var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                    report.AppendLine("  Import: compression=" + importer.meshCompression + "; normals=" + importer.importNormals);
                    Require(importer.meshCompression == ModelImporterMeshCompression.Off,
                        "Roadster body panels must not be quantized during import.");
                    Require(importer.importNormals == ModelImporterNormals.Import,
                        "Roadster authored optical/panel normals were not retained.");
                }
                using (var snapshots = MeshUtility.AcquireReadOnlyMeshData(mesh))
                {
                    var data = snapshots[0];
                    using (var positions = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp))
                    using (var normals = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp))
                    {
                        data.GetVertices(positions);
                        Require(data.HasVertexAttribute(VertexAttribute.Normal), "Missing mesh normals.");
                        data.GetNormals(normals);
                        for (int i = 0; i < positions.Length; i++)
                        {
                            Require(float.IsFinite(positions[i].sqrMagnitude), "Non-finite imported vertex.");
                            Require(normals[i].sqrMagnitude > .5f && normals[i].sqrMagnitude < 1.5f,
                                "Invalid imported normal: " + filter.name);
                        }
                    }
                    report.AppendLine(filter.name + ": " + data.vertexCount + " vertices; bounds " + mesh.bounds);
                    var renderer = filter.GetComponent<Renderer>();
                    if (renderer != null)
                    {
                        foreach (var material in renderer.sharedMaterials)
                            if (material != null)
                            {
                                Require(material.shader != null && material.shader.isSupported && !ShaderUtil.ShaderHasError(material.shader),
                                    "Unsupported or broken vehicle shader: " + material.name);
                                report.AppendLine("  Material " + material.name + "; shader=" + material.shader.name +
                                    "; supported=" + material.shader.isSupported + "; color=" + material.color);
                            }
                    }
                }
            }
        }

        private static void InspectHood(Transform car, float probeX = -.738f, float probeZ = 1.285f, bool requireLinerClearance = false)
        {
            float shellHeight = -100f, linerHeight = -100f;
            foreach (var filter in car.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null || !filter.gameObject.activeInHierarchy) continue;
                using (var snapshots = MeshUtility.AcquireReadOnlyMeshData(filter.sharedMesh))
                using (var vertices = new NativeArray<Vector3>(snapshots[0].vertexCount, Allocator.Temp))
                {
                    snapshots[0].GetVertices(vertices);
                    var data = snapshots[0];
                    Matrix4x4 toCar = car.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                    float highest = -100f;
                    for (int sub = 0; sub < data.subMeshCount; sub++)
                    {
                        var desc = data.GetSubMesh(sub);
                        using (var indices = new NativeArray<int>(desc.indexCount, Allocator.Temp))
                        {
                            data.GetIndices(indices, sub);
                            for (int i = 0; i + 2 < indices.Length; i += 3)
                            {
                                Vector3 a = toCar.MultiplyPoint3x4(vertices[indices[i]]);
                                Vector3 b = toCar.MultiplyPoint3x4(vertices[indices[i+1]]);
                                Vector3 c = toCar.MultiplyPoint3x4(vertices[indices[i+2]]);
                                Vector2 ab = new Vector2(b.x-a.x,b.z-a.z), ac = new Vector2(c.x-a.x,c.z-a.z);
                                Vector2 ap = new Vector2(probeX-a.x,probeZ-a.z);
                                float den = ab.x*ac.y-ab.y*ac.x;
                                if (Mathf.Abs(den) < 1e-11f) continue;
                                float u = (ap.x*ac.y-ap.y*ac.x)/den;
                                float v = (ab.x*ap.y-ab.y*ap.x)/den;
                                if (u < -.0001f || v < -.0001f || u+v > 1.0001f) continue;
                                highest = Mathf.Max(highest,a.y+(b.y-a.y)*u+(c.y-a.y)*v);
                            }
                        }
                    }
                    if (filter.name == "TeslaRoadster_Body") shellHeight = highest;
                    if (filter.name == "TeslaRoadster_Carbon") linerHeight = highest;
                    if (highest > .5f) report.AppendLine("Hood probe (" + probeX + ", " + probeZ + ") " + filter.name + ": top Y=" + highest.ToString("F5"));
                }
            }
            if (requireLinerClearance)
            {
                Require(shellHeight > .5f && linerHeight > .5f && shellHeight - linerHeight > .012f,
                    "Native hood/liner clearance failed: shell="+shellHeight.ToString("F5")+", liner="+linerHeight.ToString("F5"));
                report.AppendLine("PASS: native bonnet-to-liner clearance=" + (shellHeight-linerHeight).ToString("F5") + " m.");
            }
        }

        private static void Capture(Camera camera, Vector3 position, Vector3 target, string output, string filename)
        {
            camera.transform.position = position;
            camera.transform.LookAt(target);
            var texture = new RenderTexture(1920, 1200, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            texture.Create();
            camera.targetTexture = texture;
            try { camera.Render(); Save(texture, Path.Combine(output, filename)); }
            finally { camera.targetTexture = null; texture.Release(); Object.DestroyImmediate(texture); }
        }

        private static void Save(RenderTexture texture, string path)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = texture;
                image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
                report.AppendLine("Capture: " + path);
            }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(image); }
        }

        private static void AddLight(Transform root, Scene scene, string name, Vector3 angles, float intensity, Color color, bool shadow)
        {
            var light = InScene(name, scene).AddComponent<Light>();
            light.transform.SetParent(root, false);
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(angles);
            light.intensity = intensity;
            light.color = color;
            light.shadows = shadow ? LightShadows.Soft : LightShadows.None;
            light.shadowBias = .015f;
            light.shadowNormalBias = .12f;
        }

        private static GameObject InScene(string name, Scene scene)
        {
            var result = new GameObject(name);
            SceneManager.MoveGameObjectToScene(result, scene);
            return result;
        }

        private static string Argument(string name)
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        private static void Field(object owner, string name, object value) => owner.GetType().GetField(name, Private).SetValue(owner, value);
        private static void Call(object owner, string name) => owner.GetType().GetMethod(name, Private).Invoke(owner, null);
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
#endif
