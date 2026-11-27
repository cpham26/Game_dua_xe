using TeslaRoadster.Vehicle;
using UnityEngine;
using DashboardSymbol = TeslaRoadster.UI.AuroraDashboardIcons.Symbol;

namespace TeslaRoadster.UI
{
    [RequireComponent(typeof(Camera))]
    public sealed class AuroraIslandCamera : MonoBehaviour
    {
        public const int DetailLayer = 8;
        public const int SceneryLayer = 9;
        private const float DrivingRange = 1600f;

        // Live Lobby 3D showcase orbit defaults (front 3/4 hero angle relative to car heading)
        private const float DefaultLobbyYaw = -34f;
        private const float DefaultLobbyPitch = 13f;
        private const float DefaultLobbyDistance = 6.6f;
        private const float LobbyAutoOrbitSpeed = 5.5f;
        private const float LobbyAutoOrbitResumeDelay = 2.0f;

        private readonly struct KeyHint
        {
            public readonly string Key;
            public readonly string Label;
            public readonly float KeyWidth;
            public readonly float TotalWidth;

            public KeyHint(string key, string label, float keyWidth, float totalWidth)
            {
                Key = key;
                Label = label;
                KeyWidth = keyWidth;
                TotalWidth = totalWidth;
            }
        }

        // First-person cockpit eye & front nose camera local anchors (synced with RoadsterDriverAvatar)
        private static Vector3 CockpitEyeLocal => RoadsterDriverAvatar.DriverEyeLocalPosition;
        private static readonly Vector3 FrontLookLocal = new Vector3(0f, 0.78f, 40f);
        private const float CockpitNearClip = 0.04f;
        private const float ExteriorNearClip = 0.12f;
        private const float CockpitBaseFovOffset = 8f;

        private static readonly string[] CardinalLabels = { "B", "ĐB", "Đ", "ĐN", "N", "TN", "T", "TB" };
        private const float ControlHintsPadX = 12f;
        private const float ControlHintsPadY = 8f;
        private const float ControlHintsChipGap = 8f;
        private const float ControlHintsRowHeight = 22f;
        private const float ControlHintsRowGap = 6f;
        private const float ControlHintsScrollbarWidth = 20f;

        private static readonly KeyHint[] ControlHints =
        {
            new KeyHint("W/S", "Ga·Phanh", 40f, 102f),
            new KeyHint("A/D", "Lái", 38f, 66f),
            new KeyHint("H", "Còi xe", 26f, 72f),
            new KeyHint("Space", "Phanh tay", 52f, 120f),
            new KeyHint("Shift", "Nitro", 42f, 84f),
            new KeyHint("Q/E", "Xi nhan", 38f, 92f),
            new KeyHint("Z", "Khẩn cấp", 26f, 92f),
            new KeyHint("L", "Đèn pha", 26f, 86f),
            new KeyHint("C", "Góc nhìn", 26f, 90f),
            new KeyHint("Kéo chuột", "Xoay 360°", 66f, 132f),
            new KeyHint("R", "Dựng xe", 26f, 82f),
            new KeyHint("M", "Bản đồ", 28f, 82f),
            new KeyHint("Esc", "Cài đặt", 38f, 92f),
        };

        private RoadsterIslandDrive driver;
        private Camera driveCamera;
        private AuroraGameModeController modeController;
        private AuroraNavigationHud navigation;
        private bool navigationOpen;
        private float previousTimeScale;

        // Runtime driving camera & HUD state
        private AuroraGameSettings.CameraMode lastCameraMode;
        private bool hasCameraMode;
        private bool cockpitInteriorActive;
        private bool driveOrbitActive;
        private float driveOrbitYaw;
        private float driveOrbitPitch;
        private float cockpitLookYaw;
        private float cockpitLookPitch;
        private float cockpitTargetYaw;
        private float cockpitTargetPitch;
        private float cockpitSteerLookYaw;
        private int driveOrbitControl;
        private float smoothedSpeedRatio;
        private float smoothedNitroRatio = 1f;
        private float nitroFovCurrent;
        private float cameraToastTimer;
        private string cameraToastLabel = string.Empty;
        private Vector2 controlHintsScroll;

        // Live Lobby & Mode Select 3D showcase orbit state
        private bool wasInLobbyOrMenu;
        private float lobbyYaw = DefaultLobbyYaw;
        private float lobbyPitch = DefaultLobbyPitch;
        private float lobbyDistance = DefaultLobbyDistance;
        private float lobbyTargetYaw = DefaultLobbyYaw;
        private float lobbyTargetPitch = DefaultLobbyPitch;
        private float lobbyTargetDistance = DefaultLobbyDistance;
        private float lobbyFramingOffset = 1.05f;
        private float lobbyFramingOffsetCurrent = 1.05f;
        private float lobbyAutoOrbitPauseTimer;
        private bool lobbyOrbitDragging;
        private int lobbyOrbitControl;
        private RaycastHit[] lobbySphereHits = new RaycastHit[32];
        private RaycastHit[] lobbyGroundHits = new RaycastHit[32];
        private const int MaxLobbyPhysicsHits = 512;

        // Cached local GUIStyle clones (never mutate shared AuroraLiquidGlass styles)
        private GUIStyle centeredHeaderStyle;
        private GUIStyle centeredMutedStyle;
        private GUIStyle rightMutedStyle;
        private GUIStyle gearBadgeStyle;
        private GUIStyle unitLabelStyle;
        private GUIStyle compassHeadingStyle;
        private GUIStyle statusPillStyle;

        private void Awake()
        {
            driveCamera = GetComponent<Camera>();
            if (!Application.isPlaying) return;

            AuroraEnvironmentController.EnsureForIsland();
            AuroraSettingsOverlay.Ensure();
            modeController = AuroraGameModeController.Ensure(this);
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            navigation = new AuroraNavigationHud();
            ApplyCameraSettings(settings);
            AuroraGameSettings.Changed += HandleSettingsChanged;
        }

        private void Start()
        {
            if (driver == null) RoadsterHUD.FetchCarForIsland(this);
        }

        private void OnDisable()
        {
            SetCockpitInteriorActive(false);
            CloseNavigationMap();
            ReleaseDriveOrbitControl();
            ReleaseLobbyOrbitControl();
        }

        private void OnDestroy()
        {
            SetCockpitInteriorActive(false);
            AuroraGameSettings.Changed -= HandleSettingsChanged;
        }

        private void SetCockpitInteriorActive(bool active)
        {
            if (driver == null)
            {
                cockpitInteriorActive = false;
                return;
            }
            if (cockpitInteriorActive == active) return;
            cockpitInteriorActive = active;
            driver.SetFirstPersonInteriorView(active);
        }

        private void HandleSettingsChanged()
        {
            if (driveCamera == null) return;
            ApplyCameraSettings(AuroraGameSettings.Instance);
        }

        private void ApplyCameraSettings(AuroraGameSettings settings)
        {
            if (driveCamera == null || settings == null) return;
            float drawScale = settings.DrawDistanceScale;
            var ranges = driveCamera.layerCullDistances;
            ranges[DetailLayer] = 220f * drawScale;
            ranges[SceneryLayer] = 600f * drawScale;
            driveCamera.layerCullDistances = ranges;
            driveCamera.layerCullSpherical = true;

            settings.AttachScreenFx(driveCamera);

            driveCamera.farClipPlane = DrivingRange * drawScale;
            if (AuroraGameModeController.IsInLobbyOrMenu)
            {
                driveCamera.fieldOfView = Mathf.Clamp(settings.DriveFov - 12f, 44f, 54f);
            }
            else if (driver == null || (driver.SpeedKmh < 30f && !driver.NitroActive))
            {
                bool isCockpit = settings.DriveCamera == AuroraGameSettings.CameraMode.Cockpit;
                driveCamera.fieldOfView = Mathf.Clamp(
                    settings.DriveFov + (isCockpit ? CockpitBaseFovOffset : 0f),
                    52f, isCockpit ? 98f : 104f);
            }
        }

