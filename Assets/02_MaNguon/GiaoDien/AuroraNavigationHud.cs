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
        private Vector2 overviewCenter;
        private float overviewZoom = 1f;
        private float warningUntil;
        private int selectedPlace = -1;
        private int mapControl;
        private Vector2 pressPoint, pressCenter;
        private bool panning;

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
            if (IsRestrictedModeActive(out _))
            {
                if (navigation != null && navigation.HasDestination)
                {
                    navigation.Clear();
                    selectedPlace = -1;
                }
                return;
            }
            navigation?.UpdatePosition(Flat(car.position));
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

        public static Rect GetMinimapRect(float screenWidth, float bottom)
        {
            float width = Mathf.Clamp(screenWidth * .22f, 182f, 254f);
            return new Rect(14f, bottom - 170f, width, 170f);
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
                string guidance = restricted ? RaceGuidance(race, car, speed) : Guidance(out distance);
                if (race != null && !race.Finished) distance = FormatDistance(race.RemainingDistance);

                var summary = new Rect(panel.x + 12f, panel.y + 1f, panel.width - 82f, 32f);
                AuroraLiquidGlass.DrawShadowedLabel(summary, guidance, routeLabel);
                if (!string.IsNullOrEmpty(distance))
                {
                    var distancePill = new Rect(panel.xMax - 77f, panel.y + 6f, 67f, 22f);
                    AuroraLiquidGlass.DrawGlassWell(distancePill, 11f);
                    GUI.Label(distancePill, distance, badge);
                }
                var map = new Rect(panel.x + 9f, panel.y + 36f, panel.width - 18f, panel.height - 45f);
                AuroraLiquidGlass.DrawGlassWell(Expand(map, 3f), 10f);
                float span = restricted
                    ? (activeMode == AuroraPlayMode.RaceCircuit
                        ? Mathf.Lerp(380f, 600f, Mathf.Clamp01(speed / 220f))
                        : Mathf.Lerp(340f, 540f, Mathf.Clamp01(speed / 160f)))
                    : Mathf.Lerp(460f, 760f, Mathf.Clamp01(speed / 170f));
                DrawMap(map, Flat(car.position), car, map.width / span, false);
                var key = new Rect(map.xMax - 30f, map.yMax - 24f, 26f, 20f);
                AuroraLiquidGlass.DrawGlassWell(key, 6f);
                GUI.Label(key, "M", badge);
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
            AuroraLiquidGlass.DrawBackdropDim(new Rect(0f, 0f, screenWidth, screenHeight), .66f);
            AuroraLiquidGlass.DrawGlassPanel(card, 25f, 1.28f, highlighted: true);

            float left = card.x + 16f;
            float closeW = 85f;
            float closeX = card.xMax - closeW - 16f;
            float titleMaxW = closeX - left - 18f;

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

            AuroraLiquidGlass.DrawShadowedLabel(new Rect(left + 5f, card.y + 7f, titleMaxW, 42f),
                "Bản đồ đảo Aurora", title);
            if (AuroraLiquidGlass.GlassButton(new Rect(closeX, card.y + 12f, closeW, 28f), "Đóng (M)"))
            {
                ReleasePointer();
                return true;
            }

            var map = new Rect(left, card.y + 52f, card.width - (wide ? 280f : 32f), card.height - (wide ? 85f : 154f));
            Rect bounds = AuroraNavigationMap.AtlasBounds;
            float fit = Mathf.Min(map.width / bounds.width, map.height / bounds.height) * .97f;
            HandleMapPointer(map, fit, car);
            AuroraLiquidGlass.DrawGlassWell(Expand(map, 3f), 11f);
            DrawMap(map, overviewCenter, car, fit * overviewZoom, true);
            if (OverviewMoved && AuroraLiquidGlass.GlassButton(new Rect(map.xMax - 88f, map.y + 8f, 80f, 25f),
                restricted ? "Khu đua" : "Toàn đảo"))
                OpenOverview();

            var sidebar = wide
                ? new Rect(map.xMax + 14f, map.y, card.xMax - map.xMax - 30f, map.height)
                : new Rect(map.x, map.yMax + 8f, map.width, 61f);
            DrawTrip(sidebar, wide);

            string help;
            bool warnActive = Time.unscaledTime < warningUntil;
            if (restricted)
            {
                help = warnActive
                    ? "Chỉ đường toàn đảo khả dụng trong chế độ Khám phá."
                    : "Chỉ đường toàn đảo khả dụng trong chế độ Khám phá  ·  Kéo để di chuyển  ·  Cuộn để thu phóng";
            }
            else
            {
                help = warnActive
                    ? "Chọn một điểm gần đường để đặt đích."
                    : "Bấm đường hoặc biểu tượng để đặt đích  ·  Kéo để di chuyển  ·  Cuộn để thu phóng";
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
                if (i != selectedPlace && PlaceLabelRect(view, Places[i], marker).Contains(pointer)) distance = 0f;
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

        private void DrawTrip(Rect box, bool wide)
        {
            AuroraLiquidGlass.DrawGlassWell(box, 13f);
            bool restricted = IsRestrictedModeActive(out AuroraPlayMode activeMode);
            string name = restricted
                ? activeMode switch
                {
                    AuroraPlayMode.RaceCircuit => "Trường đua GP Aurora",
                    AuroraPlayMode.RaceDirtPass => "Đèo đất Rừng Thông",
                    _ => "Phố ven vịnh"
                }
                : (selectedPlace >= 0 ? Places[selectedPlace].Label : "Đảo Aurora");
            string image = restricted
                ? activeMode switch
                {
                    AuroraPlayMode.RaceCircuit => "Circuit",
                    AuroraPlayMode.RaceDirtPass => "Pass",
                    _ => "Town"
                }
                : (selectedPlace >= 0 ? Places[selectedPlace].Picture : "Overview");
            bool hasDestination = !restricted && navigation != null && navigation.HasDestination;
            if (hasDestination && selectedPlace < 0) name = "Điểm đã đánh dấu";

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
            float textW = box.xMax - textX - (wide || !hasDestination ? 12f : 102f);
            GUI.Label(new Rect(textX, textY, textW, 24f), name, label);

            if (restricted)
            {
                AuroraRaceSession race = AuroraGameModeController.Current.ActiveRace;
                string modeTag = race == null ? "Chỉ đường tới đích"
                    : race.Finished ? "Đã về đích" : $"Còn {FormatDistance(race.RemainingDistance)} tới đích";
                GUI.Label(new Rect(textX, textY + 24f, textW, 21f), modeTag, routeLabel);
                if (wide)
                {
                    GUI.Label(new Rect(textX, textY + 48f, textW, 42f),
                        "Tuyến màu vàng dẫn tới cờ đích.", wrappedMuted);
                }
            }
            else
            {
                string description = !hasDestination ? "Chưa đặt điểm đến" : navigation.Arrived ? "Đã tới đích" :
                    navigation.HasRoute ? $"Còn {FormatDistance(navigation.Distance)}" : "Đưa xe trở lại đường";
                GUI.Label(new Rect(textX, textY + 24f, textW, 21f), description, hasDestination ? routeLabel : muted);
            }

            if (hasDestination)
            {
                var cancel = wide ? new Rect(textX, textY + 57f, textW, 29f) : new Rect(box.xMax - 94f, box.y + 15f, 86f, 29f);
                if (AuroraLiquidGlass.GlassButton(cancel, "Hủy tuyến"))
                {
                    navigation.Clear();
                    selectedPlace = -1;
                }
            }

            if (wide && box.yMax - textY >= 202f)
            {
                float legendY = textY + 110f;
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

        private void DrawMap(Rect rect, Vector2 center, Transform car, float scale, bool overview)
        {
            if (Event.current.type != EventType.Repaint) return;
            GUI.BeginGroup(rect);
            try
            {
                var frame = new Rect(0f, 0f, rect.width, rect.height);
                var view = new MapView(frame, center, scale);
                Paint(frame, Sea);
                DrawAtlas(view);
                if (IsRestrictedModeActive(out _))
                {
                    AuroraRaceSession race = AuroraGameModeController.Current.ActiveRace;
                    if (race != null)
                    {
                        if (!race.Finished) DrawRoute(view, race.MapPath, race.NextMapSample, race.MapStart);
                        Vector2 finish = view.ToGui(race.FinishPoint);
                        if (frame.Contains(finish)) DrawRaceFinish(finish);
                    }
                }
                else if (navigation != null && navigation.HasDestination)
                {
                    DrawRoute(view, navigation.Path);
                    Vector2 destination = view.ToGui(navigation.Destination);
                    if (frame.Contains(destination)) DrawDestination(destination);
                }
                DrawPlaces(view, overview);
                Vector2 vehicle = view.ToGui(Flat(car.position));
                if (frame.Contains(vehicle)) DrawVehicle(vehicle, car.forward);
                DrawScale(view, overview);
            }
            finally
            {
                GUI.EndGroup();
            }
        }

        private void DrawAtlas(MapView view)
        {
            if (atlas == null) return;
            Rect bounds = AuroraNavigationMap.AtlasBounds;
            Vector2 northWest = view.ToWorld(Vector2.zero), southEast = view.ToWorld(view.Frame.max);
            float xMin = Mathf.Max(bounds.xMin, northWest.x), xMax = Mathf.Min(bounds.xMax, southEast.x);
            float yMin = Mathf.Max(bounds.yMin, southEast.y), yMax = Mathf.Min(bounds.yMax, northWest.y);
            if (xMax <= xMin || yMax <= yMin) return;
            Vector2 top = view.ToGui(new Vector2(xMin, yMax)), bottom = view.ToGui(new Vector2(xMax, yMin));
            var uv = new Rect((xMin - bounds.xMin) / bounds.width, (yMin - bounds.yMin) / bounds.height,
                (xMax - xMin) / bounds.width, (yMax - yMin) / bounds.height);
            GUI.DrawTextureWithTexCoords(Rect.MinMaxRect(top.x, top.y, bottom.x, bottom.y), atlas, uv, false);
        }

        private void DrawPlaces(MapView view, bool overview)
        {
            for (int i = 0; i < Places.Length; i++)
            {
                Place place = Places[i];
                Vector2 position = view.ToGui(place.Point);
                if (!view.Frame.Contains(position) || selectedPlace == i) continue;
                float size = overview ? 15f : 10f;
                Paint(new Rect(position.x - size / 2f, position.y - size / 2f, size, size), Panel, size / 2f);
                Paint(new Rect(position.x - 3f, position.y - 3f, 6f, 6f), Cyan, 3f);
                if (!overview) continue;
                Rect background = PlaceLabelRect(view, place, position);
                AuroraLiquidGlass.DrawGlassWell(background, 5f);
                GUI.Label(background, place.Label, mapLabel);
            }
        }

        private Rect PlaceLabelRect(MapView view, Place place, Vector2 position)
        {
            Vector2 size = mapLabel.CalcSize(new GUIContent(place.Label)) + new Vector2(10f, 2f);
            float x = place.LabelLeft ? position.x - size.x - 10f : position.x + 10f;
            return new Rect(Mathf.Clamp(x, view.Frame.xMin + 2f, view.Frame.xMax - size.x - 2f),
                Mathf.Clamp(position.y - size.y - 8f, view.Frame.yMin + 2f, view.Frame.yMax - size.y - 2f), size.x, size.y);
        }

        private static void DrawRoute(MapView view, IReadOnlyList<Vector2> path, int firstIndex = 0, Vector2? start = null)
        {
            if (path.Count == 0) return;
            Rect clip = Rect.MinMaxRect(4f, 4f, view.Frame.xMax - 4f, view.Frame.yMax - 4f);
            // Skip sub-pixel samples at low zoom so the entire island route stays cheap to draw.
            for (int pass = 0; pass < 2; pass++)
            {
                float width = pass == 0 ? 7f : 3.5f;
                Color color = pass == 0 ? Panel : RouteColor;
                Vector2 previous = view.ToGui(start ?? path[firstIndex]);
                for (int i = start.HasValue ? firstIndex : firstIndex + 1; i < path.Count; i++)
                {
                    Vector2 point = view.ToGui(path[i]);
                    if (i < path.Count - 1 && (point - previous).sqrMagnitude < 6.25f) continue;
                    Vector2 delta = point - previous;
                    float first = 0f, last = 1f;
                    if (ClipAxis(previous.x, delta.x, clip.xMin, clip.xMax, ref first, ref last) &&
                        ClipAxis(previous.y, delta.y, clip.yMin, clip.yMax, ref first, ref last))
                    {
                        Vector2 clippedStart = previous + delta * first;
                        Line(clippedStart, previous + delta * last, width, color);
                        Paint(new Rect(clippedStart.x - width * .5f, clippedStart.y - width * .5f, width, width), color, width * .5f);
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

        private void DrawScale(MapView view, bool overview)
        {
            var north = new Rect(7f, 7f, 24f, 22f);
            AuroraLiquidGlass.DrawGlassWell(north, 6f);
            GUI.Label(north, "B", badge);
            if (!overview) return;
            float span = view.Scale * 1000f < 100f ? 1000f : view.Scale * 250f < 100f ? 250f : 100f;
            float widthInPixels = span * view.Scale;
            var box = new Rect(8f, view.Frame.yMax - 31f, Mathf.Max(56f, widthInPixels + 12f), 25f);
            AuroraLiquidGlass.DrawGlassWell(box, 6f);
            GUI.Label(new Rect(box.x, box.y, box.width, 18f), FormatDistance(span), badge);
            Paint(new Rect(box.center.x - widthInPixels / 2f, box.yMax - 6f, widthInPixels, 2f), Ink, 1f);
        }

        private string Guidance(out string distance)
        {
            distance = string.Empty;
            if (navigation == null || !navigation.HasDestination) return "Bản đồ";
            if (navigation.Arrived) return "Đã tới đích";
            if (!navigation.HasRoute) return "Trở lại đường";
            if (navigation.TurnDirection == 0)
            {
                distance = FormatDistance(navigation.Distance);
                return "Đi tiếp";
            }
            distance = FormatDistance(navigation.TurnDistance);
            return navigation.TurnDirection < 0 ? "↰  Rẽ trái" : "↱  Rẽ phải";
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
            Vector2 delta = to - from;
            if (delta.sqrMagnitude < .001f) return;
            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, from);
            Paint(new Rect(from.x - .3f, from.y - width * .5f, delta.magnitude + .6f, width), color);
            GUI.matrix = matrix;
        }
    }
}
