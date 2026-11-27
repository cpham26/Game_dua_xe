using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraCarPreview : IDisposable
    {
        private const int Layer = 31;
        private const float Aspect = 16f / 9f;
        private readonly GameObject root;
        private readonly Camera camera;
        private readonly Transform[] models = new Transform[AuroraPlayerCars.All.Length];
        private readonly RenderTexture[] frames = new RenderTexture[AuroraPlayerCars.All.Length];
        private readonly Color[] backgrounds = new Color[AuroraPlayerCars.All.Length];
        private readonly List<Material> materials = new List<Material>();
        private int hovered = -1;
        private int previouslyHovered = -1;
        private bool initialized;
        private bool disposed;
        private float nextFrame;

        internal AuroraCarPreview(RoadsterColorCustomizer source)
        {
            root = new GameObject("Aurora Car Card Studio") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.position = new Vector3(0f, -3500f, 0f);
            camera = Child(root.transform, "Card Camera").gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.cullingMask = 1 << Layer;
            camera.orthographic = true;
            camera.aspect = Aspect;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 23f;
            camera.allowHDR = false;
            camera.useOcclusionCulling = false;

            AddLight("Warm key", new Vector3(37f, -145f, 0f), new Color(1f, .93f, .82f), 1.35f);
            AddLight("Cool fill", new Vector3(48f, 20f, 0f), new Color(.65f, .80f, 1f), .92f);
            AddLight("Rim light", new Vector3(20f, 101f, 0f), new Color(.79f, .86f, 1f), .65f);

            Material glass = Finish("Card glass", new Color(.07f, .14f, .20f), .67f, .85f);
            Material trim = Finish("Card trim", new Color(.048f, .058f, .075f), .22f, .45f);
            Material lens = Finish("Card headlight", new Color(.65f, .89f, 1f), .21f, .82f);
            Material rear = Finish("Card taillight", new Color(.78f, .025f, .05f), .21f, .74f);
            Material tire = Finish("Card rubber", new Color(.043f, .046f, .053f), 0f, .22f);
            Material rotor = Finish("Card rotor", new Color(.26f, .28f, .32f), .52f, .52f);
            Material platformMaterial = Finish("Card plinth", new Color(.095f, .126f, .156f), .16f, .44f);
            for (int i = 0; i < models.Length; i++)
            {
                AuroraPlayerCar model = AuroraPlayerCars.Get(i);
                Mesh[] parts = source.ModelParts(i);
                if (parts.Length == 0 || parts[0] == null) continue;
                Transform platform = Child(root.transform, model.Name);
                Transform car = Child(platform, "Car");
                models[i] = platform;

                int finish = source.ModelPreviewFinish(i);
                Material paint = Finish(model.Name + " paint", source.ModelPreviewPaint(i),
                    finish == 2 ? .94f : .42f, finish == 1 ? .28f : .84f);
                backgrounds[i] = Color.Lerp(new Color(.051f, .071f, .099f), paint.color, .13f);
                Material rim = Finish(model.Name + " rims", source.ModelPreviewWheelColor(i), .65f, .57f);
                Material[] bodyMaterials = { paint, glass, trim, lens, rear };
                for (int j = 0; j < parts.Length; j++)
                {
                    if (parts[j] == null) continue;
                    Transform part = Child(car, AuroraPlayerCars.PartNames[j]);
                    part.gameObject.AddComponent<MeshFilter>().sharedMesh = parts[j];
                    part.gameObject.AddComponent<MeshRenderer>().sharedMaterial = bodyMaterials[j];
                }

                RoadsterWheelVisuals.Ensure(car, i);
                foreach (var renderer in car.GetComponentsInChildren<MeshRenderer>())
                {
                    renderer.gameObject.layer = Layer;
                    if (renderer.transform.parent == car) continue;
                    if (renderer.name == "Wheel_SpinRoot")
                        renderer.sharedMaterials = new[] { tire, rim, trim, rotor };
                    else if (renderer.name == "Tyre_Tread")
                        renderer.sharedMaterial = tire;
                    else if (renderer.name == "Wheel_BrakeCaliper")
                        renderer.sharedMaterial = rotor;
                }

                var pedestal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pedestal.name = "Display Plinth";
                pedestal.layer = Layer;
                pedestal.transform.SetParent(platform, false);
                pedestal.transform.localPosition = new Vector3(0f, -.10f, 0f);
                pedestal.transform.localScale = new Vector3(model.Size.z * 1.22f, .097f, model.Size.z * 1.22f);
                pedestal.GetComponent<Collider>().enabled = false;
                pedestal.GetComponent<MeshRenderer>().sharedMaterial = platformMaterial;
                platform.gameObject.SetActive(false);

                var frame = new RenderTexture(512, 288, 24, RenderTextureFormat.ARGB32)
                {
                    name = model.Name + " 3D Card",
                    hideFlags = HideFlags.DontSave,
                    antiAliasing = 2,
                    filterMode = FilterMode.Bilinear
                };
                frame.Create();
                frames[i] = frame;
            }
        }

        internal Texture Frame(int index) => !disposed && initialized && index >= 0 && index < frames.Length ? frames[index] : null;

        internal void Focus(int index) => hovered = index >= 0 && index < models.Length ? index : -1;

        internal void Render()
        {
            if (disposed || camera == null || root == null) return;
            if (!initialized)
            {
                for (int i = 0; i < models.Length; i++) RenderModel(i, 0f);
                initialized = true;
            }
            if (previouslyHovered >= 0 && previouslyHovered != hovered) RenderModel(previouslyHovered, 0f);
            previouslyHovered = hovered;
            if (hovered < 0 || Time.unscaledTime < nextFrame) return;
            nextFrame = Time.unscaledTime + 1f / 24f;
            RenderModel(hovered, 12f * Mathf.Sin(Time.unscaledTime * 1.35f));
        }

        private void RenderModel(int index, float yaw)
        {
            Transform model = models[index];
            if (model == null || frames[index] == null) return;
            AuroraPlayerCar profile = AuroraPlayerCars.Get(index);
            model.gameObject.SetActive(true);
            var target = Vector3.up * (profile.Size.y * .45f);
            Vector3 offset = Quaternion.Euler(0f, -38f + yaw, 0f) * new Vector3(0f, 3.1f, 8.6f);
            camera.transform.localPosition = target + offset;
            camera.transform.localRotation = Quaternion.LookRotation(-offset);
            camera.orthographicSize = Mathf.Max(profile.Size.z / Aspect * .69f, profile.Size.y * .73f);
            camera.backgroundColor = backgrounds[index];
            camera.targetTexture = frames[index];
            try
            {
                camera.Render();
            }
            finally
            {
                camera.targetTexture = null;
                model.gameObject.SetActive(false);
            }
        }

        private Material Finish(string name, Color color, float metallic, float smoothness)
        {
            var material = new Material(Shader.Find("Standard")) { name = name, color = color };
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Glossiness", smoothness);
            materials.Add(material);
            return material;
        }

        private static Transform Child(Transform parent, string name)
        {
            var part = new GameObject(name) { layer = Layer };
            part.transform.SetParent(parent, false);
            return part.transform;
        }

        private void AddLight(string name, Vector3 angles, Color tint, float strength)
        {
            Transform part = Child(root.transform, name);
            part.localRotation = Quaternion.Euler(angles);
            Light light = part.gameObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = tint;
            light.intensity = strength;
            light.cullingMask = 1 << Layer;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (root != null) root.SetActive(false);
            if (camera != null) camera.targetTexture = null;
            foreach (RenderTexture frame in frames)
            {
                if (frame == null) continue;
                frame.Release();
                Object.Destroy(frame);
            }
            foreach (Material material in materials) Object.Destroy(material);
            Object.Destroy(root);
        }
    }
}
