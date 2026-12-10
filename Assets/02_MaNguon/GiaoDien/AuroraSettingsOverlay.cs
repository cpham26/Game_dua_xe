using System;
using UnityEngine;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Persistent Liquid Glass floating FPS & performance telemetry pill +
    /// full 6-tab live Settings Modal (Escape to toggle, F3 to toggle FPS pill).
    /// Renders at GUI.depth = -100 above all scene HUDs inside DontDestroyOnLoad
    /// during Play Mode so MainScene keeps its exact 3 persistent root objects
    /// and Unity cleans it up on Play Mode exit.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraSettingsOverlay : MonoBehaviour
    {
        private static readonly string[] TabLabels =
        {
            "Đồ họa",
            "Ánh sáng & AA",
            "Thời tiết",
            "Camera & Lái",
            "Giao diện & FPS",
            "Âm thanh"
        };

        private static readonly string[] CompactTabLabels =
        {
            "Đồ họa",
            "AA & Sáng",
            "Thời tiết",
            "Lái xe",
            "HUD & FPS",
            "Âm thanh"
        };

        private static readonly string[] QualityLabels = { "Thấp", "Trung bình", "Cao", "Rất cao", "Siêu cao", "Tùy chỉnh" };
        private static readonly string[] ShadowLabels = { "Tắt", "Thấp", "TB", "Cao", "Siêu nét" };
        private static readonly string[] TerrainLabels = { "Thấp", "Trung bình", "Cao" };
        private static readonly string[] ReflectionLabels = { "Thấp", "Vừa", "Cao" };
        private static readonly string[] OcclusionLabels = { "Tắt", "Vừa", "Cao" };
        private static readonly string[] WaterDetailLabels = { "Thấp", "Tiêu chuẩn", "Siêu cao" };
        private static readonly string[] TrafficDensityLabels = { "Thưa", "Vừa", "Đông" };
        private static readonly string[] PedestrianDensityLabels = { "Thưa", "Vừa", "Đông" };
        private static readonly string[] WildlifeDensityLabels = { "Tắt", "Thưa", "Vừa", "Đông" };
        private static readonly string[] ExtraGreeneryLabels = { "Tắt", "Vừa", "Dày" };
        private static readonly string[] FpsCapLabels = { "Không GH", "30", "60", "90", "120", "144" };
        private static readonly string[] DisplayModeLabels = { "Toàn màn viền mỏng", "Toàn màn hình", "Cửa sổ" };
        private static readonly string[] WeatherLabels = { "Quang đãng", "Nhiều mây", "Sương mù", "Mưa rào", "Mưa bão" };
        private static readonly string[] DayLengthLabels = { "1 giờ", "2 giờ", "4 giờ", "24 giờ" };
        private static readonly string[] CameraLabels = { "Trong xe", "Trước đầu xe", "Phía sau xe" };
        private static readonly string[] PhotoResolutionLabels = { "Màn hình", "1920×1080", "3840×2160" };
        private static readonly string[] SpeedUnitLabels = { "km/h", "mph" };
        private static readonly string[] HudModeLabels = { "Đầy đủ", "Tối giản", "Ẩn HUD" };
        private static readonly string[] SideMirrorLabels = { "Tắt", "Chỉ trong xe", "Luôn bật" };
        private static readonly string[] FpsCornerLabels = { "Trên phải", "Trên trái", "Dưới phải", "Dưới trái" };
        private static readonly string[] GlassPresetLabels = { "Trong veo", "Pha lê", "Kính mờ", "Blur sâu" };
        private static readonly string[] GlassStyleLabels = { "Pha lê", "Sương sáng", "Khói tối" };

        private static readonly string[] AntiAliasingLabels =
        {
            "Tắt",
            "FXAA",
            "MSAA 2×",
            "MSAA 4×",
            "MSAA 8×",
            "MSAA 4× + FXAA"
        };

        private static AuroraSettingsOverlay instance;
        private static bool isOpen;
        private static float previousTimeScale;
        private static int activeTab;
        private static bool shuttingDown;

        // Live FPS & 1% low telemetry ring buffer
        private const int SampleCapacity = 120;
        private readonly float[] frameTimes = new float[SampleCapacity];
        private readonly float[] sortBuffer = new float[SampleCapacity];
        private int sampleCursor;
        private int sampleCount;
        private float smoothedFps = 60f;
        private float displayFps = 60f;
        private float displayMs = 16.6f;
        private float displayOnePercentLow = 60f;
        private float telemetryRefreshTimer;
        private string cachedFpsSimple = "60 FPS";
        private string cachedFpsDetailed = "60 FPS  ·  16.6 ms  ·  1% 60";
        private static GUIStyle wrappedMutedStyle;

        private Vector2 contentScroll;

        public static bool IsOpen => isOpen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            isOpen = false;
            previousTimeScale = 1f;
            activeTab = 0;
            shuttingDown = false;
            wrappedMutedStyle = null;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterEditorPlayModeCleanup()
        {
            UnityEditor.EditorApplication.playModeStateChanged -= HandleEditorPlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged += HandleEditorPlayModeStateChanged;
            UnityEditor.EditorApplication.delayCall -= CleanupLeakedRuntimeObjectsInEditMode;
            UnityEditor.EditorApplication.delayCall += CleanupLeakedRuntimeObjectsInEditMode;
        }

        private static void HandleEditorPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                shuttingDown = true;
                Close();
            }
            else if (state == UnityEditor.PlayModeStateChange.EnteredEditMode)
            {
                CleanupLeakedRuntimeObjectsInEditMode();
            }
        }

        private static void CleanupLeakedRuntimeObjectsInEditMode()
        {
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;
            isOpen = false;
            AuroraGlassBackdrop.ReleaseResources();
            DestroyAllNonPersistent<AuroraSettingsOverlay>();
            DestroyAllNonPersistent<AuroraGameSettings>();
            DestroyAllNonPersistent<AuroraEnvironmentController>();
            DestroyAllNonPersistent<AuroraGarageStage>();
            DestroyAllNonPersistent<AuroraAudioSystem>();
        }

        private static void DestroyAllNonPersistent<T>() where T : MonoBehaviour
        {
            T[] found = Resources.FindObjectsOfTypeAll<T>();
            for (int i = 0; i < found.Length; i++)
            {
                T item = found[i];
                if (item == null) continue;
                GameObject go = item.gameObject;
                if (go == null || UnityEditor.EditorUtility.IsPersistent(go)) continue;
                DestroyImmediate(go);
            }
        }