        public void AttachCar(RoadsterHUD car, bool lights)
        {
            if (driver != null) return;
            driver = car.gameObject.AddComponent<RoadsterIslandDrive>();
            var traffic = FindAnyObjectByType<AuroraStreetTraffic>();
            if (traffic != null) traffic.SetPlayer(driver);
            driver.StartDriving(lights);

            AuroraGameSettings settings = AuroraGameSettings.Instance;
            driveCamera.fieldOfView = settings.DriveFov;
            driveCamera.nearClipPlane = .12f;
            driveCamera.farClipPlane = DrivingRange * settings.DrawDistanceScale;
            lastCameraMode = settings.DriveCamera;
            hasCameraMode = true;
            ResetDriveOrbit();

            if (modeController == null) modeController = AuroraGameModeController.Ensure(this);
            modeController.BindVehicle(driver, car, car.GetComponent<RoadsterColorCustomizer>());

            if (!AuroraGameModeController.IsInLobbyOrMenu)
            {
                wasInLobbyOrMenu = false;
                FollowCar(true);
            }
        }

        /// <summary>
        /// Immediately snaps the 3D Live Lobby showcase camera to frame the vehicle cleanly
        /// from a scenic front-3/4 angle at its current road pose.
        /// </summary>
        public void SnapLobbyShowcaseCamera()
        {
            SetCockpitInteriorActive(false);
            ReleaseDriveOrbitControl();
            ReleaseLobbyOrbitControl();
            lobbyYaw = DefaultLobbyYaw;
            lobbyTargetYaw = DefaultLobbyYaw;
            lobbyPitch = DefaultLobbyPitch;
            lobbyTargetPitch = DefaultLobbyPitch;
            lobbyDistance = DefaultLobbyDistance;
            lobbyTargetDistance = DefaultLobbyDistance;
            lobbyAutoOrbitPauseTimer = 0.6f;
            lobbyFramingOffsetCurrent = lobbyFramingOffset;
            wasInLobbyOrMenu = true;
            if (driver != null)
            {
                UpdateLobbyShowcaseCamera(snap: true);
            }
        }

        private void OpenNavigationMap()
        {
            if (!isActiveAndEnabled || navigation == null || navigationOpen || driver == null || AuroraSettingsOverlay.IsOpen ||
                AuroraGameModeController.IsInLobbyOrMenu || modeController?.IsRaceResultsOpen == true) return;
            ReleaseDriveOrbitControl();
            navigation.OpenOverview();
            previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            navigationOpen = true;
        }

        public bool CloseNavigationMap()
        {
            navigation?.ReleasePointer();
            if (!navigationOpen) return false;
            navigationOpen = false;
            Time.timeScale = previousTimeScale;
            return true;
        }

        private void Update()
        {
            if (!Application.isPlaying || AuroraSettingsOverlay.IsOpen) return;

            if (cameraToastTimer > 0f)
            {
                cameraToastTimer = Mathf.Max(0f, cameraToastTimer - Time.unscaledDeltaTime);
            }

            if (driver == null)
            {
                CloseNavigationMap();
                ReleaseDriveOrbitControl();
                ReleaseLobbyOrbitControl();
                return;
            }

            if (AuroraGameModeController.IsInLobbyOrMenu)
            {
                if (navigationOpen) CloseNavigationMap();
                return;
            }

            if (Input.GetKeyDown(KeyCode.M))
            {
                if (!CloseNavigationMap()) OpenNavigationMap();
                return;
            }
            if (navigationOpen) return;
            if (Input.GetKeyDown(KeyCode.C)) CycleCameraMode();
            navigation.UpdatePosition(driver.transform);
        }

        private void CycleCameraMode()
        {
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            int next = ((int)settings.DriveCamera + 1) % 3;
            settings.DriveCamera = (AuroraGameSettings.CameraMode)next;
            settings.ApplyAndSave();
            cameraToastLabel = AuroraGameSettings.GetCameraDisplayName(settings.DriveCamera);
            cameraToastTimer = 2.0f;
        }

        private void LateUpdate()
        {
            if (driver == null || AuroraSettingsOverlay.IsOpen) return;

            if (AuroraGameModeController.IsInLobbyOrMenu)
            {
                SetCockpitInteriorActive(false);
                if (!wasInLobbyOrMenu)
                {
                    if (navigationOpen) CloseNavigationMap();
                    ResetDriveOrbit();
                    SnapLobbyShowcaseCamera();
                }
                else
                {
                    UpdateLobbyShowcaseCamera(snap: false);
                }
                return;
            }

            bool enteredDriving = wasInLobbyOrMenu;
            wasInLobbyOrMenu = false;
            if (enteredDriving)
            {
                ReleaseLobbyOrbitControl();
                ResetDriveOrbit();
                smoothedSpeedRatio = 0f;
                smoothedNitroRatio = driver.NitroLevel;
                nitroFovCurrent = 0f;
            }

            if (!navigationOpen) FollowCar(enteredDriving);
        }

        private void UpdateLobbyShowcaseCamera(bool snap)
        {
            if (driver == null || driveCamera == null) return;

            AuroraGameSettings settings = AuroraGameSettings.Instance;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);

            float clampedFraming = float.IsNaN(lobbyFramingOffset) || float.IsInfinity(lobbyFramingOffset)
                ? 0f
                : Mathf.Clamp(lobbyFramingOffset, -2.5f, 2.5f);

            if (!snap)
            {
                if (lobbyAutoOrbitPauseTimer > 0f && !lobbyOrbitDragging)
                {
                    lobbyAutoOrbitPauseTimer = Mathf.Max(0f, lobbyAutoOrbitPauseTimer - dt);
                }

                bool inLobby = modeController == null || modeController.Mode == AuroraPlayMode.Lobby;
                if (inLobby && !lobbyOrbitDragging && !AuroraSettingsOverlay.IsOpen && lobbyAutoOrbitPauseTimer <= 0f)
                {
                    lobbyTargetYaw += LobbyAutoOrbitSpeed * dt;
                }

                float damp = 1f - Mathf.Exp(-10f * dt);
                lobbyYaw = Mathf.Lerp(lobbyYaw, lobbyTargetYaw, damp);
                lobbyPitch = Mathf.Lerp(lobbyPitch, lobbyTargetPitch, damp);
                lobbyDistance = Mathf.Lerp(lobbyDistance, lobbyTargetDistance, damp);
                lobbyFramingOffsetCurrent = Mathf.Lerp(lobbyFramingOffsetCurrent, clampedFraming, 1f - Mathf.Exp(-8f * dt));
            }
            else
            {
                lobbyYaw = lobbyTargetYaw;
                lobbyPitch = lobbyTargetPitch;
                lobbyDistance = lobbyTargetDistance;
                lobbyFramingOffsetCurrent = clampedFraming;
            }

            float targetFov = settings != null ? Mathf.Clamp(settings.DriveFov - 12f, 44f, 54f) : 50f;
            driveCamera.fieldOfView = snap
                ? targetFov
                : Mathf.Lerp(driveCamera.fieldOfView, targetFov, 1f - Mathf.Exp(-8f * dt));
            if (Mathf.Abs(driveCamera.nearClipPlane - ExteriorNearClip) > 0.001f)
            {
                driveCamera.nearClipPlane = ExteriorNearClip;
            }

            if (settings != null)
            {
                float targetFar = DrivingRange * settings.DrawDistanceScale;
                if (Mathf.Abs(driveCamera.farClipPlane - targetFar) > 0.5f)
                {
                    driveCamera.farClipPlane = targetFar;
                }
            }

            Transform car = driver.transform;
            Vector3 heading = Vector3.ProjectOnPlane(car.forward, Vector3.up);
            if (heading.sqrMagnitude < 0.001f) heading = Vector3.forward;
            else heading.Normalize();

            float baseYaw = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
            float worldYaw = baseYaw + lobbyYaw;

