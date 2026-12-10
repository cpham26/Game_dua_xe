using System;
using TeslaRoadster.Vehicle;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraSideMirrors : IDisposable
    {
        internal const float Aspect = 2.5f;

        private Camera camera;
        private RenderTexture left, right;
        private int quality = -1;
        private bool visible, nextLeft;
        private double nextRender;

        public void Update(Camera sceneCamera, RoadsterIslandDrive driver, int graphicsPreset)
        {
            if (camera == null) CreateCamera(sceneCamera);
            int nextQuality = graphicsPreset == 0 ? 0 : graphicsPreset == 4 ? 2 : 1;
            if (quality != nextQuality) ApplyQuality(nextQuality);
            // Alternate sides to spread the two off-screen renders across frames.
            double renderInterval = quality == 0 ? 1.0 / 16.0 : quality == 2 ? 1.0 / 45.0 : 1.0 / 30.0;
            double now = Time.realtimeSinceStartupAsDouble;
            if (visible && now < nextRender && left.IsCreated() && right.IsCreated()) return;

            if (!visible || !left.IsCreated() || !right.IsCreated())
            {
                Render(driver, -1f, left);
                Render(driver, 1f, right);
                visible = true;
                nextLeft = true;
                nextRender = now + renderInterval;
                return;
            }

            Render(driver, nextLeft ? -1f : 1f, nextLeft ? left : right);
            nextLeft = !nextLeft;
            nextRender = Math.Max(nextRender + renderInterval, now + renderInterval * 0.5);
        }

        public void Hide() => visible = false;

        private void CreateCamera(Camera sceneCamera)
        {
            var root = new GameObject("Aurora side mirror camera") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.SetParent(sceneCamera.transform, false);
            camera = root.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = sceneCamera.clearFlags;
            camera.backgroundColor = sceneCamera.backgroundColor;
            camera.cullingMask = sceneCamera.cullingMask & ~((1 << 5) | (1 << AuroraGarageStage.PreviewLayer) | (1 << 31));
            camera.nearClipPlane = .12f;
            camera.fieldOfView = 38f;
            camera.aspect = Aspect;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.layerCullSpherical = true;
        }

        private void ApplyQuality(int value)
        {
            quality = value;
            Hide();
            camera.targetTexture = null;
            Release(ref left);
            Release(ref right);
            int height = quality == 0 ? 64 : quality == 2 ? 192 : 128;
            left = CreateTarget("Aurora left side mirror", height);
            right = CreateTarget("Aurora right side mirror", height);
            camera.farClipPlane = quality == 0 ? 80f : quality == 2 ? 165f : 135f;
            var distances = new float[32];
            distances[AuroraIslandCamera.DetailLayer] = quality == 0 ? 30f : quality == 2 ? 85f : 60f;
            distances[AuroraIslandCamera.SceneryLayer] = quality == 0 ? 65f : quality == 2 ? 145f : 110f;
            camera.layerCullDistances = distances;
        }

        private static RenderTexture CreateTarget(string name, int height) =>
            new RenderTexture(Mathf.RoundToInt(height * Aspect), height, 16, RenderTextureFormat.ARGB32)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

        private void Render(RoadsterIslandDrive driver, float side, RenderTexture target)
        {
            AuroraPlayerCar model = driver.VehicleModel;
            Transform car = driver.transform;
            var position = new Vector3(side * (model.Size.x * .5f + .11f), model.Size.y * .76f, model.FrontAxle * .45f);
            var direction = new Vector3(side * .21f, -.075f, -1f);
            camera.transform.SetPositionAndRotation(car.TransformPoint(position),
                Quaternion.LookRotation(car.TransformDirection(direction), car.up));
            camera.targetTexture = target;
            RenderTexture previous = RenderTexture.active;
            float previousShadowDistance = QualitySettings.shadowDistance;
            float previousLodBias = QualitySettings.lodBias;
            try
            {
                // Mirror insets can reuse cheaper geometry and omit shadow maps.
                QualitySettings.shadowDistance = 0f;
                QualitySettings.lodBias = previousLodBias * 0.65f;
                camera.Render();
            }
            finally
            {
                QualitySettings.shadowDistance = previousShadowDistance;
                QualitySettings.lodBias = previousLodBias;
                RenderTexture.active = previous;
            }
        }

        public void Draw(Rect leftFrame, Rect rightFrame, GUIStyle label)
        {
            if (!visible || leftFrame.width <= 0f || Event.current.type != EventType.Repaint) return;
            DrawMirror(leftFrame, left, label, true);
            DrawMirror(rightFrame, right, label, false);
        }

        private static void DrawMirror(Rect frame, Texture image, GUIStyle label, bool isLeft)
        {
            AuroraLiquidGlass.DrawGlassWell(frame, 14f);
            var lens = new Rect(frame.x + 4f, frame.y + 4f, frame.width - 8f, frame.height - 8f);
            Matrix4x4 matrix = GUI.matrix;
            try
            {
                GUIUtility.ScaleAroundPivot(new Vector2(-1f, 1f), lens.center);
                GUI.DrawTexture(lens, image, ScaleMode.StretchToFill, false, 0f, Color.white, 0f, 10f);
            }
            finally { GUI.matrix = matrix; }

            var marker = new Rect(isLeft ? lens.x + 6f : lens.xMax - 43f, lens.y + 5f, 37f, 16f);
            AuroraLiquidGlass.DrawGlassWell(marker, 7f);
            AuroraLiquidGlass.DrawShadowedLabel(marker, isLeft ? "TRÁI" : "PHẢI", label);
        }

        public void Dispose()
        {
            Hide();
            quality = -1;
            if (camera != null)
            {
                camera.targetTexture = null;
                Object.Destroy(camera.gameObject);
                camera = null;
            }
            Release(ref left);
            Release(ref right);
        }

        private static void Release(ref RenderTexture target)
        {
            if (target == null) return;
            target.Release();
            Object.Destroy(target);
            target = null;
        }
    }
}