#endif

        public static AuroraSettingsOverlay Ensure()
        {
            if (!Application.isPlaying || shuttingDown) return null;

            if (instance == null)
            {
                instance = FindAnyObjectByType<AuroraSettingsOverlay>();
                if (instance == null)
                {
                    var go = new GameObject("Aurora Settings Overlay (Runtime)");
                    DontDestroyOnLoad(go);
                    instance = go.AddComponent<AuroraSettingsOverlay>();
                }
            }
            // Touch settings singleton so engine settings apply on boot
            _ = AuroraGameSettings.Instance;
            return instance;
        }

        public static void Open(int tabIndex = 0)
        {
            if (!Application.isPlaying || shuttingDown) return;
            AuroraPhotoMode.ExitActive();
            if (Ensure() == null || !instance.isActiveAndEnabled) return;
            if (!isOpen)
            {
                FindAnyObjectByType<AuroraIslandCamera>()?.CloseNavigationMap();
                GUIUtility.hotControl = 0;
                previousTimeScale = Time.timeScale;
                Time.timeScale = 0f;
                isOpen = true;
            }
            activeTab = Mathf.Clamp(tabIndex, 0, TabLabels.Length - 1);
            instance.contentScroll = Vector2.zero;
        }

        public static void Close()
        {
            if (!isOpen) return;
            isOpen = false;
            GUIUtility.hotControl = 0;
            Time.timeScale = previousTimeScale;
        }

        public static void Toggle()
        {
            if (isOpen) Close();
            else Open(activeTab);
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                if (Application.isPlaying) Destroy(gameObject);
                else DestroyImmediate(gameObject);
                return;
            }
            instance = this;
            if (Application.isPlaying) DontDestroyOnLoad(gameObject);
            if (Application.isPlaying && !shuttingDown) _ = AuroraGameSettings.Instance;
        }

        private void OnApplicationQuit()
        {
            shuttingDown = true;
            Close();
            if (Application.isPlaying) Destroy(gameObject);
        }

        private void OnDisable()
        {
            if (instance == this) Close();
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                Close();
                instance = null;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying || shuttingDown) return;

            SampleTelemetry();

            // Photo Mode owns Escape. This is checked before the settings toggle so
            // script execution order cannot open Settings on the same frame as exit.
            if (Input.GetKeyDown(KeyCode.Escape) && AuroraPhotoMode.HandleEscape()) return;

            if (Input.GetKeyDown(KeyCode.Escape) && AuroraGameModeController.Current?.IsRaceResultsOpen != true)
            {
                if (isOpen)
                {
                    Close();
                }
                else if (AuroraGameModeController.Current != null && AuroraGameModeController.Current.CloseModeSelectIfOpen())
                {
                    // Closed Mode Select cleanly without opening Settings
                }
                else
                {
                    var island = FindAnyObjectByType<AuroraIslandCamera>();
                    if (island == null || !island.CloseNavigationMap()) Toggle();
                }
            }

            if (Input.GetKeyDown(KeyCode.F3))
            {
                AuroraGameSettings settings = AuroraGameSettings.Instance;
                if (settings != null)
                {
                    settings.ShowFps = !settings.ShowFps;
                    settings.ApplyLightPreference();
                }
            }
        }

        private void SampleTelemetry()
        {
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0004f, 0.25f);
            frameTimes[sampleCursor] = dt;
            sampleCursor = (sampleCursor + 1) % SampleCapacity;
            if (sampleCount < SampleCapacity) sampleCount++;

            float instFps = 1f / dt;
            smoothedFps = Mathf.Lerp(smoothedFps, instFps, 1f - Mathf.Exp(-7f * dt));

            telemetryRefreshTimer += dt;
            if (telemetryRefreshTimer >= 0.14f || sampleCount <= 2)
            {
                telemetryRefreshTimer = 0f;
                float sum = 0f;
                for (int i = 0; i < sampleCount; i++)
                {
                    float v = frameTimes[i];
                    sum += v;
                    sortBuffer[i] = v;
                }
                float avgDt = sum / Mathf.Max(1, sampleCount);
                displayFps = Mathf.Lerp(smoothedFps, 1f / Mathf.Max(0.0004f, avgDt), 0.5f);
                displayMs = avgDt * 1000f;

                Array.Sort(sortBuffer, 0, sampleCount);
                int p99Index = Mathf.Clamp(Mathf.CeilToInt(sampleCount * 0.99f) - 1, 0, sampleCount - 1);
                float worstDt = Mathf.Max(0.0004f, sortBuffer[p99Index]);
                displayOnePercentLow = Mathf.Min(displayFps, 1f / worstDt);

                int roundedFps = Mathf.RoundToInt(displayFps);
                int roundedLow = Mathf.RoundToInt(displayOnePercentLow);
                cachedFpsSimple = $"{roundedFps} FPS";
                cachedFpsDetailed = $"{roundedFps} FPS  ·  {displayMs:0.0} ms  ·  1% {roundedLow}";
            }
        }

        private void OnGUI()
        {
            if (!Application.isPlaying || shuttingDown) return;
            if (AuroraPhotoMode.IsAnyActive) return;

            // Keep GUI.depth at -100 (do NOT reset in finally — Unity reads GUI.depth
            // after OnGUI returns to sort IMGUI draw order across behaviours).
            GUI.depth = -100;

            AuroraGameSettings settings = AuroraGameSettings.Instance;
            if (settings == null) return;
            AuroraLiquidGlass.BeginScaledGui();
            try
            {
                float sw = AuroraLiquidGlass.ScreenW;
                float sh = AuroraLiquidGlass.ScreenH;

                if (isOpen)
                {
                    DrawSettingsModal(settings, sw, sh);
                }
                else if (settings.ShowFps)
                {
                    DrawFpsPill(settings, sw, sh);
                }
            }
            finally
            {
                AuroraLiquidGlass.EndScaledGui();
            }
        }

        private void DrawFpsPill(AuroraGameSettings settings, float sw, float sh)
        {
            bool detailed = settings.ShowDetailedMetrics;
            float pillW = detailed ? 248f : 104f;
            float pillH = 30f;
            const float margin = 14f;

            float x = (settings.FpsCorner == 0 || settings.FpsCorner == 2) ? (sw - pillW - margin) : margin;
            float y = (settings.FpsCorner == 2 || settings.FpsCorner == 3) ? (sh - pillH - margin) : margin;
            Rect pillRect = new Rect(x, y, pillW, pillH);

            AuroraLiquidGlass.DrawGlassPill(pillRect, active: false);

            Color dotColor = displayFps >= 55f
                ? new Color(0.24f, 0.94f, 0.54f, 1f)
                : (displayFps >= 30f ? new Color(1.00f, 0.78f, 0.24f, 1f) : new Color(1.00f, 0.34f, 0.36f, 1f));

            AuroraLiquidGlass.DrawStatusDot(new Rect(pillRect.x + 11f, pillRect.y + (pillH - 9f) * 0.5f, 9f, 9f), dotColor);

            string text = detailed ? cachedFpsDetailed : cachedFpsSimple;

            Rect textRect = new Rect(pillRect.x + 26f, pillRect.y, pillRect.width - 34f, pillH);
            GUIStyle style = AuroraLiquidGlass.BadgeStyle;
            TextAnchor prevAlign = style.alignment;
            style.alignment = TextAnchor.MiddleLeft;
            AuroraLiquidGlass.DrawShadowedLabel(textRect, text, style);
            style.alignment = prevAlign;

            // Clicking the FPS pill opens Settings directly on the UI & FPS tab
            Event e = Event.current;
            if (e != null && e.type == EventType.MouseDown && e.button == 0 && pillRect.Contains(e.mousePosition))
            {
                Open(4);
                e.Use();
            }
        }

        private void DrawSettingsModal(AuroraGameSettings settings, float sw, float sh)
        {
            Rect fullScreen = new Rect(0f, 0f, sw, sh);
            if (Event.current.type == EventType.Repaint)
            {
                Texture backdrop = AuroraGlassBackdrop.SettingsBackdrop;
                Color tint = GUI.color;
                GUI.color = Color.white;
                if (backdrop != null)
                    GUI.DrawTexture(fullScreen, backdrop, ScaleMode.StretchToFill, false);
                GUI.color = tint;
                AuroraLiquidGlass.DrawBackdropDim(fullScreen, backdrop == null ? 1f : .38f);
            }

            float modalW = Mathf.Min(780f, Mathf.Max(312f, sw - 24f));
            float modalH = Mathf.Min(570f, Mathf.Max(260f, sh - 24f));
            modalW = Mathf.Min(modalW, Mathf.Max(260f, sw - 8f));
            modalH = Mathf.Min(modalH, Mathf.Max(220f, sh - 8f));
            Rect modalRect = new Rect((sw - modalW) * 0.5f, (sh - modalH) * 0.5f, modalW, modalH);

            // Close when clicking the dim backdrop outside the modal
            Event e = Event.current;
            if (e != null && e.type == EventType.MouseDown && e.button == 0 && !modalRect.Contains(e.mousePosition))
            {
                Close();
                e.Use();
                return;
            }

            AuroraLiquidGlass.DrawGlassPanel(modalRect, 20f, 1.08f, highlighted: true);

            float pad = modalW < 440f ? 12f : 20f;
            float innerW = Mathf.Max(220f, modalRect.width - pad * 2f);
            bool compact = modalH < 340f;

            // Header
            float closeW = modalW < 420f ? 84f : 108f;
            float headerTop = compact ? 8f : 14f;
            Rect titleRect = new Rect(modalRect.x + pad, modalRect.y + headerTop, Mathf.Max(80f, innerW - closeW - 10f), 24f);
            AuroraLiquidGlass.DrawShadowedLabel(titleRect, "CÀI ĐẶT HỆ THỐNG", AuroraLiquidGlass.TitleStyle);
            if (!compact)
            {
                Rect subtitleRect = new Rect(modalRect.x + pad, modalRect.y + 39f, Mathf.Max(80f, innerW - closeW - 10f), 18f);
                AuroraLiquidGlass.DrawShadowedLabel(subtitleRect, "Đã tạm dừng · Thay đổi được tự động lưu", AuroraLiquidGlass.SubtitleStyle);
            }

            Rect closeBtn = new Rect(modalRect.xMax - pad - closeW, modalRect.y + (compact ? 6f : 16f), closeW, compact ? 28f : 34f);
            if (AuroraLiquidGlass.GlassButton(closeBtn, modalW < 420f ? "Đóng" : "Đóng (Esc)"))
            {
                Close();
                return;
            }

            // Tab bar
            float tabY = compact ? 40f : 66f;
            float tabH = compact ? 30f : 36f;
            Rect tabBar = new Rect(modalRect.x + pad, modalRect.y + tabY, innerW, tabH);
            string[] visibleTabLabels = innerW < 520f ? CompactTabLabels : TabLabels;
            int nextTab = AuroraLiquidGlass.GlassSegmented(tabBar, visibleTabLabels, activeTab);
            if (nextTab != activeTab)
            {
                activeTab = nextTab;
                contentScroll = Vector2.zero;
            }

            float dividerY = tabY + tabH + (compact ? 5f : 8f);
            AuroraLiquidGlass.DrawGlassDivider(new Rect(modalRect.x + pad, modalRect.y + dividerY, innerW, 2f));

            // Scrollable tab content
            float footerH = compact ? 46f : 58f;
            float viewTop = dividerY + (compact ? 6f : 10f);
            Rect viewRect = new Rect(modalRect.x + pad, modalRect.y + viewTop, innerW,
                Mathf.Max(60f, modalRect.height - viewTop - footerH - 8f));
            float contentHeight = EstimateTabContentHeight(activeTab);
            float contentW = contentHeight > viewRect.height ? (viewRect.width - 18f) : viewRect.width;
            Rect contentRect = new Rect(0f, 0f, contentW, Mathf.Max(viewRect.height, contentHeight));

            contentScroll = GUI.BeginScrollView(viewRect, contentScroll, contentRect, false, false);
            bool dirty = false;
            switch (activeTab)
            {
                case 0: dirty = DrawGraphicsTab(settings, contentW); break;
                case 1: dirty = DrawDisplayAndAATab(settings, contentW); break;
                case 2: dirty = DrawWeatherTab(settings, contentW); break;
                case 3: dirty = DrawCameraAndDriveTab(settings, contentW); break;
                case 4: dirty = DrawUiAndFpsTab(settings, contentW); break;
                case 5: dirty = DrawAudioTab(settings, contentW); break;
            }
            GUI.EndScrollView();

            if (dirty)
            {
                settings.ApplyAndSave();
            }

            // Footer
            AuroraLiquidGlass.DrawGlassDivider(new Rect(modalRect.x + pad, modalRect.yMax - footerH - 2f, innerW, 2f));

            float footerBtnH = compact ? 30f : 36f;
            float footerY = modalRect.yMax - footerH + (footerH - footerBtnH) * 0.5f;
            float actionWidth = Mathf.Min(134f, innerW * .30f);
            Rect resetBtn = new Rect(modalRect.x + pad, footerY, Mathf.Min(178f, innerW * .42f), footerBtnH);
            if (AuroraLiquidGlass.GlassButton(resetBtn, modalW < 420f ? "Mặc định" : "Khôi phục mặc định"))
            {
                settings.ResetToDefaults();
            }

            Rect doneBtn = new Rect(modalRect.xMax - pad - actionWidth, footerY, actionWidth, footerBtnH);
            float hintRight = doneBtn.x - 8f;
            var game = AuroraGameModeController.Current;
            if (game != null && !AuroraGameModeController.IsInLobbyOrMenu)
            {
                float lobbyWidth = Mathf.Min(134f, innerW * .24f);
                Rect lobbyBtn = new Rect(doneBtn.x - 8f - lobbyWidth, footerY, lobbyWidth, footerBtnH);
                hintRight = lobbyBtn.x - 8f;
                if (AuroraLiquidGlass.GlassButton(lobbyBtn, "Về sảnh"))
                {
                    Close();
                    game.OpenLobby();
                    return;
                }
            }

            float hintWidth = hintRight - resetBtn.xMax - 8f;
            if (hintWidth >= 170f)
            {
                Rect hintRect = new Rect(resetBtn.xMax + 8f, footerY, hintWidth, footerBtnH);
                GUIStyle muted = AuroraLiquidGlass.MutedStyle;
                TextAnchor prevAlignment = muted.alignment;
                muted.alignment = TextAnchor.MiddleCenter;
                AuroraLiquidGlass.DrawShadowedLabel(hintRect, "Esc đóng · F3 bật/tắt FPS", muted);
                muted.alignment = prevAlignment;
            }

            if (AuroraLiquidGlass.GlassButton(doneBtn, "Hoàn tất", primary: true))
            {
                Close();
            }

            // Swallow remaining pointer/scroll events inside the overlay so scene orbit/controls stay locked
            if (e != null && (e.type == EventType.MouseDown || e.type == EventType.MouseDrag || e.type == EventType.ScrollWheel))
            {
                e.Use();
            }
        }

        private static GUIStyle GetWrappedMutedStyle()
        {
            if (wrappedMutedStyle == null)
            {
                wrappedMutedStyle = new GUIStyle(AuroraLiquidGlass.MutedStyle)
                {
                    wordWrap = true,
                    alignment = TextAnchor.UpperLeft
                };
            }
            return wrappedMutedStyle;
        }

        private static float EstimateTabContentHeight(int tab)
        {
            switch (tab)
            {
                case 0: return 998f;
                case 1: return 534f;
                case 2: return 534f;
                case 3: return 884f;
                case 4: return 724f;
                case 5: return 388f;
                default: return 388f;
            }
        }

        private static bool DrawGraphicsTab(AuroraGameSettings s, float w)
        {
            bool changed = false;
            float y = 4f;

            // Quality preset
            DrawRowHeading(w, ref y, "Chất lượng đồ họa tổng thể");
            int nextPreset = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 32f), QualityLabels, s.QualityPreset, out bool presetClicked);
            if (presetClicked)
            {
                if (nextPreset < 5) s.ApplyQualityPreset(nextPreset);
                else if (nextPreset != s.QualityPreset) { s.QualityPreset = 5; changed = true; }
            }
            y += 42f;

            // Shadow quality
            DrawRowHeading(w, ref y, "Chất lượng bóng đổ");
            int nextShadow = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), ShadowLabels, s.ShadowQuality);
            if (nextShadow != s.ShadowQuality)
            {
                s.ShadowQuality = nextShadow;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 40f;

            // Shadow distance
            float nextShadowDist = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Khoảng cách bóng đổ", s.ShadowDistance, 40f, 360f, $"{Mathf.RoundToInt(s.ShadowDistance)} m");
            if (Mathf.Abs(nextShadowDist - s.ShadowDistance) > 0.25f)
            {
                s.ShadowDistance = Mathf.Round(nextShadowDist);
                s.QualityPreset = 5;
                changed = true;
            }
            y += 54f;

            // Draw distance scale
            float nextDrawScale = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Tầm nhìn vật thể", s.DrawDistanceScale, 0.5f, 1.5f, $"{Mathf.RoundToInt(s.DrawDistanceScale * 100f)}%");
            if (Mathf.Abs(nextDrawScale - s.DrawDistanceScale) > 0.005f)
            {
                s.DrawDistanceScale = Mathf.Round(nextDrawScale * 20f) / 20f;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 54f;

            // Render scale
            float nextRenderScale = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Tỷ lệ phân giải kết xuất (Render Scale)", s.RenderScale, 0.70f, 1.00f, $"{Mathf.RoundToInt(s.RenderScale * 100f)}%");
            if (Mathf.Abs(nextRenderScale - s.RenderScale) > 0.005f)
            {
                s.RenderScale = Mathf.Round(nextRenderScale * 20f) / 20f;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 54f;

            // Terrain detail
            DrawRowHeading(w, ref y, "Chi tiết địa hình");
            int nextTerrain = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), TerrainLabels, s.TerrainDetail);
            if (nextTerrain != s.TerrainDetail)
            {
                s.TerrainDetail = nextTerrain;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 40f;

            DrawRowHeading(w, ref y, "Chi tiết mặt nước");
            int waterDetail = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), WaterDetailLabels, (int)s.WaterDetail);
            if (waterDetail != (int)s.WaterDetail)
            {
                s.WaterDetail = (AuroraGameSettings.WaterDetailMode)waterDetail;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 40f;

            // Reflection quality
            DrawRowHeading(w, ref y, "Chất lượng phản chiếu xe");
            int nextRefl = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), ReflectionLabels, s.ReflectionQuality);
            if (nextRefl != s.ReflectionQuality)
            {
                s.ReflectionQuality = nextRefl;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 40f;

            // Vehicle tire effects
            bool nextTireFx = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 34f), "Vệt lốp, bụi đất & nước bắn", s.VehicleTireEffects);
            if (nextTireFx != s.VehicleTireEffects)
            {
                s.VehicleTireEffects = nextTireFx;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 40f;

            bool nextCharacter = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 34f), "Bám chân & chuyển động nhân vật", s.NaturalCharacterMotion);
            if (nextCharacter != s.NaturalCharacterMotion) { s.NaturalCharacterMotion = nextCharacter; changed = true; }
            y += 42f;
            bool nextFootsteps = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 34f), "Bụi & nước bắn theo bước chân", s.FootstepEffects);
            if (nextFootsteps != s.FootstepEffects) { s.FootstepEffects = nextFootsteps; s.QualityPreset = 5; changed = true; }
            y += 42f;

            // Traffic density
            DrawRowHeading(w, ref y, "Mật độ xe cộ trên đảo");
            int nextTraffic = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), TrafficDensityLabels, s.TrafficDensity);
            if (nextTraffic >= 0 && nextTraffic != s.TrafficDensity)
            {
                s.TrafficDensity = nextTraffic;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 40f;

            DrawRowHeading(w, ref y, "Mật độ người dân trên đảo");
            int density = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), PedestrianDensityLabels, s.PedestrianDensity);
            if (density >= 0 && density != s.PedestrianDensity) { s.PedestrianDensity = density; s.QualityPreset = 5; changed = true; }
            y += 40f;

            DrawRowHeading(w, ref y, "Động vật trên đảo");
            int wildlife = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), WildlifeDensityLabels, s.WildlifeDensity);
            if (wildlife >= 0 && wildlife != s.WildlifeDensity) { s.WildlifeDensity = wildlife; s.QualityPreset = 5; changed = true; }
            y += 40f;

            DrawRowHeading(w, ref y, "Cây xanh & cảnh quan bổ sung");
            int greenery = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), ExtraGreeneryLabels, s.ExtraGreeneryDensity);
            if (greenery >= 0 && greenery != s.ExtraGreeneryDensity) { s.ExtraGreeneryDensity = greenery; s.QualityPreset = 5; changed = true; }
            y += 40f;

            // VSync
            bool nextVsync = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 34f), "Đồng bộ dọc (V-Sync)", s.VSync);
            if (nextVsync != s.VSync) { s.VSync = nextVsync; changed = true; }
            y += 40f;

            // Target FPS
            int fpsIdx = 0;
            for (int i = 0; i < AuroraGameSettings.TargetFpsOptions.Length; i++)
            {
                if (AuroraGameSettings.TargetFpsOptions[i] == s.TargetFps) { fpsIdx = i; break; }
            }
            DrawRowHeading(w, ref y, "Giới hạn tốc độ khung hình (FPS)");
            int nextFpsIdx = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), FpsCapLabels, fpsIdx);
            if (nextFpsIdx != fpsIdx)
            {
                s.TargetFps = AuroraGameSettings.TargetFpsOptions[nextFpsIdx];
                changed = true;
            }
            y += 34f;
            if (s.VSync)
            {
                AuroraLiquidGlass.DrawShadowedLabel(new Rect(6f, y, w - 12f, 20f),
                    "V-Sync đang bật và sẽ ưu tiên tần số quét màn hình thay vì giới hạn FPS.",
                    AuroraLiquidGlass.MutedStyle);
            }
            y += 26f;

            // Display mode
            DrawRowHeading(w, ref y, "Chế độ hiển thị màn hình");
            int nextDisplay = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), DisplayModeLabels, s.DisplayMode);
            if (nextDisplay != s.DisplayMode) { s.DisplayMode = nextDisplay; changed = true; }

            return changed;
        }

        private static bool DrawDisplayAndAATab(AuroraGameSettings s, float w)
        {
            bool changed = false;
            float y = 4f;

            // Anti-aliasing 2x3 clean pill grid so labels never crowd
            DrawRowHeading(w, ref y, "Khử răng cưa (Anti-Aliasing)");
            const float gap = 8f;
            float btnW = (w - gap * 2f) / 3f;
            int currentAA = (int)s.AntiAliasing;
            for (int i = 0; i < AntiAliasingLabels.Length; i++)
            {
                int col = i % 3;
                int row = i / 3;
                Rect r = new Rect(col * (btnW + gap), y + row * 38f, btnW, 32f);
                if (AuroraLiquidGlass.GlassButton(r, AntiAliasingLabels[i], active: currentAA == i))
                {
                    if (currentAA != i)
                    {
                        s.AntiAliasing = (AuroraGameSettings.AntiAliasingMode)i;
                        s.QualityPreset = 5;
                        changed = true;
                    }
                }
            }
            y += 80f;

            // Live AA pipeline status badge
            int msaa = AuroraGameSettings.GetMsaaSamples(s.AntiAliasing);
            bool fxaa = AuroraGameSettings.UsesFxaa(s.AntiAliasing);
            string aaSummary = $"Đang hoạt động: MSAA {(msaa > 0 ? msaa + "×" : "Tắt")}  ·  FXAA {(fxaa ? "Bật" : "Tắt")}";
            Rect aaStatusRect = new Rect(0f, y, w, 28f);
            AuroraLiquidGlass.DrawGlassPill(aaStatusRect, active: msaa > 0 || fxaa);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(12f, y, w - 24f, 28f), aaSummary, AuroraLiquidGlass.MutedStyle);
            y += 38f;

            AuroraLiquidGlass.DrawGlassDivider(new Rect(0f, y, w, 2f));
            y += 10f;

            bool nextBloom = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 34f), "Hiệu ứng quầng sáng (Bloom)", s.BloomEnabled);
            if (nextBloom != s.BloomEnabled) { s.BloomEnabled = nextBloom; s.QualityPreset = 5; changed = true; }
            y += 42f;

            AuroraLiquidGlass.DrawShadowedLabel(new Rect(0f, y, w, 24f), "Bóng tiếp xúc & chiều sâu (SSAO)", AuroraLiquidGlass.MutedStyle);
            y += 26f;
            int nextAo = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 30f), OcclusionLabels, s.AmbientOcclusionQuality);
            if (nextAo != s.AmbientOcclusionQuality) { s.AmbientOcclusionQuality = nextAo; s.QualityPreset = 5; changed = true; }
            y += 40f;

            float nextSharpen = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Độ sắc nét hình ảnh (Sharpen)", s.SharpenStrength, 0f, 1f, $"{Mathf.RoundToInt(s.SharpenStrength * 100f)}%");
            if (Mathf.Abs(nextSharpen - s.SharpenStrength) > 0.005f)
            {
                s.SharpenStrength = Mathf.Round(nextSharpen * 20f) / 20f;
                s.QualityPreset = 5;
                changed = true;
            }
            y += 54f;

            // Brightness
            float nextBright = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Độ sáng / Phơi sáng (Sáng - Tối)", s.Brightness, 0.55f, 1.55f, $"{Mathf.RoundToInt(s.Brightness * 100f)}%");
            if (Mathf.Abs(nextBright - s.Brightness) > 0.004f) { s.Brightness = nextBright; changed = true; }
            y += 56f;

            // Contrast
            float nextContrast = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Độ tương phản", s.Contrast, 0.75f, 1.35f, $"{Mathf.RoundToInt(s.Contrast * 100f)}%");
            if (Mathf.Abs(nextContrast - s.Contrast) > 0.004f) { s.Contrast = nextContrast; changed = true; }
            y += 56f;

            // Saturation
            float nextSat = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Độ bão hòa màu sắc", s.Saturation, 0.65f, 1.35f, $"{Mathf.RoundToInt(s.Saturation * 100f)}%");
            if (Mathf.Abs(nextSat - s.Saturation) > 0.004f) { s.Saturation = nextSat; changed = true; }
            y += 58f;

            if (AuroraLiquidGlass.GlassButton(new Rect(0f, y, 220f, 32f), "Đặt lại màu sắc chuẩn (100%)"))
            {
                s.Brightness = 1f;
                s.Contrast = 1f;
                s.Saturation = 1f;
                changed = true;
            }

            return changed;
        }

        private static bool DrawWeatherTab(AuroraGameSettings s, float w)
        {
            bool changed = false;
            float y = 4f;

            DrawRowHeading(w, ref y, "Thời tiết trên đảo Aurora");
            int nextWeather = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 34f), WeatherLabels, (int)s.Weather);
            if (nextWeather != (int)s.Weather)
            {
                s.Weather = (AuroraGameSettings.WeatherMode)nextWeather;
                changed = true;
            }
            y += 46f;

            DrawRowHeading(w, ref y, "Chọn nhanh thời điểm trong ngày");
            const float gap = 8f;
            float btnW = (w - gap * 3f) / 4f;
            if (AuroraLiquidGlass.GlassButton(new Rect(0f, y, btnW, 34f), "Bình minh", active: IsNearHour(s.TimeOfDayHours, 6.5f)))
                s.SetTimePreset(AuroraGameSettings.TimePreset.Dawn);
            if (AuroraLiquidGlass.GlassButton(new Rect(btnW + gap, y, btnW, 34f), "Ban ngày", active: IsNearHour(s.TimeOfDayHours, 11.5f)))
                s.SetTimePreset(AuroraGameSettings.TimePreset.Day);
            if (AuroraLiquidGlass.GlassButton(new Rect((btnW + gap) * 2f, y, btnW, 34f), "Hoàng hôn", active: IsNearHour(s.TimeOfDayHours, 17.75f)))
                s.SetTimePreset(AuroraGameSettings.TimePreset.Sunset);
            if (AuroraLiquidGlass.GlassButton(new Rect((btnW + gap) * 3f, y, btnW, 34f), "Ban đêm", active: IsNearHour(s.TimeOfDayHours, 22.0f)))
                s.SetTimePreset(AuroraGameSettings.TimePreset.Night);
            y += 48f;

            float nextHours = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Giờ trong ngày (00:00 – 23:59)", s.TimeOfDayHours, 0f, 24f - 1f / 60f,
                AuroraGameSettings.FormatTimeHours(s.TimeOfDayHours));
            if (Mathf.Abs(nextHours - s.TimeOfDayHours) > 0.02f)
            {
                s.TimeOfDayHours = nextHours;
                changed = true;
            }
            y += 58f;

            bool nextCycle = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Chu kỳ ngày đêm tự động", s.DynamicTimeCycle);
            if (nextCycle != s.DynamicTimeCycle) { s.DynamicTimeCycle = nextCycle; changed = true; }
            y += 44f;

            DrawRowHeading(w, ref y, "Thời gian thực cho một ngày trong game");
            int nextDayLength = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 34f), DayLengthLabels, s.DayLengthIndex);
            if (nextDayLength >= 0 && nextDayLength != s.DayLengthIndex) { s.DayLengthIndex = nextDayLength; changed = true; }
            y += 42f;

            bool flashes = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Ánh chớp khi có giông", s.WeatherFlashes);
            if (flashes != s.WeatherFlashes) { s.WeatherFlashes = flashes; changed = true; }
            y += 42f;

            bool windshield = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Hạt mưa trên kính lái", s.WindshieldRain);
            if (windshield != s.WindshieldRain) { s.WindshieldRain = windshield; changed = true; }
            y += 42f;

            bool autoLights = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Tự động bật đèn xe khi trời tối hoặc mưa", s.AutoHeadlights);
            if (autoLights != s.AutoHeadlights) { s.AutoHeadlights = autoLights; changed = true; }
            y += 44f;

            // Atmospheric info card
            AuroraLiquidGlass.DrawGlassPanel(new Rect(0f, y, w, 80f), 12f, 0.85f);
            AuroraEnvironmentController environment = AuroraEnvironmentController.Current;
            float gripPct = (environment != null ? environment.WetGripMultiplier : 1f) * 100f;
            bool autoLightOn = environment != null && environment.ShouldAutoHeadlights;
            string line1 = $"Điều kiện hiện tại: {AuroraGameSettings.GetWeatherDisplayName(s.Weather)} · {AuroraGameSettings.FormatTimeHours(s.TimeOfDayHours)}";
            string line2 = $"Độ bám mặt đường: {gripPct:0}%  ·  Đèn pha & đèn đường: {(autoLightOn ? "Tự động Bật" : "Ban ngày")}";
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(14f, y + 10f, w - 28f, 22f), line1, AuroraLiquidGlass.HeaderStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(14f, y + 36f, w - 28f, 38f), line2, GetWrappedMutedStyle());

            return changed;
        }

        private static bool DrawCameraAndDriveTab(AuroraGameSettings s, float w)
        {
            bool changed = false;
            float y = 4f;

            DrawRowHeading(w, ref y, "Góc nhìn camera khi lái xe (Phím C)");
            int nextCam = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 34f), CameraLabels, (int)s.DriveCamera);
            if (nextCam != (int)s.DriveCamera)
            {
                s.DriveCamera = (AuroraGameSettings.CameraMode)nextCam;
                changed = true;
            }
            y += 46f;

            float nextFov = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Góc nhìn rộng (FOV)", s.DriveFov, 52f, 84f, $"{Mathf.RoundToInt(s.DriveFov)}°");
            if (Mathf.Abs(nextFov - s.DriveFov) > 0.2f) { s.DriveFov = Mathf.Round(nextFov); changed = true; }
            y += 56f;

            DrawRowHeading(w, ref y, "Đơn vị tốc độ");
            int nextUnit = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, Mathf.Min(260f, w), 32f), SpeedUnitLabels, s.UseMph ? 1 : 0);
            if ((nextUnit == 1) != s.UseMph) { s.UseMph = nextUnit == 1; changed = true; }
            y += 44f;

            float nextSteer = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Độ nhạy đánh lái", s.SteerSensitivity, 0.5f, 1.6f, $"{Mathf.RoundToInt(s.SteerSensitivity * 100f)}%");
            if (Mathf.Abs(nextSteer - s.SteerSensitivity) > 0.008f)
            {
                s.SteerSensitivity = Mathf.Round(nextSteer * 20f) / 20f;
                changed = true;
            }
            y += 56f;

            float nextWalk = AuroraLiquidGlass.GlassSlider(new Rect(0f, y, w, 48f), "Độ nhạy camera đi bộ",
                s.WalkCameraSensitivity, .5f, 2f, $"{Mathf.RoundToInt(s.WalkCameraSensitivity * 100f)}%");
            if (Mathf.Abs(nextWalk - s.WalkCameraSensitivity) > .008f)
            {
                s.WalkCameraSensitivity = Mathf.Round(nextWalk * 20f) / 20f;
                changed = true;
            }
            y += 56f;

            bool nextWalkLook = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Xoay camera khi rê chuột lúc đi bộ", s.WalkFreeMouseLook);
            if (nextWalkLook != s.WalkFreeMouseLook) { s.WalkFreeMouseLook = nextWalkLook; changed = true; }
            y += 42f;

            bool nextAbs = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Chống bó cứng phanh (ABS)", s.AbsEnabled);
            if (nextAbs != s.AbsEnabled) { s.AbsEnabled = nextAbs; changed = true; }
            y += 42f;

            bool nextTc = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Kiểm soát lực kéo (TCS) & cân bằng (ESP)", s.TractionControl);
            if (nextTc != s.TractionControl) { s.TractionControl = nextTc; changed = true; }
            y += 42f;

            bool nextAutoCenter = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Tự căn giữa camera sau khi xoay chuột", s.AutoCenterCamera);
            if (nextAutoCenter != s.AutoCenterCamera) { s.AutoCenterCamera = nextAutoCenter; changed = true; }
            y += 42f;

            bool reverseOrbit = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Đảo chiều kéo ngang khi xoay quanh xe", s.ReverseVehicleOrbitHorizontal);
            if (reverseOrbit != s.ReverseVehicleOrbitHorizontal) { s.ReverseVehicleOrbitHorizontal = reverseOrbit; changed = true; }
            y += 42f;

            bool nextHeadMotion = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Chuyển động đầu theo lực G trong xe", s.CockpitHeadMotion);
            if (nextHeadMotion != s.CockpitHeadMotion) { s.CockpitHeadMotion = nextHeadMotion; changed = true; }
            y += 42f;

            bool nextShake = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Rung camera cảm giác tốc độ cao", s.CameraShake);
            if (nextShake != s.CameraShake) { s.CameraShake = nextShake; changed = true; }
            y += 44f;

            AuroraLiquidGlass.DrawGlassDivider(new Rect(0f, y, w, 2f));
            y += 12f;
            DrawRowHeading(w, ref y, "Flycam chụp ảnh (P trong chế độ Tự do)");
            int nextPhotoResolution = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 32f), PhotoResolutionLabels, (int)s.PhotoResolution);
            if (nextPhotoResolution != (int)s.PhotoResolution)
            {
                s.PhotoResolution = (AuroraGameSettings.PhotoCaptureResolution)nextPhotoResolution;
                changed = true;
            }
            y += 44f;

            float nextPhotoSensitivity = AuroraLiquidGlass.GlassSlider(new Rect(0f, y, w, 48f),
                "Độ nhạy camera chụp ảnh", s.PhotoCameraSensitivity, .25f, 3f,
                $"{Mathf.RoundToInt(s.PhotoCameraSensitivity * 100f)}%");
            if (Mathf.Abs(nextPhotoSensitivity - s.PhotoCameraSensitivity) > .01f)
            {
                s.PhotoCameraSensitivity = Mathf.Round(nextPhotoSensitivity * 20f) / 20f;
                changed = true;
            }
            y += 54f;
            float nextFlightSpeed = AuroraLiquidGlass.GlassSlider(new Rect(0f, y, w, 48f),
                "Tốc độ bay flycam", s.PhotoFlightSpeed, 1f, 30f, $"{Mathf.RoundToInt(s.PhotoFlightSpeed)} m/s");
            if (Mathf.Abs(nextFlightSpeed - s.PhotoFlightSpeed) > .1f)
            {
                s.PhotoFlightSpeed = Mathf.Round(nextFlightSpeed);
                changed = true;
            }
            y += 54f;
            bool nextPhotoInvert = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f),
                "Đảo trục Y khi nhìn trong chế độ chụp ảnh", s.PhotoInvertY);
            if (nextPhotoInvert != s.PhotoInvertY) { s.PhotoInvertY = nextPhotoInvert; changed = true; }
            y += 42f;
            bool nextPhotoGrid = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f),
                "Hiển thị lưới bố cục 3×3", s.PhotoCompositionGrid);
            if (nextPhotoGrid != s.PhotoCompositionGrid) { s.PhotoCompositionGrid = nextPhotoGrid; changed = true; }

            return changed;
        }

        private static bool DrawUiAndFpsTab(AuroraGameSettings s, float w)
        {
            bool changed = false;
            float y = 4f;

            DrawRowHeading(w, ref y, "Chế độ hiển thị HUD khi lái");
            int nextHudMode = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 32f), HudModeLabels, (int)s.HudMode);
            if (nextHudMode != (int)s.HudMode) { s.HudMode = (AuroraGameSettings.HudDisplayMode)nextHudMode; changed = true; }
            y += 42f;

            DrawRowHeading(w, ref y, "Gương chiếu hậu");
            int nextMirrors = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 32f), SideMirrorLabels, (int)s.SideMirrorMode);
            if (nextMirrors != (int)s.SideMirrorMode) { s.SideMirrorMode = (AuroraGameSettings.SideMirrorDisplayMode)nextMirrors; changed = true; }
            y += 42f;

            bool nextMinimapRotate = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Bản đồ nhỏ xoay theo hướng xe", s.MinimapRotateWithCar);
            if (nextMinimapRotate != s.MinimapRotateWithCar) { s.MinimapRotateWithCar = nextMinimapRotate; changed = true; }
            y += 42f;

            DrawRowHeading(w, ref y, "Hiệu ứng kính lỏng (Trong suốt → Blur)");
            int activePreset = -1;
            if (s.GlassTransparency >= 0.90f && s.GlassBlur <= 0.08f) activePreset = 0;
            else if (Mathf.Abs(s.GlassTransparency - 0.82f) < 0.06f && Mathf.Abs(s.GlassBlur - 0.48f) < 0.08f) activePreset = 1;
            else if (Mathf.Abs(s.GlassTransparency - 0.72f) < 0.07f && Mathf.Abs(s.GlassBlur - 0.68f) < 0.12f) activePreset = 2;
            else if (s.GlassBlur >= 0.90f) activePreset = 3;

            int nextPreset = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 32f), GlassPresetLabels, activePreset);
            if (nextPreset != activePreset && nextPreset >= 0)
            {
                switch (nextPreset)
                {
                    case 0: s.GlassTransparency = 0.94f; s.GlassBlur = 0.00f; break;
                    case 1: s.GlassTransparency = 0.82f; s.GlassBlur = 0.48f; break;
                    case 2: s.GlassTransparency = 0.72f; s.GlassBlur = 0.68f; break;
                    case 3: s.GlassTransparency = 0.64f; s.GlassBlur = 1.00f; break;
                }
                changed = true;
            }
            y += 44f;

            float nextTrans = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Độ trong suốt kính", s.GlassTransparency, 0f, 1f, $"{Mathf.RoundToInt(s.GlassTransparency * 100f)}%");
            if (Mathf.Abs(nextTrans - s.GlassTransparency) > 0.005f) { s.GlassTransparency = nextTrans; changed = true; }
            y += 54f;

            float nextBlur = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Độ mờ nền kính (Blur)", s.GlassBlur, 0f, 1f, $"{Mathf.RoundToInt(s.GlassBlur * 100f)}%");
            if (Mathf.Abs(nextBlur - s.GlassBlur) > 0.005f) { s.GlassBlur = nextBlur; changed = true; }
            y += 54f;

            DrawRowHeading(w, ref y, "Tông màu kính");
            int nextStyle = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, Mathf.Min(360f, w), 32f), GlassStyleLabels, s.GlassStyle);
            if (nextStyle != s.GlassStyle) { s.GlassStyle = nextStyle; changed = true; }
            y += 46f;

            float nextScale = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), "Tỷ lệ kích thước giao diện (UI Scale)", s.UiScale, 0.85f, 1.25f, $"{Mathf.RoundToInt(s.UiScale * 100f)}%");
            if (Mathf.Abs(nextScale - s.UiScale) > 0.005f)
            {
                s.UiScale = Mathf.Round(nextScale * 20f) / 20f;
                changed = true;
            }
            y += 56f;

            bool nextShowFps = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Hiển thị bộ đếm FPS nổi (Phím F3)", s.ShowFps);
            if (nextShowFps != s.ShowFps) { s.ShowFps = nextShowFps; changed = true; }
            y += 42f;

            bool nextDetail = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Hiển thị chỉ số chi tiết (ms & 1% Low)", s.ShowDetailedMetrics);
            if (nextDetail != s.ShowDetailedMetrics) { s.ShowDetailedMetrics = nextDetail; changed = true; }
            y += 44f;

            DrawRowHeading(w, ref y, "Vị trí góc hiển thị FPS");
            int nextCorner = AuroraLiquidGlass.GlassSegmented(new Rect(0f, y, w, 32f), FpsCornerLabels, s.FpsCorner);
            if (nextCorner != s.FpsCorner) { s.FpsCorner = nextCorner; changed = true; }
            y += 46f;

            bool nextHints = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Hiển thị gợi ý phím điều khiển", s.ShowControlHints);
            if (nextHints != s.ShowControlHints) { s.ShowControlHints = nextHints; changed = true; }
            y += 42f;

            bool nextCompass = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Hiển thị la bàn & tên khu vực đảo", s.ShowCompass);
            if (nextCompass != s.ShowCompass) { s.ShowCompass = nextCompass; changed = true; }

            return changed;
        }

        private static bool DrawAudioTab(AuroraGameSettings s, float w)
        {
            bool changed = false;
            float y = 4f;

            changed |= DrawAudioSlider(w, ref y, "Âm lượng tổng", s.MasterVolume, value => s.MasterVolume = value, isMaster: true);
            changed |= DrawAudioSlider(w, ref y, "Nhạc", s.MusicVolume, value => s.MusicVolume = value, isMaster: false);
            changed |= DrawAudioSlider(w, ref y, "Hiệu ứng", s.EffectsVolume, value => s.EffectsVolume = value, isMaster: false);
            changed |= DrawAudioSlider(w, ref y, "Động cơ", s.EngineVolume, value => s.EngineVolume = value, isMaster: false);
            changed |= DrawAudioSlider(w, ref y, "Môi trường", s.AmbienceVolume, value => s.AmbienceVolume = value, isMaster: false);

            bool nextMuffle = AuroraLiquidGlass.GlassToggle(new Rect(0f, y, w, 36f), "Cách âm khoang lái khi nhìn trong xe", s.CabinAudioMuffling);
            if (nextMuffle != s.CabinAudioMuffling) { s.CabinAudioMuffling = nextMuffle; changed = true; }
            y += 42f;

            AuroraLiquidGlass.DrawGlassPanel(new Rect(0f, y + 2f, w, 54f), 12f, 0.85f);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(13f, y + 10f, w - 26f, 42f),
                "Âm thanh được tổng hợp trực tiếp trong trò chơi; kéo thanh trượt để nghe mức âm lượng mẫu và tự động lưu.",
                GetWrappedMutedStyle());
            return changed;
        }

        private static bool DrawAudioSlider(float w, ref float y, string label, float current, Action<float> apply, bool isMaster)
        {
            float requested = AuroraLiquidGlass.GlassSlider(
                new Rect(0f, y, w, 48f), label, current, 0f, 1f, GetAudioVolumeLabel(current));
            y += 54f;
            if (!TryGetAudioSliderChange(current, requested, out float next)) return false;
            apply(next);
            AuroraAudioSystem.Current?.PlayAudioPreviewBlip(isMaster ? 1f : next);
            return true;
        }

        private static bool TryGetAudioSliderChange(float current, float requested, out float next)
        {
            next = Mathf.Clamp01(requested);
            // GlassSlider returns its input unchanged until interaction; an epsilon loses endpoint changes.
            return next != current;
        }

        private static string GetAudioVolumeLabel(float volume)
        {
            volume = Mathf.Clamp01(volume);
            int percent = Mathf.RoundToInt(volume * 100f);
            if (volume > 0f && percent == 0) return "<1%";
            if (volume < 1f && percent == 100) return ">99%";
            return $"{percent}%";
        }

        private static void DrawRowHeading(float w, ref float y, string text)
        {
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(6f, y, w - 12f, 20f), text, AuroraLiquidGlass.HeaderStyle);
            y += 23f;
        }

        private static bool IsNearHour(float hours, float target)
        {
            float diff = Mathf.Abs(Mathf.DeltaAngle(hours * 15f, target * 15f)) / 15f;
            return diff < 0.75f;
        }
    }
}
