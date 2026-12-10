using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraNavigationHud
    {
        private static readonly Color Panel = new Color32(14, 29, 42, 255);
        private static readonly Color Sea = new Color32(16, 38, 53, 255);
        private static readonly Color RouteColor = new Color32(255, 200, 110, 255);
        private static readonly Color Cyan = new Color32(146, 226, 217, 255);
        private static readonly Color Ink = new Color32(229, 242, 241, 255);
        private static readonly Color Muted = new Color32(157, 185, 192, 255);
        private const string LandmarkTourBestTimePrefKey = "Aurora.BestLandmarkTourSeconds";

        private readonly struct TourStop
        {
            public readonly string Label, Picture;
            public readonly Vector2 Point;

            public TourStop(string label, string picture, float x, float z)
            {
                Label = label;
                Picture = picture;
                Point = new Vector2(x, z);
            }
        }

        // A fixed, optional four-stop driving challenge. Each leg is routed over the existing Aurora road graph.
        private static readonly TourStop[] LandmarkTourStops =
        {
            new TourStop("Bến cảng", "Harbour", 4290f, -226f),
            new TourStop("Sân bay Aurora", "Airport", 1776f, -2530f),
            new TourStop("Trường đua Aurora", "Circuit", 690f, -4370f),
            new TourStop("Sân vận động Tây Vịnh", "Stadium", -2910f, 250f)
        };
        private static AuroraNavigationHud currentInstance;

        private readonly struct Place
        {
            public readonly string Label, Picture;
            public readonly Vector2 Point;
            public readonly bool LabelLeft;

            public Place(string label, string picture, float x, float z, bool labelLeft = false)
            {
                Label = label;
                Picture = picture;
                Point = new Vector2(x, z);
                LabelLeft = labelLeft;
            }
        }

        private static readonly Place[] Places =
        {
            new Place("Đèo Rừng Thông", "Pass", 552f, 4862f),
            new Place("Phố ven vịnh", "Town", 2620f, -210f, true),
            new Place("Bến cảng", "Harbour", 4290f, -226f),
            new Place("Trường đua Aurora", "Circuit", 690f, -4370f),
            new Place("Khu đô thị Trường đua", "Circuit", -135f, -3940f, true),
            new Place("Sân vận động Tây Vịnh", "Stadium", -2910f, 250f, true),
            new Place("Khu dân cư Tây Vịnh", "Stadium", -2990f, -170f),
            new Place("Sân bay Aurora", "Airport", 1776f, -2530f),
        };

        private readonly struct MapView
        {
            public readonly Rect Frame;
            public readonly Vector2 Center;
            public readonly float Scale;

            public MapView(Rect frame, Vector2 center, float scale)
            {
                Frame = frame;
                Center = center;
                Scale = scale;
            }

            public Vector2 ToGui(Vector2 point) => Frame.center + new Vector2(point.x - Center.x, Center.y - point.y) * Scale;

            public Vector2 ToWorld(Vector2 gui) => Center + new Vector2(gui.x - Frame.center.x, Frame.center.y - gui.y) / Scale;
        }

        private readonly Texture2D atlas = Resources.Load<Texture2D>("AuroraMap/Atlas");
        private readonly Dictionary<string, Texture2D> illustrations = new Dictionary<string, Texture2D>();
        private readonly AuroraNavigationMap navigation;
        private GUIStyle title, label, muted, wrappedMuted, routeLabel, badge, mapLabel;
        private GUIStyle tourResultStyle;
        private GUIContent[] placeLabelContents;
        private Vector2[] placeLabelSizes;
        private int cachedMinimapDistKey = int.MinValue;
        private string cachedMinimapDistText = string.Empty;
        private int cachedSidebarDistKey = int.MinValue;
        private string cachedSidebarDistText = string.Empty;
        private Vector2 overviewCenter;
        private float overviewZoom = 1f;
        private float warningUntil;
        private int selectedPlace = -1;
        private int mapControl;
        private Vector2 pressPoint, pressCenter;
        private bool panning;
        private bool landmarkTourActive;
        private bool landmarkTourCompleted;
        private bool hadDestinationBeforeTour;
        private bool landmarkTourWasRecord;
        private int landmarkTourStop;
        private int placeBeforeTour = -1;
        private Vector2 destinationBeforeTour;
        private float landmarkTourElapsed;
        private float landmarkTourFinishTime;
        private float landmarkTourBestTime;
        private Vector2 lastVehiclePosition;
        private Transform lastVehicle;

#if !AURORA_NAVIGATION_AUDIT_STANDALONE
        private static readonly int RectParamsId = Shader.PropertyToID("_RectParams");
        private static readonly int MapCenterId = Shader.PropertyToID("_MapCenter");
        private static readonly int AtlasBoundsId = Shader.PropertyToID("_AtlasBounds");
        private static readonly int SeaColorId = Shader.PropertyToID("_SeaColor");
        private static readonly int LineSegId = Shader.PropertyToID("_LineSeg");
        private static readonly int LineBoxId = Shader.PropertyToID("_LineBox");
        private static readonly int LineColorId = Shader.PropertyToID("_LineColor");
        private static Material minimapMaterial;
        private static bool minimapShaderChecked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void RegisterResourceReset()
        {
            ReleaseSharedResources();
            Application.quitting -= ReleaseSharedResources;
            Application.quitting += ReleaseSharedResources;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterEditorResourceReset()
        {
            UnityEditor.EditorApplication.playModeStateChanged -= HandlePlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
        }

        private static void HandlePlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode ||
                state == UnityEditor.PlayModeStateChange.EnteredEditMode)
            {
                ReleaseSharedResources();
            }
        }
#endif

        internal static void ReleaseSharedResources()
        {
            if (minimapMaterial != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(minimapMaterial);
                else UnityEngine.Object.DestroyImmediate(minimapMaterial);
                minimapMaterial = null;
            }
            minimapShaderChecked = false;
        }

        private static Material EnsureMinimapMaterial()
        {
            if (minimapMaterial != null) return minimapMaterial;
            if (minimapShaderChecked) return null;
            minimapShaderChecked = true;
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return null;
            Shader shader = Resources.Load<Shader>("Shaders/AuroraMinimapUI");
            if (shader == null) shader = Shader.Find("Aurora/MinimapUI");
            if (shader != null && shader.isSupported)
            {
                minimapMaterial = new Material(shader)
                {
                    name = "Aurora Minimap UI Material",
                    hideFlags = HideFlags.DontSave
                };
            }
            return minimapMaterial;
        }
#else
        internal static void ReleaseSharedResources() { }
