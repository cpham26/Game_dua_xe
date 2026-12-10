using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraCarPreview : IDisposable
    {
        private const int Layer = 31;
        private const int LayerMaskBit = 1 << Layer;
        private const float Aspect = 16f / 9f;

        private static readonly Texture2D[] CachedFrames = new Texture2D[AuroraPlayerCars.All.Length];
        private static readonly int[] CachedAppearanceKeys = new int[AuroraPlayerCars.All.Length];
        private static bool quitHooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticCache()
        {
            ClearStaticCache();
            quitHooked = false;
        }

        private static void ClearStaticCache()
        {
            for (int i = 0; i < CachedFrames.Length; i++)
            {
                if (CachedFrames[i] != null)
                {
                    if (Application.isPlaying) Object.Destroy(CachedFrames[i]);
                    else Object.DestroyImmediate(CachedFrames[i]);
                    CachedFrames[i] = null;
                }
                CachedAppearanceKeys[i] = 0;
            }
        }

        private static int ComputeAppearanceKey(RoadsterColorCustomizer source, int index)
        {
            Color paint = source.ModelPreviewPaint(index);
            Color rim = source.ModelPreviewWheelColor(index);
            int finish = source.ModelPreviewFinish(index);
            int hash = 17;
            hash = hash * 31 + finish;
            hash = hash * 31 + Mathf.RoundToInt(paint.r * 255f) + (Mathf.RoundToInt(paint.g * 255f) << 8) + (Mathf.RoundToInt(paint.b * 255f) << 16);
            hash = hash * 31 + Mathf.RoundToInt(rim.r * 255f) + (Mathf.RoundToInt(rim.g * 255f) << 8) + (Mathf.RoundToInt(rim.b * 255f) << 16);
            return hash == 0 ? 1 : hash;
        }

        private readonly GameObject root;
        private readonly Camera camera;
        private readonly Transform[] models = new Transform[AuroraPlayerCars.All.Length];
        private readonly Texture2D[] frames = new Texture2D[AuroraPlayerCars.All.Length];
        private readonly Color[] backgrounds = new Color[AuroraPlayerCars.All.Length];
        private readonly int[] desiredKeys = new int[AuroraPlayerCars.All.Length];
        private readonly List<Material> materials = new List<Material>();
        private bool initialized;
        private bool disposed;
        private bool studioReleased;

        internal AuroraCarPreview(RoadsterColorCustomizer source)
        {
            if (!quitHooked)
            {
                quitHooked = true;
                Application.quitting -= ClearStaticCache;
                Application.quitting += ClearStaticCache;
            }

            bool allCached = true;
            for (int i = 0; i < models.Length; i++)
            {
                desiredKeys[i] = ComputeAppearanceKey(source, i);
                if (CachedFrames[i] != null && CachedAppearanceKeys[i] == desiredKeys[i])
                {
                    frames[i] = CachedFrames[i];
                }
                else
                {
                    allCached = false;
                }
            }
            if (allCached)
            {
                initialized = true;
                studioReleased = true;
                return;
            }

            root = new GameObject("Aurora Car Card Studio") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.position = new Vector3(0f, -3500f, 0f);
            camera = Child(root.transform, "Card Camera").gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.cullingMask = LayerMaskBit;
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
            for (int i = 0; i < models.Length; i++)
            {
                if (frames[i] != null) continue;
                AuroraPlayerCar model = AuroraPlayerCars.Get(i);
                Mesh[] parts = source.ModelParts(i);
                if (parts.Length == 0 || parts[0] == null) continue;
                Transform car = Child(root.transform, model.Name);
                models[i] = car;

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

                car.gameObject.SetActive(false);
            }
        }

        internal Texture Frame(int index) => !disposed && initialized && index >= 0 && index < frames.Length ? frames[index] : null;

        internal void Render()
        {
            if (disposed || initialized || camera == null || root == null) return;
            initialized = true;
            try
            {
                AuroraCardCapture.ExecuteIsolated(root.transform, LayerMaskBit, () =>
                {
                    for (int i = 0; i < models.Length; i++)
                    {
                        if (frames[i] == null) RenderModel(i);
                    }
                });
            }
            finally { ReleaseStudio(); }
        }

        private void RenderModel(int index)
        {
            Transform model = models[index];
            if (model == null) return;
            AuroraPlayerCar profile = AuroraPlayerCars.Get(index);
            model.gameObject.SetActive(true);
            var target = Vector3.up * (profile.Size.y * .45f);
            Vector3 offset = Quaternion.Euler(0f, -49f, 0f) * new Vector3(0f, 2.25f, 8.6f);
            camera.transform.localPosition = target + offset;
            camera.transform.localRotation = Quaternion.LookRotation(-offset);
            camera.orthographicSize = Mathf.Max(profile.Size.z / Aspect * .60f, profile.Size.y * .68f);
            camera.backgroundColor = backgrounds[index];
            try
            {
                Texture2D photo = AuroraCardCapture.Take(camera, profile.Name + " Card Photo", 576, 324);
                frames[index] = photo;
                if (CachedFrames[index] != null && CachedFrames[index] != photo)
                {
                    if (Application.isPlaying) Object.Destroy(CachedFrames[index]);
                    else Object.DestroyImmediate(CachedFrames[index]);
                }
                CachedFrames[index] = photo;
                CachedAppearanceKeys[index] = desiredKeys[index];
            }
            finally
            {
                model.gameObject.SetActive(false);
            }
        }

        private Material Finish(string name, Color color, float metallic, float smoothness)
        {
            var material = new Material(Shader.Find("Standard")) { name = name, color = color, hideFlags = HideFlags.DontSave };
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
            light.cullingMask = LayerMaskBit;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (frames != null)
            {
                for (int i = 0; i < frames.Length; i++)
                {
                    Texture2D frame = frames[i];
                    if (frame != null && (i >= CachedFrames.Length || !ReferenceEquals(frame, CachedFrames[i])))
                        Object.Destroy(frame);
                }
            }
            ReleaseStudio();
        }

        private void ReleaseStudio()
        {
            if (studioReleased) return;
            studioReleased = true;
            if (root != null)
            {
                root.SetActive(false);
                Object.Destroy(root);
            }
            if (materials != null)
            {
                foreach (Material material in materials) Object.Destroy(material);
                materials.Clear();
            }
        }
    }

    internal static class AuroraCardCapture
    {
        internal static void ExecuteIsolated(Transform studioRoot, int layerBit, Action renderAction)
        {
            bool fog = RenderSettings.fog;
            AmbientMode ambientMode = RenderSettings.ambientMode;
            Color ambient = RenderSettings.ambientLight;
            float ambientIntensity = RenderSettings.ambientIntensity;
            Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
            var savedMasks = new int[lights.Length];
            var masked = new bool[lights.Length];
            try
            {
                for (int i = 0; i < lights.Length; i++)
                {
                    Light light = lights[i];
                    if (light == null || (studioRoot != null && light.transform.IsChildOf(studioRoot))) continue;
                    savedMasks[i] = light.cullingMask;
                    if ((savedMasks[i] & layerBit) != 0)
                    {
                        light.cullingMask = savedMasks[i] & ~layerBit;
                        masked[i] = true;
                    }
                }
                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(.32f, .37f, .45f);
                RenderSettings.ambientIntensity = 1f;
                renderAction?.Invoke();
            }
            finally
            {
                RenderSettings.fog = fog;
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientLight = ambient;
                RenderSettings.ambientIntensity = ambientIntensity;
                for (int i = 0; i < lights.Length; i++)
                    if (masked[i] && lights[i] != null) lights[i].cullingMask = savedMasks[i];
            }
        }

        internal static Texture2D Take(Camera camera, string name, int width, int height)
        {
            RenderTexture target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Texture2D photo = null;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                photo = new Texture2D(width, height, TextureFormat.RGB24, false)
                {
                    name = name,
                    hideFlags = HideFlags.DontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                photo.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                photo.Apply(false, true);
                return photo;
            }
            catch
            {
                if (photo != null) Object.Destroy(photo);
                throw;
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
