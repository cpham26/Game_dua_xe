using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.EditorTools
{
    /// <summary>Importer scoped exclusively to the original Aurora airport kit.</summary>
    internal sealed class AuroraAirportImporter : AssetPostprocessor
    {
        internal const string Folder = "Assets/05_DiaHinh/AuroraAirport";
        public override uint GetVersion() => 1;

        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Folder + "/Models/", StringComparison.Ordinal)) return;
            var model = (ModelImporter)assetImporter;
            model.globalScale = 1f;
            model.useFileScale = true;
            model.importAnimation = false;
            model.importCameras = false;
            model.importLights = false;
            model.importBlendShapes = false;
            model.importNormals = ModelImporterNormals.Import;
            model.importTangents = ModelImporterTangents.CalculateMikk;
            model.meshCompression = ModelImporterMeshCompression.Off;
            model.isReadable = false;
            model.addCollider = false;
            model.generateSecondaryUV = true;
            model.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        }

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder + "/Textures/", StringComparison.Ordinal)) return;
            var texture = (TextureImporter)assetImporter;
            texture.maxTextureSize = 1024;
            texture.mipmapEnabled = true;
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.anisoLevel = 8;
            texture.textureCompression = TextureImporterCompression.CompressedHQ;
            if (assetPath.EndsWith("_Normal.png", StringComparison.Ordinal))
            {
                texture.textureType = TextureImporterType.NormalMap;
                texture.sRGBTexture = false;
            }
            else texture.sRGBTexture = !assetPath.EndsWith("_MetallicSmoothness.png", StringComparison.Ordinal);
        }
    }

    public static class AuroraAirportAssets
    {
        private const string Root = AuroraAirportImporter.Folder;
        private const string Prefabs = Root + "/Prefabs";
        private const string Materials = Root + "/Materials";
#pragma warning disable CS0649 // Populated via UnityEngine.JsonUtility.FromJson
        [Serializable] private sealed class MaterialSpec
        {
            public string name, color, texture;
            public float roughness, metallic, emission;
        }
        [Serializable] private sealed class Placement
        {
            public string asset;
            public float[] position;
            public float yaw;
        }
        [Serializable] private sealed class Manifest
        {
            public MaterialSpec[] materials;
            public Placement[] placements, parked_aircraft;
        }
#pragma warning restore CS0649

        [MenuItem("Aurora/Airport/Build prepared prefabs and preview scene")]
        public static void BuildPreparedAssets()
        {
            Build(false, null);
            Debug.Log("Aurora airport prefabs and separate preview scene are ready in " + Root);
        }

        public static void RunBatch()
        {
            try
            {
                var args = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(args, "-auroraAirportOutput");
                if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Missing -auroraAirportOutput");
                Build(true, args[index + 1]);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        private static Manifest ReadManifest()
        {
            return JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "/Airport-Manifest.json"));
        }

        private static void Build(bool batch, string output)
        {
            var previousScene = SceneManager.GetActiveScene();
            var manifest = ReadManifest();
            Directory.CreateDirectory(Prefabs);
            Directory.CreateDirectory(Materials);
            Directory.CreateDirectory(Root + "/Collisions");
            Directory.CreateDirectory(Root + "/Scenes");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            CreateMaterials(manifest.materials);
            var modelNames = manifest.placements.Select(placement => placement.asset).Append("Airliner").Distinct();
            foreach (string key in modelNames)
            {
                string path = Root + "/Models/AA_" + key + ".fbx";
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!model) throw new InvalidOperationException("Missing model " + path);
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                foreach (var source in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Material>())
                {
                    if (AuroraEnvironmentArt.IsRealismMaterial(source)) continue;
                    string name = source.name;
                    int suffix = name.IndexOf('.');
                    if (suffix >= 0) name = name.Substring(0, suffix);
                    var replacement = AssetDatabase.LoadAssetAtPath<Material>(Materials + "/" + name + ".mat");
                    if (replacement) importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), source.name), replacement);
                }
                importer.SaveAndReimport();
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, batch ? NewSceneMode.Single : NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            try
            {
                var plane = CreateAirliner();
                string planePath = Prefabs + "/Aurora_Airliner.prefab";
                var planePrefab = PrefabUtility.SaveAsPrefabAsset(plane, planePath);
                UnityEngine.Object.DestroyImmediate(plane);
                var airport = new GameObject("Aurora Airport - 2200m runway");
                var axisModel = InstantiateModel("Runway", airport.transform);
                Vector3 axisX = Anchor(axisModel.transform, "AA_Runway_AxisX") - Anchor(axisModel.transform, "AA_Runway_Origin");
                Vector3 axisY = Anchor(axisModel.transform, "AA_Runway_AxisY") - Anchor(axisModel.transform, "AA_Runway_Origin");
                Vector3 up = Anchor(axisModel.transform, "AA_Runway_AxisZ") - Anchor(axisModel.transform, "AA_Runway_Origin");
                if (Mathf.Abs(axisX.magnitude - 1) > .001f || Vector3.Dot(up.normalized, Vector3.up) < .999f)
                    throw new InvalidOperationException("FBX axes or metre scale are incorrect.");
                Vector3 Map(float x, float y, float z) => axisX*x + axisY*y + up*z;
                foreach (var p in manifest.placements)
                {
                    if (p.asset == "Runway") continue;
                    var model = InstantiateModel(p.asset, airport.transform);
                    model.transform.position = Map(p.position[0], p.position[1], p.position[2]);
                    model.transform.rotation = Quaternion.AngleAxis(-p.yaw, up) * model.transform.rotation;
                }
                foreach (var p in manifest.parked_aircraft)
                {
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(planePrefab, airport.transform);
                    instance.name = "Parked_Airliner_" + p.position[1];
                    instance.transform.position = Map(p.position[0], p.position[1], p.position[2]);
                    float radians = p.yaw*Mathf.Deg2Rad;
                    instance.transform.rotation = Quaternion.LookRotation(Map(Mathf.Sin(radians),-Mathf.Cos(radians),0),up);
                }
                foreach (var filter in airport.GetComponentsInChildren<MeshFilter>())
                {
                    if (filter.name.StartsWith("Runway_Chunk_", StringComparison.Ordinal))
                    {
                        var collider = filter.gameObject.AddComponent<MeshCollider>();
                        collider.sharedMesh = filter.sharedMesh;
                    }
                }
                // Visual slab joints must not become holes under a vehicle's wheels.
                // Short collision cells also avoid kilometre-long PhysX triangles.
                AddPavementCollider(airport.transform,"Taxiway",Map,new[] {
                    new Rect(138.5f,-1030,23,2060),
                    new Rect(26.5f,-911.5f,112,23),new Rect(26.5f,-311.5f,112,23),
                    new Rect(26.5f,288.5f,112,23),new Rect(26.5f,888.5f,112,23) });
                AddPavementCollider(airport.transform,"Apron",Map,new[] {
                    new Rect(178,-160,160,320),new Rect(161.5f,-160,16.5f,320),
                    new Rect(227,160,74,53) });
                AddPavementCollider(airport.transform,"Landside",Map,new[] {
                    new Rect(388,-110,16,220) });
                AddPavementCollider(airport.transform,"Hangar",Map,new[] {
                    new Rect(232.5f,213,63,66) });
                AddPavementCollider(airport.transform,"PublicAccess",Map,new[] {
                    Rect.MinMaxRect(401,-7,612,7), Rect.MinMaxRect(418,-111,434,-7),
                    Rect.MinMaxRect(418,7,434,111), Rect.MinMaxRect(434,-111,567,-14),
                    Rect.MinMaxRect(434,14,567,111) });
                AddPublicSidewalks(airport.transform, Map);
                AddPavementCollider(airport.transform,"ServicePavement",Map,new[] {
                    Rect.MinMaxRect(161,-247,326,-228), Rect.MinMaxRect(240,-327,326,-247),
                    Rect.MinMaxRect(301,213,419,282), Rect.MinMaxRect(313,282,419,328) });
                AddBox(airport.transform,"Terminal main",Map(353,0,6.7f),new Vector3(34,13.4f,178));
                AddBox(airport.transform,"Tower base",Map(395,140,3),new Vector3(13,6,14));
                AddBox(airport.transform,"Tower stem",Map(395,140,20),new Vector3(5.8f,34,6.2f));
                AddBox(airport.transform,"Hangar left wall",Map(234,246,7.8f),new Vector3(.5f,15.6f,58));
                AddBox(airport.transform,"Hangar right wall",Map(294,246,7.8f),new Vector3(.5f,15.6f,58));
                AddBox(airport.transform,"Hangar rear",Map(264,275.3f,7.8f),new Vector3(60,15.6f,.5f));
                AddBox(airport.transform,"Fire and rescue",Map(296,-300,4.2f),new Vector3(50,8.4f,42));
                AddBox(airport.transform,"Cargo",Map(384,290,5.25f),new Vector3(60,10.5f,48));
                AddEntranceSign(airport.transform, Map);
                AddBox(airport.transform,"Airfield west fence",Map(-96,0,1.25f),new Vector3(.16f,2.5f,2340f));
                foreach (int side in new[] { -1, 1 })
                {
                    AddBox(airport.transform,"Airfield end fence",Map(6,side*1170,1.25f),new Vector3(204f,2.5f,.16f));
                    AddBox(airport.transform,"Service fence",Map(423,side*245,1.25f),new Vector3(.16f,2.5f,209f));
                }
                foreach (var t in airport.GetComponentsInChildren<Transform>())
                    if (!t.GetComponentInParent<LODGroup>()) t.gameObject.isStatic = true;
                string airportPath = Prefabs + "/Aurora_Airport.prefab";
                PrefabUtility.SaveAsPrefabAsset(airport,airportPath);
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "Preview terrain - replace with island terrain";
                ground.transform.position = Map(225,0,-.45f);
                ground.transform.localScale = new Vector3(840,.5f,2580);
                ground.GetComponent<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(Materials+"/AA_Grass.mat");
                ground.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                SetupLighting();
                var camera = new GameObject("Airport Review Camera").AddComponent<Camera>();
                camera.nearClipPlane = 1.2f;
                camera.farClipPlane = 10000;
                camera.fieldOfView = 39;
                SetCamera(camera,Map(-65,-255,76),Map(290,0,8));
                EditorSceneManager.SaveScene(scene,Root+"/Scenes/AuroraAirportPreview.unity");
                AssetDatabase.SaveAssets();
                if (batch)
                {
                    Directory.CreateDirectory(output);
                    // This branch runs only in the disposable review project.
                    QualitySettings.shadowDistance = 1500;
                    QualitySettings.shadows = ShadowQuality.All;
                    QualitySettings.shadowResolution = ShadowResolution.High;
                    QualitySettings.shadowCascades = 4;
                    var report = Validate(airport,planePrefab);
                    foreach (var view in new[] {
                        new View("Unity-Terminal-Apron",Map(-65,-255,76),Map(290,0,8)),
                        new View("Unity-Airliner",Map(331,14,10),Map(292,-22,3.5f)),
                        new View("Unity-Landside",Map(612,-172,49),Map(432,-5,6)),
                        new View("Unity-Facilities",Map(546,-401,85),Map(330,-170,8)),
                        new View("Unity-Runway",Map(-53,-1245,13),Map(0,-740,1)),
                        new View("Unity-Overview",Map(-1550,-2220,1820),Map(125,0,0)) })
                    {
                        SetCamera(camera,view.position,view.target);
                        Capture(camera,Path.Combine(output,view.name+".png"));
                    }
                    File.WriteAllText(Path.Combine(output,"Unity-Airport-Review.txt"),report);
                    Debug.Log(report);
                }
            }
            finally
            {
                if (!batch)
                {
                    EditorSceneManager.CloseScene(scene,true);
                    if (previousScene.IsValid() && previousScene.isLoaded) SceneManager.SetActiveScene(previousScene);
                }
            }
        }

        private static void CreateMaterials(MaterialSpec[] specs)
        {
            var shader = Shader.Find("Standard");
            if (!shader) throw new InvalidOperationException("Built-in Standard shader unavailable.");
            foreach (var spec in specs)
            {
                string path = Materials+"/"+spec.name+".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!mat) { mat = new Material(shader); AssetDatabase.CreateAsset(mat,path); }
                mat.shader = shader;
                ColorUtility.TryParseHtmlString("#"+spec.color,out Color color);
                mat.color = color;
                mat.SetFloat("_Metallic",spec.metallic);
                mat.SetFloat("_Glossiness",1-spec.roughness);
                if (!string.IsNullOrEmpty(spec.texture))
                {
                    string prefix = Root+"/Textures/"+spec.texture;
                    mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(prefix+"_BaseColor.png");
                    // Texture already includes the base color; do not tint it twice.
                    mat.color = Color.white;
                    mat.SetTexture("_MetallicGlossMap",AssetDatabase.LoadAssetAtPath<Texture2D>(prefix+"_MetallicSmoothness.png"));
                    mat.SetTexture("_BumpMap",AssetDatabase.LoadAssetAtPath<Texture2D>(prefix+"_Normal.png"));
                    mat.SetFloat("_BumpScale",spec.texture == "Airframe" ? .35f : .65f);
                    mat.EnableKeyword("_METALLICGLOSSMAP");
                    mat.EnableKeyword("_NORMALMAP");
                }
                if (spec.emission > 0)
                {
                    mat.SetColor("_EmissionColor",color*spec.emission);
                    mat.EnableKeyword("_EMISSION");
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                }
                mat.enableInstancing = true;
                EditorUtility.SetDirty(mat);
            }
            AssetDatabase.SaveAssets();
        }

        private static GameObject InstantiateModel(string key,Transform parent)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Root+"/Models/AA_"+key+".fbx");
            var obj = (GameObject)PrefabUtility.InstantiatePrefab(model,parent);
            obj.name = "AA_"+key;
            // Deterministic material binding also handles already-remapped FBX subassets.
            foreach (var renderer in obj.GetComponentsInChildren<Renderer>(true))
            {
                var slots = renderer.sharedMaterials;
                for (int i=0;i<slots.Length;i++)
                {
                    if (AuroraEnvironmentArt.IsRealismMaterial(slots[i])) continue;
                    if (!slots[i]) throw new InvalidOperationException("Null source material on "+renderer.name);
                    string name = slots[i].name.Split('.')[0];
                    var material = AssetDatabase.LoadAssetAtPath<Material>(Materials+"/"+name+".mat");
                    if (!material) throw new InvalidOperationException("Unmapped material "+name);
                    slots[i] = material;
                }
                renderer.sharedMaterials = slots;
                if (renderer.name.StartsWith("Runway_Chunk_",StringComparison.Ordinal) ||
                    renderer.name.StartsWith("Taxiway_Pavement",StringComparison.Ordinal) ||
                    renderer.name.StartsWith("Apron_Concrete",StringComparison.Ordinal) ||
                    renderer.name.StartsWith("Windows_Details_",StringComparison.Ordinal) ||
                    renderer.name.Contains("Markings") || renderer.name.StartsWith("Thresholds_",StringComparison.Ordinal))
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            return obj;
        }

        private static GameObject CreateAirliner()
        {
            var root = new GameObject("Aurora Airliner - exterior");
            var model = InstantiateModel("Airliner",root.transform);
            Vector3 nose = Anchor(model.transform,"Socket_NoseTip")-model.transform.position;
            model.transform.rotation = Quaternion.FromToRotation(Vector3.ProjectOnPlane(nose,Vector3.up).normalized,Vector3.forward)*model.transform.rotation;
            var sourceGroups = model.GetComponentsInChildren<LODGroup>(true);
            if (sourceGroups.Length != 1)
                throw new InvalidOperationException("Airliner source must contain exactly one authored LODGroup; found " + sourceGroups.Length);
            var lods = new LOD[3];
            float[] heights = {.50f,.19f,.035f};
            for (int i=0;i<3;i++)
            {
                var part = Find(model.transform,"LOD"+i);
                if (!part) throw new InvalidOperationException("Missing authored LOD"+i);
                part.gameObject.SetActive(true);
                var renderers = part.GetComponentsInChildren<Renderer>(true);
                foreach (var r in renderers) { r.gameObject.SetActive(true); r.enabled = true; }
                lods[i] = new LOD(heights[i],renderers);
            }
            // The FBX importer already creates a group for the authored LOD names.
            var group = sourceGroups[0];
            group.SetLODs(lods);
            group.RecalculateBounds();
            PrefabUtility.RecordPrefabInstancePropertyModifications(group);
            AddBox(root.transform,"Fuselage collision",new Vector3(0,4.28f,0),new Vector3(3.95f,3.95f,34));
            AddBox(root.transform,"Wing collision",new Vector3(0,3.65f,-1),new Vector3(33,.65f,7));
            AddBox(root.transform,"Tail collision",new Vector3(0,8,-13),new Vector3(.5f,7,6));
            return root;
        }

        private static BoxCollider AddBox(Transform parent,string name,Vector3 center,Vector3 size)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent,false);
            obj.transform.position = center;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = size;
            return collider;
        }

        private static void AddEntranceSign(Transform airport, Func<float,float,float,Vector3> map)
        {
            BoxCollider sign = AddBox(airport, "Airport entrance sign", map(581f, -29f, 2.5f),
                new Vector3(1.12f, 4.1f, 23f));
            var baseCollider = sign.gameObject.AddComponent<BoxCollider>();
            baseCollider.center = sign.transform.InverseTransformPoint(map(581f, -29f, .125f));
            baseCollider.size = new Vector3(3.6f, 1.35f, 27f);
        }

        private static void AddPublicSidewalks(Transform airport, Func<float,float,float,Vector3> map)
        {
            AddPavementCollider(airport, "PublicSidewalk", (x, y, z) => map(x, y, z + .12f), new[]
            {
                Rect.MinMaxRect(404f, -111f, 418f, -7f), Rect.MinMaxRect(404f, 7f, 418f, 111f),
                Rect.MinMaxRect(434f, -14f, 567f, -7f), Rect.MinMaxRect(434f, 7f, 567f, 14f)
            });
        }

        private static void AddPavementCollider(Transform parent,string name,
            Func<float,float,float,Vector3> map,Rect[] rectangles)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            foreach (var rect in rectangles)
            {
                int columns = Mathf.CeilToInt(rect.width/50f);
                int rows = Mathf.CeilToInt(rect.height/50f);
                for (int y=0;y<rows;y++)
                    for (int x=0;x<columns;x++)
                    {
                        float x0 = Mathf.Lerp(rect.xMin,rect.xMax,(float)x/columns);
                        float x1 = Mathf.Lerp(rect.xMin,rect.xMax,(float)(x+1)/columns);
                        float y0 = Mathf.Lerp(rect.yMin,rect.yMax,(float)y/rows);
                        float y1 = Mathf.Lerp(rect.yMin,rect.yMax,(float)(y+1)/rows);
                        int start = vertices.Count;
                        vertices.Add(map(x0,y0,0));
                        vertices.Add(map(x1,y0,0));
                        vertices.Add(map(x1,y1,0));
                        vertices.Add(map(x0,y1,0));
                        bool upward = Vector3.Cross(vertices[start+1]-vertices[start],
                            vertices[start+2]-vertices[start]).y > 0;
                        indices.AddRange(upward
                            ? new[] {start,start+1,start+2,start,start+2,start+3}
                            : new[] {start,start+2,start+1,start,start+3,start+2});
                    }
            }
            string path = Root+"/Collisions/AA_"+name+"_Collision.asset";
            var data = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (!data)
            {
                data = new Mesh {name="AA_"+name+"_Collision"};
                AssetDatabase.CreateAsset(data,path);
            }
            else data.Clear();
            data.SetVertices(vertices);
            data.SetTriangles(indices,0);
            data.RecalculateNormals();
            data.RecalculateBounds();
            EditorUtility.SetDirty(data);
            var obj = new GameObject(name+" continuous pavement collision");
            obj.transform.SetParent(parent,false);
            obj.AddComponent<MeshCollider>().sharedMesh = data;
        }

        private static Transform Find(Transform root,string name)
        {
            return root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name == name);
        }
        private static Vector3 Anchor(Transform root,string name)
        {
            var anchor = Find(root,name);
            if (!anchor) throw new InvalidOperationException("Missing anchor "+name);
            return anchor.position;
        }
        private readonly struct View
        {
            public readonly string name;
            public readonly Vector3 position,target;
            public View(string n,Vector3 p,Vector3 t) { name=n; position=p; target=t; }
        }
        private static void SetCamera(Camera camera,Vector3 position,Vector3 target)
        {
            camera.transform.position = position;
            camera.transform.LookAt(target);
        }
        private static void SetupLighting()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.40f,.49f,.60f);
            RenderSettings.ambientEquatorColor = new Color(.22f,.26f,.31f);
            RenderSettings.ambientGroundColor = new Color(.17f,.17f,.15f);
            RenderSettings.ambientIntensity = 1;
            RenderSettings.fog = false;
            var sun = new GameObject("Airport daylight").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.05f;
            sun.color = new Color(1,.92f,.82f);
            sun.shadows = LightShadows.Soft;
            sun.shadowBias = .12f;
            sun.transform.rotation = Quaternion.Euler(35,-35,0);
            RenderSettings.sun = sun;
        }
        private static void Capture(Camera camera,string path)
        {
            camera.backgroundColor = new Color(.55f,.67f,.76f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            var target = RenderTexture.GetTemporary(1600,1000,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB,4);
            var previous = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(1600,1000,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,1600,1000),0,0);
            image.Apply();
            File.WriteAllBytes(path,image.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(image);
        }
        private static string Validate(GameObject airport,GameObject planePrefab)
        {
            var all = airport.GetComponentsInChildren<MeshFilter>(true);
            foreach (var mesh in all)
            {
                if (!mesh.sharedMesh || mesh.sharedMesh.vertexCount == 0) throw new InvalidOperationException("Empty mesh "+mesh.name);
                if (!mesh.sharedMesh.HasVertexAttribute(VertexAttribute.TexCoord0)) throw new InvalidOperationException("Missing UV0 "+mesh.name);
                if (!mesh.sharedMesh.HasVertexAttribute(VertexAttribute.Normal)) throw new InvalidOperationException("Missing normals "+mesh.name);
            }
            foreach (var r in airport.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (!m || !m.shader || !m.shader.isSupported || m.shader.name.Contains("InternalError"))
                        throw new InvalidOperationException("Missing/unsupported material "+r.name);
            var groups = planePrefab.GetComponentsInChildren<LODGroup>(true);
            if (groups.Length != 1) throw new InvalidOperationException("Airliner prefab contains " + groups.Length + " LODGroups; expected one authored group.");
            var parkedGroups = airport.GetComponentsInChildren<LODGroup>(true);
            if (parkedGroups.Length != ReadManifest().parked_aircraft.Length)
                throw new InvalidOperationException("Each parked aircraft must contain exactly one LODGroup.");
            var owners = new Dictionary<Renderer,LODGroup>();
            foreach (var parkedGroup in parkedGroups)
            foreach (var level in parkedGroup.GetLODs())
            foreach (var renderer in level.renderers)
            {
                if (!renderer || !renderer.transform.IsChildOf(parkedGroup.transform))
                    throw new InvalidOperationException("Invalid parked aircraft LOD renderer.");
                if (owners.ContainsKey(renderer))
                    throw new InvalidOperationException("Renderer belongs to multiple aircraft LOD levels/groups: " + renderer.name);
                owners.Add(renderer,parkedGroup);
            }
            var group = groups[0];
            var levels = group.GetLODs();
            var triangles = new List<long>();
            foreach (var lod in levels)
            {
                long count=0;
                foreach (var r in lod.renderers)
                {
                    var data = r.GetComponent<MeshFilter>().sharedMesh;
                    for (int s=0;s<data.subMeshCount;s++) count += (long)data.GetIndexCount(s)/3;
                }
                triangles.Add(count);
            }
            if (triangles.Count != 3 || triangles[1] >= triangles[0] || triangles[2] >= triangles[1])
                throw new InvalidOperationException("Authored LODs are not progressively cheaper.");
            var bounds = levels[0].renderers[0].bounds;
            foreach (var r in levels[0].renderers) bounds.Encapsulate(r.bounds);
            if (Mathf.Abs(bounds.size.x-35.8f) > .20f || Mathf.Abs(bounds.size.z-37.57f) > .20f || bounds.min.y < -.03f)
                throw new InvalidOperationException("Airliner scale/contact invalid: "+bounds);
            int ground = airport.GetComponentsInChildren<MeshCollider>().Length;
            if (ground < 15) throw new InvalidOperationException("Missing drivable pavement colliders.");
            var runway = Find(airport.transform,"AA_Runway");
            Vector3 axisX = Anchor(runway,"AA_Runway_AxisX")-Anchor(runway,"AA_Runway_Origin");
            Vector3 axisY = Anchor(runway,"AA_Runway_AxisY")-Anchor(runway,"AA_Runway_Origin");
            Physics.SyncTransforms();
            var probes = new[] {
                new Vector2(0,0),new Vector2(150,500),new Vector2(200,0),new Vector2(264,190),
                new Vector2(188,10),new Vector2(264,160),new Vector2(161.75f,0),new Vector2(150,0),
                new Vector2(396,0),new Vector2(264,246),new Vector2(408,0),new Vector2(603,0),
                new Vector2(426,90),new Vector2(503,-80),new Vector2(242,-237),new Vector2(324,-268),
                new Vector2(337,255) };
            foreach (var point in probes)
            {
                Vector3 position = axisX*point.x+axisY*point.y;
                if (!Physics.Raycast(position+Vector3.up*10,Vector3.down,out RaycastHit hit,20,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) || !(hit.collider is MeshCollider) || Mathf.Abs(hit.point.y) > .03f)
                    throw new InvalidOperationException("Pavement collision probe failed: "+point);
            }
            return "PASS - Aurora airport Unity import and prefab review\n"+
                   "Unity: "+Application.unityVersion+"\n"+
                   "Color space: "+QualitySettings.activeColorSpace+"\n"+
                   "Meshes (including parked LODs): "+all.Length+"\n"+
                   "Airliner LOD triangles: "+string.Join(" / ",triangles)+"\n"+
                   "Airliner bounds metres: "+bounds.size.ToString("F3")+"\n"+
                   "Parked aircraft LOD ownership: "+parkedGroups.Length+" groups, "+owners.Count+" unique renderers PASS\n"+
                   "Ground mesh colliders: "+ground+"\n"+
                   "Runway / taxiway / apron / landside / airport access / facilities raycasts: "+probes.Length+"/"+probes.Length+" PASS\n"+
                   "Prepared pavement collision: continuous surfaces, cells at most 50 metres\n"+
                   "Normals, UV0, materials, shader support, 3 LODs, dimensions, ground contact: PASS\n"+
                   "The original island scene was not opened or changed.\n";
        }
    }
}