#endif

        private bool OverviewMoved
        {
            get
            {
                if (IsRestrictedModeActive(out AuroraPlayMode mode))
                {
                    RaceMapHome(mode, out Vector2 homeCenter, out float homeZoom);
                    return Mathf.Abs(overviewZoom - homeZoom) > 0.05f ||
                           (overviewCenter - homeCenter).sqrMagnitude > 16f;
                }
                return overviewZoom > 1.01f ||
                       (overviewCenter - AuroraNavigationMap.AtlasBounds.center).sqrMagnitude > 1f;
            }
        }

        public AuroraNavigationHud()
        {
            currentInstance = this;
            landmarkTourBestTime = Mathf.Max(0f, PlayerPrefs.GetFloat(LandmarkTourBestTimePrefKey, 0f));
            TextAsset graph = Resources.Load<TextAsset>("AuroraMap/Roads");
            if (graph == null) return;
            try
            {
                navigation = new AuroraNavigationMap(graph);
            }
            catch (InvalidDataException error)
            {
                Debug.LogWarning("Aurora navigation graph could not be loaded: " + error.Message);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTourInstance()
        {
            currentInstance = null;
        }

        internal static void CancelLandmarkTourForModeTransition(Transform vehicle)
        {
            AuroraNavigationHud hud = currentInstance;
            if (hud == null) return;
            Vector2 car = vehicle != null ? Flat(vehicle.position) : hud.lastVehiclePosition;
            if (hud.landmarkTourActive) hud.CancelLandmarkTour(car);
            else if (hud.landmarkTourCompleted)
            {
                hud.landmarkTourCompleted = false;
                hud.hadDestinationBeforeTour = false;
            }
        }

        private static bool IsRestrictedModeActive(out AuroraPlayMode activeMode)
        {
            AuroraGameModeController ctrl = AuroraGameModeController.Current;
            if (ctrl != null && AuroraGameModeController.IsRestrictedMode)
            {
                activeMode = ctrl.Mode;
                return true;
            }
            activeMode = AuroraPlayMode.FreeRoam;
            return false;
        }

        public void UpdatePosition(Transform car)
        {
            currentInstance = this;
            if (car != null)
            {
                lastVehicle = car;
                lastVehiclePosition = Flat(car.position);
            }
            if (IsRestrictedModeActive(out _))
            {
                Vector2 position = car != null ? Flat(car.position) : lastVehiclePosition;
                if (landmarkTourActive) CancelLandmarkTour(position);
                if (landmarkTourCompleted)
                {
                    landmarkTourCompleted = false;
                    hadDestinationBeforeTour = false;
                }
                if (navigation != null && navigation.HasDestination)
                {
                    navigation.Clear();
                    selectedPlace = -1;
                }
                return;
            }
            if (landmarkTourActive && (car == null || car.GetComponentInParent<TeslaRoadster.Vehicle.RoadsterIslandDrive>() == null))
            {
                CancelLandmarkTour(lastVehiclePosition);
                return;
            }
            if (navigation != null)
            {
                navigation.UpdatePosition(Flat(car.position), Flat(car.forward), true);
                if (!navigation.HasDestination) selectedPlace = -1;
                if (landmarkTourActive)
                {
                    TeslaRoadster.Vehicle.RoadsterIslandDrive vehicle = car.GetComponentInParent<TeslaRoadster.Vehicle.RoadsterIslandDrive>();
                    if (vehicle != null && vehicle.SpeedKmh > 1f) landmarkTourElapsed += Time.deltaTime;
                    if (navigation.Arrived) AdvanceLandmarkTour(Flat(car.position));
                }
            }
        }

        public void OpenOverview()
        {
            ReleasePointer();
            warningUntil = 0f;
            if (IsRestrictedModeActive(out AuroraPlayMode mode))
            {
                if (navigation != null && navigation.HasDestination)
                {
                    navigation.Clear();
                    selectedPlace = -1;
                }
                RaceMapHome(mode, out overviewCenter, out overviewZoom);
                return;
            }
            overviewCenter = AuroraNavigationMap.AtlasBounds.center;
            overviewZoom = 1f;
        }

        private static void RaceMapHome(AuroraPlayMode mode, out Vector2 center, out float zoom)
        {
            (center, zoom) = mode switch
            {
                AuroraPlayMode.RaceCircuit => (new Vector2(690f, -5100f), 5f),
                AuroraPlayMode.RaceDirtPass => (new Vector2(-420f, 4660f), 4.2f),
                _ => (new Vector2(2510f, -47.5f), 12f)
            };
        }

        public bool DrawMinimap(Rect panel, Transform car, float speed)
        {
            ReleasePointer();
            EnsureStyles();
            if (Event.current.type == EventType.Repaint)
            {
                AuroraLiquidGlass.DrawGlassPanel(panel, 17f, 1.08f, highlighted: true);
                bool restricted = IsRestrictedModeActive(out AuroraPlayMode activeMode);
                AuroraRaceSession race = restricted ? AuroraGameModeController.Current.ActiveRace : null;
                string distance = string.Empty;
                int turnIcon = 0;
                string guidance;
                if (restricted)
                {
                    guidance = RaceGuidance(race, car, speed);
                    turnIcon = guidance == "Rẽ trái" ? -1 : guidance == "Rẽ phải" ? 1 : guidance == "Quay đầu" ? 2 : 0;
                    if (race != null && !race.Finished)
                    {
                        distance = FormatCachedDistance(race.RemainingDistance, ref cachedMinimapDistKey, ref cachedMinimapDistText);
                    }
                }
                else
                {
                    guidance = Guidance(out distance, out turnIcon);
                }

                var key = new Rect(panel.xMax - 36f, panel.y + 6f, 26f, 22f);
                AuroraLiquidGlass.DrawGlassWell(key, 6f);
                GUI.Label(key, "M", badge);
                float summaryRight = key.xMin - 8f;
                if (!string.IsNullOrEmpty(distance))
                {
                    var distancePill = new Rect(summaryRight - 62f, key.y, 62f, key.height);
                    AuroraLiquidGlass.DrawGlassWell(distancePill, 11f);
                    GUI.Label(distancePill, distance, badge);
                    summaryRight = distancePill.xMin - 8f;
                }
                float summaryLeft = panel.x + 12f;
#if !AURORA_NAVIGATION_AUDIT_STANDALONE
                if (turnIcon != 0)
                {
                    AuroraDashboardIcons.Symbol iconSym = turnIcon < 0
                        ? AuroraDashboardIcons.Symbol.TurnLeft
                        : (turnIcon == 2 ? AuroraDashboardIcons.Symbol.UTurn : AuroraDashboardIcons.Symbol.TurnRight);
                    AuroraDashboardIcons.Draw(new Rect(panel.x + 10f, panel.y + 8f, 18f, 18f), iconSym, RouteColor);
                    summaryLeft = panel.x + 32f;
                }
#endif
                var summary = new Rect(summaryLeft, panel.y + 1f, Mathf.Max(20f, summaryRight - summaryLeft), 32f);
                AuroraLiquidGlass.DrawShadowedLabel(summary, guidance, routeLabel);
                var map = new Rect(panel.x + 9f, panel.y + 36f, panel.width - 18f, panel.height - 45f);
                AuroraLiquidGlass.DrawGlassWell(Expand(map, 3f), 10f);
                float span = restricted
                    ? (activeMode == AuroraPlayMode.RaceCircuit
                        ? Mathf.Lerp(380f, 600f, Mathf.Clamp01(speed / 220f))
                        : Mathf.Lerp(340f, 540f, Mathf.Clamp01(speed / 160f)))
                    : Mathf.Lerp(460f, 760f, Mathf.Clamp01(speed / 170f));
                bool rotateWithCar = false;
#if !AURORA_NAVIGATION_AUDIT_STANDALONE
                rotateWithCar = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance.MinimapRotateWithCar;
#endif
                DrawMap(map, Flat(car.position), car, map.width / span, false, rotateWithCar);
            }
            if (landmarkTourCompleted)
            {
                DrawLandmarkTourMinimapResult(panel, car);
                return false;
            }
            if (landmarkTourActive)
            {
                Rect cancelTour = new Rect(panel.xMax - 96f, panel.y + 38f, 84f, 24f);
                if (AuroraLiquidGlass.GlassButton(cancelTour, "Hủy tour")) CancelLandmarkTour(Flat(car.position));
            }
            return GUI.Button(panel, GUIContent.none, GUIStyle.none);
        }

        public bool DrawOverview(float screenWidth, float screenHeight, Transform car)
        {
            EnsureStyles();
            bool restricted = IsRestrictedModeActive(out AuroraPlayMode activeMode);
            var card = new Rect(0f, 0f, Mathf.Min(1160f, screenWidth - 28f), Mathf.Min(790f, screenHeight - 28f));
            card.center = new Vector2(screenWidth, screenHeight) * .5f;
            bool wide = card.width >= 770f;
            bool narrow = card.width < 640f;
            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, screenWidth, screenHeight), .66f);
            AuroraLiquidGlass.DrawGlassPanel(card, 25f, 1.28f, highlighted: true);
            if (landmarkTourCompleted)
            {
                DrawLandmarkTourCompletion(screenWidth, screenHeight, car);
                return false;
            }

            float left = card.x + 16f;
            float closeW = narrow ? 74f : 85f;
            float closeX = card.xMax - closeW - 16f;
            float titleMaxW = Mathf.Max(120f, closeX - left - 14f);

            if (restricted && card.width >= 580f)
            {
                string modeBanner = AuroraGameModeController.Current.ActiveModeDisplayName;
                Color accent = activeMode switch
                {
                    AuroraPlayMode.RaceCircuit => new Color(.95f, .30f, .32f),
                    AuroraPlayMode.RaceDirtPass => new Color(.95f, .66f, .22f),
                    _ => new Color(.24f, .73f, .99f)
                };
                float pillW = Mathf.Min(254f, card.width * 0.34f);
                Rect modePill = new Rect(closeX - pillW - 10f, card.y + 12f, pillW, 28f);
                AuroraLiquidGlass.DrawGlassPill(modePill, active: true, accent: accent);
                AuroraLiquidGlass.DrawShadowedLabel(modePill, modeBanner, badge);
                titleMaxW = Mathf.Max(140f, modePill.x - left - 12f);
            }

            int prevTitleSize = title.fontSize;
            if (narrow) title.fontSize = 19;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(left + 5f, card.y + 7f, titleMaxW, 42f),
                "Bản đồ đảo Aurora", title);
            title.fontSize = prevTitleSize;
            if (AuroraLiquidGlass.GlassButton(new Rect(closeX, card.y + 12f, closeW, 28f), narrow ? "Đóng" : "Đóng (M)"))
            {
                ReleasePointer();
                return true;
            }

            var map = new Rect(left, card.y + 52f, card.width - (wide ? 280f : 32f), card.height - (wide ? 85f : 154f));
            Rect bounds = AuroraNavigationMap.AtlasBounds;
            float fit = Mathf.Min(map.width / bounds.width, map.height / bounds.height) * .97f;
            if (!landmarkTourCompleted) HandleMapPointer(map, fit, car);
            AuroraLiquidGlass.DrawGlassWell(Expand(map, 3f), 11f);
            DrawMap(map, overviewCenter, car, fit * overviewZoom, true, false);
            if (OverviewMoved && AuroraLiquidGlass.GlassButton(new Rect(map.xMax - 88f, map.y + 8f, 80f, 25f),
                restricted ? "Khu đua" : "Toàn đảo"))
                OpenOverview();

            var sidebar = wide
                ? new Rect(map.xMax + 14f, map.y, card.xMax - map.xMax - 30f, map.height)
                : new Rect(map.x, map.yMax + 8f, map.width, 61f);
            DrawTrip(sidebar, wide, car);

            string help;
            bool warnActive = Time.unscaledTime < warningUntil;
            if (restricted)
            {
                help = warnActive
                    ? "Chỉ đường toàn đảo khả dụng trong chế độ Khám phá."
                    : (narrow
                        ? "Kéo di chuyển · Cuộn thu phóng"
                        : "Chỉ đường toàn đảo khả dụng trong chế độ Khám phá  ·  Kéo để di chuyển  ·  Cuộn để thu phóng");
            }
            else
            {
                help = warnActive
                    ? "Chọn một điểm gần đường để đặt đích."
                    : (narrow
                        ? "Bấm đường để đặt đích · Kéo/Cuộn"
                        : "Bấm đường hoặc biểu tượng để đặt đích  ·  Kéo để di chuyển  ·  Cuộn để thu phóng");
            }
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(left + 4f, card.yMax - 29f, card.width - 40f, 23f),
                help, warnActive ? routeLabel : muted);
            return false;
        }

        public void ReleasePointer()
        {
            if (mapControl == 0) return;
            if (GUIUtility.hotControl == mapControl) GUIUtility.hotControl = 0;
            mapControl = 0;
        }

        private void HandleMapPointer(Rect map, float fit, Transform car)
        {
            Event input = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive, map);
            // Draw after pointer handling so the map and its markers use the same view in this frame.
            bool inside = map.Contains(input.mousePosition);
            var view = new MapView(map, overviewCenter, fit * overviewZoom);
            if (mapControl != 0 && (GUIUtility.hotControl != mapControl ||
                (input.type == EventType.Repaint && !Input.GetMouseButton(0)))) ReleasePointer();
            switch (input.GetTypeForControl(control))
            {
                case EventType.MouseDown when input.button == 0 && inside && GUIUtility.hotControl == 0:
                    // Leave the reset control to the button drawn over the map.
                    if (OverviewMoved && new Rect(map.xMax - 88f, map.y + 8f, 80f, 25f).Contains(input.mousePosition)) return;
                    mapControl = GUIUtility.hotControl = control;
                    pressPoint = input.mousePosition;
                    pressCenter = overviewCenter;
                    panning = false;
                    input.Use();
                    break;
                case EventType.MouseDrag when mapControl == control:
                    Vector2 delta = input.mousePosition - pressPoint;
                    panning |= delta.sqrMagnitude >= 25f;
                    if (panning) SetCenter(pressCenter + new Vector2(-delta.x, delta.y) / view.Scale);
                    input.Use();
                    break;
                case EventType.MouseUp when input.button == 0 && mapControl == control:
                    ReleasePointer();
                    if (inside && !panning) PickDestination(view, input.mousePosition, Flat(car.position));
                    input.Use();
                    break;
                case EventType.ScrollWheel when inside && mapControl == 0:
                    Vector2 anchor = view.ToWorld(input.mousePosition);
                    overviewZoom = Mathf.Clamp(overviewZoom * Mathf.Pow(1.14f, -input.delta.y), 1f, 20f);
                    Vector2 offset = input.mousePosition - map.center;
                    SetCenter(overviewZoom <= 1f ? AuroraNavigationMap.AtlasBounds.center :
                        anchor - new Vector2(offset.x, -offset.y) / (fit * overviewZoom));
                    input.Use();
                    break;
            }
        }

        private void SetCenter(Vector2 position)
        {
            Rect bounds = AuroraNavigationMap.AtlasBounds;
            overviewCenter = new Vector2(Mathf.Clamp(position.x, bounds.xMin, bounds.xMax),
                Mathf.Clamp(position.y, bounds.yMin, bounds.yMax));
        }

        private void PickDestination(MapView view, Vector2 pointer, Vector2 car)
        {
            if (landmarkTourActive)
            {
                warningUntil = Time.unscaledTime + 2.5f;
                return;
            }
            if (IsRestrictedModeActive(out _))
            {
                warningUntil = Time.unscaledTime + 3.5f;
                return;
            }

            int place = -1;
            float closest = 196f;
            for (int i = 0; i < Places.Length; i++)
            {
                Vector2 marker = view.ToGui(Places[i].Point);
                if (!view.Frame.Contains(marker)) continue;
                float distance = (marker - pointer).sqrMagnitude;
                if (i != selectedPlace && PlaceLabelRect(view, i, marker).Contains(pointer)) distance = 0f;
                if (distance >= closest) continue;
                closest = distance;
                place = i;
            }

            Vector2 point = place >= 0 ? Places[place].Point : view.ToWorld(pointer);
            float range = place >= 0 ? 240f : Mathf.Clamp(14f / view.Scale, 50f, 360f);
            if (navigation == null || !navigation.SetDestination(point, range, car))
            {
                warningUntil = Time.unscaledTime + 3f;
                return;
            }
            selectedPlace = place;
            warningUntil = 0f;
        }

        private void DrawTrip(Rect box, bool wide, Transform car)
        {
            AuroraLiquidGlass.DrawGlassWell(box, 13f);
            bool restricted = IsRestrictedModeActive(out AuroraPlayMode activeMode);
            string name = landmarkTourActive
                ? LandmarkTourStops[landmarkTourStop].Label
                : restricted
                ? activeMode switch
                {
                    AuroraPlayMode.RaceCircuit => "Trường đua GP Aurora",
                    AuroraPlayMode.RaceDirtPass => "Đèo đất Rừng Thông",
                    _ => "Phố ven vịnh"
                }
                : (selectedPlace >= 0 ? Places[selectedPlace].Label : "Đảo Aurora");
            string image = landmarkTourActive
                ? LandmarkTourStops[landmarkTourStop].Picture
                : restricted
                ? activeMode switch
                {
                    AuroraPlayMode.RaceCircuit => "Circuit",
                    AuroraPlayMode.RaceDirtPass => "Pass",
                    _ => "Town"
                }
                : (selectedPlace >= 0 ? Places[selectedPlace].Picture : "Overview");
            bool hasDestination = !restricted && navigation != null && navigation.HasDestination;
            if (hasDestination && selectedPlace < 0) name = "Điểm đã đánh dấu";
            if (landmarkTourActive) name = $"Tour thắng cảnh · {landmarkTourStop + 1}/{LandmarkTourStops.Length}: {LandmarkTourStops[landmarkTourStop].Label}";

            float imageHeight = wide ? Mathf.Clamp(box.height * .33f, 60f, 139f) : box.height - 10f;
            var photo = new Rect(box.x + (wide ? 10f : 5f), box.y + (wide ? 10f : 5f),
                wide ? box.width - 20f : Mathf.Min(105f, box.width * .22f), imageHeight);
            if (Event.current.type == EventType.Repaint)
            {
                if (!illustrations.TryGetValue(image, out Texture2D texture))
                {
                    texture = Resources.Load<Texture2D>("AuroraMap/" + image);
                    illustrations.Add(image, texture);
                }
                if (texture != null)
                {
                    AuroraLiquidGlass.DrawGlassWell(Expand(photo, 2f), 6f);
                    GUI.DrawTexture(photo, texture, ScaleMode.ScaleAndCrop, false);
                }
            }

            float textX = wide ? box.x + 12f : photo.xMax + 10f;
            float textY = wide ? photo.yMax + 12f : box.y + 6f;
            bool canStartTour = car != null && car.GetComponentInParent<TeslaRoadster.Vehicle.RoadsterIslandDrive>() != null;
            bool compactTourAction = !wide && !restricted && !landmarkTourActive && !landmarkTourCompleted &&
                !hasDestination && navigation != null && canStartTour;
            float textW = box.xMax - textX - (wide || (!hasDestination && !compactTourAction) ? 12f : 102f);
            GUI.Label(new Rect(textX, textY, textW, 24f), name, label);

            if (landmarkTourActive)
            {
                string status = navigation == null || !navigation.HasRoute ? "Đưa xe trở lại đường" : navigation.Arrived ? "Đã tới điểm dừng" : FormatCachedRemaining(navigation.Distance, false);
                GUI.Label(new Rect(textX, textY + 24f, textW, 21f), $"{FormatDistanceTime(landmarkTourElapsed)} · {status}", routeLabel);
                if (wide) GUI.Label(new Rect(textX, textY + 48f, textW, 38f), "Tiếp tục lái để tới điểm kế tiếp. Đồng hồ chỉ chạy khi lái xe.", wrappedMuted);
            }
            else if (restricted)
            {
                AuroraRaceSession race = AuroraGameModeController.Current.ActiveRace;
                string modeTag = race == null ? "Chỉ đường tới đích"
                    : race.Finished ? "Đã về đích"
                    : FormatCachedRemaining(race.RemainingDistance, true);
                GUI.Label(new Rect(textX, textY + 24f, textW, 21f), modeTag, routeLabel);
                if (wide)
                {
                    GUI.Label(new Rect(textX, textY + 48f, textW, 42f),
                        "Tuyến màu vàng dẫn tới cờ đích.", wrappedMuted);
                }
            }
            else
            {
                string best = landmarkTourBestTime > .01f ? FormatDistanceTime(landmarkTourBestTime) : "Chưa có kỷ lục";
                string description = !hasDestination ? (navigation != null ? $"Tour 4 điểm · Tốt nhất {best}" : "Chưa đặt điểm đến") : navigation.Arrived ? "Đã tới đích" :
                    navigation.HasRoute ? FormatCachedRemaining(navigation.Distance, false) : "Đưa xe trở lại đường";
                GUI.Label(new Rect(textX, textY + 24f, textW, 21f), description, hasDestination ? routeLabel : muted);
            }

            if (hasDestination && !landmarkTourActive)
            {
                var cancel = wide ? new Rect(textX, textY + 57f, textW, 29f) : new Rect(box.xMax - 94f, box.y + 15f, 86f, 29f);
                if (AuroraLiquidGlass.GlassButton(cancel, "Hủy tuyến"))
                {
                    navigation.Clear();
                    selectedPlace = -1;
                }
            }

            if (!restricted)
            {
                if (landmarkTourActive)
                {
                    Rect cancelTour = wide ? new Rect(textX, textY + 86f, textW, 29f) :
                        new Rect(box.xMax - 94f, box.y + 15f, 86f, 29f);
                    if (AuroraLiquidGlass.GlassButton(cancelTour, "Hủy tour")) CancelLandmarkTour(Flat(car.position));
                }
                else if (!landmarkTourCompleted && canStartTour && (wide || !hasDestination))
                {
                    float tourButtonY = wide ? textY + (hasDestination ? 92f : 57f) :
                        box.y + 15f;
                    Rect startTour = wide ? new Rect(textX, tourButtonY, textW, 29f) :
                        new Rect(box.xMax - 110f, box.y + 15f, 102f, 29f);
                    if (AuroraLiquidGlass.GlassButton(startTour, wide ? "Bắt đầu tour thắng cảnh" : "Bắt đầu tour"))
                    {
                        if (!StartLandmarkTour(car)) warningUntil = Time.unscaledTime + 3f;
                    }
                }
            }

            if (wide && box.yMax - textY >= (hasDestination ? 270f : 230f))
            {
                float legendY = textY + (hasDestination ? 160f : 124f);
                if (Event.current.type == EventType.Repaint)
                {
                    AuroraLiquidGlass.DrawGlassDivider(new Rect(textX, legendY - 11f, textW, 1f));
                    DrawVehicle(new Vector2(textX + 10f, legendY + 13f), Vector3.forward);
                    DrawDestination(new Vector2(textX + 10f, legendY + 39f));
                    Line(new Vector2(textX + 3f, legendY + 65f), new Vector2(textX + 17f, legendY + 65f), 3f, RouteColor);
                }
                GUI.Label(new Rect(textX + 28f, legendY, textW - 28f, 26f), "Xe của bạn", muted);
                GUI.Label(new Rect(textX + 28f, legendY + 26f, textW - 28f, 26f), "Điểm đến", muted);
                GUI.Label(new Rect(textX + 28f, legendY + 52f, textW - 28f, 26f), "Tuyến chỉ đường", muted);
            }
        }

        private bool StartLandmarkTour(Transform car)
        {
            if (navigation == null || car == null ||
                car.GetComponentInParent<TeslaRoadster.Vehicle.RoadsterIslandDrive>() == null ||
                landmarkTourActive || LandmarkTourStops.Length == 0) return false;
            hadDestinationBeforeTour = navigation.HasDestination;
            destinationBeforeTour = hadDestinationBeforeTour ? navigation.Destination : default;
            placeBeforeTour = selectedPlace;
            if (!navigation.SetDestination(LandmarkTourStops[0].Point, 240f, Flat(car.position)))
            {
                hadDestinationBeforeTour = false;
                placeBeforeTour = -1;
                return false;
            }
            if (!navigation.HasRoute)
            {
                RestoreDestinationAfterTour(Flat(car.position));
                return false;
            }

            landmarkTourActive = true;
            landmarkTourCompleted = false;
            landmarkTourWasRecord = false;
            landmarkTourStop = 0;
            landmarkTourElapsed = 0f;
            selectedPlace = -1;
            warningUntil = 0f;
            return true;
        }

        private void AdvanceLandmarkTour(Vector2 car)
        {
            if (!landmarkTourActive) return;
            landmarkTourStop++;
            if (landmarkTourStop >= LandmarkTourStops.Length)
            {
                FinishLandmarkTour();
                return;
            }

            if (!navigation.SetDestination(LandmarkTourStops[landmarkTourStop].Point, 240f, car) || !navigation.HasRoute)
            {
                warningUntil = Time.unscaledTime + 3f;
                CancelLandmarkTour(car);
            }
        }

        private void FinishLandmarkTour()
        {
            landmarkTourActive = false;
            landmarkTourCompleted = true;
            landmarkTourFinishTime = landmarkTourElapsed;
            landmarkTourWasRecord = landmarkTourBestTime <= .01f || landmarkTourFinishTime < landmarkTourBestTime;
            if (landmarkTourWasRecord)
            {
                landmarkTourBestTime = landmarkTourFinishTime;
                PlayerPrefs.SetFloat(LandmarkTourBestTimePrefKey, landmarkTourBestTime);
                PlayerPrefs.Save();
            }
            navigation?.Clear();
            selectedPlace = -1;
            RestoreDestinationAfterTour(lastVehiclePosition);
        }

        private void CancelLandmarkTour(Vector2 car)
        {
            if (!landmarkTourActive && !landmarkTourCompleted) return;
            landmarkTourActive = false;
            landmarkTourCompleted = false;
            landmarkTourWasRecord = false;
            navigation?.Clear();
            RestoreDestinationAfterTour(car);
        }

        private void DismissLandmarkTourResult(Vector2 car, bool restart)
        {
            if (!landmarkTourCompleted) return;
            landmarkTourCompleted = false;
            if (restart && (lastVehicle == null || !StartLandmarkTour(lastVehicle)))
                warningUntil = Time.unscaledTime + 3f;
        }

        private void RestoreDestinationAfterTour(Vector2 car)
        {
            if (hadDestinationBeforeTour && navigation != null && navigation.SetDestination(destinationBeforeTour, 1f, car))
                selectedPlace = placeBeforeTour;
            else
            {
                navigation?.Clear();
                selectedPlace = -1;
            }
            hadDestinationBeforeTour = false;
            destinationBeforeTour = default;
            placeBeforeTour = -1;
        }

        private void DrawLandmarkTourCompletion(float screenWidth, float screenHeight, Transform car)
        {
            EnsureStyles();
            float width = Mathf.Min(430f, screenWidth - 32f);
            float height = 224f;
            Rect panel = new Rect((screenWidth - width) * .5f, (screenHeight - height) * .5f, width, height);
            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, screenWidth, screenHeight), .54f);
            AuroraLiquidGlass.DrawGlassPanel(panel, 22f, 1.15f, highlighted: true);

            float x = panel.x + 20f;
            float contentWidth = panel.width - 40f;
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, panel.y + 18f, contentWidth, 34f),
                "TOUR THẮNG CẢNH HOÀN THÀNH", AuroraLiquidGlass.TitleStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, panel.y + 60f, contentWidth, 25f),
                $"Thời gian: {FormatDistanceTime(landmarkTourFinishTime)}", tourResultStyle);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(x, panel.y + 91f, contentWidth, 21f),
                landmarkTourWasRecord ? "Kỷ lục mới!" : $"Thành tích tốt nhất: {FormatDistanceTime(landmarkTourBestTime)}",
                landmarkTourWasRecord ? tourResultStyle : muted);

            const float gap = 9f;
            float buttonWidth = (contentWidth - gap) * .5f;
            float buttonY = panel.yMax - 54f;
            if (AuroraLiquidGlass.GlassButton(new Rect(x, buttonY, buttonWidth, 38f), "Xong"))
                DismissLandmarkTourResult(Flat(car.position), restart: false);
            if (AuroraLiquidGlass.GlassButton(new Rect(x + buttonWidth + gap, buttonY, buttonWidth, 38f), "Thử lại", primary: true))
                DismissLandmarkTourResult(Flat(car.position), restart: true);
        }

        private void DrawLandmarkTourMinimapResult(Rect minimap, Transform car)
        {
            float width = Mathf.Max(180f, minimap.width - 12f);
            const float height = 112f;
            Rect panel = new Rect(minimap.x + 6f, minimap.y + 41f, width, height);
            AuroraLiquidGlass.DrawGlassPanel(panel, 13f, 1.10f, highlighted: true);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(panel.x + 8f, panel.y + 7f, panel.width - 16f, 22f),
                "Tour hoàn thành", label);
            AuroraLiquidGlass.DrawShadowedLabel(new Rect(panel.x + 8f, panel.y + 30f, panel.width - 16f, 21f),
                $"{FormatDistanceTime(landmarkTourFinishTime)} · {(landmarkTourWasRecord ? "Kỷ lục mới" : "Tốt nhất " + FormatDistanceTime(landmarkTourBestTime))}", muted);
            const float gap = 6f;
            float buttonWidth = (panel.width - 24f - gap) * .5f;
            float buttonY = panel.yMax - 34f;
            if (AuroraLiquidGlass.GlassButton(new Rect(panel.x + 8f, buttonY, buttonWidth, 27f), "Xong"))
                DismissLandmarkTourResult(Flat(car.position), restart: false);
            if (AuroraLiquidGlass.GlassButton(new Rect(panel.x + 16f + buttonWidth + gap, buttonY, buttonWidth, 27f), "Thử lại", primary: true))
                DismissLandmarkTourResult(Flat(car.position), restart: true);
        }

        private static string FormatDistanceTime(float seconds)
        {
            float clamped = Mathf.Max(0f, seconds);
            int mins = Mathf.FloorToInt(clamped / 60f);
            float remainder = clamped - mins * 60f;
            int secs = Mathf.FloorToInt(remainder);
            int hundredths = Mathf.FloorToInt((remainder - secs) * 100f);
            return $"{mins:00}:{secs:00}.{hundredths:00}";
        }

        private void DrawMap(Rect rect, Vector2 center, Transform car, float scale, bool overview, bool rotateWithCar)
        {
            if (Event.current.type != EventType.Repaint) return;
            GUI.BeginGroup(rect);
            try
            {
                var frame = new Rect(0f, 0f, rect.width, rect.height);
                var view = new MapView(frame, center, scale);

                bool rotated = !overview && rotateWithCar;
                float cosYaw = 1f;
                float sinYaw = 0f;
                if (rotated)
                {
                    Vector2 fwd = Flat(car.forward);
                    if (fwd.sqrMagnitude > 1e-6f)
                    {
                        float invLen = 1f / MathF.Sqrt(fwd.sqrMagnitude);
                        sinYaw = fwd.x * invLen;
                        cosYaw = fwd.y * invLen;
                    }
                }

                DrawAtlas(view, overview, cosYaw, sinYaw);

                Rect routeClip = Rect.MinMaxRect(4f, 4f, frame.xMax - 4f, frame.yMax - 4f);
                Rect markerClip = overview ? frame : Rect.MinMaxRect(8f, 8f, frame.xMax - 8f, frame.yMax - 8f);

                if (IsRestrictedModeActive(out _))
                {
                    AuroraRaceSession race = AuroraGameModeController.Current.ActiveRace;
                    if (race != null)
                    {
                        if (!race.Finished)
                            DrawRoute(view, race.MapPath, routeClip, overview, rotated, cosYaw, sinYaw,
                                race.NextMapSample, race.MapStart);
                        Vector2 finish = Project(view, race.FinishPoint, rotated, cosYaw, sinYaw);
                        if (markerClip.Contains(finish)) DrawRaceFinish(finish);
                    }
                }
                else if (navigation != null && navigation.HasDestination)
                {
                    DrawRoute(view, navigation.Path, routeClip, overview, rotated, cosYaw, sinYaw);
                    Vector2 destination = Project(view, navigation.Destination, rotated, cosYaw, sinYaw);
                    if (markerClip.Contains(destination)) DrawDestination(destination);
                }

                DrawPlaces(view, markerClip, overview, rotated, cosYaw, sinYaw);

                if (rotated)
                {
                    DrawVehicle(frame.center, Vector3.forward);
                }
                else
                {
                    Vector2 vehicle = view.ToGui(Flat(car.position));
                    if (frame.Contains(vehicle)) DrawVehicle(vehicle, car.forward);
                }
                DrawScale(view, overview, rotated, cosYaw, sinYaw);
            }
            finally
            {
                GUI.EndGroup();
            }
        }

        private static Vector2 Project(MapView view, Vector2 point, bool rotated, float cosYaw, float sinYaw)
        {
            if (!rotated) return view.ToGui(point);
            float dx = (point.x - view.Center.x) * view.Scale;
            float dy = (point.y - view.Center.y) * view.Scale;
            return new Vector2(
                view.Frame.center.x + (dx * cosYaw - dy * sinYaw),
                view.Frame.center.y - (dx * sinYaw + dy * cosYaw));
        }

        private void DrawAtlas(MapView view, bool overview, float cosYaw, float sinYaw)
        {
            float cornerRadius = overview ? 8f : 7f;
            Rect bounds = AuroraNavigationMap.AtlasBounds;
#if !AURORA_NAVIGATION_AUDIT_STANDALONE
            Material mat = EnsureMinimapMaterial();
            if (mat != null && atlas != null)
            {
                mat.SetVector(RectParamsId, new Vector4(view.Frame.width, view.Frame.height, cornerRadius, view.Scale));
                mat.SetVector(MapCenterId, new Vector4(view.Center.x, view.Center.y, cosYaw, sinYaw));
                mat.SetVector(AtlasBoundsId, new Vector4(bounds.xMin, bounds.yMin, bounds.width, bounds.height));
                mat.SetColor(SeaColorId, Sea);
                Graphics.DrawTexture(view.Frame, atlas, mat, 0);
                return;
            }
#endif
            Paint(view.Frame, Sea, cornerRadius);
            if (atlas == null) return;
            Vector2 northWest = view.ToWorld(new Vector2(view.Frame.xMin, view.Frame.yMin));
            Vector2 southEast = view.ToWorld(new Vector2(view.Frame.xMax, view.Frame.yMax));
            float xMin = Mathf.Max(bounds.xMin, northWest.x), xMax = Mathf.Min(bounds.xMax, southEast.x);
            float yMin = Mathf.Max(bounds.yMin, southEast.y), yMax = Mathf.Min(bounds.yMax, northWest.y);
            if (xMax <= xMin || yMax <= yMin) return;
            Vector2 top = view.ToGui(new Vector2(xMin, yMax)), bottom = view.ToGui(new Vector2(xMax, yMin));
            var uv = new Rect((xMin - bounds.xMin) / bounds.width, (yMin - bounds.yMin) / bounds.height,
                (xMax - xMin) / bounds.width, (yMax - yMin) / bounds.height);
            GUI.DrawTextureWithTexCoords(Rect.MinMaxRect(top.x, top.y, bottom.x, bottom.y), atlas, uv, false);
        }