            Vector3 direction = Quaternion.Euler(-lobbyPitch, worldYaw, 0f) * Vector3.forward;
            Quaternion lookRot = Quaternion.LookRotation(-direction, Vector3.up);
            Vector3 camRight = lookRot * Vector3.right;

            AuroraPlayerCar model = driver.VehicleModel;
            Vector3 carFocus = car.position + Vector3.up * (.92f + model.RideLift * .55f);
            Vector3 target = carFocus - camRight * lobbyFramingOffsetCurrent;
            Vector3 desiredPos = target + direction * (lobbyDistance + model.RideLift * 1.8f);

            // Keep showcase camera clear of buildings, guardrails, rocks, and hillside slopes
            Vector3 rayVec = desiredPos - carFocus;
            float rayLen = rayVec.magnitude;
            if (rayLen > 0.25f)
            {
                Vector3 rayDir = rayVec / rayLen;
                int hitCount = SphereCastLobby(carFocus, 0.24f, rayDir, rayLen, out RaycastHit[] hits);
                float bestDist = rayLen;
                for (int i = 0; i < hitCount; i++)
                {
                    Collider col = hits[i].collider;
                    if (col == null || col.transform.IsChildOf(car) || hits[i].rigidbody != null) continue;
                    if (hits[i].distance > 0.05f && hits[i].distance < bestDist)
                    {
                        bestDist = hits[i].distance;
                    }
                }
                if (bestDist < rayLen)
                {
                    desiredPos = carFocus + rayDir * Mathf.Max(2.2f, bestDist - 0.18f);
                }
            }

            // Ground-clearance clamp so steep terrain (e.g. Dirt Mountain Pass) never clips lens
            float groundY = car.position.y;
            int downHitCount = RaycastLobby(desiredPos + Vector3.up * 12f, Vector3.down, 40f,
                out RaycastHit[] downHits);
            float highestGround = float.NegativeInfinity;
            for (int i = 0; i < downHitCount; i++)
            {
                Collider col = downHits[i].collider;
                if (col == null || col.transform.IsChildOf(car) || downHits[i].rigidbody != null) continue;
                if (downHits[i].point.y <= desiredPos.y + 1.2f && downHits[i].point.y > highestGround)
                {
                    highestGround = downHits[i].point.y;
                }
            }
            if (highestGround > float.NegativeInfinity)
            {
                groundY = highestGround;
            }
            float minCamY = groundY + 0.55f;
            if (desiredPos.y < minCamY)
            {
                desiredPos.y = minCamY;
            }

            Vector3 lookDir = target - desiredPos;
            if (lookDir.sqrMagnitude < 0.001f) lookDir = -direction;
            transform.SetPositionAndRotation(desiredPos, Quaternion.LookRotation(lookDir, Vector3.up));
        }

