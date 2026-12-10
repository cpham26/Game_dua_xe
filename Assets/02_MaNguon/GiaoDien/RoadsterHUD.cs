using System;
using System.Collections.Generic;
using System.Text;
using TeslaRoadster.Vehicle;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.UI
{
    [RequireComponent(typeof(RoadsterColorCustomizer))]
    public sealed class RoadsterHUD : MonoBehaviour
    {
        private const float DefaultYaw = -34f;
        private const float DefaultPitch = 15.5f;
        private const float DefaultDistance = 7.2f;

        private static readonly string[] ShortModelSwitcherLabels = Array.ConvertAll(AuroraPlayerCars.All, car => car.ShortName);
        private static readonly string[] FinishShortLabels = { "Kim loại", "Mờ nhám", "Chrome" };
        private static readonly string[] TintShortLabels = { "Khói", "Đen Limo", "Trong xanh" };

        private static readonly Color[] WheelSwatchColors =
        {
            new Color(0.19f, 0.215f, 0.25f, 1f),
            new Color(0.80f, 0.84f, 0.89f, 1f),
            new Color(0.45f, 0.48f, 0.52f, 1f),
            new Color(0.92f, 0.75f, 0.22f, 1f),
            Color.white // Dynamically overridden by CurrentBodyColor
        };

        private static readonly Color[] CaliperSwatchColors =
        {
            new Color(0.88f, 0.05f, 0.08f, 1f),
            new Color(1.00f, 0.35f, 0.00f, 1f),
            new Color(0.15f, 0.92f, 0.10f, 1f),
            new Color(1.00f, 0.78f, 0.02f, 1f),
            new Color(0.14f, 0.14f, 0.17f, 1f)
        };

        private static readonly Color[] UnderglowSwatchColors =
        {
            new Color(0.18f, 0.22f, 0.29f, 1f), // Tắt
            new Color(0.00f, 0.90f, 1.00f, 1f),
            new Color(1.00f, 0.09f, 0.22f, 1f),
            new Color(1.00f, 0.84f, 0.00f, 1f),
            new Color(0.35f, 1.00f, 0.05f, 1f),
            new Color(0.85f, 0.05f, 1.00f, 1f)
        };

        private static AuroraIslandCamera islandWaitingForCar;
        private static bool hasEnteredHub;

        private readonly List<Rect> interactiveRects = new List<Rect>(8);
        private RoadsterColorCustomizer appearance;
        private AuroraGarageStage stage;

        private float yaw = DefaultYaw;
        private float pitch = DefaultPitch;
        private float distance = DefaultDistance;
        private float targetYaw = DefaultYaw;
        private float targetPitch = DefaultPitch;
        private float targetDistance = DefaultDistance;
        private int capturedOrbitControl;

        private bool showLaunchScreen;
        private bool customizerCollapsed;
        private bool doorsOpen;
        private bool headlightsOn;
        private Vector2 launchScroll;
        private Vector2 customizerScroll;

        private Texture2D softWashTex;

        public bool HeadlightsOn => TryGetComponent(out RoadsterIslandDrive drive) ? drive.HeadlightsOn : headlightsOn;
        public bool WingDeployed => TryGetComponent(out RoadsterActiveAero aero) &&
            aero.Mode == RoadsterActiveAero.WingMode.Deployed;
        public string ActiveModelShortName => GetShortModelName(EnsureAppearance() != null ? appearance.CurrentCarModelIndex : 0);
        public string ActivePaintSummary
        {
            get
            {
                RoadsterColorCustomizer custom = EnsureAppearance();
                if (custom == null) return string.Empty;
                int colorIdx = Mathf.Clamp(custom.CurrentColorIndex, 0, RoadsterColorCustomizer.ColorPresets.Length - 1);
                int finishIdx = Mathf.Clamp(custom.CurrentFinishIndex, 0, FinishShortLabels.Length - 1);
                return $"{CleanLabel(RoadsterColorCustomizer.ColorPresets[colorIdx].name)} · {FinishShortLabels[finishIdx]}";
            }
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTransfer()
        {
            islandWaitingForCar = null;
            hasEnteredHub = false;
            CleanedLabelCache.Clear();
        }

        internal static void FetchCarForIsland(AuroraIslandCamera island)
        {
            islandWaitingForCar = island;
            SceneManager.LoadSceneAsync("MainScene", LoadSceneMode.Additive);
        }

        public void EnterGarageHub()
        {
            hasEnteredHub = true;
            showLaunchScreen = false;
            customizerCollapsed = false;
        }

        public void ShowLaunchScreen()
        {
            showLaunchScreen = true;
        }

        public void SwitchModel(int modelIndex)
        {
            SwitchCarModel(modelIndex);
        }

        public void ToggleDoors()
        {
            RoadsterColorCustomizer custom = EnsureAppearance();
            if (custom == null || custom.CurrentCarModelIndex != 1) return;
            ToggleThrustDoors();
        }

        public void ToggleWing()
        {
            RoadsterColorCustomizer custom = EnsureAppearance();
            if (custom == null || custom.CurrentCarModelIndex != 1) return;
            var aero = GetComponent<RoadsterActiveAero>();
            if (aero == null) aero = RoadsterActiveAero.Ensure(transform);
            if (aero == null) return;
            bool deployed = aero.Mode == RoadsterActiveAero.WingMode.Deployed;
            aero.SetMode(deployed ? RoadsterActiveAero.WingMode.Retracted : RoadsterActiveAero.WingMode.Deployed);
        }

        public void ToggleHeadlights()
        {
            bool next = !HeadlightsOn;
            headlightsOn = next;
            if (TryGetComponent(out RoadsterIslandDrive drive))
            {
                drive.SetHeadlights(next);
            }
            RoadsterColorCustomizer custom = EnsureAppearance();
            if (custom != null)
            {
                custom.UpdateDynamicLightStates(next, false, false);
            }
        }

        public void CloseShowcasePreviews(bool resetAeroAutomatic = true)
        {
            if (TryGetComponent(out RoadsterDoor door))
            {
                door.ClearShowroomPreview();
                door.SnapClosed();
            }
            doorsOpen = false;
            if (resetAeroAutomatic && TryGetComponent(out RoadsterActiveAero aero))
            {
                aero.SetMode(RoadsterActiveAero.WingMode.Automatic);
            }
        }

        private RoadsterColorCustomizer EnsureAppearance()
        {
            if (appearance == null) appearance = GetComponent<RoadsterColorCustomizer>();
            return appearance;
        }

        private void Start()
        {
            appearance = GetComponent<RoadsterColorCustomizer>();
            if (islandWaitingForCar)
            {
                var island = islandWaitingForCar;
                islandWaitingForCar = null;
                Scene garage = gameObject.scene;
                enabled = false;
                SceneManager.MoveGameObjectToScene(gameObject, island.gameObject.scene);
                island.AttachCar(this, headlightsOn);
                SceneManager.UnloadSceneAsync(garage);
                return;
            }

            // Seamlessly transfer directly into Aurora Island's Live In-City Lobby on Play Mode entry
            // while keeping RoadsterShowroomValidation batch tests intact on MainScene.
            bool showroomValidationActive = false;
#if UNITY_EDITOR
            showroomValidationActive = UnityEditor.SessionState.GetBool("RoadsterShowroomValidation.Active", false);
#endif
            if (!showroomValidationActive && Application.CanStreamedLevelBeLoaded("AuroraIsland"))
            {
                TransferDirectlyToIslandLobby();
                return;
            }

            showLaunchScreen = !hasEnteredHub;

            AuroraSettingsOverlay.Ensure();
            // Keep the showroom/gara path audible as well as the island path. The
            // audio service is runtime-only and does not add a persistent scene root.
            AuroraAudioSystem.Ensure();
            EnsureSoftWashTexture();

            stage = AuroraGarageStage.Ensure(appearance);
            stage.SetResolution(Mathf.Max(320, Screen.width), Mathf.Max(180, Screen.height));
            stage.SetFramingOffset(ComputeDesiredFramingOffset(), immediate: true);
            stage.SetOrbit(yaw, pitch, distance);
            stage.SetVisible(true);
        }

        private void TransferDirectlyToIslandLobby()
        {
            hasEnteredHub = true;
            if (AuroraSettingsOverlay.IsOpen) AuroraSettingsOverlay.Close();

            CloseShowcasePreviews(resetAeroAutomatic: false);
            if (stage != null) stage.SetVisible(false);

            enabled = false;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded -= ArriveOnIsland;
            SceneManager.sceneLoaded += ArriveOnIsland;
            SceneManager.LoadScene("AuroraIsland");
        }

        private void Update()
        {
            if (stage == null || !stage.IsVisible) return;

            stage.SetResolution(Mathf.Max(320, Screen.width), Mathf.Max(180, Screen.height));

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
            float damp = 1f - Mathf.Exp(-10f * dt);
            yaw = Mathf.Lerp(yaw, targetYaw, damp);
            pitch = Mathf.Lerp(pitch, targetPitch, damp);
            distance = Mathf.Lerp(distance, targetDistance, damp);

            stage.SetFramingOffset(ComputeDesiredFramingOffset());
            stage.SetOrbit(yaw, pitch, distance);
        }

        private void OnDisable()
        {
            ReleaseOrbitControl();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= ArriveOnIsland;
            if (stage != null) stage.SetVisible(false);
            if (softWashTex != null)
            {
                if (Application.isPlaying) Destroy(softWashTex);
                else DestroyImmediate(softWashTex);
                softWashTex = null;
            }
        }

        public void OpenIsland()
        {
            if (!enabled) return;
            hasEnteredHub = true;

            if (AuroraSettingsOverlay.IsOpen) AuroraSettingsOverlay.Close();

            if (TryGetComponent(out RoadsterDoor door))
            {
                door.ClearShowroomPreview();
                door.SnapClosed();
            }
            if (stage != null) stage.SetVisible(false);
            enabled = false;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += ArriveOnIsland;
            SceneManager.LoadScene("AuroraIsland");
        }

        private void ArriveOnIsland(Scene scene, LoadSceneMode mode)
        {
            SceneManager.sceneLoaded -= ArriveOnIsland;
            if (scene.name != "AuroraIsland")
            {
                Destroy(gameObject);
                return;
            }
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            var island = Camera.main != null ? Camera.main.GetComponent<AuroraIslandCamera>() : null;
            if (island == null) island = FindAnyObjectByType<AuroraIslandCamera>();
            if (island != null)
            {
                island.AttachCar(this, headlightsOn);
            }
        }

        private void OnGUI()
        {
            // Keep Showroom backdrop + Launch/Garage HUD strictly behind AuroraSettingsOverlay (-100).
            GUI.depth = 10;
            if (stage == null || appearance == null) return;

            int physW = Mathf.Max(1, Screen.width);
            int physH = Mathf.Max(1, Screen.height);
            Rect fullPhysical = new Rect(0f, 0f, physW, physH);

            AuroraGameSettings settings = AuroraGameSettings.Instance;

            if (Event.current.type == EventType.Repaint)
            {
                if (stage.PreviewTexture != null)
                {
                    GUI.DrawTexture(fullPhysical, stage.PreviewTexture, ScaleMode.ScaleAndCrop, false);
                }
                if (showLaunchScreen && softWashTex != null)
                {
                    Color prev = GUI.color;
                    GUI.color = new Color(1f, 1f, 1f, 0.85f);
                    GUI.DrawTexture(fullPhysical, softWashTex, ScaleMode.StretchToFill, true);
                    GUI.color = prev;
                }
            }

            interactiveRects.Clear();
            bool modalOpen = AuroraSettingsOverlay.IsOpen;

            AuroraLiquidGlass.BeginScaledGui();
            bool prevGuiEnabled = GUI.enabled;
            try
            {
                float sw = AuroraLiquidGlass.ScreenW;
                float sh = AuroraLiquidGlass.ScreenH;

                ReserveFpsRect(settings, sw, sh);

                if (modalOpen) GUI.enabled = false;

                if (showLaunchScreen)
                {
                    DrawLaunchScreen(settings, sw, sh);
                }
                else
                {
                    DrawGarageHub(settings, sw, sh);
                }

                GUI.enabled = prevGuiEnabled;
                HandleOrbit(modalOpen);
            }
            finally
            {
                GUI.enabled = prevGuiEnabled;
                AuroraLiquidGlass.EndScaledGui();
            }
        }

        private void DrawLaunchScreen(AuroraGameSettings settings, float sw, float sh)
        {
            bool islandAvailable = Application.CanStreamedLevelBeLoaded("AuroraIsland");
            float topLeftReserve = (settings.ShowFps && settings.FpsCorner == 1) ? 46f : 0f;
            float bottomRightReserve = (settings.ShowFps && settings.FpsCorner == 2) ? 46f : 0f;

            float cardW = Mathf.Min(sw - 32f, Mathf.Clamp(sw * 0.36f, 404f, 444f));
            float cardX = sw < 740f ? (sw - cardW) * 0.5f : Mathf.Clamp(sw * 0.035f, 24f, 52f);
            float contentH = 382f;
            float maxCardH = Mathf.Max(320f, sh - 44f - topLeftReserve);
            float cardH = Mathf.Min(contentH, maxCardH);
            float cardY = Mathf.Max(22f + topLeftReserve, (sh - cardH) * 0.5f);

            Rect heroRect = new Rect(cardX, cardY, cardW, cardH);
            interactiveRects.Add(heroRect);

            AuroraLiquidGlass.DrawGlassPanel(heroRect, 22f, 1.04f, highlighted: true);

            const float padX = 22f;
            const float padY = 20f;
            bool needsScroll = contentH > cardH + 2f;
            Rect viewRect = new Rect(heroRect.x + padX, heroRect.y + padY, heroRect.width - padX * 2f, heroRect.height - padY * 2f);
            float innerW = needsScroll ? Mathf.Max(180f, viewRect.width - 16f) : viewRect.width;

            if (needsScroll)
            {
                launchScroll = GUI.BeginScrollView(viewRect, launchScroll, new Rect(0f, 0f, innerW, contentH - padY * 2f), false, false);
            }

            float ox = needsScroll ? 0f : viewRect.x;
            float oy = needsScroll ? 0f : viewRect.y;
            float y = oy;

            // Eyebrow pill
            Rect eyebrowRect = new Rect(ox, y, Mathf.Min(212f, innerW), 24f);
            AuroraLiquidGlass.DrawGlassPill(eyebrowRect, active: false);
            AuroraLiquidGlass.DrawStatusDot(new Rect(eyebrowRect.x + 10f, eyebrowRect.y + 8f, 8f, 8f), new Color(0.92f, 0.96f, 1f, 1f));
            DrawAlignedLabel(new Rect(eyebrowRect.x + 24f, eyebrowRect.y, eyebrowRect.width - 32f, eyebrowRect.height),
                "SHOWROOM & THẾ GIỚI MỞ", AuroraLiquidGlass.BadgeStyle, TextAnchor.MiddleLeft);
            y += 32f;

            // Hero title & subtitle
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(ox, y, innerW, 36f), "AURORA ISLAND", AuroraLiquidGlass.HeroStyle);
            y += 36f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(ox, y, innerW, 18f), "TESLA ROADSTER · SHOWROOM & OPEN WORLD", AuroraLiquidGlass.SubtitleStyle);
            y += 28f;

            AuroraLiquidGlass.DrawGlassDivider(new Rect(ox, y, innerW, 2f));
            y += 14f;

            // Active vehicle status pill
            Rect vehicleCard = new Rect(ox, y, innerW, 56f);
            AuroraLiquidGlass.DrawGlassPanel(vehicleCard, 12f, 0.86f);
            AuroraLiquidGlass.DrawStatusDot(new Rect(vehicleCard.x + 14f, vehicleCard.y + 15f, 26f, 26f), appearance.CurrentBodyColor);

            float switchBtnW = 84f;
            float infoX = vehicleCard.x + 50f;
            float infoW = Mathf.Max(80f, vehicleCard.width - 50f - switchBtnW - 18f);
            string activeModelShort = GetShortModelName(appearance.CurrentCarModelIndex);
            string paintSummary = $"{CleanLabel(RoadsterColorCustomizer.ColorPresets[appearance.CurrentColorIndex].name)} · {FinishShortLabels[appearance.CurrentFinishIndex]}";
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(infoX, vehicleCard.y + 8f, infoW, 22f), activeModelShort, AuroraLiquidGlass.HeaderStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(infoX, vehicleCard.y + 30f, infoW, 18f), paintSummary, AuroraLiquidGlass.MutedStyle);

            Rect quickSwitchRect = new Rect(vehicleCard.xMax - switchBtnW - 10f, vehicleCard.y + 13f, switchBtnW, 30f);
            if (AuroraLiquidGlass.GlassButton(quickSwitchRect, "Đổi mẫu"))
            {
                SwitchCarModel((appearance.CurrentCarModelIndex + 1) % AuroraPlayerCars.All.Length);
            }
            y += 66f;

            // Action buttons
            bool prevEnabled = GUI.enabled;
            GUI.enabled = prevEnabled && islandAvailable;
            if (AuroraLiquidGlass.GlassButton(
                new Rect(ox, y, innerW, 54f),
                "Lái xe ngay",
                active: false,
                primary: true,
                subtitle: "Vào thành phố Phố ven vịnh"))
            {
                OpenIsland();
            }
            GUI.enabled = prevEnabled;
            y += 64f;

            if (AuroraLiquidGlass.GlassButton(
                new Rect(ox, y, innerW, 44f),
                "Vào Gara tùy biến",
                active: false,
                primary: false,
                subtitle: "Đổi mẫu xe, màu sơn, mâm, kính & LED gầm"))
            {
                EnterGarageHub();
            }
            y += 54f;

            // Settings + Quit row
            const float rowGap = 10f;
            float settingsW = (innerW - rowGap) * 0.52f;
            float quitW = innerW - rowGap - settingsW;
            if (AuroraLiquidGlass.GlassButton(new Rect(ox, y, settingsW, 36f), "Cài đặt"))
            {
                AuroraSettingsOverlay.Open(0);
            }
            if (AuroraLiquidGlass.GlassButton(new Rect(ox + settingsW + rowGap, y, quitW, 36f), "Thoát game"))
            {
                QuitGame();
            }

            if (needsScroll)
            {
                GUI.EndScrollView();
            }

            // Bottom-right subtle glass badge (only if enough horizontal room next to hero card)
            float badgeW = Mathf.Clamp(sw * 0.38f, 320f, 448f);
            float badgeH = 54f;
            float badgeX = sw - badgeW - 20f;
            float badgeY = sh - badgeH - 18f - bottomRightReserve;
            if (badgeX > heroRect.xMax + 14f || badgeY > heroRect.yMax + 10f)
            {
                Rect badgeRect = new Rect(badgeX, badgeY, badgeW, badgeH);
                interactiveRects.Add(badgeRect);
                AuroraLiquidGlass.DrawGlassPanel(badgeRect, 14f, 0.90f);

                AuroraLiquidGlass.DrawStatusDot(new Rect(badgeRect.x + 14f, badgeRect.y + 13f, 8f, 8f), new Color(0.32f, 0.94f, 0.64f, 1f));
                string modelTag = GetShortModelName(appearance.CurrentCarModelIndex) + " · Gara 3D";
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(badgeRect.x + 28f, badgeRect.y + 7f, badgeRect.width - 40f, 20f),
                    modelTag, AuroraLiquidGlass.HeaderStyle);
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(badgeRect.x + 14f, badgeRect.y + 29f, badgeRect.width - 28f, 18f),
                    "Kéo chuột để xoay xe  ·  Cuộn thu phóng  ·  Esc: Cài đặt", AuroraLiquidGlass.MutedStyle);
            }
        }

        private void DrawGarageHub(AuroraGameSettings settings, float sw, float sh)
        {
            float fpsWidth = settings.ShowDetailedMetrics ? 266f : 122f;
            float topLeftReserve = (settings.ShowFps && settings.FpsCorner == 1) ? fpsWidth : 0f;
            float topRightReserve = (settings.ShowFps && settings.FpsCorner == 0) ? fpsWidth : 0f;
            float bottomRightReserve = (settings.ShowFps && settings.FpsCorner == 2) ? 44f : 0f;
            float bottomLeftReserve = (settings.ShowFps && settings.FpsCorner == 3) ? 44f : 0f;

            // 1. Top Floating Liquid Glass Header Bar
            float headerY = 14f;
            float headerX = 16f + topLeftReserve;
            float headerW = sw - 32f - topLeftReserve - topRightReserve;
            if (headerW < 850f && (topLeftReserve > 0f || topRightReserve > 0f))
            {
                // Drop cleanly below the FPS pill on tight viewports so controls never collide
                headerY = 50f;
                headerX = 16f;
                headerW = sw - 32f;
            }
            headerW = Mathf.Max(320f, headerW);

            Rect headerRect = new Rect(headerX, headerY, headerW, 54f);
            interactiveRects.Add(headerRect);
            AuroraLiquidGlass.DrawGlassPanel(headerRect, 16f, 0.96f);

            DrawGarageHeaderContents(headerRect);

            // 2. Bottom-Right Floating Liquid Glass Launch Dock (compute first so left card never collides on tight screens)
            float dockW = Mathf.Min(sw - 32f, Mathf.Clamp(sw * 0.36f, 404f, 438f));
            float dockH = 88f;
            Rect dockRect = new Rect(sw - dockW - 16f, sh - dockH - 16f - bottomRightReserve, dockW, dockH);
            interactiveRects.Add(dockRect);
            DrawLaunchDock(dockRect);

            // 3. Left Floating Liquid Glass Customizer Card (collapsible + scrollable)
            float leftY = headerRect.yMax + 12f;
            if (customizerCollapsed)
            {
                Rect expandRect = new Rect(16f, leftY, 174f, 40f);
                interactiveRects.Add(expandRect);
                if (AuroraLiquidGlass.GlassButton(expandRect, "Mở tùy biến xe"))
                {
                    customizerCollapsed = false;
                }
            }
            else
            {
                float customW = Mathf.Clamp(sw * 0.27f, 304f, 344f);
                float maxBottom = (16f + customW + 12f > dockRect.x)
                    ? (dockRect.y - 10f)
                    : (sh - 16f - bottomLeftReserve);
                float customH = Mathf.Max(220f, maxBottom - leftY);
                Rect customRect = new Rect(16f, leftY, customW, customH);
                interactiveRects.Add(customRect);
                DrawCustomizerCard(customRect);
            }
        }

        private void DrawGarageHeaderContents(Rect headerRect)
        {
            const float pad = 10f;
            float btnH = 34f;
            float btnY = headerRect.y + (headerRect.height - btnH) * 0.5f;
            bool isThrust = appearance.CurrentCarModelIndex == 1;

            // Left block: Return to Launch Screen + optional brand pill
            float homeW = headerRect.width < 760f ? 96f : 122f;
            if (AuroraLiquidGlass.GlassButton(new Rect(headerRect.x + pad, btnY, homeW, btnH),
                headerRect.width < 760f ? "Trang chủ" : "Màn hình chính"))
            {
                ShowLaunchScreen();
            }

            float leftUsedMax = headerRect.x + pad + homeW;
            if (headerRect.width >= 1010f)
            {
                Rect brandPill = new Rect(leftUsedMax + 10f, btnY + 3f, 118f, btnH - 6f);
                AuroraLiquidGlass.DrawGlassPill(brandPill, active: false);
                AuroraLiquidGlass.DrawStatusDot(new Rect(brandPill.x + 10f, brandPill.y + 10f, 8f, 8f), new Color(0.92f, 0.96f, 1f, 1f));
                DrawAlignedLabel(new Rect(brandPill.x + 22f, brandPill.y, brandPill.width - 28f, brandPill.height),
                    "GARA AURORA", AuroraLiquidGlass.BadgeStyle, TextAnchor.MiddleLeft);
                leftUsedMax = brandPill.xMax;
            }

            // Right block: quick studio action pills laid out right-to-left for exact alignment
            const float gap = 6f;
            float rightCursor = headerRect.xMax - pad;

            float settingsW = 74f;
            rightCursor -= settingsW;
            if (AuroraLiquidGlass.GlassButton(new Rect(rightCursor, btnY, settingsW, btnH), "Cài đặt"))
            {
                AuroraSettingsOverlay.Open(0);
            }

            float resetW = headerRect.width < 820f ? 78f : 104f;
            rightCursor -= (resetW + gap);
            if (AuroraLiquidGlass.GlassButton(new Rect(rightCursor, btnY, resetW, btnH),
                headerRect.width < 820f ? "Góc nhìn" : "Đặt lại góc"))
            {
                ResetOrbitView();
            }

            if (isThrust)
            {
                var aero = GetComponent<RoadsterActiveAero>();
                if (aero != null)
                {
                    bool deployed = aero.Mode == RoadsterActiveAero.WingMode.Deployed;
                    float wingW = 82f;
                    rightCursor -= (wingW + gap);
                    if (AuroraLiquidGlass.GlassButton(new Rect(rightCursor, btnY, wingW, btnH), "Cánh gió", active: deployed))
                    {
                        aero.SetMode(deployed ? RoadsterActiveAero.WingMode.Retracted : RoadsterActiveAero.WingMode.Deployed);
                    }
                }

                float doorW = 84f;
                rightCursor -= (doorW + gap);
                if (AuroraLiquidGlass.GlassButton(new Rect(rightCursor, btnY, doorW, btnH),
                    doorsOpen ? "Đóng cửa" : "Mở cửa", active: doorsOpen))
                {
                    ToggleThrustDoors();
                }
            }

            float lightW = 78f;
            rightCursor -= (lightW + gap);
            if (AuroraLiquidGlass.GlassButton(new Rect(rightCursor, btnY, lightW, btnH), "Đèn pha", active: HeadlightsOn))
            {
                ToggleHeadlights();
            }

            // Center the model switcher in the available middle space.
            float availLeft = leftUsedMax + 12f;
            float availRight = rightCursor - 12f;
            float availW = Mathf.Max(150f, availRight - availLeft);
            float segW = Mathf.Min(availW, 276f);
            float idealX = headerRect.x + (headerRect.width - segW) * 0.5f;
            float segX = Mathf.Clamp(idealX, availLeft, Mathf.Max(availLeft, availRight - segW));

            int nextModel = AuroraLiquidGlass.GlassSegmented(new Rect(segX, btnY, segW, btnH),
                ShortModelSwitcherLabels, appearance.CurrentCarModelIndex);
            if (nextModel != appearance.CurrentCarModelIndex)
            {
                SwitchCarModel(nextModel);
            }
        }

        public void DrawEmbeddedCustomizerCard(Rect cardRect, Action onCollapse)
        {
            RoadsterColorCustomizer custom = EnsureAppearance();
            if (custom == null) return;

            AuroraLiquidGlass.DrawGlassPanel(cardRect, 18f, 0.96f, highlighted: true);

            const float padX = 16f;
            float headerH = 42f;

            // Fixed card header
            AuroraLiquidGlass.DrawShadowedLabel(
                new Rect(cardRect.x + padX, cardRect.y + 10f, cardRect.width - padX * 2f - 82f, 24f),
                "TÙY BIẾN XE", AuroraLiquidGlass.HeaderStyle);

            if (AuroraLiquidGlass.GlassButton(
                new Rect(cardRect.xMax - padX - 76f, cardRect.y + 8f, 76f, 26f), "Quay lại"))
            {
                onCollapse?.Invoke();
                return;
            }

            AuroraLiquidGlass.DrawGlassDivider(new Rect(cardRect.x + padX, cardRect.y + headerH, cardRect.width - padX * 2f, 2f));

            // Fixed quick controls: Model Switcher + Live Lights / Thrust Doors / Wing
            float ctrlY = cardRect.y + headerH + 8f;
            float ctrlW = cardRect.width - padX * 2f;
            int nextModel = AuroraLiquidGlass.GlassSegmented(
                new Rect(cardRect.x + padX, ctrlY, ctrlW, 30f),
                ShortModelSwitcherLabels,
                custom.CurrentCarModelIndex);
            if (nextModel != custom.CurrentCarModelIndex)
            {
                SwitchModel(nextModel);
            }
            ctrlY += 36f;

            bool isThrust = custom.CurrentCarModelIndex == 1;
            bool lightsActive = HeadlightsOn;
            if (isThrust)
            {
                const float btnGap = 6f;
                float btnW = (ctrlW - btnGap * 2f) / 3f;
                if (AuroraLiquidGlass.GlassButton(new Rect(cardRect.x + padX, ctrlY, btnW, 28f), "Đèn pha", active: lightsActive))
                {
                    ToggleHeadlights();
                }
                if (AuroraLiquidGlass.GlassButton(new Rect(cardRect.x + padX + btnW + btnGap, ctrlY, btnW, 28f),
                    doorsOpen ? "Đóng cửa" : "Mở cửa", active: doorsOpen))
                {
                    ToggleDoors();
                }
                bool wingUp = WingDeployed;
                if (AuroraLiquidGlass.GlassButton(new Rect(cardRect.x + padX + (btnW + btnGap) * 2f, ctrlY, btnW, 28f),
                    "Cánh gió", active: wingUp))
                {
                    ToggleWing();
                }
            }
            else
            {
                if (AuroraLiquidGlass.GlassButton(new Rect(cardRect.x + padX, ctrlY, ctrlW, 28f),
                    lightsActive ? "Đèn pha: Đang bật" : "Đèn pha: Đang tắt", active: lightsActive))
                {
                    ToggleHeadlights();
                }
            }

            ctrlY += 35f;
            AuroraLiquidGlass.DrawGlassDivider(new Rect(cardRect.x + padX, ctrlY, ctrlW, 2f));

            // Scrollable customization sections
            float scrollTop = ctrlY + 8f;
            Rect viewRect = new Rect(cardRect.x + padX, scrollTop,
                ctrlW, Mathf.Max(40f, cardRect.yMax - scrollTop - 12f));
            DrawCustomizerSectionsScrollView(viewRect);
        }

        private void DrawCustomizerCard(Rect cardRect)
        {
            AuroraLiquidGlass.DrawGlassPanel(cardRect, 18f, 0.96f);

            const float padX = 16f;
            float headerH = 42f;

            // Fixed card header
            AuroraLiquidGlass.DrawShadowedLabel(
                new Rect(cardRect.x + padX, cardRect.y + 10f, cardRect.width - padX * 2f - 82f, 24f),
                "TÙY BIẾN XE", AuroraLiquidGlass.HeaderStyle);

            if (AuroraLiquidGlass.GlassButton(
                new Rect(cardRect.xMax - padX - 74f, cardRect.y + 8f, 74f, 26f), "Thu gọn"))
            {
                customizerCollapsed = true;
                return;
            }

            AuroraLiquidGlass.DrawGlassDivider(new Rect(cardRect.x + padX, cardRect.y + headerH, cardRect.width - padX * 2f, 2f));

            // Scrollable customizer content
            Rect viewRect = new Rect(cardRect.x + padX, cardRect.y + headerH + 8f,
                cardRect.width - padX * 2f, Mathf.Max(40f, cardRect.height - headerH - 18f));
            DrawCustomizerSectionsScrollView(viewRect);
        }

        private void DrawCustomizerSectionsScrollView(Rect viewRect)
        {
            const float contentHeight = 540f;
            bool needsScroll = contentHeight > viewRect.height + 1f;
            float w = needsScroll ? Mathf.Max(160f, viewRect.width - 16f) : viewRect.width;

            customizerScroll = GUI.BeginScrollView(viewRect, customizerScroll,
                new Rect(0f, 0f, w, Mathf.Max(viewRect.height, contentHeight)), false, false);

            float y = 2f;

            // 1. Sơn thân xe (10 live RGB presets in 5x2 swatch grid)
            var presets = RoadsterColorCustomizer.ColorPresets;
            DrawSectionHeader(w, ref y, "Sơn thân xe", CleanLabel(presets[appearance.CurrentColorIndex].name));
            const int paintCols = 5;
            const float swatchGap = 6f;
            float paintW = (w - swatchGap * (paintCols - 1)) / paintCols;
            float paintH = 34f;
            for (int i = 0; i < presets.Length; i++)
            {
                int col = i % paintCols;
                int row = i / paintCols;
                Rect r = new Rect(col * (paintW + swatchGap), y + row * (paintH + swatchGap), paintW, paintH);
                if (AuroraLiquidGlass.GlassSwatch(r, presets[i].color, null, appearance.CurrentColorIndex == i))
                {
                    appearance.ApplyColor(i);
                }
            }
            int paintRows = Mathf.CeilToInt(presets.Length / (float)paintCols);
            y += paintRows * paintH + (paintRows - 1) * swatchGap + 12f;

            // 2. Chất liệu bề mặt
            DrawSectionHeader(w, ref y, "Chất liệu bề mặt", CleanLabel(RoadsterColorCustomizer.FinishNames[appearance.CurrentFinishIndex]));
            int nextFinish = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), FinishShortLabels, appearance.CurrentFinishIndex);
            if (nextFinish != appearance.CurrentFinishIndex) appearance.ApplyFinish(nextFinish);
            y += 42f;

            // 3. Màu mâm (5 swatches)
            DrawSectionHeader(w, ref y, "Màu mâm", RoadsterColorCustomizer.WheelColorNames[appearance.CurrentWheelIndex]);
            int wheelCount = RoadsterColorCustomizer.WheelColorNames.Length;
            float wheelW = (w - swatchGap * (wheelCount - 1)) / wheelCount;
            for (int i = 0; i < wheelCount; i++)
            {
                Color c = i == 4 ? appearance.CurrentBodyColor : WheelSwatchColors[Mathf.Min(i, WheelSwatchColors.Length - 1)];
                Rect r = new Rect(i * (wheelW + swatchGap), y, wheelW, 32f);
                if (AuroraLiquidGlass.GlassSwatch(r, c, null, appearance.CurrentWheelIndex == i))
                {
                    appearance.ApplyWheelColor(i);
                }
            }
            y += 44f;

            // 4. Cùm phanh (5 swatches)
            DrawSectionHeader(w, ref y, "Cùm phanh", RoadsterColorCustomizer.CaliperNames[appearance.CurrentCaliperIndex]);
            int calCount = RoadsterColorCustomizer.CaliperNames.Length;
            float calW = (w - swatchGap * (calCount - 1)) / calCount;
            for (int i = 0; i < calCount; i++)
            {
                Color c = CaliperSwatchColors[Mathf.Min(i, CaliperSwatchColors.Length - 1)];
                Rect r = new Rect(i * (calW + swatchGap), y, calW, 32f);
                if (AuroraLiquidGlass.GlassSwatch(r, c, null, appearance.CurrentCaliperIndex == i))
                {
                    appearance.ApplyCaliperColor(i);
                }
            }
            y += 44f;

            // 5. Độ tối kính
            DrawSectionHeader(w, ref y, "Độ tối kính", RoadsterColorCustomizer.WindowTintNames[appearance.CurrentTintIndex]);
            int nextTint = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), TintShortLabels, appearance.CurrentTintIndex);
            if (nextTint != appearance.CurrentTintIndex) appearance.ApplyWindowTint(nextTint);
            y += 42f;

            // 6. LED gầm (6 swatches)
            DrawSectionHeader(w, ref y, "LED gầm", RoadsterColorCustomizer.UnderglowNames[appearance.CurrentUnderglowIndex]);
            int glowCount = RoadsterColorCustomizer.UnderglowNames.Length;
            const float glowGap = 5f;
            float glowW = (w - glowGap * (glowCount - 1)) / glowCount;
            for (int i = 0; i < glowCount; i++)
            {
                Color c = UnderglowSwatchColors[Mathf.Min(i, UnderglowSwatchColors.Length - 1)];
                Rect r = new Rect(i * (glowW + glowGap), y, glowW, 30f);
                if (AuroraLiquidGlass.GlassSwatch(r, c, null, appearance.CurrentUnderglowIndex == i))
                {
                    appearance.ApplyUnderglow(i);
                }
            }
            y += 42f;

            AuroraLiquidGlass.DrawGlassDivider(new Rect(0f, y, w, 2f));
            y += 10f;

            // 7. Compact Glass Vehicle Spec Card
            DrawVehicleSpecCard(new Rect(0f, y, w, 102f));

            GUI.EndScrollView();
        }

        private int cachedSpecModel = -1;
        private bool cachedSpecMph;
        private string cachedTopSpeedLabel = string.Empty;
        private string cachedMassLabel = string.Empty;
        private static readonly Dictionary<string, string> CleanedLabelCache = new Dictionary<string, string>(24);

        private void DrawVehicleSpecCard(Rect rect)
        {
            AuroraLiquidGlass.DrawGlassPanel(rect, 12f, 0.78f);
            int modelIdx = appearance.CurrentCarModelIndex;
            AuroraPlayerCar model = AuroraPlayerCars.Get(modelIdx);
            bool useMph = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null && AuroraGameSettings.Instance.UseMph;
            if (cachedSpecModel != modelIdx || cachedSpecMph != useMph)
            {
                cachedSpecModel = modelIdx;
                cachedSpecMph = useMph;
                float topKmh = model.TopSpeed * 3.6f;
                cachedTopSpeedLabel = useMph
                    ? $"{Mathf.RoundToInt(topKmh * 0.621371f)} mph"
                    : $"{Mathf.RoundToInt(topKmh)} km/h";
                cachedMassLabel = $"{model.Mass:0} kg";
            }

            float pad = 12f;
            float innerW = rect.width - pad * 2f;
            float y = rect.y + 9f;

            AuroraLiquidGlass.DrawShadowedLabel(new Rect(rect.x + pad, y, innerW, 20f),
                model.Name,
                AuroraLiquidGlass.HeaderStyle);
            y += 23f;

            DrawSpecRow(rect.x + pad, y, innerW, "Phong cách", model.Specialty);
            y += 21f;
            DrawSpecRow(rect.x + pad, y, innerW, "Tốc độ tối đa", cachedTopSpeedLabel);
            y += 21f;
            DrawSpecRow(rect.x + pad, y, innerW, "Khối lượng", cachedMassLabel);
        }

        private static void DrawSpecRow(float x, float y, float w, string label, string value)
        {
            float leftW = Mathf.Min(96f, w * 0.34f);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, y, leftW, 18f), label, AuroraLiquidGlass.MutedStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x + leftW, y, w - leftW, 18f), value, AuroraLiquidGlass.ValueStyle);
        }

        private void DrawLaunchDock(Rect dockRect)
        {
            bool islandAvailable = Application.CanStreamedLevelBeLoaded("AuroraIsland");
            AuroraLiquidGlass.DrawGlassPanel(dockRect, 18f, 0.98f, highlighted: true);

            const float pad = 14f;
            float innerW = dockRect.width - pad * 2f;
            float x = dockRect.x + pad;
            float y = dockRect.y + 11f;

            // Header row + orbit hint
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x + 2f, y, innerW * 0.68f, 18f),
                "Khám phá Đảo Aurora", AuroraLiquidGlass.HeaderStyle);
            DrawAlignedLabel(new Rect(x + innerW * 0.55f, y, innerW * 0.45f, 18f),
                "Kéo để xoay xe", AuroraLiquidGlass.MutedStyle, TextAnchor.MiddleRight);
            y += 24f;

            bool prevEnabled = GUI.enabled;
            GUI.enabled = prevEnabled && islandAvailable;
            if (AuroraLiquidGlass.GlassButton(new Rect(x, y, innerW, 42f), "Lái xe trên đảo", primary: true))
            {
                OpenIsland();
            }
            GUI.enabled = prevEnabled;
        }

        private static void DrawSectionHeader(float w, ref float y, string title, string value)
        {
            float leftW = w * 0.44f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(2f, y, leftW, 18f), title, AuroraLiquidGlass.LabelStyle);
            if (!string.IsNullOrEmpty(value))
            {
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(leftW - 4f, y, w - leftW + 2f, 18f), value, AuroraLiquidGlass.ValueStyle);
            }
            y += 21f;
        }

        private static void DrawAlignedLabel(Rect rect, string text, GUIStyle style, TextAnchor align)
        {
            TextAnchor prev = style.alignment;
            style.alignment = align;
            AuroraLiquidGlass.DrawShadowedLabel(rect, text, style);
            style.alignment = prev;
        }

        private void SwitchCarModel(int modelIndex)
        {
            RoadsterColorCustomizer custom = EnsureAppearance();
            if (custom == null) return;
            if (TryGetComponent(out RoadsterDoor door))
            {
                door.ClearShowroomPreview();
                door.SnapClosed();
            }
            doorsOpen = false;
            custom.ApplyCarModel(modelIndex);
            bool activeLights = HeadlightsOn;
            custom.UpdateDynamicLightStates(activeLights, false, false);
        }

        private void ToggleThrustDoors()
        {
            if (!TryGetComponent(out RoadsterDoor door)) door = gameObject.AddComponent<RoadsterDoor>();
            door.Initialize();
            doorsOpen = !doorsOpen;
            door.SetShowroomPreview(doorsOpen);
        }

        private void ResetOrbitView()
        {
            targetYaw = DefaultYaw;
            targetPitch = DefaultPitch;
            targetDistance = DefaultDistance;
        }

        private static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private float ComputeDesiredFramingOffset()
        {
            float sw = AuroraLiquidGlass.ScreenW;
            if (sw < 780f) return 0f;
            if (showLaunchScreen) return 1.05f;
            return customizerCollapsed ? 0f : 0.72f;
        }

        private void ReserveFpsRect(AuroraGameSettings settings, float sw, float sh)
        {
            if (!settings.ShowFps) return;
            float pillW = settings.ShowDetailedMetrics ? 248f : 104f;
            float pillH = 30f;
            const float margin = 14f;
            float x = (settings.FpsCorner == 0 || settings.FpsCorner == 2) ? (sw - pillW - margin) : margin;
            float y = (settings.FpsCorner == 2 || settings.FpsCorner == 3) ? (sh - pillH - margin) : margin;
            interactiveRects.Add(new Rect(x - 2f, y - 2f, pillW + 4f, pillH + 4f));
        }

        private bool IsPointerOverUi(Vector2 pos)
        {
            for (int i = 0; i < interactiveRects.Count; i++)
            {
                if (interactiveRects[i].Contains(pos)) return true;
            }
            return false;
        }

        private void HandleOrbit(bool blockedByModal)
        {
            Event input = Event.current;
            if (input == null) return;

            int orbitControl = GUIUtility.GetControlID(FocusType.Passive);
            if (blockedByModal || (input.type == EventType.Repaint && !Input.GetMouseButton(0)))
            {
                ReleaseOrbitControl();
                if (blockedByModal) return;
            }

            switch (input.GetTypeForControl(orbitControl))
            {
                case EventType.MouseDown when input.button == 0 && !IsPointerOverUi(input.mousePosition) && GUIUtility.hotControl == 0:
                    capturedOrbitControl = orbitControl;
                    GUIUtility.hotControl = orbitControl;
                    input.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == orbitControl:
                    targetYaw += AuroraGameSettings.Instance.VehicleOrbitYawDelta(input.delta.x, .38f);
                    targetPitch = Mathf.Clamp(targetPitch + input.delta.y * 0.30f, 6f, 55f);
                    input.Use();
                    break;
                case EventType.MouseUp when input.button == 0 && GUIUtility.hotControl == orbitControl:
                    ReleaseOrbitControl();
                    input.Use();
                    break;
                case EventType.ScrollWheel when !IsPointerOverUi(input.mousePosition):
                    targetDistance = Mathf.Clamp(targetDistance + input.delta.y * 0.28f, 4.2f, 11.5f);
                    input.Use();
                    break;
            }
        }

        private void ReleaseOrbitControl()
        {
            if (capturedOrbitControl != 0 && GUIUtility.hotControl == capturedOrbitControl) GUIUtility.hotControl = 0;
            capturedOrbitControl = 0;
        }

        private void EnsureSoftWashTexture()
        {
            if (softWashTex != null) return;
            const int width = 64;
            softWashTex = new Texture2D(width, 1, TextureFormat.RGBA32, false)
            {
                name = "Aurora Launch Soft Wash",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color[] pixels = new Color[width];
            for (int x = 0; x < width; x++)
            {
                float u = x / (float)(width - 1);
                float leftFade = Mathf.Pow(Mathf.Clamp01(1f - u / 0.56f), 1.6f);
                pixels[x] = new Color(0.03f, 0.035f, 0.042f, leftFade * 0.34f);
            }
            softWashTex.SetPixels(pixels);
            softWashTex.Apply(false, true);
        }

        private static string GetShortModelName(int modelIndex)
        {
            return AuroraPlayerCars.Get(modelIndex).Name;
        }

        /// <summary>Strips leading emoji symbols that IMGUI default fonts cannot render cleanly.</summary>
        private static string CleanLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            if (CleanedLabelCache.TryGetValue(raw, out string cached)) return cached;
            var sb = new StringBuilder(raw.Length);
            bool started = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (char.IsSurrogate(ch)) continue;
                if (!started)
                {
                    if (char.IsLetterOrDigit(ch))
                    {
                        started = true;
                        sb.Append(ch);
                    }
                }
                else
                {
                    if (ch != '\uFE0F' && ch != '\u200D') sb.Append(ch);
                }
            }
            string cleaned = sb.ToString().Trim();
            string result = string.IsNullOrEmpty(cleaned) ? raw.Trim() : cleaned;
            CleanedLabelCache[raw] = result;
            return result;
        }
    }
}