#if !AURORA_NAVIGATION_AUDIT_STANDALONE
        private AuroraBusStop[] busStops;
        private UnityEngine.SceneManagement.Scene busScene;
#endif

        private void DrawPlaces(MapView view, Rect clipBounds, bool overview, bool rotated, float cosYaw, float sinYaw)
        {
#if !AURORA_NAVIGATION_AUDIT_STANDALONE
            if (overview && !IsRestrictedModeActive(out _))
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if (busStops == null || scene != busScene)
                {
                    busScene=scene;
                    busStops=UnityEngine.Object.FindObjectsByType<AuroraBusStop>();
                }
                foreach (var stop in busStops)
                {
                    if (!stop || (stop.depot ? stop.firstLine!=1 : overviewZoom<1.65f)) continue;
                    Vector2 p=view.ToGui(Flat(stop.transform.position));
                    if (!clipBounds.Contains(p)) continue;
                    Paint(new Rect(p.x-5,p.y-5,10,10),Panel,2);
                    Paint(new Rect(p.x-3,p.y-3,6,6),new Color(.98f,.72f,.24f),1);
                    if (stop.depot || (Event.current.mousePosition-p).sqrMagnitude<100)
                    {
                        string label=stop.depot ? "Bến trung chuyển Aurora" : stop.stopName+" · "+stop.servedLines;
                        var content=new GUIContent(label);
                        GUI.Label(new Rect(p.x+6,p.y-18,mapLabel.CalcSize(content).x+7,21),content,mapLabel);
                    }
                }
            }