        private int SphereCastLobby(Vector3 origin, float radius, Vector3 direction, float distance, out RaycastHit[] hits)
        {
            int count = Physics.SphereCastNonAlloc(origin, radius, direction, lobbySphereHits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            while (count == lobbySphereHits.Length && lobbySphereHits.Length < MaxLobbyPhysicsHits)
            {
                System.Array.Resize(ref lobbySphereHits, Mathf.Min(MaxLobbyPhysicsHits, lobbySphereHits.Length * 2));
                count = Physics.SphereCastNonAlloc(origin, radius, direction, lobbySphereHits, distance,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            }
            // Preserve every hit in dense geometry, then leave spare capacity so an unchanged
            // query does not fill the fallback array and allocate again on the next frame.
            if (count == lobbySphereHits.Length && lobbySphereHits.Length >= MaxLobbyPhysicsHits)
            {
                lobbySphereHits = Physics.SphereCastAll(origin, radius, direction, distance,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                count = lobbySphereHits.Length;
                System.Array.Resize(ref lobbySphereHits, Mathf.Max(MaxLobbyPhysicsHits * 2, count * 2));
            }
            hits = lobbySphereHits;
            return count;
        }

        private int RaycastLobby(Vector3 origin, Vector3 direction, float distance, out RaycastHit[] hits)
        {
            int count = Physics.RaycastNonAlloc(origin, direction, lobbyGroundHits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            while (count == lobbyGroundHits.Length && lobbyGroundHits.Length < MaxLobbyPhysicsHits)
            {
                System.Array.Resize(ref lobbyGroundHits, Mathf.Min(MaxLobbyPhysicsHits, lobbyGroundHits.Length * 2));
                count = Physics.RaycastNonAlloc(origin, direction, lobbyGroundHits, distance,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            }
            if (count == lobbyGroundHits.Length && lobbyGroundHits.Length >= MaxLobbyPhysicsHits)
            {
                lobbyGroundHits = Physics.RaycastAll(origin, direction, distance,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                count = lobbyGroundHits.Length;
                System.Array.Resize(ref lobbyGroundHits, Mathf.Max(MaxLobbyPhysicsHits * 2, count * 2));
            }
            hits = lobbyGroundHits;
            return count;
        }

        private void FollowCar(bool snap)
        {
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            AuroraGameSettings.CameraMode mode = settings.DriveCamera;
            if (!hasCameraMode || lastCameraMode != mode)
            {
                lastCameraMode = mode;
                hasCameraMode = true;
                ResetDriveOrbit();
                snap = true;
            }

            bool isCockpit = mode == AuroraGameSettings.CameraMode.Cockpit;
            SetCockpitInteriorActive(isCockpit);

            float targetNear = isCockpit ? CockpitNearClip : ExteriorNearClip;
            if (Mathf.Abs(driveCamera.nearClipPlane - targetNear) > 0.001f)
            {
                driveCamera.nearClipPlane = targetNear;
            }

            var car = driver.transform;
            float speedKmh = driver.SpeedKmh;
            float dt = Time.deltaTime;
            bool nitroActive = driver.NitroActive;

            // Dynamic FOV kick at high speed + Nitro Boost surge (clamped safely)
            float targetNitroFov = nitroActive ? (isCockpit ? 7.5f : 9.5f) : 0f;
            nitroFovCurrent = snap
                ? targetNitroFov
                : Mathf.Lerp(nitroFovCurrent, targetNitroFov, 1f - Mathf.Exp(-(nitroActive ? 9.5f : 6.0f) * dt));

            float speed01 = Mathf.Clamp01((speedKmh - 30f) / 210f);
            float fovBoost = mode == AuroraGameSettings.CameraMode.Front ? 8.5f
                : (isCockpit ? 5.0f : 6.0f);
            float cockpitFov = CockpitBaseFovOffset + (driver.VehicleModel.OffRoad ? 4f : 0f);
            float baseFov = settings.DriveFov + (isCockpit ? cockpitFov : 0f);
            float maxFov = isCockpit ? 98f : 104f;
            float targetFov = Mathf.Clamp(baseFov + speed01 * speed01 * fovBoost + nitroFovCurrent, 52f, maxFov);
            driveCamera.fieldOfView = snap || (speed01 <= 0.0001f && nitroFovCurrent < 0.01f)
                ? targetFov
                : Mathf.Lerp(driveCamera.fieldOfView, targetFov, 1f - Mathf.Exp(-7.5f * dt));

            // Keep far clip synced to DrawDistanceScale
            float targetFar = DrivingRange * settings.DrawDistanceScale;
            if (Mathf.Abs(driveCamera.farClipPlane - targetFar) > 0.5f)
            {
                driveCamera.farClipPlane = targetFar;
            }

            // Speed-proportional vibration + energetic high-frequency Nitro surge vibration
            Vector3 shakeLocal = Vector3.zero;
            if (settings.CameraShake && !AuroraSettingsOverlay.IsOpen && (speedKmh > 35f || nitroActive))
            {
                if (speedKmh > 35f)
                {
                    float s = Mathf.Clamp01((speedKmh - 35f) / 205f);
                    float baseAmp = isCockpit ? 0.0045f : (mode == AuroraGameSettings.CameraMode.Front ? 0.009f : 0.026f);
                    float dirtMul = driver.OnDirtSurface ? 1.55f : 1.0f;
                    float amp = baseAmp * s * Mathf.Sqrt(s) * dirtMul;
                    float t = Time.time * (18f + 14f * s);
                    shakeLocal.x = (Mathf.PerlinNoise(t, 1.37f) - 0.5f) * 2f * amp;
                    shakeLocal.y = (Mathf.PerlinNoise(4.91f, t * 1.13f) - 0.5f) * 2f * amp * 0.78f;
                }

                if (nitroActive)
                {
                    float nitroAmp = isCockpit ? 0.0085f : (mode == AuroraGameSettings.CameraMode.Front ? 0.014f : 0.032f);
                    float nt = Time.time * 46f;
                    shakeLocal.x += (Mathf.PerlinNoise(nt, 7.13f) - 0.5f) * 2f * nitroAmp;
                    shakeLocal.y += (Mathf.PerlinNoise(11.41f, nt * 1.19f) - 0.5f) * 2f * nitroAmp * 0.82f;
                }
            }

            // 1. Driver Cockpit View (Trong xe người lái)
            if (isCockpit)
            {
                float steerTargetYaw = driveOrbitActive ? 0f : Mathf.Clamp(driver.SteeringNormalized * 7.5f, -7.5f, 7.5f);
                float lookDamp = snap ? 1f : (1f - Mathf.Exp(-14f * dt));
                cockpitLookYaw = Mathf.Lerp(cockpitLookYaw, cockpitTargetYaw, lookDamp);
                cockpitLookPitch = Mathf.Lerp(cockpitLookPitch, cockpitTargetPitch, lookDamp);
                cockpitSteerLookYaw = snap
                    ? steerTargetYaw
                    : Mathf.Lerp(cockpitSteerLookYaw, steerTargetYaw, 1f - Mathf.Exp(-7f * dt));

                AuroraPlayerCar model = driver.VehicleModel;
                Vector3 eyeWorld = car.TransformPoint(CockpitEyeLocal + model.CabinPosition + model.EyeAdjustment);
                Vector3 cabinUp = Vector3.Slerp(Vector3.up, car.up, 0.72f).normalized;
                Quaternion baseRot = Quaternion.LookRotation(car.forward, cabinUp);
                float finalPitch = model.CockpitPitch + cockpitLookPitch;
                float finalYaw = cockpitLookYaw + cockpitSteerLookYaw;
                Quaternion headRot = baseRot * Quaternion.Euler(-finalPitch, finalYaw, 0f);
                Vector3 pos = eyeWorld + headRot * shakeLocal;
                transform.SetPositionAndRotation(pos, headRot);
                return;
            }

            // 2. Front Nose / Bumper View (Trước đầu xe)
            if (mode == AuroraGameSettings.CameraMode.Front)
            {
                AuroraPlayerCar model = driver.VehicleModel;
                Vector3 mount = car.TransformPoint(model.BumperCamera);
                Vector3 lookAt = car.TransformPoint(FrontLookLocal + Vector3.up * (model.OffRoad ? model.RideLift : 0f));
                Vector3 up = Vector3.Slerp(Vector3.up, car.up, 0.45f).normalized;
                Quaternion rot = Quaternion.LookRotation(lookAt - mount, up);
                Vector3 pos = mount + rot * shakeLocal;
                transform.SetPositionAndRotation(pos, rot);
                return;
            }

            // 3. Rear Chase View (Phía sau xe như hiện tại — default, full 360° mouse orbit)
            Vector3 heading = Vector3.ProjectOnPlane(car.forward, Vector3.up).normalized;
            if (heading.sqrMagnitude < .01f) heading = Vector3.forward;

            float lift = driver.VehicleModel.RideLift;
            float pivotHeight = 1.32f + lift;
            float backDistance = 6.3f + 1.75f * lift;
            float boomHeight = 1.95f + .36f * lift;
            float lookAhead = 2.6f;
            const float followSpeed = 12f;

            Vector3 pivot = car.position + Vector3.up * pivotHeight;
            Vector3 boom = -heading * backDistance + Vector3.up * boomHeight;
            if (driveOrbitActive)
            {
                float elevation = Mathf.Atan2(boomHeight, backDistance) + driveOrbitPitch * Mathf.Deg2Rad;
                Vector3 radial = Quaternion.AngleAxis(driveOrbitYaw, Vector3.up) * -heading;
                boom = (radial * Mathf.Cos(elevation) + Vector3.up * Mathf.Sin(elevation)) * boom.magnitude;
                lookAhead = 0f;
            }

            Vector3 destination = pivot + boom;
            bool blocked = Physics.SphereCast(pivot, .18f, boom.normalized, out var hit, boom.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !hit.collider.transform.IsChildOf(car);
            if (blocked) destination = pivot + boom.normalized * Mathf.Max(.2f, hit.distance - .12f);

            // Use the orbit position directly so fast drags cannot lerp the camera through the car.
            float blend = snap || driveOrbitActive || blocked || (destination - transform.position).sqrMagnitude > 144f
                ? 1f : 1f - Mathf.Exp(-followSpeed * dt);
            Vector3 position = Vector3.Lerp(transform.position, destination, blend);
            Quaternion rotation = Quaternion.LookRotation(pivot + heading * lookAhead - position, Vector3.up);
            if (shakeLocal.sqrMagnitude > 1e-8f)
            {
                position += rotation * shakeLocal;
            }
            transform.SetPositionAndRotation(position, rotation);
        }

        private void ResetDriveOrbit()
        {
            driveOrbitActive = false;
            driveOrbitYaw = 0f;
            driveOrbitPitch = 0f;
            cockpitLookYaw = 0f;
            cockpitLookPitch = 0f;
            cockpitTargetYaw = 0f;
            cockpitTargetPitch = 0f;
            cockpitSteerLookYaw = 0f;
        }

        // ---- Zone & Compass Helpers ----

        private static string DetectIslandZone(Vector3 worldPos, bool onDirt)
        {
            float x = worldPos.x;
            float z = worldPos.z;

            if (x >= 1200f && x <= 1980f && z >= -3760f && z <= -1300f)
                return "Sân bay Aurora";

            if (x >= -3460f && x <= -2480f && z >= -315f && z <= 330f)
            {
                return "Khu thể thao Tây Vịnh";
            }

            // 1. Mountain Summit Overlook (OverlookFrame at 552, 4862)
            float dxSummit = x - 552f;
            float dzSummit = z - 4862f;
            if (dxSummit * dxSummit + dzSummit * dzSummit <= 230f * 230f)
            {
                return "Đỉnh ngắm cảnh";
            }

            // 2. Pine Forest Dirt Mountain Pass
            if (onDirt || (x >= -2020f && x <= 1260f && z >= 3640f && z <= 5720f))
            {
                return "Đèo đất Rừng Thông";
            }

            // 3. Aurora GP Circuit
            if (x >= -460f && x <= 1860f && z >= -6020f && z <= -4220f)
            {
                return "Trường đua GP Aurora";
            }

            // 4. Aurora Bay Harbour Quay & Ferry Pier (east of Coastal Ring at x=3650)
            if (x >= 3760f && x <= 4750f && z >= -420f && z <= 40f)
            {
                return "Bến cảng Aurora";
            }

            // 5. Bayfront Town (StreetsX 1650..3460, StreetsZ -785..405 + outer terraces)
            if (x >= 1520f && x <= 3560f && z >= -900f && z <= 540f)
            {
                return "Phố ven vịnh";
            }

            // 6. Coastal Ring perimeter (matches AuroraIslandPlan.Coast shore band)
            float shore = EstimateShoreSignedDistance(x, z);
            if (shore <= 0.25f)
            {
                return "Đường vành đai ven biển";
            }

            return "Đảo Aurora";
        }

        private static float EstimateShoreSignedDistance(float x, float z)
        {
            float nx = (x - 190f * Mathf.Sin(z / 1800f)) / 4870f;
            float nz = z / 7770f;
            float angle = Mathf.Atan2(nz, nx);
            float inlets = x > 0f ? .093f * Mathf.Exp(-Mathf.Pow((z + 590f) / 1170f, 2f)) : 0f;
            float radius = 1f + .052f * Mathf.Sin(3f * angle + .72f)
                              + .030f * Mathf.Sin(7f * angle - .41f)
                              + .014f * Mathf.Sin(13f * angle + .67f) - inlets;
            return radius - Mathf.Sqrt(nx * nx + nz * nz);
        }

        private static void ComputeCompass(Vector3 forward, out string cardinal, out int degrees)
        {
            Vector3 flat = Vector3.ProjectOnPlane(forward, Vector3.up);
            if (flat.sqrMagnitude < 0.001f) flat = Vector3.forward;
            float deg = Mathf.Repeat(Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg, 360f);
            degrees = Mathf.RoundToInt(deg) % 360;
            int idx = Mathf.FloorToInt((deg + 22.5f) / 45f) % 8;
            cardinal = CardinalLabels[idx];
        }

        private static string GetWeatherClockChipText(AuroraGameSettings settings)
        {
            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            string weather = env != null
                ? env.CurrentWeatherLabel
                : AuroraGameSettings.GetWeatherDisplayName(settings.Weather);
            string clock = env != null
                ? env.CurrentTimeLabel
                : AuroraGameSettings.FormatTimeHours(settings.TimeOfDayHours);
            return $"{weather} · {clock}";
        }

        private static Rect GetFpsPillRect(AuroraGameSettings settings, float sw, float sh)
        {
            float pillW = settings.ShowDetailedMetrics ? 248f : 104f;
            const float pillH = 30f;
            const float margin = 14f;
            float x = (settings.FpsCorner == 0 || settings.FpsCorner == 2) ? (sw - pillW - margin) : margin;
            float y = (settings.FpsCorner == 2 || settings.FpsCorner == 3) ? (sh - pillH - margin) : margin;
            return new Rect(x, y, pillW, pillH);
        }

        // Pure geometry shared by rendering, pointer capture and the isolated HUD regression.
        public readonly struct DriveTopHudLayout
        {
            public readonly bool IsRace;
            public readonly Rect Panel, Mode, Status, Rank, Progress, Context, CameraToast, RecoveryWarning, Fps;

            public DriveTopHudLayout(bool isRace, Rect panel, Rect mode, Rect status, Rect rank,
                Rect progress, Rect context, Rect cameraToast, Rect recoveryWarning, Rect fps)
            {
                IsRace = isRace;
                Panel = panel;
                Mode = mode;
                Status = status;
                Rank = rank;
                Progress = progress;
                Context = context;
                CameraToast = cameraToast;
                RecoveryWarning = recoveryWarning;
                Fps = fps;
            }

            public bool BlocksPointer(Vector2 pointer) =>
                Panel.Contains(pointer) || CameraToast.Contains(pointer) ||
                RecoveryWarning.Contains(pointer) || Fps.Contains(pointer);
        }

        public static DriveTopHudLayout ComputeDriveTopHudLayout(float sw, float sh, AuroraPlayMode mode,
            bool showCompass, bool showFps, bool detailedMetrics, int fpsCorner,
            bool showCameraToast, bool showRecoveryWarning)
        {
            bool isRace = mode == AuroraPlayMode.RaceCircuit || mode == AuroraPlayMode.RaceDirtPass ||
                mode == AuroraPlayMode.RaceStreet;
            if (!isRace && mode != AuroraPlayMode.FreeRoam) return default;

            const float margin = 14f;
            const float gap = 8f;
            float usableWidth = Mathf.Max(1f, sw - margin * 2f);
            float fpsWidth = detailedMetrics ? 248f : 104f;
            Rect fps = showFps ? new Rect(fpsCorner == 0 || fpsCorner == 2 ? sw - fpsWidth - margin : margin,
                fpsCorner == 2 || fpsCorner == 3 ? sh - 44f : margin, fpsWidth, 30f) : default;
            float left = margin;
            float right = sw - margin;
            float top = margin;
            if (showFps && fpsCorner == 0) right = fps.x - 12f;
            if (showFps && fpsCorner == 1) left = fps.xMax + 12f;

            Rect panel = default, title = default, status = default, rank = default;
            Rect progress = default, context = default, toast = default, warning = default;
            if (isRace || showCompass)
            {
                // A detailed corner counter must never squeeze out race time/rank or hide the compass.
                if (right - left < Mathf.Min(usableWidth, isRace ? 460f : 430f))
                {
                    left = margin;
                    right = sw - margin;
                    top = fps.yMax + gap;
                }
                float width = Mathf.Min(right - left, isRace ? 660f : 516f);
                panel = new Rect(Mathf.Clamp((sw - width) * .5f, left, right - width), top,
                    width, isRace ? (showCompass ? 80f : 52f) : 56f);
                if (isRace)
                {
                    float innerWidth = width - 28f;
                    // Shared fractional edges can overlap under Mono's intermediate precision.
                    // Whole-pixel columns and real gutters also keep neighboring labels visually separate.
                    const float telemetryGap = 6f;
                    float titleWidth = Mathf.Floor(innerWidth * .30f);
                    float rankWidth = Mathf.Floor(innerWidth * .22f);
                    title = new Rect(panel.x + 14f, top + 7f, titleWidth, 23f);
                    rank = new Rect(panel.xMax - 14f - rankWidth, title.y, rankWidth, title.height);
                    float statusLeft = title.xMax + telemetryGap;
                    status = new Rect(statusLeft, title.y, rank.x - telemetryGap - statusLeft, title.height);
                    progress = new Rect(title.x, top + 36f, innerWidth, 7f);
                    if (showCompass) context = new Rect(title.x, top + 52f, innerWidth, 22f);
                }
                else context = panel;
            }

            // Both notices share one row so a 640x360 viewport retains clearance above the minimap.
            if (showCameraToast || showRecoveryWarning)
            {
                float toastWidth = showCameraToast ? Mathf.Min(216f, usableWidth * (showRecoveryWarning ? .42f : 1f)) : 0f;
                float warningWidth = showRecoveryWarning
                    ? Mathf.Min(300f, usableWidth - toastWidth - (showCameraToast ? gap : 0f)) : 0f;
                float noticeWidth = toastWidth + warningWidth + (showCameraToast && showRecoveryWarning ? gap : 0f);
                float noticeTop = panel.height > 0f ? panel.yMax + gap : margin;
                float noticeLeft = margin, noticeRight = sw - margin;
                if (showFps && fpsCorner < 2 && noticeTop < fps.yMax + gap)
                {
                    noticeLeft = left;
                    noticeRight = right;
                    if (noticeRight - noticeLeft < noticeWidth)
                    {
                        noticeTop = fps.yMax + gap;
                        noticeLeft = margin;
                        noticeRight = sw - margin;
                    }
                }
                float x = Mathf.Clamp((sw - noticeWidth) * .5f, noticeLeft, noticeRight - noticeWidth);
                if (showCameraToast) toast = new Rect(x, noticeTop, toastWidth, 28f);
                if (showRecoveryWarning) warning = new Rect(x + (showCameraToast ? toastWidth + gap : 0f),
                    noticeTop, warningWidth, 28f);
            }
            return new DriveTopHudLayout(isRace, panel, title, status, rank, progress, context, toast, warning, fps);
        }

        // ---- Liquid Glass IMGUI Rendering ----

        private void EnsureLocalStyles()
        {
            if (centeredHeaderStyle != null) return;

            centeredHeaderStyle = new GUIStyle(AuroraLiquidGlass.HeaderStyle)
            {
                alignment = TextAnchor.MiddleCenter
            };
            centeredMutedStyle = new GUIStyle(AuroraLiquidGlass.MutedStyle)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11
            };
            rightMutedStyle = new GUIStyle(AuroraLiquidGlass.MutedStyle)
            {
                alignment = TextAnchor.MiddleRight,
                fontSize = 11
            };
            gearBadgeStyle = new GUIStyle(AuroraLiquidGlass.TitleStyle)
            {
                fontSize = 21,
                alignment = TextAnchor.MiddleCenter
            };
            unitLabelStyle = new GUIStyle(AuroraLiquidGlass.HeaderStyle)
            {
                fontSize = 13,
                alignment = TextAnchor.LowerLeft
            };
            unitLabelStyle.normal.textColor = new Color(0.76f, 0.90f, 1.00f, 0.92f);

            compassHeadingStyle = new GUIStyle(AuroraLiquidGlass.ValueStyle)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleCenter
            };
            statusPillStyle = new GUIStyle(AuroraLiquidGlass.BadgeStyle)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter
            };
        }

        private void OnGUI()
        {
            if (!Application.isPlaying || driver == null) return;
            if (AuroraSettingsOverlay.IsOpen)
            {
                if (driveOrbitControl != 0) ReleaseDriveOrbitControl();
                if (lobbyOrbitControl != 0) ReleaseLobbyOrbitControl();
                return;
            }

            GUI.depth = 10;
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            AuroraLiquidGlass.BeginScaledGui();
            try
            {
                EnsureLocalStyles();
                float sw = AuroraLiquidGlass.ScreenW;
                float sh = AuroraLiquidGlass.ScreenH;

                if (AuroraGameModeController.IsInLobbyOrMenu)
                {
                    if (driveOrbitControl != 0) ReleaseDriveOrbitControl();
                    if (lobbyOrbitControl != 0 && (AuroraSettingsOverlay.IsOpen ||
                        (Event.current.type == EventType.Repaint && !Input.GetMouseButton(0))))
                    {
                        ReleaseLobbyOrbitControl();
                    }

                    bool pointerOverUi = false;
                    if (modeController != null)
                    {
                        modeController.DrawLobbyAndModeUi(sw, sh, out pointerOverUi, out lobbyFramingOffset);
                    }
                    if (settings.ShowFps && GetFpsPillRect(settings, sw, sh).Contains(Event.current.mousePosition))
                    {
                        pointerOverUi = true;
                    }

                    HandleLobbyShowcaseOrbit(pointerOverUi);
                    return;
                }

                if (lobbyOrbitControl != 0) ReleaseLobbyOrbitControl();

                if (driveOrbitControl != 0 && (navigationOpen || AuroraSettingsOverlay.IsOpen ||
                    (Event.current.type == EventType.Repaint && !Input.GetMouseButton(0))))
                {
                    ReleaseDriveOrbitControl();
                }

                if (navigationOpen)
                {
                    if (navigation.DrawOverview(sw, sh, driver.transform)) CloseNavigationMap();
                    return;
                }
                DrawDriveHud(settings, sw, sh);
            }
            finally
            {
                AuroraLiquidGlass.EndScaledGui();
            }
        }

        private void DrawDriveHud(AuroraGameSettings settings, float sw, float sh)
        {
            int orbitControl = GUIUtility.GetControlID(FocusType.Passive);
            Vector2 pointer = Event.current.mousePosition;
            float speedKmh = driver.SpeedKmh;
            bool isParked = !driver.Reversing && !driver.Braking && speedKmh < 0.8f && Mathf.Abs(driver.ThrottleInput) < 0.05f;
            string gear = driver.Reversing ? "R" : (isParked ? "P" : "D");
            Color gearTint = driver.Reversing
                ? new Color(1.00f, 0.45f, 0.42f, 1f)
                : (isParked ? new Color(0.84f, 0.88f, 0.94f, 1f) : new Color(0.95f, 0.98f, 1.00f, 1f));
            DriveTopHudLayout topHud = ComputeDriveTopHudLayout(sw, sh,
                modeController != null ? modeController.Mode : AuroraPlayMode.FreeRoam,
                settings.ShowCompass, settings.ShowFps, settings.ShowDetailedMetrics, settings.FpsCorner,
                cameraToastTimer > 0f && !string.IsNullOrEmpty(cameraToastLabel), driver.RecoveryBlocked);
            bool pointerBlocked = topHud.BlocksPointer(pointer);
            if (topHud.Panel.height > 0f && (modeController == null || !modeController.IsRaceResultsOpen))
                AuroraLiquidGlass.DrawGlassPanel(topHud.Panel, 18f, highlighted: topHud.IsRace);
            if (modeController != null && modeController.DrawRaceTelemetryHud(sw, sh, topHud))
            {
                ReleaseDriveOrbitControl();
                return;
            }
            if (topHud.Context.height > 0f && DrawDriveCompass(topHud, settings))
            {
                ReleaseDriveOrbitControl();
                return;
            }
            if (topHud.CameraToast.height > 0f)
            {
                AuroraLiquidGlass.DrawGlassPill(topHud.CameraToast, active: true);
                AuroraLiquidGlass.DrawShadowedLabel(topHud.CameraToast, $"Góc nhìn: {cameraToastLabel}", statusPillStyle);
            }
            if (topHud.RecoveryWarning.height > 0f)
            {
                AuroraLiquidGlass.DrawGlassPill(topHud.RecoveryWarning, active: true,
                    accent: new Color(.95f, .55f, .20f, 1f));
                AuroraLiquidGlass.DrawShadowedLabel(topHud.RecoveryWarning,
                    "Chỗ dựng xe bị chặn · đang thử lại", statusPillStyle);
            }

            float speedoBottom = (settings.ShowFps && settings.FpsCorner == 2) ? 52f : 16f;
            const float speedoW = 320f;
            const float speedoH = 153f;
            var speedoRect = new Rect(sw - speedoW - 16f, sh - speedoH - speedoBottom, speedoW, speedoH);
            pointerBlocked |= speedoRect.Contains(pointer);
            DrawInstrumentCluster(speedoRect, settings, gear, gearTint, speedKmh, pointer);

            float minimapBottom = sh - ((settings.ShowFps && settings.FpsCorner == 3) ? 52f : 16f);
            Rect minimap = AuroraNavigationHud.GetMinimapRect(sw, minimapBottom);
            if (minimap.xMax + 8f > speedoRect.x) minimap.y = speedoRect.y - minimap.height - 8f;
            pointerBlocked |= minimap.Contains(pointer);
            if (navigation.DrawMinimap(minimap, driver.transform, speedKmh))
            {
                OpenNavigationMap();
                return;
            }

            if (settings.ShowControlHints)
            {
                Rect hintsRect = DrawControlHintsBar(minimap.xMax + 12f, minimapBottom, speedoRect.x - 12f,
                    Mathf.Min(minimap.height, speedoRect.height));
                pointerBlocked |= hintsRect.Contains(pointer);
            }

            HandleDriveOrbit(orbitControl, pointerBlocked);
        }

        private bool DrawDriveCompass(DriveTopHudLayout layout, AuroraGameSettings settings)
        {
            ComputeCompass(driver.transform.forward, out string cardinal, out int headingDeg);
            string zoneName = DetectIslandZone(driver.transform.position, driver.OnDirtSurface);
            Rect panel = layout.Panel;
            Rect direction, zone, chip;
            if (layout.IsRace)
            {
                Rect row = layout.Context;
                AuroraLiquidGlass.DrawGlassDivider(new Rect(row.x, row.y - 3f, row.width, 1f));
                float chipWidth = row.width >= 500f ? 166f : 146f;
                direction = new Rect(row.x, row.y, 78f, row.height);
                chip = new Rect(row.xMax - chipWidth, row.y, chipWidth, row.height);
                zone = new Rect(direction.xMax + 6f, row.y, chip.x - direction.xMax - 12f, row.height);
                AuroraLiquidGlass.DrawShadowedLabel(zone, zoneName, centeredMutedStyle);
            }
            else
            {
                float chipWidth = panel.width >= 440f ? 166f : 132f;
                direction = new Rect(panel.x + 10f, panel.y + 10f, 94f, 36f);
                chip = new Rect(panel.xMax - chipWidth - 10f, direction.y, chipWidth, 36f);
                zone = new Rect(direction.xMax + 6f, panel.y + 7f, chip.x - direction.xMax - 12f, 22f);
                AuroraLiquidGlass.DrawGlassPill(direction, active: false);
                AuroraLiquidGlass.DrawShadowedLabel(zone, zoneName, centeredHeaderStyle);
                int altitude = Mathf.Max(0, Mathf.RoundToInt(driver.transform.position.y));
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(zone.x, panel.y + 29f, zone.width, 18f),
                    $"Cao độ {altitude} m · {AuroraGameSettings.GetCameraDisplayName(settings.DriveCamera)}", centeredMutedStyle);
            }
            AuroraLiquidGlass.DrawShadowedLabel(direction, $"{cardinal} · {headingDeg:000}°", compassHeadingStyle);
            if (!AuroraLiquidGlass.GlassButton(chip, GetWeatherClockChipText(settings))) return false;
            AuroraSettingsOverlay.Open(2);
            return true;
        }

        private void DrawInstrumentCluster(Rect panel, AuroraGameSettings settings, string gear, Color gearTint,
            float speedKmh, Vector2 pointer)
        {
            AuroraLiquidGlass.DrawGlassPanel(panel, 20f, highlighted: speedKmh > 145f || driver.NitroActive);
            Color dim = new Color(.68f, .78f, .87f, .47f);
            Color green = new Color(.29f, 1f, .62f);
            Color amber = new Color(1f, .75f, .27f);
            Color red = new Color(1f, .36f, .39f);
            Color cyan = new Color(.29f, .87f, 1f);
            bool hazard = driver.TurnSignal == RoadsterIslandDrive.TurnSignalMode.Hazard;
            Color direction = hazard ? amber : green;
            Color abs = Color.Lerp(new Color(1f, .51f, .19f), amber, driver.AbsPulse);
            Color boost = driver.NitroActive ? Color.Lerp(cyan, Color.white, .5f + .5f * Mathf.Sin(Time.unscaledTime * 18f)) : cyan;
            string hover = null;
            int slot = 0;
            int symbols = driver.IsThrustModel ? 8 : 7;
            float slotWidth = (panel.width - 22f) / symbols;

            Indicator(DashboardSymbol.Left, driver.LeftSignalLit, direction, "Xi nhan trái (Q)");
            Indicator(DashboardSymbol.Hazard, hazard && (driver.LeftSignalLit || driver.RightSignalLit), amber, "Đèn cảnh báo (Z)");
            Indicator(DashboardSymbol.Headlight, driver.HeadlightsOn, green, "Đèn pha (L)");
            Indicator(DashboardSymbol.Brake, driver.Braking, red, "Đang phanh");
            Indicator(DashboardSymbol.Abs, driver.AbsActive, abs, "Chống bó cứng bánh xe (ABS)");
            Indicator(DashboardSymbol.Traction, driver.TractionIntervention,
                amber, settings.TractionControl ? "Cân bằng và kiểm soát lực kéo" : "Kiểm soát lực kéo đã tắt");
            if (driver.IsThrustModel)
                Indicator(DashboardSymbol.Wing, driver.ActiveAeroDeployed, cyan, "Cánh gió đang mở");
            Indicator(DashboardSymbol.Right, driver.RightSignalLit, direction, "Xi nhan phải (E)");

            AuroraLiquidGlass.DrawGlassDivider(new Rect(panel.x + 13f, panel.y + 38f, panel.width - 26f, 1f));
            Rect gearRect = new Rect(panel.x + 14f, panel.y + 49f, 41f, 40f);
            AuroraLiquidGlass.DrawGlassPill(gearRect, active: true, accent: gearTint);
            AuroraLiquidGlass.DrawShadowedLabel(gearRect, gear, gearBadgeStyle);
            float displayedSpeed = settings.UseMph ? speedKmh * .621371f : speedKmh;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(panel.x + 65f, panel.y + 37f, 168f, 57f),
                Mathf.RoundToInt(displayedSpeed).ToString(), AuroraLiquidGlass.SpeedStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(panel.xMax - 76f, panel.y + 63f, 63f, 22f),
                settings.UseMph ? "mph" : "km/h", unitLabelStyle);

            float nitro = Mathf.Clamp01(driver.NitroLevel);
            if (Event.current.type == EventType.Repaint)
            {
                float dt = Time.unscaledDeltaTime;
                smoothedSpeedRatio = Mathf.Lerp(smoothedSpeedRatio, Mathf.Clamp01(speedKmh / 360f), 1f - Mathf.Exp(-14f * dt));
                smoothedNitroRatio = Mathf.Lerp(smoothedNitroRatio, nitro, 1f - Mathf.Exp(-18f * dt));
            }
            Color speedColor = driver.Braking ? (driver.AbsActive ? abs : red) : driver.NitroActive ? boost : Color.white;
            AuroraLiquidGlass.DrawGlassProgressBar(new Rect(panel.x + 14f, panel.y + 97f, panel.width - 28f, 7f),
                smoothedSpeedRatio, speedColor);
            DrawIcon(new Rect(panel.x + 15f, panel.y + 118f, 20f, 22f), DashboardSymbol.Boost, boost, "Nitro (Shift)");
            AuroraLiquidGlass.DrawGlassProgressBar(new Rect(panel.x + 42f, panel.y + 125f, panel.width - 143f, 7f),
                smoothedNitroRatio, nitro < .08f ? dim : boost);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(panel.xMax - 94f, panel.y + 117f, 46f, 21f),
                $"{Mathf.RoundToInt(nitro * 100f)}%", rightMutedStyle);

            var environment = AuroraEnvironmentController.Current;
            float grip = (driver.OnDirtSurface ? .72f : 1f) * (environment != null ? environment.WetGripMultiplier : 1f);
            DashboardSymbol surface = driver.OnDirtSurface ? DashboardSymbol.Dirt :
                driver.IsWetSurface ? DashboardSymbol.Wet : DashboardSymbol.Road;
            Color surfaceColor = driver.OnDirtSurface ? amber : driver.IsWetSurface ? cyan : dim;
            DrawIcon(new Rect(panel.xMax - 32f, panel.y + 119f, 19f, 19f), surface, surfaceColor,
                $"Độ bám {Mathf.RoundToInt(grip * 100f)}%");

            if (hover != null && Event.current.type == EventType.Repaint)
            {
                Rect hint = new Rect(panel.x + 14f, panel.y - 30f, panel.width - 28f, 24f);
                AuroraLiquidGlass.DrawGlassPill(hint, active: false);
                AuroraLiquidGlass.DrawShadowedLabel(hint, hover, centeredMutedStyle);
            }

            void Indicator(DashboardSymbol symbol, bool active, Color color, string hint)
            {
                float x = panel.x + 11f + slotWidth * slot++ + (slotWidth - 25f) * .5f;
                DrawIcon(new Rect(x, panel.y + 8f, 25f, 25f), symbol, active ? color : dim, hint);
            }

            void DrawIcon(Rect rect, DashboardSymbol symbol, Color color, string hint)
            {
                AuroraDashboardIcons.Draw(rect, symbol, color);
                if (rect.Contains(pointer)) hover = hint;
            }
        }

        private void HandleLobbyShowcaseOrbit(bool pointerOverUi)
        {
            Event input = Event.current;
            if (input == null) return;

            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (AuroraSettingsOverlay.IsOpen)
            {
                if (lobbyOrbitControl == control) ReleaseLobbyOrbitControl();
                return;
            }

            switch (input.GetTypeForControl(control))
            {
                case EventType.MouseDown when input.button == 0 && !pointerOverUi && GUIUtility.hotControl == 0:
                    if (input.clickCount == 2)
                    {
                        lobbyTargetYaw = DefaultLobbyYaw;
                        lobbyTargetPitch = DefaultLobbyPitch;
                        lobbyTargetDistance = DefaultLobbyDistance;
                        lobbyAutoOrbitPauseTimer = LobbyAutoOrbitResumeDelay;
                    }
                    lobbyOrbitControl = control;
                    lobbyOrbitDragging = true;
                    lobbyAutoOrbitPauseTimer = LobbyAutoOrbitResumeDelay;
                    GUIUtility.hotControl = control;
                    input.Use();
                    break;
                case EventType.MouseDrag when lobbyOrbitControl == control:
                    if (input.delta.sqrMagnitude > 0f)
                    {
                        lobbyTargetYaw -= input.delta.x * 0.38f;
                        lobbyTargetPitch = Mathf.Clamp(lobbyTargetPitch + input.delta.y * 0.28f, 6f, 52f);
                        lobbyAutoOrbitPauseTimer = LobbyAutoOrbitResumeDelay;
                    }
                    input.Use();
                    break;
                case EventType.MouseUp when input.button == 0 && lobbyOrbitControl == control:
                    ReleaseLobbyOrbitControl();
                    lobbyAutoOrbitPauseTimer = LobbyAutoOrbitResumeDelay;
                    input.Use();
                    break;
                case EventType.ScrollWheel when !pointerOverUi:
                    lobbyTargetDistance = Mathf.Clamp(lobbyTargetDistance + input.delta.y * 0.32f, 4.2f, 11.5f);
                    lobbyAutoOrbitPauseTimer = LobbyAutoOrbitResumeDelay;
                    input.Use();
                    break;
            }
        }

        private void ReleaseLobbyOrbitControl()
        {
            if (GUIUtility.hotControl == lobbyOrbitControl) GUIUtility.hotControl = 0;
            lobbyOrbitControl = 0;
            lobbyOrbitDragging = false;
        }

        private void HandleDriveOrbit(int control, bool pointerBlocked)
        {
            if (AuroraSettingsOverlay.IsOpen) return;

            AuroraGameSettings.CameraMode mode = AuroraGameSettings.Instance.DriveCamera;
            if (mode == AuroraGameSettings.CameraMode.Front)
            {
                if (driveOrbitControl == control) ReleaseDriveOrbitControl();
                return;
            }

            Event input = Event.current;
            switch (input.GetTypeForControl(control))
            {
                case EventType.MouseDown when input.button == 0 && !pointerBlocked && GUIUtility.hotControl == 0:
                    if (input.clickCount == 2 && driveOrbitActive)
                    {
                        ResetDriveOrbit();
                        FollowCar(true);
                    }
                    driveOrbitControl = control;
                    GUIUtility.hotControl = control;
                    input.Use();
                    break;
                case EventType.MouseDrag when driveOrbitControl == control:
                    if (input.delta.sqrMagnitude > 0f)
                    {
                        driveOrbitActive = true;
                        if (mode == AuroraGameSettings.CameraMode.Cockpit)
                        {
                            cockpitTargetYaw = Mathf.Clamp(cockpitTargetYaw + input.delta.x * 0.28f, -68f, 68f);
                            cockpitTargetPitch = Mathf.Clamp(cockpitTargetPitch - input.delta.y * 0.22f, -14f, 22f);
                        }
                        else
                        {
                            driveOrbitYaw = Mathf.Repeat(driveOrbitYaw - input.delta.x * .36f, 360f);
                            driveOrbitPitch = Mathf.Clamp(driveOrbitPitch + input.delta.y * .24f, -10f, 55f);
                        }
                    }
                    input.Use();
                    break;
                case EventType.MouseUp when input.button == 0 && driveOrbitControl == control:
                    ReleaseDriveOrbitControl();
                    input.Use();
                    break;
            }
        }

        private void ReleaseDriveOrbitControl()
        {
            if (GUIUtility.hotControl == driveOrbitControl) GUIUtility.hotControl = 0;
            driveOrbitControl = 0;
        }

        private static Rect GetControlHintsRect(float left, float bottom, float maxRight, float maxHeight,
            out float contentHeight)
        {
            contentHeight = 0f;
            float availW = maxRight - left;
            // Keep the widest chip (132 px), panel padding and a possible scrollbar readable.
            if (availW < 132f + ControlHintsPadX * 2f + ControlHintsScrollbarWidth) return Rect.zero;

            int maxRows = Mathf.FloorToInt((maxHeight - ControlHintsPadY * 2f + ControlHintsRowGap) /
                (ControlHintsRowHeight + ControlHintsRowGap));
            if (maxRows < 1) return Rect.zero;

            float innerLimit = availW - ControlHintsPadX * 2f;
            contentHeight = MeasureControlHints(innerLimit, out float maxRowUsedW);
            float barH = ControlHintsPadY * 2f + contentHeight;
            float barW = Mathf.Min(availW, maxRowUsedW + ControlHintsPadX * 2f);
            if (barH > maxHeight)
            {
                // A narrow window keeps every hint available without growing above the bottom HUD.
                contentHeight = MeasureControlHints(innerLimit - ControlHintsScrollbarWidth, out _);
                barW = availW;
                barH = ControlHintsPadY * 2f + maxRows * ControlHintsRowHeight + (maxRows - 1) * ControlHintsRowGap;
            }
            return new Rect(left, bottom - barH, barW, barH);
        }

        private static float MeasureControlHints(float innerLimit, out float maxRowUsedW)
        {
            int rowCount = 1;
            float cursorX = 0f;
            maxRowUsedW = 0f;

            for (int i = 0; i < ControlHints.Length; i++)
            {
                float w = ControlHints[i].TotalWidth;
                if (cursorX > 0f && cursorX + ControlHintsChipGap + w > innerLimit)
                {
                    if (cursorX > maxRowUsedW) maxRowUsedW = cursorX;
                    rowCount++;
                    cursorX = w;
                }
                else
                {
                    cursorX = cursorX > 0f ? cursorX + ControlHintsChipGap + w : w;
                }
            }
            if (cursorX > maxRowUsedW) maxRowUsedW = cursorX;
            return rowCount * ControlHintsRowHeight + (rowCount - 1) * ControlHintsRowGap;
        }

        private Rect DrawControlHintsBar(float left, float bottom, float maxRight, float maxHeight)
        {
            Rect barRect = GetControlHintsRect(left, bottom, maxRight, maxHeight, out float contentHeight);
            if (barRect.width <= 0f) return Rect.zero;
            AuroraLiquidGlass.DrawGlassPanel(barRect, 14f, 0.90f);

            Rect viewport = new Rect(barRect.x + ControlHintsPadX, barRect.y + ControlHintsPadY,
                barRect.width - ControlHintsPadX * 2f, barRect.height - ControlHintsPadY * 2f);
            bool scroll = contentHeight > viewport.height;
            float innerWidth = viewport.width - (scroll ? ControlHintsScrollbarWidth : 0f);
            if (scroll)
                controlHintsScroll = GUI.BeginScrollView(viewport, controlHintsScroll,
                    new Rect(0f, 0f, innerWidth, contentHeight), false, true);
            else
                controlHintsScroll = Vector2.zero;

            float originX = scroll ? 0f : viewport.x;
            float drawX = 0f;
            float drawY = scroll ? 0f : viewport.y;

            for (int i = 0; i < ControlHints.Length; i++)
            {
                KeyHint hint = ControlHints[i];
                if (drawX > 0f && drawX + hint.TotalWidth > innerWidth)
                {
                    drawX = 0f;
                    drawY += ControlHintsRowHeight + ControlHintsRowGap;
                }

                Rect keyRect = new Rect(originX + drawX, drawY, hint.KeyWidth, ControlHintsRowHeight);
                AuroraLiquidGlass.DrawGlassPill(keyRect, active: false);
                AuroraLiquidGlass.DrawShadowedLabel(keyRect, hint.Key, AuroraLiquidGlass.KeycapStyle);

                Rect lblRect = new Rect(keyRect.xMax + 5f, drawY, hint.TotalWidth - hint.KeyWidth - 5f, ControlHintsRowHeight);
                AuroraLiquidGlass.DrawShadowedLabel(lblRect, hint.Label, AuroraLiquidGlass.MutedStyle);

                drawX += hint.TotalWidth + ControlHintsChipGap;
            }

            if (scroll) GUI.EndScrollView();
            return barRect;
        }
    }
}
