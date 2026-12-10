using TeslaRoadster.Vehicle;
using UnityEngine;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraDriverPreview : System.IDisposable
    {
        private const int Layer = 31;
        private const int LayerMaskBit = 1 << Layer;

        private static Texture2D[] cachedPortraits;
        private static bool quitHooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticCache()
        {
            ClearStaticCache();
            quitHooked = false;
        }

        private static void ClearStaticCache()
        {
            if (cachedPortraits == null) return;
            for (int i = 0; i < cachedPortraits.Length; i++)
            {
                if (cachedPortraits[i] != null)
                {
                    if (Application.isPlaying) Object.Destroy(cachedPortraits[i]);
                    else Object.DestroyImmediate(cachedPortraits[i]);
                    cachedPortraits[i] = null;
                }
            }
            cachedPortraits = null;
        }

        private readonly GameObject root;
        private readonly Camera camera;
        private readonly Transform[] models;
        private readonly Texture2D[] portraits;
        private bool initialized;
        private bool disposed;
        private bool studioReleased;

        public AuroraDriverPreview()
        {
            if (!quitHooked)
            {
                quitHooked = true;
                Application.quitting -= ClearStaticCache;
                Application.quitting += ClearStaticCache;
            }

            int count = AuroraDriverRoster.Drivers.Length;
            portraits = new Texture2D[count];
            if (cachedPortraits != null && cachedPortraits.Length == count)
            {
                bool allValid = true;
                for (int i = 0; i < count; i++)
                {
                    if (cachedPortraits[i] == null) { allValid = false; break; }
                    portraits[i] = cachedPortraits[i];
                }
                if (allValid)
                {
                    initialized = true;
                    studioReleased = true;
                    return;
                }
            }

            root = new GameObject("Driver Card Studio") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.position = new Vector3(0f, -3500f, 0f);

            var lens = new GameObject("Card Camera");
            lens.transform.SetParent(root.transform, false);
            camera = lens.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.cullingMask = LayerMaskBit;
            camera.orthographic = true;
            camera.aspect = 4f / 5f;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 8f;
            camera.allowHDR = false;
            camera.useOcclusionCulling = false;

            AddLight("Key", new Vector3(22f, -23f, 0f), new Color(1f, .92f, .81f), 1.3f);
            AddLight("Fill", new Vector3(30f, 155f, 0f), new Color(.63f, .81f, 1f), .8f);

            models = new Transform[count];
            for (int i = 0; i < count; i++)
            {
                var asset = AuroraDriverRoster.LoadModel(i);
                if (asset == null) continue;
                var actor = Object.Instantiate(asset, root.transform, false);
                actor.transform.localRotation = Quaternion.Euler(0f, -12f, 0f) * actor.transform.localRotation;
                foreach (Transform part in actor.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = Layer;
                foreach (var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>())
                    skin.updateWhenOffscreen = true;
                _ = new AuroraTravellerVisuals(actor.transform, actor.transform, true);
                models[i] = actor.transform;

                actor.SetActive(false);
            }
        }

        public Texture GetPortrait(int index) => !disposed && index >= 0 && index < portraits.Length ? portraits[index] : null;

        public void Render()
        {
            if (disposed || initialized || camera == null || root == null) return;
            initialized = true;
            try
            {
                AuroraCardCapture.ExecuteIsolated(root.transform, LayerMaskBit, () =>
                {
                    if (cachedPortraits == null || cachedPortraits.Length != portraits.Length)
                        cachedPortraits = new Texture2D[portraits.Length];
                    for (int i = 0; i < models.Length; i++)
                    {
                        CapturePortrait(i);
                        cachedPortraits[i] = portraits[i];
                    }
                });
            }
            finally { ReleaseStudio(); }
        }

        private void CapturePortrait(int index)
        {
            Transform model = models[index];
            if (model == null) return;
            model.gameObject.SetActive(true);
            var bounds = new Bounds(model.position + Vector3.up * .87f, new Vector3(.36f, 1.74f, .30f));
            foreach (SkinnedMeshRenderer skin in model.GetComponentsInChildren<SkinnedMeshRenderer>()) bounds.Encapsulate(skin.bounds);
            Vector3 center = new Vector3(bounds.center.x, Mathf.Lerp(bounds.min.y, bounds.max.y, .71f), bounds.center.z);
            camera.transform.SetPositionAndRotation(center + Vector3.forward * 3.2f, Quaternion.LookRotation(Vector3.back));
            camera.orthographicSize = bounds.size.y * .34f;
            AuroraDriverRoster.Driver entry = AuroraDriverRoster.Drivers[index];
            camera.backgroundColor = Color.Lerp(new Color(.052f, .07f, .103f), entry.Accent, .14f);
            try { portraits[index] = AuroraCardCapture.Take(camera, entry.Name + " Card Photo", 320, 400); }
            finally { model.gameObject.SetActive(false); }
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
            light.cullingMask = LayerMaskBit;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (portraits != null)
            {
                for (int i = 0; i < portraits.Length; i++)
                {
                    Texture2D portrait = portraits[i];
                    bool isCached = cachedPortraits != null && i < cachedPortraits.Length && ReferenceEquals(portrait, cachedPortraits[i]);
                    if (portrait != null && !isCached) Object.Destroy(portrait);
                }
            }
            ReleaseStudio();
        }

        private void ReleaseStudio()
        {
            if (studioReleased) return;
            studioReleased = true;
            if (root == null) return;
            root.SetActive(false);
            Object.Destroy(root);
        }
    }
}