#endif
            for (int i = 0; i < Places.Length; i++)
            {
                Place place = Places[i];
                Vector2 position = Project(view, place.Point, rotated, cosYaw, sinYaw);
                if (!clipBounds.Contains(position) || selectedPlace == i) continue;
                float size = overview ? 15f : 10f;
                Paint(new Rect(position.x - size / 2f, position.y - size / 2f, size, size), Panel, size / 2f);
                Paint(new Rect(position.x - 3f, position.y - 3f, 6f, 6f), Cyan, 3f);
                if (!overview) continue;
                Rect background = PlaceLabelRect(view, i, position);
                AuroraLiquidGlass.DrawGlassWell(background, 5f);
                GUI.Label(background, place.Label, mapLabel);
            }
        }

        private Rect PlaceLabelRect(MapView view, int placeIndex, Vector2 position)
        {
            Place place = Places[placeIndex];
            EnsurePlaceLabelMetrics();
            Vector2 size = placeLabelSizes[placeIndex];
            float x = place.LabelLeft ? position.x - size.x - 10f : position.x + 10f;
            return new Rect(Mathf.Clamp(x, view.Frame.xMin + 2f, view.Frame.xMax - size.x - 2f),
                Mathf.Clamp(position.y - size.y - 8f, view.Frame.yMin + 2f, view.Frame.yMax - size.y - 2f), size.x, size.y);
        }

        private void EnsurePlaceLabelMetrics()
        {
            if (placeLabelSizes != null) return;
            EnsureStyles();
            placeLabelContents = new GUIContent[Places.Length];
            placeLabelSizes = new Vector2[Places.Length];
            for (int i = 0; i < Places.Length; i++)
            {
                placeLabelContents[i] = new GUIContent(Places[i].Label);
                placeLabelSizes[i] = mapLabel.CalcSize(placeLabelContents[i]) + new Vector2(10f, 2f);
            }
        }

        private static void DrawRoute(MapView view, IReadOnlyList<Vector2> path, Rect clip, bool overview,
            bool rotated, float cosYaw, float sinYaw, int firstIndex = 0, Vector2? start = null)
        {
            if (path.Count == 0) return;
            float minStepSqr = overview ? 9f : 16f;
            bool needVertexCap = true;
#if !AURORA_NAVIGATION_AUDIT_STANDALONE
            needVertexCap = EnsureMinimapMaterial() == null;
#endif
            // Skip sub-pixel samples at low zoom; Pass 1 SDF capsules already include rounded end caps.
            for (int pass = 0; pass < 2; pass++)
            {
                float width = pass == 0 ? 7f : 3.5f;
                float halfW = width * .5f;
                Color color = pass == 0 ? Panel : RouteColor;
                Vector2 previous = Project(view, start ?? path[firstIndex], rotated, cosYaw, sinYaw);
                Vector2 prevDir = Vector2.zero;
                bool hasPrevDir = false;
                for (int i = start.HasValue ? firstIndex : firstIndex + 1; i < path.Count; i++)
                {
                    Vector2 point = Project(view, path[i], rotated, cosYaw, sinYaw);
                    Vector2 delta = point - previous;
                    if (i < path.Count - 1 && delta.sqrMagnitude < minStepSqr) continue;
                    float first = 0f, last = 1f;
                    if (ClipAxis(previous.x, delta.x, clip.xMin, clip.xMax, ref first, ref last) &&
                        ClipAxis(previous.y, delta.y, clip.yMin, clip.yMax, ref first, ref last))
                    {
                        Vector2 clippedStart = previous + delta * first;
                        Line(clippedStart, previous + delta * last, width, color);
                        if (needVertexCap)
                        {
                            Vector2 dir = delta.normalized;
                            if (!hasPrevDir || first > 0f || Vector2.Dot(prevDir, dir) < 0.94f)
                            {
                                Paint(new Rect(clippedStart.x - halfW, clippedStart.y - halfW, width, width), color, halfW);
                            }
                            prevDir = dir;
                            hasPrevDir = true;
                        }
                    }
                    else
                    {
                        hasPrevDir = false;
                    }
                    previous = point;
                }
            }
        }

        private static bool ClipAxis(float origin, float movement, float min, float max, ref float first, ref float last)
        {
            if (Mathf.Abs(movement) < .001f) return origin >= min && origin <= max;
            float a = (min - origin) / movement, b = (max - origin) / movement;
            first = Mathf.Max(first, Mathf.Min(a, b));
            last = Mathf.Min(last, Mathf.Max(a, b));
            return first <= last;
        }

        private static void DrawDestination(Vector2 point)
        {
            Paint(new Rect(point.x - 8f, point.y - 8f, 16f, 16f), Panel, 8f);
            Paint(new Rect(point.x - 5f, point.y - 5f, 10f, 10f), RouteColor, 5f);
            Paint(new Rect(point.x - 2f, point.y - 2f, 4f, 4f), Panel, 2f);
        }

        private static void DrawRaceFinish(Vector2 point)
        {
            Paint(new Rect(point.x - 10f, point.y - 10f, 20f, 20f), Panel, 5f);
            Paint(new Rect(point.x - 6f, point.y - 6f, 2f, 13f), Color.white, 0f);
            for (int row = 0; row < 2; row++)
            for (int col = 0; col < 3; col++)
                if ((row + col) % 2 == 0)
                    Paint(new Rect(point.x - 4f + col * 4f, point.y - 6f + row * 4f, 4f, 4f), Color.white, 0f);
        }

        private static string RaceGuidance(AuroraRaceSession race, Transform car, float speedKmh)
        {
            if (race == null || race.Countdown > 0f) return "GPS tới đích";
            if (race.Finished) return "Đã về đích";
            if (race.RemainingDistance <= 18f) return "Sắp tới đích";

            Vector2 direction = race.GuidePoint(Mathf.Clamp(20f + speedKmh / 3.6f * .65f, 20f, 64f)) - Flat(car.position);
            float angle = Vector2.SignedAngle(Flat(car.forward), direction);
            if (Mathf.Abs(angle) >= 120f) return "Quay đầu";
            if (angle < -19f) return "Rẽ phải";
            if (angle > 19f) return "Rẽ trái";
            return "Đi thẳng";
        }

        private static void DrawVehicle(Vector2 point, Vector3 forward)
        {
            Vector2 heading = new Vector2(forward.x, -forward.z).normalized;
            if (heading == Vector2.zero) heading = Vector2.up * -1f;
            Vector2 normal = new Vector2(-heading.y, heading.x);
            Paint(new Rect(point.x - 10f, point.y - 10f, 20f, 20f), Panel, 10f);
            Paint(new Rect(point.x - 8f, point.y - 8f, 16f, 16f), Cyan, 8f);
            Line(point - heading * 4f, point + heading * 4.8f, 2.2f, Panel);
            Line(point + heading * 4.8f, point - heading * 1.2f + normal * 4f, 2f, Panel);
            Line(point + heading * 4.8f, point - heading * 1.2f - normal * 4f, 2f, Panel);
        }

        private void DrawScale(MapView view, bool overview, bool rotated, float cosYaw, float sinYaw)
        {
            Rect north;
            if (rotated)
            {
                Vector2 northDir = new Vector2(-sinYaw, -cosYaw);
                float halfW = Mathf.Max(8f, view.Frame.width * .5f - 16f);
                float halfH = Mathf.Max(8f, view.Frame.height * .5f - 15f);
                float tx = Mathf.Abs(northDir.x) > 1e-4f ? halfW / Mathf.Abs(northDir.x) : float.PositiveInfinity;
                float ty = Mathf.Abs(northDir.y) > 1e-4f ? halfH / Mathf.Abs(northDir.y) : float.PositiveInfinity;
                Vector2 pillCenter = view.Frame.center + northDir * Mathf.Min(tx, ty);
                north = new Rect(pillCenter.x - 11f, pillCenter.y - 10f, 22f, 20f);
                AuroraLiquidGlass.DrawGlassWell(north, 6f);
                Vector2 tip = pillCenter + northDir * 9f;
                Paint(new Rect(tip.x - 2f, tip.y - 2f, 4f, 4f), RouteColor, 2f);
            }
            else
            {
                north = new Rect(7f, 7f, 24f, 22f);
                AuroraLiquidGlass.DrawGlassWell(north, 6f);
            }
            GUI.Label(north, "B", badge);
            if (!overview) return;
            float span = view.Scale * 1000f < 100f ? 1000f : view.Scale * 250f < 100f ? 250f : 100f;
            float widthInPixels = span * view.Scale;
            var box = new Rect(8f, view.Frame.yMax - 31f, Mathf.Max(56f, widthInPixels + 12f), 25f);
            AuroraLiquidGlass.DrawGlassWell(box, 6f);
            GUI.Label(new Rect(box.x, box.y, box.width, 18f), FormatDistance(span), badge);
            Paint(new Rect(box.center.x - widthInPixels / 2f, box.yMax - 6f, widthInPixels, 2f), Ink, 1f);
        }

        private string Guidance(out string distance) => Guidance(out distance, out _);

        private string Guidance(out string distance, out int turnIcon)
        {
            distance = string.Empty;
            turnIcon = 0;
            if (navigation == null || !navigation.HasDestination) return "Bản đồ";
            if (navigation.Arrived) return "Đã tới đích";
            if (!navigation.HasRoute) return "Trở lại đường";
            if (navigation.WrongWay)
            {
                distance = FormatCachedDistance(navigation.Distance, ref cachedMinimapDistKey, ref cachedMinimapDistText);
                turnIcon = 2;
                return "Quay đầu";
            }
            if (navigation.TurnDirection == 0)
            {
                distance = FormatCachedDistance(navigation.Distance, ref cachedMinimapDistKey, ref cachedMinimapDistText);
                return "Đi tiếp";
            }
            distance = FormatCachedDistance(navigation.TurnDistance, ref cachedMinimapDistKey, ref cachedMinimapDistText);
            turnIcon = navigation.TurnDirection < 0 ? -1 : 1;
            return navigation.TurnDirection < 0 ? "Rẽ trái" : "Rẽ phải";
        }

        private string FormatCachedRemaining(float meters, bool toFinish)
        {
            int key = EncodeDistanceKey(meters) * 2 + (toFinish ? 1 : 0);
            if (key != cachedSidebarDistKey)
            {
                cachedSidebarDistKey = key;
                string dist = FormatDistance(meters);
                cachedSidebarDistText = toFinish ? $"Còn {dist} tới đích" : $"Còn {dist}";
            }
            return cachedSidebarDistText;
        }

        private static string FormatCachedDistance(float meters, ref int lastKey, ref string lastText)
        {
            int key = EncodeDistanceKey(meters);
            if (key != lastKey)
            {
                lastKey = key;
                lastText = FormatDistance(meters);
            }
            return lastText;
        }

        private static int EncodeDistanceKey(float meters)
        {
            if (meters >= 1000f) return 1000000 + Mathf.RoundToInt(meters / 100f);
            return Mathf.RoundToInt(Mathf.Max(0f, meters));
        }

        private static string FormatDistance(float meters) => meters >= 1000f ? $"{meters / 1000f:0.0} km" :
            $"{Mathf.RoundToInt(meters)} m";

        private static Vector2 Flat(Vector3 point) => new Vector2(point.x, point.z);

        private void EnsureStyles()
        {
            if (title != null) return;
            title = Style(AuroraLiquidGlass.TitleStyle, 26, Ink);
            label = Style(AuroraLiquidGlass.HeaderStyle, 15, Ink);
            muted = Style(AuroraLiquidGlass.MutedStyle, 12, Muted);
            wrappedMuted = Style(AuroraLiquidGlass.MutedStyle, 12, Muted, TextAnchor.UpperLeft);
            wrappedMuted.wordWrap = true;
            routeLabel = Style(AuroraLiquidGlass.HeaderStyle, 13, RouteColor);
            badge = Style(AuroraLiquidGlass.HeaderStyle, 11, Ink, TextAnchor.MiddleCenter);
            mapLabel = Style(AuroraLiquidGlass.MutedStyle, 12, Ink, TextAnchor.MiddleCenter);
            tourResultStyle = Style(AuroraLiquidGlass.HeaderStyle, 14, Ink, TextAnchor.MiddleCenter);
        }

        private static GUIStyle Style(GUIStyle source, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var style = new GUIStyle(source) { fontSize = size, alignment = align, clipping = TextClipping.Clip };
            style.normal.textColor = color;
            return style;
        }

        private static Rect Expand(Rect rect, float inset) =>
            Rect.MinMaxRect(rect.xMin - inset, rect.yMin - inset, rect.xMax + inset, rect.yMax + inset);

        private static void Paint(Rect rect, Color color, float radius = 0f)
        {
            if (Event.current.type != EventType.Repaint) return;
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, radius);
        }

        private static void Line(Vector2 from, Vector2 to, float width, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            Vector2 delta = to - from;
            if (delta.sqrMagnitude < .001f) return;
#if !AURORA_NAVIGATION_AUDIT_STANDALONE
            Material mat = EnsureMinimapMaterial();
            if (mat != null)
            {
                float halfW = width * .5f;
                float pad = halfW + 1.5f;
                float xMin = Mathf.Min(from.x, to.x) - pad;
                float yMin = Mathf.Min(from.y, to.y) - pad;
                float xMax = Mathf.Max(from.x, to.x) + pad;
                float yMax = Mathf.Max(from.y, to.y) + pad;
                Rect bbox = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
                mat.SetVector(LineSegId, new Vector4(from.x - xMin, from.y - yMin, to.x - xMin, to.y - yMin));
                mat.SetVector(LineBoxId, new Vector4(bbox.width, bbox.height, halfW, 0f));
                mat.SetColor(LineColorId, color);
                Graphics.DrawTexture(bbox, Texture2D.whiteTexture, mat, 1);
                return;
            }
#endif
            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, from);
            Paint(new Rect(from.x - .3f, from.y - width * .5f, delta.magnitude + .6f, width), color);
            GUI.matrix = matrix;
        }
    }
}
