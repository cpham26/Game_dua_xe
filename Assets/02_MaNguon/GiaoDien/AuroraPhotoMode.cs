using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.UI
{
    /// <summary>Temporary free-camera and clean-world PNG capture for the island.</summary>
    public sealed class AuroraPhotoMode
    {
        public const int FullHdWidth = 1920;
        public const int FullHdHeight = 1080;
        public const int UltraHdWidth = 3840;
        public const int UltraHdHeight = 2160;
        private const float MinFov = 20f;
        private const float MaxFov = 100f;
        private const string MouseXAxis = "Photo Mouse X";
        private const string MouseYAxis = "Photo Mouse Y";
        private const float ControlsBodyHeight = 188f;
        private static readonly string[] ResolutionLabels = { "Màn hình", "1080p", "4K" };
        private static readonly GUIContent FlightHints = new GUIContent(
            "WASD bay ngang · Q/E hạ/nâng · Giữ chuột phải để ngắm\nCuộn tiến/lùi · Shift nhanh · Ctrl chậm · [ / ] đổi tốc độ\nF ngắm chủ thể · +/- đổi góc nhìn · Z/X nghiêng · H ẩn bảng · Enter chụp");
        private const float CameraCollisionRadius = .20f;
        private const float CameraCollisionSkin = .045f;

        private static AuroraPhotoMode activeMode;
        private static int escapeHandledFrame = -1;

        private readonly AuroraIslandCamera island;
        private readonly RaycastHit[] movementHits = new RaycastHit[64];
        private readonly Collider[] overlapHits = new Collider[32];
        private Camera camera;
        private AuroraScreenFX screenFx;
        private bool active;
        private float previousTimeScale;
        private Vector3 previousPosition;
        private Quaternion previousRotation;
        private float previousFov, previousAspect, previousScreenFxSpeed, previousBrightness;
        private Rect previousRect;
        private bool previousSuppressBackdrop;
        private RenderTexture previousTarget;
        private CursorLockMode previousCursorLock;
        private bool previousCursorVisible;
        private bool previousCockpitView;
        private Vector3 entryPosition;
        private Quaternion entryRotation;
        private float yaw, pitch, roll, fov, speedMultiplier = 1f, exposure = 1f;
        private bool looking, hideInterface;
        private bool capturePending;
        private string notice = "";
        private float noticeUntil;
        private Vector2 controlsScroll;
        private GUIStyle noticeStyle;

        internal AuroraPhotoMode(AuroraIslandCamera island) => this.island = island;

        internal bool IsActive => active;
        public static bool IsAnyActive => activeMode != null && activeMode.active;
        internal static bool SuppressEscapeThisFrame => IsAnyActive || escapeHandledFrame == Time.frameCount;

        internal static bool HandleEscape()
        {
            if (activeMode == null || !activeMode.active) return escapeHandledFrame == Time.frameCount;
            escapeHandledFrame = Time.frameCount;
            activeMode.Exit();
            return true;
        }

        internal static void ExitActive() => activeMode?.Exit();

        internal bool CanEnter => island != null && island.PhotoModeCanEnter;

        internal bool TryEnter()
        {
            if (active || !CanEnter) return false;
            camera = island.PhotoCamera;
            if (camera == null) return false;
            screenFx = camera.GetComponent<AuroraScreenFX>();

            previousTimeScale = Time.timeScale;
            previousPosition = camera.transform.position;
            previousRotation = camera.transform.rotation;
            entryPosition = previousPosition;
            entryRotation = previousRotation;
            previousFov = camera.fieldOfView;
            previousAspect = camera.aspect;
            previousRect = camera.rect;
            previousTarget = camera.targetTexture;
            previousCursorLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            previousCockpitView = island.PhotoCockpitViewActive;
            previousScreenFxSpeed = screenFx != null ? screenFx.VehicleSpeedKmh : 0f;
            previousBrightness = screenFx != null ? screenFx.Brightness : 1f;
            previousSuppressBackdrop = screenFx != null && screenFx.SuppressBackdropCapture;

            Vector3 angles = previousRotation.eulerAngles;
            yaw = angles.y;
            pitch = NormalizeAngle(angles.x);
            roll = NormalizeAngle(angles.z);
            fov = Mathf.Clamp(previousFov, MinFov, MaxFov);
            exposure = 1f;
            speedMultiplier = 1f;
            notice = "";
            capturePending = false;
            controlsScroll = Vector2.zero;
            hideInterface = looking = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            island.ReleasePhotoModeControls();
            island.SetPhotoCockpitView(false);
            if (screenFx != null) screenFx.VehicleSpeedKmh = 0f;
            active = true;
            activeMode = this;
            Time.timeScale = 0f;
            return true;
        }

        internal void Tick()
        {
            if (!active) return;
            if (!CanEnter)
            {
                Exit();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                escapeHandledFrame = Time.frameCount;
                Exit();
                return;
            }
            if (Input.GetKeyDown(KeyCode.P))
            {
                Exit();
                return;
            }

            AuroraGameSettings settings = AuroraGameSettings.Instance;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, .1f);
            bool wantsLook = Application.isFocused && Input.GetMouseButton(1);
            if (wantsLook != looking || (wantsLook && Cursor.lockState != CursorLockMode.Locked))
                SetLooking(wantsLook);
            else if (looking)
                Look(new Vector2(Input.GetAxisRaw(MouseXAxis), Input.GetAxisRaw(MouseYAxis)), settings);
            if (!Application.isFocused) return;

            if (Input.GetKeyDown(KeyCode.H))
            {
                hideInterface = !hideInterface;
                GUIUtility.hotControl = 0;
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) capturePending = true;
            if (Input.GetKeyDown(KeyCode.F)) AimAtSubject();

            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) fov = Mathf.Max(MinFov, fov - 2f);
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) fov = Mathf.Min(MaxFov, fov + 2f);
            if (Input.GetKey(KeyCode.Z)) roll -= 42f * dt;
            if (Input.GetKey(KeyCode.X)) roll += 42f * dt;
            if (Input.GetKeyDown(KeyCode.LeftBracket)) speedMultiplier = Mathf.Max(.25f, speedMultiplier * .5f);
            if (Input.GetKeyDown(KeyCode.RightBracket)) speedMultiplier = Mathf.Min(8f, speedMultiplier * 2f);

            Quaternion rotation = Quaternion.Euler(pitch, yaw, roll);
            Vector3 axes = new Vector3(
                (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f),
                (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f),
                (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f));
            float modifier = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 3f
                : Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ? .25f : 1f;
            Vector3 position = camera.transform.position;
            Vector3 movement = FlightDirection(axes, yaw) * (settings.PhotoFlightSpeed * speedMultiplier * modifier * dt);
            movement = ConstrainCameraMovement(position, movement, island.PhotoVehicleRoot, island.PhotoWalkerRoot);
            camera.transform.SetPositionAndRotation(position + movement, rotation);
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > .001f && (looking || hideInterface || !ControlsPanel(AuroraLiquidGlass.ScreenW, AuroraLiquidGlass.ScreenH).Contains(AuroraLiquidGlass.MousePos)))
            {
                Vector3 dolly = camera.transform.forward * (wheel * settings.PhotoFlightSpeed * .2f * speedMultiplier * modifier);
                camera.transform.position += ConstrainCameraMovement(camera.transform.position, dolly,
                    island.PhotoVehicleRoot, island.PhotoWalkerRoot);
            }
            camera.fieldOfView = fov;
            if (screenFx != null) screenFx.Brightness = Mathf.Clamp(previousBrightness * exposure, .5f, 1.6f);
        }

        private void SetLooking(bool value)
        {
            looking = value;
            GUIUtility.hotControl = 0;
            Cursor.lockState = value ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !value;
        }

        private void Look(Vector2 delta, AuroraGameSettings settings)
        {
            float sensitivity = settings.PhotoCameraSensitivity * 1.2f;
            yaw = Mathf.Repeat(yaw + delta.x * sensitivity, 360f);
            pitch = Mathf.Clamp(pitch + delta.y * sensitivity * (settings.PhotoInvertY ? 1f : -1f), -89f, 89f);
        }

        private static Vector3 FlightDirection(Vector3 axes, float heading) =>
            Quaternion.AngleAxis(heading, Vector3.up) * Vector3.ClampMagnitude(axes, 1f);

        private void AimAtSubject()
        {
            Transform walker = island.PhotoWalkerRoot;
            Transform subject = walker != null ? walker : island.PhotoVehicleRoot;
            if (subject == null) return;
            Vector3 offset = subject.position + Vector3.up * (walker != null ? 1.2f : 1f) - camera.transform.position;
            if (offset.sqrMagnitude <= .0001f) return;
            float horizontal = Mathf.Sqrt(offset.x * offset.x + offset.z * offset.z);
            if (horizontal > .001f) yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            pitch = -Mathf.Atan2(offset.y, horizontal) * Mathf.Rad2Deg;
            roll = 0f;
        }

        internal void LateUpdate()
        {
            if (!active) return;
            ConfigurePreviewAspect(AuroraGameSettings.Instance.PhotoResolution);
            if (capturePending)
            {
                capturePending = false;
                CaptureSelected();
            }
        }

        internal void ReapplyTemporaryCameraOverrides()
        {
            if (!active) return;
            if (camera != null) camera.fieldOfView = fov;
            if (screenFx != null)
            {
                screenFx.Brightness = Mathf.Clamp(previousBrightness * exposure, .5f, 1.6f);
                screenFx.VehicleSpeedKmh = 0f;
            }
        }

        /// <summary>Stops free-camera movement before solid world geometry without correcting its entry pose.</summary>
        internal Vector3 ConstrainCameraMovement(Vector3 origin, Vector3 movement, Transform vehicleRoot, Transform walkerRoot)
        {
            float distance = movement.magnitude;
            if (distance <= .0001f) return Vector3.zero;
            Vector3 direction = movement / distance;
            int overlapCount = Physics.OverlapSphereNonAlloc(origin, CameraCollisionRadius, overlapHits,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            // If the camera intentionally starts inside solid geometry, don't teleport it.
            // Permit motion toward its nearest bounds face, but never through to the far side.
            if (overlapCount >= overlapHits.Length) return Vector3.zero;
            float startOverlapLimit = distance;
            uint departingOverlaps = 0;
            for (int i = 0; i < overlapCount; i++)
            {
                Collider collider = overlapHits[i];
                if (collider == null || IsIgnored(collider.transform, vehicleRoot) || IsIgnored(collider.transform, walkerRoot)) continue;
                Bounds bounds = collider.bounds;
                if (!bounds.Contains(origin))
                {
                    if (Vector3.Dot(direction, origin - bounds.ClosestPoint(origin)) > 0f)
                        departingOverlaps |= 1u << i;
                    continue;
                }
                Vector3 normal = NearestBoundsFaceDirection(origin, bounds);
                if (Vector3.Dot(direction, normal) <= .001f) return Vector3.zero;
                float exitDistance = BoundsExitDistance(origin, direction, bounds);
                if (float.IsPositiveInfinity(exitDistance)) return Vector3.zero;
                startOverlapLimit = Mathf.Min(startOverlapLimit, exitDistance + .02f);
                departingOverlaps |= 1u << i;
            }
            if (startOverlapLimit <= .0001f) return Vector3.zero;

            int count = Physics.SphereCastNonAlloc(origin, CameraCollisionRadius, direction, movementHits,
                startOverlapLimit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            // A saturated NonAlloc buffer may omit the nearest wall. Fail closed rather than tunneling.
            if (count >= movementHits.Length) return Vector3.zero;
            float allowedDistance = startOverlapLimit;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = movementHits[i];
                Collider collider = hit.collider;
                if (collider == null || IsIgnored(collider.transform, vehicleRoot) || IsIgnored(collider.transform, walkerRoot)) continue;
                // A sphere cast can report zero distance for an overlap we already allowed the camera to leave.
                if (hit.distance <= .0001f && departingOverlaps != 0)
                {
                    int overlapIndex = Array.IndexOf(overlapHits, collider, 0, overlapCount);
                    if (overlapIndex >= 0 && (departingOverlaps & (1u << overlapIndex)) != 0) continue;
                }
                allowedDistance = Mathf.Min(allowedDistance, Mathf.Max(0f, hit.distance - CameraCollisionSkin));
            }
            return direction * allowedDistance;
        }

        private static Vector3 NearestBoundsFaceDirection(Vector3 point, Bounds bounds)
        {
            Vector3 min = bounds.min, max = bounds.max;
            float nearest = point.x - min.x;
            Vector3 direction = Vector3.left;
            float candidate = max.x - point.x;
            if (candidate < nearest) { nearest = candidate; direction = Vector3.right; }
            candidate = point.y - min.y;
            if (candidate < nearest) { nearest = candidate; direction = Vector3.down; }
            candidate = max.y - point.y;
            if (candidate < nearest) { nearest = candidate; direction = Vector3.up; }
            candidate = point.z - min.z;
            if (candidate < nearest) { nearest = candidate; direction = Vector3.back; }
            candidate = max.z - point.z;
            if (candidate < nearest) direction = Vector3.forward;
            return direction;
        }

        private static float BoundsExitDistance(Vector3 origin, Vector3 direction, Bounds bounds)
        {
            float exit = float.PositiveInfinity;
            Vector3 min = bounds.min, max = bounds.max;
            if (direction.x > .0001f) exit = Mathf.Min(exit, (max.x - origin.x) / direction.x);
            else if (direction.x < -.0001f) exit = Mathf.Min(exit, (min.x - origin.x) / direction.x);
            if (direction.y > .0001f) exit = Mathf.Min(exit, (max.y - origin.y) / direction.y);
            else if (direction.y < -.0001f) exit = Mathf.Min(exit, (min.y - origin.y) / direction.y);
            if (direction.z > .0001f) exit = Mathf.Min(exit, (max.z - origin.z) / direction.z);
            else if (direction.z < -.0001f) exit = Mathf.Min(exit, (min.z - origin.z) / direction.z);
            return exit >= 0f ? exit : float.PositiveInfinity;
        }

        private static bool IsIgnored(Transform candidate, Transform root) => root != null &&
            (candidate == root || candidate.IsChildOf(root));

        private static Rect ControlsPanel(float width, float height) =>
            new Rect(12f, 12f, Mathf.Min(386f, Mathf.Max(1f, width - 24f)),
                Mathf.Min(238f, Mathf.Max(1f, height - 24f)));

        internal void DrawUi(float screenWidth, float screenHeight)
        {
            if (!active) return;
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            Rect frame = PreviewFrame(screenWidth, screenHeight, settings.PhotoResolution);
            DrawPreviewFrame(frame, screenWidth, screenHeight, !hideInterface && settings.PhotoCompositionGrid);

            Rect panel = ControlsPanel(screenWidth, screenHeight);
            if (!hideInterface)
            {
                const float pad = 12f;
                AuroraLiquidGlass.DrawGlassPanel(panel, 16f, 1.08f, highlighted: true);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(panel.x + pad, panel.y + 6f, panel.width - 95f, 32f),
                    "FLYCAM CHỤP ẢNH", AuroraLiquidGlass.HeaderStyle);
                if (AuroraLiquidGlass.GlassButton(new Rect(panel.xMax - 74f, panel.y + 8f, 62f, 28f), "Thoát"))
                {
                    Exit();
                    return;
                }

                var view = new Rect(panel.x + pad, panel.y + 41f, panel.width - pad * 2f, panel.height - 47f);
                float width = view.width - (view.height < ControlsBodyHeight ? 18f : 1f);
                bool wasEnabled = GUI.enabled;
                GUI.enabled = wasEnabled && !looking;
                controlsScroll = GUI.BeginScrollView(view, controlsScroll, new Rect(0f, 0f, width, ControlsBodyHeight), false, false);
                try { DrawControls(settings, width); }
                finally
                {
                    GUI.EndScrollView();
                    GUI.enabled = wasEnabled;
                }
            }

            noticeStyle ??= new GUIStyle(AuroraLiquidGlass.MutedStyle)
            {
                alignment = TextAnchor.MiddleCenter, wordWrap = true
            };
            float stripWidth = Mathf.Min(620f, screenWidth - 24f);
            float stripX = (screenWidth - stripWidth) * .5f;
            if (!string.IsNullOrEmpty(notice) && Time.unscaledTime < noticeUntil)
            {
                var toast = new Rect(stripX, screenHeight - 53f, stripWidth, 41f);
                AuroraLiquidGlass.DrawGlassPill(toast, active: true);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(toast.x + 8f, toast.y, toast.width - 16f, toast.height), notice, noticeStyle);
            }
            else if (!hideInterface)
            {
                float hintHeight = noticeStyle.CalcHeight(FlightHints, stripWidth - 20f) + 12f;
                var strip = new Rect(stripX, screenHeight - hintHeight - 12f, stripWidth, hintHeight);
                if (strip.y >= panel.yMax + 6f)
                {
                    AuroraLiquidGlass.DrawGlassPanel(strip, 12f, .94f);
                    AuroraLiquidGlass.DrawShadowedLabel(new Rect(strip.x + 10f, strip.y + 4f, strip.width - 20f, strip.height - 8f), FlightHints.text, noticeStyle);
                }
            }
        }

        private void DrawControls(AuroraGameSettings settings, float width)
        {
            int resolution = AuroraLiquidGlass.GlassSegmented(new Rect(0f, 0f, width, 30f), ResolutionLabels, (int)settings.PhotoResolution);
            if (resolution != (int)settings.PhotoResolution)
            {
                settings.PhotoResolution = (AuroraGameSettings.PhotoCaptureResolution)resolution;
                settings.ApplyAndSave();
            }
            fov = AuroraLiquidGlass.GlassSlider(new Rect(0f, 34f, width, 42f), "Góc nhìn", fov, MinFov, MaxFov, $"{fov:0}°");
            exposure = AuroraLiquidGlass.GlassSlider(new Rect(0f, 77f, width, 42f), "Phơi sáng", exposure, .6f, 1.4f, $"{exposure:0.00}×");
            bool grid = AuroraLiquidGlass.GlassToggle(new Rect(0f, 120f, width, 30f), "Lưới bố cục 3×3", settings.PhotoCompositionGrid);
            if (grid != settings.PhotoCompositionGrid)
            {
                settings.PhotoCompositionGrid = grid;
                settings.ApplyAndSave();
            }

            float buttonWidth = (width - 8f) * .5f;
            if (AuroraLiquidGlass.GlassButton(new Rect(0f, 154f, buttonWidth, 32f), "Đặt lại")) ResetComposition();
            if (AuroraLiquidGlass.GlassButton(new Rect(buttonWidth + 8f, 154f, buttonWidth, 32f), "Chụp ảnh", primary: true))
                capturePending = true;
        }

        internal static Rect PreviewFrame(float width, float height, AuroraGameSettings.PhotoCaptureResolution resolution)
        {
            const float aspect = 16f / 9f;
            if (resolution == AuroraGameSettings.PhotoCaptureResolution.Native) return new Rect(0f, 0f, width, height);
            float frameWidth = Mathf.Min(width, height * aspect);
            float frameHeight = Mathf.Min(height, width / aspect);
            return new Rect((width - frameWidth) * .5f, (height - frameHeight) * .5f, frameWidth, frameHeight);
        }

        private void ConfigurePreviewAspect(AuroraGameSettings.PhotoCaptureResolution resolution)
        {
            if (camera == null) return;
            float width = Mathf.Max(1f, Screen.width);
            float height = Mathf.Max(1f, Screen.height);
            Rect frame = PreviewFrame(width, height, resolution);
            camera.rect = new Rect(frame.x / width, frame.y / height, frame.width / width, frame.height / height);
            camera.aspect = frame.width / frame.height;
        }

        private static void DrawPreviewFrame(Rect frame, float width, float height, bool grid)
        {
            if (Event.current.type != EventType.Repaint) return;
            Color previous = GUI.color;
            GUI.color = Color.black;
            if (frame.x > .5f)
            {
                GUI.DrawTexture(new Rect(0f, 0f, frame.x, height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(frame.xMax, 0f, width - frame.xMax, height), Texture2D.whiteTexture);
            }
            if (frame.y > .5f)
            {
                GUI.DrawTexture(new Rect(0f, 0f, width, frame.y), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0f, frame.yMax, width, height - frame.yMax), Texture2D.whiteTexture);
            }

            if (grid)
            {
                GUI.color = new Color(.9f, .95f, 1f, .32f);
                for (int i = 1; i <= 2; i++)
                {
                    GUI.DrawTexture(new Rect(frame.x + frame.width * i / 3f - .5f, frame.y, 1f, frame.height), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(frame.x, frame.y + frame.height * i / 3f - .5f, frame.width, 1f), Texture2D.whiteTexture);
                }
            }
            GUI.color = previous;
        }

        private void CaptureSelected()
        {
            AuroraGameSettings.PhotoCaptureResolution resolution = AuroraGameSettings.Instance.PhotoResolution;
            int width = resolution == AuroraGameSettings.PhotoCaptureResolution.UltraHd ? UltraHdWidth
                : resolution == AuroraGameSettings.PhotoCaptureResolution.Native ? Mathf.Max(1, Screen.width) : FullHdWidth;
            int height = resolution == AuroraGameSettings.PhotoCaptureResolution.UltraHd ? UltraHdHeight
                : resolution == AuroraGameSettings.PhotoCaptureResolution.Native ? Mathf.Max(1, Screen.height) : FullHdHeight;
            bool fullHd = width == FullHdWidth && height == FullHdHeight;
            bool usedFallback = !fullHd && !CanCaptureResolution(width, height);
            if (usedFallback)
            {
                width = FullHdWidth;
                height = FullHdHeight;
            }
            string directory = Path.Combine(Application.persistentDataPath, "Photos");
            string path = Path.Combine(directory, $"Aurora-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.png");
            if (TryCapture(camera, screenFx, width, height, path, out _, out string error))
            {
                notice = (usedFallback
                    ? "Đã lưu ảnh 1080p thay cho độ phân giải đã chọn · Thư mục Photos"
                    : $"Đã lưu ảnh {width} × {height} · Thư mục Photos");
            }
            else
            {
                if (!fullHd && !usedFallback && TryCapture(camera, screenFx, FullHdWidth, FullHdHeight,
                    path, out _, out error))
                    notice = "Đã lưu ảnh 1080p thay cho độ phân giải đã chọn · Thư mục Photos";
                else
                    notice = "Không thể lưu ảnh: " + error;
            }
            noticeUntil = Time.unscaledTime + 8f;
        }

        internal static bool CanCaptureResolution(int width, int height)
        {
            if (width <= 0 || height <= 0 || width > SystemInfo.maxTextureSize || height > SystemInfo.maxTextureSize ||
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ||
                !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32)) return false;
            if ((long)width * height > (long)UltraHdWidth * UltraHdHeight) return false;
            if (width == UltraHdWidth && height == UltraHdHeight &&
                SystemInfo.graphicsMemorySize > 0 && SystemInfo.graphicsMemorySize < 2048) return false;
            return true;
        }

        internal static bool TryCapture(Camera source, AuroraScreenFX fx, int width, int height, string path,
            out string savedPath, out string error)
        {
            savedPath = null;
            error = null;
            if (source == null) { error = "Camera chính không tồn tại."; return false; }
            if (!CanCaptureResolution(width, height)) { error = "Độ phân giải không được hỗ trợ."; return false; }

            RenderTexture target = null;
            Texture2D image = null;
            string temporaryPath = null;
            bool committed = false;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = source.targetTexture;
            Vector3 previousPosition = source.transform.position;
            Quaternion previousRotation = source.transform.rotation;
            float previousAspect = source.aspect;
            Rect previousRect = source.rect;
            float previousFov = source.fieldOfView;
            bool previousSuppressBackdrop = fx != null && fx.SuppressBackdropCapture;
            try
            {
                var descriptor = new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 24)
                {
                    msaaSamples = 1,
                    useMipMap = false,
                    autoGenerateMips = false,
                    sRGB = true
                };
                target = new RenderTexture(descriptor)
                {
                    name = "Aurora Photo Capture",
                    hideFlags = HideFlags.DontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                target.Create();
                if (!target.IsCreated()) throw new InvalidOperationException("Không cấp phát được RenderTexture.");
                image = new Texture2D(width, height, TextureFormat.RGB24, false, false)
                {
                    name = "Aurora Photo PNG",
                    hideFlags = HideFlags.DontSave
                };
                source.targetTexture = target;
                source.aspect = (float)width / height;
                source.rect = new Rect(0f, 0f, 1f, 1f);
                if (fx != null) fx.SuppressBackdropCapture = true;
                source.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                image.Apply(false, false);
                byte[] png = image.EncodeToPNG();
                if (png == null || png.Length < 32) throw new IOException("Unity không mã hóa được PNG.");
                string directory = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(directory)) throw new IOException("Đường dẫn lưu ảnh không hợp lệ.");
                Directory.CreateDirectory(directory);
                if (File.Exists(path) || Directory.Exists(path))
                    throw new IOException("Tệp đích đã tồn tại.");

                // Write beside the destination, then move atomically. A failed disk write
                // therefore cannot expose a partially encoded PNG at the public path.
                temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temporaryPath, png);
                File.Move(temporaryPath, path);
                temporaryPath = null;
                committed = true;
                savedPath = path;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
            finally
            {
                if (!committed && !string.IsNullOrEmpty(temporaryPath))
                {
                    try
                    {
                        if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                    }
                    catch { /* Preserve the original capture error. */ }
                }
                RenderTexture.active = previousActive;
                source.targetTexture = previousTarget;
                source.aspect = previousAspect;
                source.rect = previousRect;
                source.fieldOfView = previousFov;
                source.transform.SetPositionAndRotation(previousPosition, previousRotation);
                if (fx != null) fx.SuppressBackdropCapture = previousSuppressBackdrop;
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.Destroy(target);
                }
                if (image != null) UnityEngine.Object.Destroy(image);
            }
        }

        internal void Exit()
        {
            if (!active) return;
            active = false;
            if (activeMode == this) activeMode = null;
            capturePending = false;
            if (camera != null)
            {
                camera.transform.SetPositionAndRotation(previousPosition, previousRotation);
                camera.fieldOfView = previousFov;
                camera.aspect = previousAspect;
                camera.rect = previousRect;
                camera.targetTexture = previousTarget;
            }
            if (screenFx != null)
            {
                screenFx.SuppressBackdropCapture = previousSuppressBackdrop;
                screenFx.VehicleSpeedKmh = previousScreenFxSpeed;
                screenFx.Brightness = previousBrightness;
            }
            island.SetPhotoCockpitView(previousCockpitView);
            Cursor.lockState = previousCursorLock;
            Cursor.visible = previousCursorVisible;
            Time.timeScale = previousTimeScale;
            GUIUtility.hotControl = 0;
            looking = false;
        }

        internal void ResetComposition()
        {
            if (camera == null) return;
            camera.transform.SetPositionAndRotation(entryPosition, entryRotation);
            Vector3 angles = entryRotation.eulerAngles;
            yaw = angles.y;
            pitch = NormalizeAngle(angles.x);
            roll = NormalizeAngle(angles.z);
            fov = previousFov;
            exposure = 1f;
            speedMultiplier = 1f;
            camera.fieldOfView = fov;
            if (screenFx != null) screenFx.Brightness = previousBrightness;
        }

        private static float NormalizeAngle(float angle) => angle > 180f ? angle - 360f : angle;
    }
}
