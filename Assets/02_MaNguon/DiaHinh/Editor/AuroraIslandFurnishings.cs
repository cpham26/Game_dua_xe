using System;
using System.IO;
using System.Linq;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraIslandFurnishings
    {
        private const string Folder = AuroraIslandAuthoring.ArtFolder + "/IslandFurnishings/";
        private const string RootName = "Tiện ích công cộng trên đảo";
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";

        internal static void Place(Scene scene)
        {
            var anchors = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            var old = scene.GetRootGameObjects().SingleOrDefault(r => r.name == RootName);
            if (old) UnityEngine.Object.DestroyImmediate(old);
            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);
            Physics.SyncTransforms();
            Transform District(string name)
            {
                var group = new GameObject(name).transform;
                group.SetParent(root.transform, false);
                return group;
            }
            Transform[] Instances(string key) => anchors.Where(a => a && a.name == key &&
                PrefabUtility.IsAnyPrefabInstanceRoot(a.gameObject)).ToArray();
            Transform One(string key) => Instances(key).Single();

            Transform port = District("Bến phà và chợ cá");
            Vector3 quay = One("Harbour_Terminal").position - new Vector3(28, 0, 31);
            void Pier(string key, float x, float z, float yaw) =>
                Add(port, key, quay + new Vector3(x, -.18f, z), yaw);
            foreach (float side in new[] { -1f, 1f })
            {
                foreach (float x in new[] { 108f, 170f, 242f })
                    Pier("RescueStation", x, side * 9.3f, side < 0 ? 0 : 180);
                foreach (float x in new[] { 113.5f, 167.5f, 230.5f })
                    Pier("MooringBitts", x, side * 10.3f, side < 0 ? 0 : 180);
                Pier("ViewingScope", 266f, side*7.2f, side<0 ? 110 : 70);
            }
            Add(port, "FishPavilion", quay + new Vector3(44,0,-36), 0);
            Add(port, "FishPavilion", quay + new Vector3(54,0,-36), 0);

            Transform pit = District("Xưởng dịch vụ đường đua");
            foreach (Transform garage in Instances("Pit_Garage"))
            {
                Add(pit,"PitTyreRack",garage.position + new Vector3(6.5f,0,-6.1f),0);
                Add(pit,"PitToolChest",garage.position + new Vector3(-6.9f,0,-6.1f),0);
            }

            Transform park = District("Công viên Trung tâm");
            float plaza = anchors.Single(t => t && t.name == "Công viên Trung tâm Aurora")
                .GetComponentsInChildren<Transform>().First(t => t.name == "Park_Kiosk").position.y;
            Add(park,"CycleStands",new Vector3(2176.8f,plaza,-249),90);
            Add(park,"DrinkingFountain",new Vector3(2164.5f,plaza,-251.5f),90);
            Add(park,"TrailMarker",new Vector3(2167.0f,plaza,-253.5f),30);

            Transform summit = District("Đài vọng cảnh đèo thông");
            Transform deck = One("Mountain_Viewing_Deck");
            Quaternion heading = Heading(deck);
            float yaw = heading.eulerAngles.y;
            // Blender +Y / +X on the engraved compass correspond to map north (+Z) / east (+X).
            Add(summit,"OrientationTable",deck.position+heading*new Vector3(1.55f,.878f,1.60f),180);
            Add(summit,"TrailMarker",deck.position+heading*new Vector3(-5.7f,.878f,-1.9f),yaw+165);

            Transform terminal = District("Điểm đón khách sân bay");
            Vector3 origin = anchors.Single(a => a && a.name == "AA_Runway_Origin").position;
            Vector3 east = (anchors.Single(a => a && a.name == "AA_Runway_AxisX").position - origin).normalized;
            Vector3 north = (anchors.Single(a => a && a.name == "AA_Runway_AxisY").position - origin).normalized;
            foreach (int station in new[] { -58, -18, 18, 58 })
            {
                Vector3 bay = origin + east * 406f + north * station + Vector3.up * .12f;
                for (int i = 0; i < 3; i++)
                    Add(terminal,"BaggageTrolley",bay+north*(i*.79f),Quaternion.LookRotation(east).eulerAngles.y);
            }

            Transform transit = District("Mái trạm xe buýt");
            foreach (Transform shelter in Instances("Bus_Shelter"))
            {
                if (shelter.GetComponentInParent<AuroraBusStop>()) continue;
                Renderer[] parts = shelter.GetComponentsInChildren<Renderer>();
                float roof = parts.Max(r => r.bounds.max.y);
                Add(transit,"ShelterSolar",new Vector3(shelter.position.x,roof,shelter.position.z),
                    Heading(shelter).eulerAngles.y, false);
            }
        }

        private static Quaternion Heading(Transform anchor)
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(anchor.gameObject);
            return anchor.rotation * Quaternion.Inverse(source.transform.localRotation);
        }

        private static void Box(Transform parent, Vector3 center, Vector3 size)
        {
            var box = parent.gameObject.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
        }

        private static void Add(Transform district, string key, Vector3 position, float yaw, bool solid = true)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + key + ".fbx");
            if (!model) throw new InvalidDataException("Missing furnishing: " + key);
            var fixture = new GameObject(key).transform;
            fixture.SetParent(district, false);
            fixture.SetPositionAndRotation(position, Quaternion.Euler(0,yaw,0));
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(model, fixture);
            var renderer = visual.GetComponentInChildren<MeshRenderer>();
            renderer.gameObject.layer = key == "FishPavilion" ? AuroraIslandCamera.SceneryLayer : AuroraIslandCamera.DetailLayer;
            if (!solid) return;
            if (key == "FishPavilion")
            {
                for (int x = -1; x <= 1; x++)
                    foreach (int z in new[] {-1,1})
                        Box(fixture,new Vector3(x*2.6f,1.40f,z*1.36f),new Vector3(.19f,2.8f,.19f));
                foreach (float x in new[] {-1.56f,1.56f})
                    Box(fixture,new Vector3(x,.52f,0),new Vector3(1.82f,1.04f,.86f));
                Box(fixture,new Vector3(0,3.05f,0),new Vector3(6.05f,.47f,3.38f));
            }
            else if (key == "CycleStands")
            {
                foreach (float x in new[] {-.92f,0,.92f})
                    Box(fixture,new Vector3(x,.4f,0),new Vector3(.06f,.80f,.89f));
            }
            else
            {
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                Bounds local = mesh.bounds;
                var bounds = GeometryUtility.CalculateBounds(LocalCorners(local),
                    fixture.worldToLocalMatrix * renderer.localToWorldMatrix);
                Box(fixture,bounds.center,bounds.size);
            }
        }

        private static Vector3[] LocalCorners(Bounds bounds)
        {
            var points = new Vector3[8];
            for (int i = 0; i < 8; i++)
                points[i] = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((i & 1)==0?-1:1,(i & 2)==0?-1:1,(i & 4)==0?-1:1));
            return points;
        }

        // Rebuild also runs from the full island baker, so regenerated roads retain the details.
        public static void InstallBatch()
        {
            try
            {
                InstallTrailPrint();
                var scene = EditorSceneManager.OpenScene(ScenePath);
                Place(scene);
                Verify(scene);
                int materials = 0;
                foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] {AuroraEnvironmentArt.Materials}))
                {
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                    if (!mat.HasProperty("_BumpMap")) continue;
                    var normal = mat.GetTexture("_BumpMap");
                    if (!normal || !AuroraEnvironmentArt.ApplySurfaceCavity(mat,Path.GetFileName(AssetDatabase.GetAssetPath(normal)))) continue;
                    EditorUtility.SetDirty(mat);
                    materials++;
                }
                if (materials == 0) throw new InvalidOperationException("No surface cavity maps bound.");
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Island scene did not save.");
                scene = EditorSceneManager.OpenScene(ScenePath);
                Verify(scene);
                Capture(scene);
                Debug.Log("AURORA FURNISHINGS SAVED; shared surface materials: " + materials);
                if (Environment.GetCommandLineArgs().Contains("-checkFurnishingsInPlayMode"))
                {
                    SessionState.SetBool("Aurora.CheckFurnishings",true);
                    WatchPlayCheck();
                    EditorApplication.EnterPlaymode();
                }
                else EditorApplication.Exit(0);
            }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        [InitializeOnLoadMethod]
        private static void WatchPlayCheck()
        {
            if (!SessionState.GetBool("Aurora.CheckFurnishings",false)) return;
            EditorApplication.update -= CheckPlayingScene;
            EditorApplication.update += CheckPlayingScene;
        }

        private static void CheckPlayingScene()
        {
            if (!EditorApplication.isPlaying || Time.frameCount < 8) return;
            EditorApplication.update -= CheckPlayingScene;
            SessionState.EraseBool("Aurora.CheckFurnishings");
            try
            {
                var cam = UnityEngine.Object.FindAnyObjectByType<AuroraIslandCamera>().GetComponent<Camera>();
                var settings = AuroraGameSettings.Instance;
                float oldDistance = settings.DrawDistanceScale;
                int oldAo = settings.AmbientOcclusionQuality;
                try
                {
                    foreach (var scale in new[] {.65f,1.25f})
                    {
                        settings.DrawDistanceScale = scale;
                        settings.AmbientOcclusionQuality = scale < 1 ? 0 : 2;
                        settings.ApplyAll();
                        var ao = cam.GetComponent<AuroraAmbientOcclusion>();
                        if (!Mathf.Approximately(cam.layerCullDistances[AuroraIslandCamera.DetailLayer],220f*scale) ||
                            !Mathf.Approximately(cam.layerCullDistances[AuroraIslandCamera.SceneryLayer],600f*scale) ||
                            !ao || ao.enabled != (scale > 1))
                            throw new InvalidOperationException("Camera quality did not apply: "+scale);
                        cam.Render();
                    }
                    var shader = Resources.Load<Shader>("Shaders/AuroraAmbientOcclusion");
                    if (!shader || ShaderUtil.ShaderHasError(shader) || !shader.isSupported)
                        throw new InvalidDataException("Ambient occlusion shader failed on the game camera.");
                    var foliage = Shader.Find("Aurora/Environment/Foliage");
                    if (!foliage || !foliage.isSupported || ShaderUtil.ShaderHasError(foliage))
                        throw new InvalidDataException("Island foliage shader failed.");
                    var world = SceneManager.GetActiveScene().GetRootGameObjects().Single(r=>r.name==RootName);
                    if (!world.activeInHierarchy) throw new InvalidDataException("Island furnishings inactive in play mode.");
                    Debug.Log("AURORA PLAY VERIFIED: detail culls at 143/275m, pavilions at 390/750m; AO off/high; "+SystemInfo.graphicsDeviceName);
                }
                finally
                {
                    settings.DrawDistanceScale = oldDistance;
                    settings.AmbientOcclusionQuality = oldAo;
                    settings.ApplyAll();
                }
                EditorApplication.Exit(0);
            }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        private static void InstallTrailPrint()
        {
            const string name = "AR_trail_face_c66abc2";
            string path = AuroraEnvironmentArt.Materials + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat = new Material(Shader.Find("Standard")) {name = name, enableInstancing = true};
                AssetDatabase.CreateAsset(mat,path);
            }
            mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"TrailMarkerPrint.png");
            if (!mat.mainTexture) throw new FileNotFoundException("Island emblem print missing.");
            mat.SetFloat("_Glossiness",.28f);
            EditorUtility.SetDirty(mat);
            var importer = (ModelImporter)AssetImporter.GetAtPath(Folder+"TrailMarker.fbx");
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material),name),mat);
            importer.SaveAndReimport();
        }

        private static void Verify(Scene scene)
        {
            Physics.SyncTransforms();
            var root = scene.GetRootGameObjects().Single(r => r.name == RootName);
            var fixtures = root.transform.Cast<Transform>().SelectMany(g => g.Cast<Transform>()).ToArray();
            if (root.transform.childCount != 6 || fixtures.Select(f => f.name).Distinct().Count() != 12 ||
                root.transform.Cast<Transform>().Any(d => d.childCount == 0))
                throw new InvalidDataException("Incomplete island districts.");
            foreach (var f in fixtures)
            {
                var renderer = f.GetComponentInChildren<MeshRenderer>();
                Bounds b = renderer.bounds;
                if (renderer.sharedMaterials.Any(m => !AuroraEnvironmentArt.IsRealismMaterial(m)) ||
                    b.size.magnitude < .4f || b.size.magnitude > 10 || Math.Abs(b.min.y-f.position.y)>.12f)
                    throw new InvalidDataException("Invalid mesh, material or scale: " + f.name + " " + b);
                if (f.name == "ShelterSolar")
                {
                    var roof = Physics.RaycastAll(f.position+Vector3.up*.08f,Vector3.down,.24f);
                    if (!roof.Any(h => h.collider.GetComponentsInParent<Transform>().Any(t=>t.name=="Bus_Shelter")))
                        throw new InvalidDataException("Solar rack outside bus shelter roof: " + f.position);
                    continue;
                }
                var floor = Physics.RaycastAll(f.position + Vector3.up*.18f,Vector3.down,.36f,~0,QueryTriggerInteraction.Ignore);
                if (!floor.Any(h => !h.transform.IsChildOf(root.transform) && h.normal.y>.65f))
                    throw new InvalidDataException("Unsupported fixture: " + f.name + " " + f.position);
                foreach (var box in f.GetComponents<BoxCollider>())
                {
                    // Test the volume (including the rim of a table), leaving 3cm for floor contact.
                    Vector3 half = Vector3.Max(Vector3.one*.012f,box.size*.5f-Vector3.one*.03f);
                    var blockers = Physics.OverlapBox(f.TransformPoint(box.center),half,f.rotation,~0,QueryTriggerInteraction.Ignore);
                    var obstacle = blockers.FirstOrDefault(c=>!c.transform.IsChildOf(f));
                    if (obstacle) throw new InvalidDataException($"Fixture intersects {obstacle.name}: {f.name} at {f.position}");
                }
            }
            Debug.Log("AURORA FURNISHINGS VERIFIED " + fixtures.Length + " placements; " +
                string.Join(", ",root.transform.Cast<Transform>().Select(g => g.name+"="+g.childCount)));
        }

        public static void CaptureSavedScene()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath);
            Verify(scene);
            Capture(scene);
        }

        private static void Capture(Scene scene)
        {
            var root = scene.GetRootGameObjects().Single(r => r.name == RootName).transform;
            string dir = "Art/AuroraIsland/Furnishings-Preview";
            Directory.CreateDirectory(dir);
            var cam = new GameObject("Fixture review").AddComponent<Camera>();
            var rt = RenderTexture.GetTemporary(1000,640,24);
            var previous = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.fieldOfView = 46;
                cam.farClipPlane = 1700;
                foreach (var key in new[] {"FishPavilion","RescueStation","PitTyreRack","ViewingScope","OrientationTable","BaggageTrolley","TrailMarker","ShelterSolar"})
                {
                    var f = root.Cast<Transform>().SelectMany(g => g.Cast<Transform>()).First(t=>t.name==key);
                    var b = f.GetComponentInChildren<Renderer>().bounds;
                    float distance = Mathf.Max(3.4f,b.extents.magnitude*2.9f);
                    Vector3 offset = key switch
                    {
                        "FishPavilion" => new Vector3(-.65f,.32f,-1),
                        "PitTyreRack" => new Vector3(-.40f,.38f,-1),
                        "OrientationTable" => new Vector3(.45f,1.55f,.7f),
                        _ => new Vector3(.60f,.40f,1)
                    };
                    Vector3 direction = f.rotation * offset.normalized;
                    // Stay below the timber rafters when photographing the engraved compass.
                    cam.transform.position = key == "OrientationTable" ?
                        b.center + new Vector3(.22f,1.66f,-.83f) : b.center + direction*distance;
                    cam.transform.LookAt(key == "OrientationTable" ? b.center+Vector3.up*.36f : b.center);
                    cam.Render();
                    RenderTexture.active = rt;
                    var image = new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                    image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                    image.Apply();
                    File.WriteAllBytes(dir + "/" + key + ".jpg",image.EncodeToJPG(88));
                    UnityEngine.Object.DestroyImmediate(image);
                }
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
            }
        }
    }
}
