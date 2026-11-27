using TeslaRoadster.Vehicle;
using UnityEngine;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraDriverPreview : System.IDisposable
    {
        private const int Layer = 31;
        private readonly GameObject root;
        private readonly Camera camera;
        private readonly Transform[] models;
        private readonly RenderTexture[] portraits;
        private readonly Material plinthMaterial;
        private float nextFrame;
        private bool disposed;

        public AuroraDriverPreview()
        {
            root = new GameObject("Driver Card Studio") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.position = new Vector3(0f, -3500f, 0f);
            plinthMaterial = new Material(Shader.Find("Standard")) { color = new Color(.091f, .15f, .19f) };

            var lens = new GameObject("Card Camera");
            lens.transform.SetParent(root.transform, false);
            camera = lens.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.cullingMask = 1 << Layer;
            camera.orthographic = true;
            camera.orthographicSize = 1.01f;
            camera.aspect = 320f / 448f;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 8f;
            camera.allowHDR = false;
            camera.useOcclusionCulling = false;

            AddLight("Key", new Vector3(22f, -23f, 0f), new Color(1f, .92f, .81f), 1.3f);
            AddLight("Fill", new Vector3(30f, 155f, 0f), new Color(.63f, .81f, 1f), .8f);

            int count = AuroraDriverRoster.Drivers.Length;
            models = new Transform[count];
            portraits = new RenderTexture[count];
            for (int i = 0; i < count; i++)
            {
                var asset = AuroraDriverRoster.LoadModel(i);
                if (asset == null) continue;
                var actor = Object.Instantiate(asset, root.transform, false);
                actor.transform.localPosition = Vector3.right * 5f * i;
                actor.transform.localRotation = Quaternion.Euler(0f, -16f, 0f) * actor.transform.localRotation;
                foreach (Transform part in actor.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = Layer;
                foreach (var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>())
                    skin.updateWhenOffscreen = true;
                _ = new AuroraTravellerVisuals(actor.transform, actor.transform, true);
                models[i] = actor.transform;

                var plinth = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                plinth.name = "Card Plinth";
                plinth.layer = Layer;
                plinth.GetComponent<Collider>().enabled = false;
                plinth.transform.SetParent(root.transform, false);
                plinth.transform.localPosition = actor.transform.localPosition - Vector3.up * .045f;
                plinth.transform.localScale = new Vector3(.59f, .045f, .59f);
                plinth.GetComponent<Renderer>().sharedMaterial = plinthMaterial;

                portraits[i] = new RenderTexture(320, 448, 24, RenderTextureFormat.ARGB32)
                {
                    name = "Portrait " + AuroraDriverRoster.Drivers[i].Name,
                    hideFlags = HideFlags.DontSave,
                    filterMode = FilterMode.Bilinear
                };
            }
        }

        public Texture GetPortrait(int index) => !disposed && index >= 0 && index < portraits.Length ? portraits[index] : null;

        public void Render()
        {
            if (disposed || camera == null || root == null || Time.unscaledTime < nextFrame) return;
            nextFrame = Time.unscaledTime + 1f / 18f;
            for (int i = 0; i < models.Length; i++)
            {
                Transform model = models[i];
                if (model == null) continue;
                model.localRotation = Quaternion.Euler(0f, -14f + Mathf.Sin(Time.unscaledTime * .85f + .8f * i) * 16f, 0f);
                Vector3 center = model.position + Vector3.up * .86f;
                camera.transform.SetPositionAndRotation(center + Vector3.forward * 3.2f + Vector3.up * .08f,
                    Quaternion.LookRotation(-Vector3.forward * 3.2f - Vector3.up * .08f));
                camera.backgroundColor = Color.Lerp(new Color(.045f, .062f, .095f), AuroraDriverRoster.Drivers[i].Accent, .12f);
                camera.targetTexture = portraits[i];
                camera.Render();
            }
            camera.targetTexture = null;
        }

        private void AddLight(string name, Vector3 angles, Color tint, float strength)
        {
            var lightObject = new GameObject(name);
            lightObject.transform.SetParent(root.transform, false);
            lightObject.transform.localRotation = Quaternion.Euler(angles);
            Light light = lightObject.AddComponent<Light>();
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
            foreach (RenderTexture portrait in portraits)
            {
                if (portrait == null) continue;
                portrait.Release();
                Object.Destroy(portrait);
            }
            Object.Destroy(plinthMaterial);
            Object.Destroy(root);
        }
    }
}
