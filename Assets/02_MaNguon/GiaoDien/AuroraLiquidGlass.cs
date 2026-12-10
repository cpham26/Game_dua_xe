using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Draws Aurora's glass controls with a rounded-distance shader and live scene blur.
    /// </summary>
    public static class AuroraLiquidGlass
    {
        private static readonly int CleanBackdropTexId = Shader.PropertyToID("_CleanBackdropTex");
        private static readonly int BackdropTexId = Shader.PropertyToID("_BackdropTex");
        private static readonly int RectParamsId = Shader.PropertyToID("_RectParams");
        private static readonly int BackdropUvId = Shader.PropertyToID("_BackdropUV");
        private static readonly int FillColorId = Shader.PropertyToID("_FillColor");
        private static readonly int DarkVeilColorId = Shader.PropertyToID("_DarkVeilColor");
        private static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        private static readonly int SpecParamsId = Shader.PropertyToID("_SpecParams");
        private static readonly int HasBackdropId = Shader.PropertyToID("_HasBackdrop");
        private static readonly int IsCircleId = Shader.PropertyToID("_IsCircle");
        private static readonly int TouchLightId = Shader.PropertyToID("_TouchLight");

        private static readonly Stack<Matrix4x4> MatrixStack = new Stack<Matrix4x4>(4);
        private static readonly Stack<Vector2> RootOriginStack = new Stack<Vector2>(4);
        private static readonly Dictionary<int, ControlMotion> Controls = new Dictionary<int, ControlMotion>();
        private static readonly List<int> IdleControls = new List<int>();
        private static int nextMotionCleanup;

        private struct ControlMotion
        {
            public Vector2 Point;
            public float Hover;
            public float Press;
            public float SegmentPosition;
            public float LastDraw;
            public int LastFrame;

            public Vector4 Light => new Vector4(Point.x, Point.y, Hover, Press);
        }

        private static bool initialized;
        private static Material glassMaterial;
        private static Texture2D whiteTex;
        private static Texture2D dividerTex;

        // Typography styles (neutral high-contrast white/silver)
        private static GUIStyle titleStyle;
        private static GUIStyle heroStyle;
        private static GUIStyle subtitleStyle;
        private static GUIStyle headerStyle;
        private static GUIStyle labelStyle;
        private static GUIStyle mutedStyle;
        private static GUIStyle valueStyle;
        private static GUIStyle speedStyle;
        private static GUIStyle badgeStyle;
        private static GUIStyle keycapStyle;
        private static GUIStyle buttonLabelStyle;
        private static GUIStyle buttonSubLabelStyle;
        private static GUIStyle segmentedLabelStyle;
        private static GUIStyle swatchLabelStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetResources()
        {
            ReleaseResources();
            Application.quitting -= HandleApplicationQuitting;
            Application.quitting += HandleApplicationQuitting;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterEditorLifecycle()
        {
            UnityEditor.EditorApplication.playModeStateChanged -= HandleEditorPlayModeChanged;
            UnityEditor.EditorApplication.playModeStateChanged += HandleEditorPlayModeChanged;
        }

        private static void HandleEditorPlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode ||
                state == UnityEditor.PlayModeStateChange.EnteredEditMode)
                ReleaseResources();
        }
#endif

        private static void HandleApplicationQuitting() => ReleaseResources();

        internal static void ReleaseResources()
        {
            DestroyOwned(glassMaterial);
            DestroyOwned(whiteTex);
            DestroyOwned(dividerTex);
            glassMaterial = null;
            whiteTex = null;
            dividerTex = null;
            initialized = false;
            titleStyle = heroStyle = subtitleStyle = headerStyle = labelStyle = null;
            mutedStyle = valueStyle = speedStyle = badgeStyle = keycapStyle = null;
            buttonLabelStyle = buttonSubLabelStyle = segmentedLabelStyle = swatchLabelStyle = null;

            MatrixStack.Clear();
            RootOriginStack.Clear();
            Controls.Clear();
            IdleControls.Clear();
            nextMotionCleanup = 0;
        }

        private static void DestroyOwned(Object resource)
        {
            if (resource == null) return;
            if (Application.isPlaying) Object.Destroy(resource);
            else Object.DestroyImmediate(resource);
        }

        private static float SafeUiScale =>
            AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                ? AuroraGameSettings.Instance.UiScale
                : 1f;

        private static float SafeTransparency =>
            AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                ? AuroraGameSettings.Instance.GlassTransparency
                : 0.82f;

        private static float SafeBlur =>
            AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                ? AuroraGameSettings.Instance.GlassBlur
                : 0.48f;

        private static int SafeGlassStyle =>
            AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                ? AuroraGameSettings.Instance.GlassStyle
                : 0;

        public static float Scale => Mathf.Clamp(SafeUiScale, 0.85f, 1.25f);
        public static float ScreenW => Screen.width / Mathf.Max(0.5f, Scale);
        public static float ScreenH => Screen.height / Mathf.Max(0.5f, Scale);

        public static Vector2 MousePos
        {
            get
            {
                if (Event.current != null)
                {
                    return MatrixStack.Count > 0
                        ? Event.current.mousePosition
                        : Event.current.mousePosition / Mathf.Max(0.5f, Scale);
                }
                Vector3 mp = Input.mousePosition;
                float s = Mathf.Max(0.5f, Scale);
                return new Vector2(mp.x / s, (Screen.height - mp.y) / s);
            }
        }

        public static GUIStyle TitleStyle { get { EnsureInitialized(); return titleStyle; } }
        public static GUIStyle HeroStyle { get { EnsureInitialized(); return heroStyle; } }
        public static GUIStyle SubtitleStyle { get { EnsureInitialized(); return subtitleStyle; } }
        public static GUIStyle HeaderStyle { get { EnsureInitialized(); return headerStyle; } }
        public static GUIStyle LabelStyle { get { EnsureInitialized(); return labelStyle; } }
        public static GUIStyle MutedStyle { get { EnsureInitialized(); return mutedStyle; } }
        public static GUIStyle ValueStyle { get { EnsureInitialized(); return valueStyle; } }
        public static GUIStyle SpeedStyle { get { EnsureInitialized(); return speedStyle; } }
        public static GUIStyle BadgeStyle { get { EnsureInitialized(); return badgeStyle; } }
        public static GUIStyle KeycapStyle { get { EnsureInitialized(); return keycapStyle; } }

        public static void BeginScaledGui()
        {
            EnsureInitialized();
            if (Event.current.type == EventType.Repaint && Time.frameCount >= nextMotionCleanup)
            {
                nextMotionCleanup = Time.frameCount + 120;
                foreach (var item in Controls)
                    if (Time.frameCount - item.Value.LastFrame > 120) IdleControls.Add(item.Key);
                foreach (int id in IdleControls) Controls.Remove(id);
                IdleControls.Clear();
            }
            MatrixStack.Push(GUI.matrix);
            float s = Scale;
            if (Mathf.Abs(s - 1f) > 0.001f)
            {
                GUIUtility.ScaleAroundPivot(new Vector2(s, s), Vector2.zero);
            }
            RootOriginStack.Push(GUIUtility.GUIToScreenPoint(Vector2.zero));
        }

        public static void EndScaledGui()
        {
            if (RootOriginStack.Count > 0)
            {
                RootOriginStack.Pop();
            }
            if (MatrixStack.Count > 0)
            {
                GUI.matrix = MatrixStack.Pop();
            }
        }

        public static void DrawBackdropDim(Rect rect, float alpha = 0.14f)
        {
            EnsureInitialized();
            if (Event.current == null || Event.current.type != EventType.Repaint || whiteTex == null) return;
            Color prev = GUI.color;
            GUI.color = new Color(0.02f, 0.025f, 0.035f, Mathf.Clamp01(alpha));
            GUI.DrawTexture(rect, whiteTex);
            GUI.color = prev;
        }

        public static void DrawGlassPanel(Rect rect, float radius = 18f, float opacityMul = 1f, bool highlighted = false)
        {
            EnsureInitialized();
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            float trans = SafeTransparency;
            float blur = SafeBlur;
            int styleMode = SafeGlassStyle;
            float uiFactor = Mathf.Clamp(opacityMul, 0.45f, 1.35f);

            Color fillColor;
            Color darkVeil;
            Color rimColor;

            if (styleMode == 1) // Kính sương sáng
            {
                float tintA = Mathf.Clamp(Mathf.Lerp(0.46f, 0.14f, trans) * uiFactor, 0.08f, 0.62f);
                float veilA = Mathf.Clamp(Mathf.Lerp(0.16f, 0.04f, trans) * uiFactor, 0.02f, 0.25f);
                fillColor = new Color(0.92f, 0.97f, 1.00f, tintA);
                darkVeil = new Color(0.07f, 0.11f, 0.16f, veilA);
                rimColor = new Color(0.95f, 0.99f, 1.00f, highlighted ? 0.82f : 0.66f);
            }
            else if (styleMode == 2) // Kính khói tối
            {
                float tintA = Mathf.Clamp(Mathf.Lerp(0.10f, 0.03f, trans) * uiFactor, 0.02f, 0.18f);
                float veilA = Mathf.Clamp(Mathf.Lerp(0.82f, 0.36f, trans) * uiFactor, 0.24f, 0.88f);
                fillColor = new Color(0.88f, 0.91f, 0.96f, tintA);
                darkVeil = new Color(0.025f, 0.04f, 0.065f, veilA);
                rimColor = new Color(0.78f, 0.89f, 1.00f, highlighted ? 0.64f : 0.46f);
            }
            else // Style 0: Pha lê trong suốt (Default)
            {
                float tintA = Mathf.Clamp(Mathf.Lerp(0.20f, 0.045f, trans) * uiFactor, 0.03f, 0.28f);
                float veilA = Mathf.Clamp(Mathf.Lerp(0.62f, 0.14f, trans) * uiFactor, 0.08f, 0.72f);
                fillColor = new Color(0.92f, 0.97f, 1.00f, tintA);
                darkVeil = new Color(0.045f, 0.057f, 0.082f, veilA);
                rimColor = new Color(0.90f, 0.97f, 1.00f, highlighted ? 0.78f : 0.60f);
            }

            float refract = Mathf.Lerp(0.33f, 0.83f, trans);
            float sheen = styleMode == 2 ? 0.07f : Mathf.Lerp(0.075f, 0.14f, trans);
            if (highlighted) sheen += .025f;
            DrawGlassShape(rect, radius, borderPx: highlighted ? 1.35f : 1.1f,
                fillColor, darkVeil, rimColor, Mathf.Lerp(.10f, 1f, blur), refract, sheen, alphaMul: 1f);
        }

        public static void DrawGlassWell(Rect rect, float radius = 12f)
        {
            EnsureInitialized();
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            int style = SafeGlassStyle;
            bool bright = style == 1;
            Color baseColor = style switch
            {
                1 => new Color(.30f, .37f, .44f, .91f),
                2 => new Color(.23f, .28f, .35f, .94f),
                _ => new Color(.26f, .33f, .40f, .93f),
            };
            var tint = new Color(.40f, .65f, .77f, bright ? .125f : .07f);
            var rim = new Color(.68f, .85f, .95f, bright ? .63f : .49f);
            DrawGlassShape(rect, radius, 1.15f, tint, baseColor, rim, 0f, 0f, .065f, 1f, forceNoBackdrop: true);
        }

        public static void DrawGlassPill(Rect rect, bool active = false, Color? accent = null)
        {
            EnsureInitialized();
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            float trans = SafeTransparency;
            float blur = SafeBlur;
            float radius = rect.height * 0.5f;

            Color fillColor;
            Color darkVeil;
            Color rimColor;

            if (accent.HasValue)
            {
                Color c = accent.Value;
                fillColor = new Color(c.r, c.g, c.b, active ? 0.42f : 0.24f);
                darkVeil = new Color(0.03f, 0.04f, 0.06f, Mathf.Lerp(0.30f, 0.10f, trans));
                rimColor = new Color(Mathf.Lerp(c.r, 1f, 0.55f), Mathf.Lerp(c.g, 1f, 0.55f), Mathf.Lerp(c.b, 1f, 0.55f), 0.78f);
            }
            else if (active)
            {
                fillColor = new Color(1.00f, 1.00f, 1.00f, Mathf.Lerp(0.34f, 0.24f, trans));
                darkVeil = new Color(0.04f, 0.05f, 0.08f, Mathf.Lerp(0.22f, 0.10f, trans));
                rimColor = new Color(1.00f, 1.00f, 1.00f, 0.82f);
            }
            else
            {
                fillColor = new Color(1.00f, 1.00f, 1.00f, Mathf.Lerp(0.14f, 0.06f, trans));
                darkVeil = new Color(0.03f, 0.04f, 0.06f, Mathf.Lerp(0.32f, 0.12f, trans));
                rimColor = new Color(1.00f, 1.00f, 1.00f, 0.36f);
            }

            DrawGlassShape(rect, radius, active ? 1.25f : 1.0f, fillColor, darkVeil, rimColor,
                blur * 0.85f, refract: 0.28f, sheen: active ? 0.14f : 0.07f, alphaMul: 1f);
        }

        public static bool GlassButton(Rect rect, string label, bool active = false, bool primary = false, string subtitle = null)
        {
            EnsureInitialized();
            Event e = Event.current;
            bool hover = GUI.enabled && e != null && rect.Contains(e.mousePosition);
            bool clicked = false;

            int controlId = GUIUtility.GetControlID(FocusType.Passive, rect);
            if (e != null && GUI.enabled)
            {
                switch (e.GetTypeForControl(controlId))
                {
                    case EventType.MouseDown:
                        if (e.button == 0 && rect.Contains(e.mousePosition))
                        {
                            GUIUtility.hotControl = controlId;
                            e.Use();
                        }
                        break;
                    case EventType.MouseUp:
                        if (GUIUtility.hotControl == controlId)
                        {
                            GUIUtility.hotControl = 0;
                            if (rect.Contains(e.mousePosition))
                            {
                                clicked = true;
                            }
                            e.Use();
                        }
                        break;
                    case EventType.MouseDrag:
                        if (GUIUtility.hotControl == controlId) e.Use();
                        break;
                }
            }

            bool pressed = GUIUtility.hotControl == controlId && hover;

            if (e != null && e.type == EventType.Repaint)
            {
                float alpha = GUI.enabled ? 1f : 0.46f;
                float trans = SafeTransparency;
                float blur = SafeBlur;
                ControlMotion motion = AnimateControl(controlId, rect, e.mousePosition, hover, pressed);
                float inset = 1.3f * motion.Press;
                float sideInset = Mathf.Min(rect.width * .03f, 4f) * motion.Press;
                Rect drawRect = new Rect(rect.x + sideInset, rect.y + inset * 1.2f,
                    rect.width - sideInset * 2f, rect.height - inset * 2f);
                float radius = Mathf.Min(drawRect.height * .5f, string.IsNullOrEmpty(subtitle) ? 24f : 20f);

                Color fillColor;
                Color darkVeil;
                Color rimColor;
                float borderPx = 1.05f;
                float sheen = 0.09f;

                if (primary)
                {
                    float pearlA = Mathf.Lerp(.83f, .92f, motion.Hover);
                    fillColor = new Color(0.94f, 0.975f, 1.00f, pearlA);
                    darkVeil = Color.clear;
                    rimColor = new Color(1.00f, 1.00f, 1.00f, 0.98f);
                    borderPx = 1.35f;
                    sheen = Mathf.Lerp(.12f, .18f, motion.Hover);
                }
                else if (active)
                {
                    fillColor = new Color(.93f, .98f, 1.00f, Mathf.Lerp(.26f, .35f, motion.Hover));
                    darkVeil = new Color(0.04f, 0.05f, 0.08f, Mathf.Lerp(0.22f, 0.10f, trans));
                    rimColor = new Color(1.00f, 1.00f, 1.00f, 0.82f);
                    borderPx = 1.25f;
                    sheen = 0.14f;
                }
                else
                {
                    float idleTint = Mathf.Lerp(0.16f, 0.08f, trans);
                    fillColor = new Color(.92f, .97f, 1.00f, idleTint + .10f * motion.Hover);
                    float idleVeil = Mathf.Lerp(0.32f, 0.12f, trans);
                    darkVeil = new Color(.045f, .057f, .082f, idleVeil);
                    rimColor = new Color(.88f, .95f, 1.00f, Mathf.Lerp(.50f, .70f, motion.Hover));
                    borderPx = Mathf.Lerp(.95f, 1.15f, motion.Hover);
                    sheen = Mathf.Lerp(.08f, .13f, motion.Hover);
                }

                DrawGlassShape(drawRect, radius, borderPx, fillColor, darkVeil, rimColor,
                    blur * .85f, refract: .37f + .14f * motion.Press, sheen: sheen, alphaMul: alpha, touchLight: motion.Light);

                Color prev = GUI.color;
                Color origBtnText = buttonLabelStyle.normal.textColor;
                Color origSubText = buttonSubLabelStyle.normal.textColor;

                if (primary)
                {
                    buttonLabelStyle.normal.textColor = new Color(0.055f, 0.07f, 0.095f, alpha);
                    buttonSubLabelStyle.normal.textColor = new Color(0.14f, 0.18f, 0.24f, 0.88f * alpha);
                }
                else
                {
                    buttonLabelStyle.normal.textColor = new Color(1f, 1f, 1f, alpha);
                    buttonSubLabelStyle.normal.textColor = new Color(0.90f, 0.93f, 0.97f, 0.88f * alpha);
                }

                if (string.IsNullOrEmpty(subtitle))
                {
                    buttonLabelStyle.fontSize = rect.height >= 42f ? 14 : (rect.height <= 26f ? 11 : 13);
                    buttonLabelStyle.alignment = TextAnchor.MiddleCenter;
                    if (primary) GUI.Label(drawRect, label ?? string.Empty, buttonLabelStyle);
                    else DrawShadowedLabel(drawRect, label ?? string.Empty, buttonLabelStyle);
                }
                else
                {
                    bool leftAlign = drawRect.width >= 190f;
                    float padX = leftAlign ? 16f : 10f;
                    float titleH = Mathf.Min(22f, drawRect.height * 0.54f);
                    Rect titleRect = new Rect(drawRect.x + padX, drawRect.y + 6f, Mathf.Max(20f, drawRect.width - padX * 2f), titleH);
                    Rect subRect = new Rect(drawRect.x + padX, titleRect.yMax, Mathf.Max(20f, drawRect.width - padX * 2f), Mathf.Max(14f, drawRect.height - titleH - 10f));

                    buttonLabelStyle.fontSize = 14;
                    buttonLabelStyle.alignment = leftAlign ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                    buttonSubLabelStyle.alignment = leftAlign ? TextAnchor.UpperLeft : TextAnchor.UpperCenter;

                    if (primary)
                    {
                        GUI.Label(titleRect, label ?? string.Empty, buttonLabelStyle);
                        GUI.Label(subRect, subtitle, buttonSubLabelStyle);
                    }
                    else
                    {
                        DrawShadowedLabel(titleRect, label ?? string.Empty, buttonLabelStyle);
                        DrawShadowedLabel(subRect, subtitle, buttonSubLabelStyle);
                    }
                    buttonLabelStyle.alignment = TextAnchor.MiddleCenter;
                }

                buttonLabelStyle.normal.textColor = origBtnText;
                buttonSubLabelStyle.normal.textColor = origSubText;
                GUI.color = prev;
            }

            if (clicked) AuroraAudioSystem.PlayUiClickIfAvailable();
            return clicked;
        }

        public static bool GlassToggle(Rect rect, string label, bool value)
        {
            EnsureInitialized();
            Event e = Event.current;
            bool hover = GUI.enabled && e != null && rect.Contains(e.mousePosition);
            bool next = value;

            int controlId = GUIUtility.GetControlID(FocusType.Passive, rect);
            if (e != null && GUI.enabled)
            {
                switch (e.GetTypeForControl(controlId))
                {
                    case EventType.MouseDown:
                        if (e.button == 0 && rect.Contains(e.mousePosition))
                        {
                            GUIUtility.hotControl = controlId;
                            e.Use();
                        }
                        break;
                    case EventType.MouseUp:
                        if (GUIUtility.hotControl == controlId)
                        {
                            GUIUtility.hotControl = 0;
                            if (rect.Contains(e.mousePosition)) next = !value;
                            e.Use();
                        }
                        break;
                }
            }

            if (e != null && e.type == EventType.Repaint)
            {
                float alpha = GUI.enabled ? 1f : 0.5f;
                if (hover)
                {
                    DrawGlassShape(rect, 10f, 0.85f,
                        new Color(1f, 1f, 1f, 0.08f), new Color(0.03f, 0.04f, 0.06f, 0.08f),
                        new Color(1f, 1f, 1f, 0.24f), SafeBlur * 0.5f, 0.1f, 0.04f, alpha);
                }

                float switchW = 44f;
                float switchH = 24f;
                Rect labelRect = new Rect(rect.x + 10f, rect.y, Mathf.Max(20f, rect.width - switchW - 22f), rect.height);
                Rect switchRect = new Rect(rect.xMax - switchW - 8f, rect.y + (rect.height - switchH) * 0.5f, switchW, switchH);

                Color origLbl = labelStyle.normal.textColor;
                labelStyle.normal.textColor = new Color(origLbl.r, origLbl.g, origLbl.b, origLbl.a * alpha);
                DrawShadowedLabel(labelRect, label ?? string.Empty, labelStyle);
                labelStyle.normal.textColor = origLbl;

                Color swFill = value ? new Color(0.26f, 0.86f, 0.56f, 0.62f) : new Color(1f, 1f, 1f, 0.10f);
                Color swVeil = value ? new Color(0.04f, 0.14f, 0.10f, 0.18f) : new Color(0.03f, 0.04f, 0.06f, 0.28f);
                Color swRim = value ? new Color(0.84f, 1.00f, 0.92f, 0.88f) : new Color(1f, 1f, 1f, 0.36f);
                DrawGlassShape(switchRect, switchH * 0.5f, 1.05f, swFill, swVeil, swRim, SafeBlur * 0.6f, 0.16f, 0.10f, alpha);

                float knobSize = switchH - 4f;
                float knobX = value ? (switchRect.xMax - knobSize - 2f) : (switchRect.x + 2f);
                Rect knobRect = new Rect(knobX, switchRect.y + 2f, knobSize, knobSize);
                DrawCircleShape(knobRect,
                    new Color(1f, 1f, 1f, 0.98f), Color.clear,
                    new Color(1f, 1f, 1f, 1.00f), sheen: 0.22f, alphaMul: alpha, useBackdrop: false);
            }

            if (next != value) AuroraAudioSystem.PlayUiClickIfAvailable();
            return next;
        }

        public static float GlassSlider(Rect rect, string label, float value, float min, float max, string valueText)
        {
            EnsureInitialized();
            Event e = Event.current;
            float clamped = Mathf.Clamp(value, min, max);
            float t = max > min ? Mathf.InverseLerp(min, max, clamped) : 0f;

            float padX = 10f;
            float topH = Mathf.Min(20f, rect.height * 0.48f);
            Rect labelRect = new Rect(rect.x + padX, rect.y, Mathf.Max(20f, rect.width * 0.66f - padX), topH);
            Rect valRect = new Rect(rect.x + rect.width * 0.55f, rect.y, rect.width * 0.45f - padX, topH);

            float trackY = rect.y + topH + Mathf.Max(6f, (rect.height - topH - 8f) * 0.45f);
            Rect trackRect = new Rect(rect.x + padX, trackY, Mathf.Max(24f, rect.width - padX * 2f), 6f);
            Rect hitRect = new Rect(trackRect.x - 8f, trackRect.y - 10f, trackRect.width + 16f, 26f);

            int controlId = GUIUtility.GetControlID(FocusType.Passive, hitRect);
            if (e != null && GUI.enabled)
            {
                switch (e.GetTypeForControl(controlId))
                {
                    case EventType.MouseDown:
                        if (e.button == 0 && hitRect.Contains(e.mousePosition))
                        {
                            GUIUtility.hotControl = controlId;
                            AuroraAudioSystem.PlayUiClickIfAvailable();
                            float nt = Mathf.Clamp01((e.mousePosition.x - trackRect.x) / Mathf.Max(1f, trackRect.width));
                            clamped = Mathf.Lerp(min, max, nt);
                            t = nt;
                            e.Use();
                        }
                        break;
                    case EventType.MouseDrag:
                        if (GUIUtility.hotControl == controlId)
                        {
                            float nt = Mathf.Clamp01((e.mousePosition.x - trackRect.x) / Mathf.Max(1f, trackRect.width));
                            clamped = Mathf.Lerp(min, max, nt);
                            t = nt;
                            e.Use();
                        }
                        break;
                    case EventType.MouseUp:
                        if (GUIUtility.hotControl == controlId)
                        {
                            GUIUtility.hotControl = 0;
                            e.Use();
                        }
                        break;
                }
            }

            if (e != null && e.type == EventType.Repaint)
            {
                float alpha = GUI.enabled ? 1f : 0.5f;
                Color origLbl = labelStyle.normal.textColor;
                Color origVal = valueStyle.normal.textColor;
                labelStyle.normal.textColor = new Color(origLbl.r, origLbl.g, origLbl.b, origLbl.a * alpha);
                valueStyle.normal.textColor = new Color(origVal.r, origVal.g, origVal.b, origVal.a * alpha);
                DrawShadowedLabel(labelRect, label ?? string.Empty, labelStyle);
                DrawShadowedLabel(valRect, valueText ?? string.Empty, valueStyle);
                labelStyle.normal.textColor = origLbl;
                valueStyle.normal.textColor = origVal;

                DrawGlassShape(trackRect, 3f, 0.85f,
                    new Color(1f, 1f, 1f, 0.12f), new Color(0.03f, 0.04f, 0.06f, 0.28f),
                    new Color(1f, 1f, 1f, 0.26f), SafeBlur * 0.4f, 0.0f, 0.04f, alpha);

                float fillW = Mathf.Max(trackRect.height, trackRect.width * t);
                if (t > 0.004f)
                {
                    Rect fillRect = new Rect(trackRect.x, trackRect.y, Mathf.Min(trackRect.width, fillW), trackRect.height);
                    DrawGlassShape(fillRect, 3f, 0.75f,
                        new Color(1f, 1f, 1f, 0.94f), Color.clear,
                        new Color(1f, 1f, 1f, 0.98f), 0f, 0f, 0.12f, alpha, forceNoBackdrop: true);
                }

                float knobSize = GUIUtility.hotControl == controlId ? 18f : 16f;
                float knobCenterX = trackRect.x + trackRect.width * t;
                Rect knobRect = new Rect(knobCenterX - knobSize * 0.5f, trackRect.y + (trackRect.height - knobSize) * 0.5f, knobSize, knobSize);
                DrawCircleShape(knobRect,
                    new Color(1f, 1f, 1f, 0.98f), Color.clear,
                    new Color(1f, 1f, 1f, 1.00f), sheen: 0.22f, alphaMul: alpha, useBackdrop: false);
            }

            return clamped;
        }

        private static ControlMotion AnimateControl(int id, Rect rect, Vector2 pointer, bool hover, bool pressed)
        {
            int frame = Time.frameCount;
            float now = Time.unscaledTime;
            bool exists = Controls.TryGetValue(id, out ControlMotion motion);
            if (exists && motion.LastFrame == frame) return motion;
            bool fresh = !exists || now - motion.LastDraw > .24f;
            if (fresh)
            {
                if (!hover)
                {
                    Controls.Remove(id);
                    return default;
                }
                motion = default;
            }

            float dt = Mathf.Min(fresh ? Time.unscaledDeltaTime : now - motion.LastDraw, .05f);
            if (hover)
            {
                Vector2 point = new Vector2(Mathf.InverseLerp(rect.xMin, rect.xMax, pointer.x),
                    Mathf.InverseLerp(rect.yMax, rect.yMin, pointer.y));
                motion.Point = motion.Hover < .01f ? point : Vector2.Lerp(motion.Point, point, 1f - Mathf.Exp(-27f * dt));
            }
            motion.Hover = Mathf.Lerp(motion.Hover, hover ? 1f : 0f, 1f - Mathf.Exp(-(hover ? 19f : 13f) * dt));
            motion.Press = Mathf.Lerp(motion.Press, pressed ? 1f : 0f, 1f - Mathf.Exp(-(pressed ? 39f : 18f) * dt));
            motion.LastFrame = frame;
            motion.LastDraw = now;
            if (hover || motion.Hover > .005f || motion.Press > .005f) Controls[id] = motion;
            else Controls.Remove(id);
            return motion;
        }

        private static float AnimateSelection(int id, int selected)
        {
            int frame = Time.frameCount;
            float now = Time.unscaledTime;
            if (!Controls.TryGetValue(id, out ControlMotion motion) || now - motion.LastDraw > .24f)
                motion.SegmentPosition = selected;
            else if (motion.LastFrame != frame)
                motion.SegmentPosition = Mathf.Lerp(motion.SegmentPosition, selected,
                    1f - Mathf.Exp(-17f * Mathf.Min(now - motion.LastDraw, .05f)));
            motion.LastFrame = frame;
            motion.LastDraw = now;
            Controls[id] = motion;
            return motion.SegmentPosition;
        }

        public static int GlassSegmented(Rect rect, string[] labels, int selected) =>
            GlassSegmented(rect, labels, selected, out _);

        public static int GlassSegmented(Rect rect, string[] labels, int selected, out bool clicked)
        {
            clicked = false;
            EnsureInitialized();
            if (labels == null || labels.Length == 0) return selected;

            Event e = Event.current;
            int next = selected;
            float trans = SafeTransparency;
            float blur = SafeBlur;
            int selectionId = GUIUtility.GetControlID(FocusType.Passive, rect);

            if (e != null && e.type == EventType.Repaint)
            {
                DrawGlassShape(rect, rect.height * 0.5f, 0.95f,
                    new Color(1f, 1f, 1f, Mathf.Lerp(0.10f, 0.04f, trans)),
                    new Color(0.03f, 0.04f, 0.06f, Mathf.Lerp(0.32f, 0.12f, trans)),
                    new Color(1f, 1f, 1f, 0.26f),
                    blur * 0.65f, refract: 0.16f, sheen: 0.04f, alphaMul: 1f);
            }

            float pad = 3f;
            float gap = 3f;
            float innerW = Mathf.Max(10f, rect.width - pad * 2f - gap * (labels.Length - 1));
            float segW = innerW / labels.Length;
            float segH = Mathf.Max(16f, rect.height - pad * 2f);

            if (e != null && e.type == EventType.Repaint && selected >= 0 && selected < labels.Length)
            {
                float position = Mathf.Clamp(AnimateSelection(selectionId, selected), 0f, labels.Length - 1);
                var selection = new Rect(rect.x + pad + position * (segW + gap), rect.y + pad, segW, segH);
                DrawGlassShape(selection, segH * .5f, 1.2f,
                    new Color(.91f, .97f, 1f, .28f), new Color(.055f, .075f, .105f, .23f),
                    new Color(.91f, .97f, 1f, .80f), blur * .78f, .40f, .13f, GUI.enabled ? 1f : .5f);
            }

            for (int i = 0; i < labels.Length; i++)
            {
                Rect segRect = new Rect(rect.x + pad + i * (segW + gap), rect.y + pad, segW, segH);
                bool isSel = i == selected;
                bool hover = GUI.enabled && e != null && segRect.Contains(e.mousePosition);

                int controlId = GUIUtility.GetControlID(FocusType.Passive, segRect);
                if (e != null && GUI.enabled)
                {
                    if (e.type == EventType.MouseDown && e.button == 0 && segRect.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = controlId;
                        e.Use();
                    }
                    else if (e.type == EventType.MouseUp && GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        if (segRect.Contains(e.mousePosition))
                        {
                            next = i;
                            clicked = true;
                        }
                        e.Use();
                    }
                }

                if (e != null && e.type == EventType.Repaint)
                {
                    float alpha = GUI.enabled ? 1f : 0.5f;
                    ControlMotion motion = AnimateControl(controlId, segRect, e.mousePosition, hover,
                        hover && GUIUtility.hotControl == controlId);
                    if (motion.Hover > .01f)
                    {
                        DrawGlassShape(segRect, segH * .5f, .85f,
                            new Color(.90f, .97f, 1f, .15f), Color.clear, new Color(.92f, .97f, 1f, .55f),
                            0f, 0f, .08f, alpha * motion.Hover * .8f, forceNoBackdrop: true, touchLight: motion.Light);
                    }

                    Color prev = GUI.color;
                    segmentedLabelStyle.fontSize = (labels.Length >= 4 || segW < 104f) ? 11 : 12;
                    segmentedLabelStyle.fontStyle = isSel ? FontStyle.Bold : FontStyle.Normal;
                    segmentedLabelStyle.normal.textColor = isSel
                        ? new Color(1f, 1f, 1f, alpha)
                        : (hover ? new Color(0.98f, 0.99f, 1.00f, 0.96f * alpha) : new Color(0.88f, 0.91f, 0.95f, 0.88f * alpha));

                    Rect labelInsetRect = new Rect(segRect.x + 4f, segRect.y, Mathf.Max(8f, segRect.width - 8f), segRect.height);
                    DrawShadowedLabel(labelInsetRect, labels[i] ?? string.Empty, segmentedLabelStyle);
                    GUI.color = prev;
                }
            }

            if (next != selected) AuroraAudioSystem.PlayUiClickIfAvailable();
            return next;
        }

        public static bool GlassSwatch(Rect rect, Color swatchColor, string label, bool selected)
        {
            EnsureInitialized();
            Event e = Event.current;
            bool hover = GUI.enabled && e != null && rect.Contains(e.mousePosition);
            bool clicked = false;

            int controlId = GUIUtility.GetControlID(FocusType.Passive, rect);
            if (e != null && GUI.enabled)
            {
                if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
                {
                    GUIUtility.hotControl = controlId;
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && GUIUtility.hotControl == controlId)
                {
                    GUIUtility.hotControl = 0;
                    if (rect.Contains(e.mousePosition)) clicked = true;
                    e.Use();
                }
            }

            if (e != null && e.type == EventType.Repaint)
            {
                float trans = SafeTransparency;
                float blur = SafeBlur;
                Color bgFill = selected
                    ? new Color(1f, 1f, 1f, 0.28f)
                    : new Color(1f, 1f, 1f, hover ? 0.16f : Mathf.Lerp(0.12f, 0.05f, trans));
                Color bgVeil = new Color(0.03f, 0.04f, 0.06f, selected ? 0.12f : Mathf.Lerp(0.28f, 0.12f, trans));
                Color bgRim = new Color(1f, 1f, 1f, selected ? 0.88f : (hover ? 0.58f : 0.32f));

                DrawGlassShape(rect, rect.height * 0.5f, selected ? 1.3f : 0.95f,
                    bgFill, bgVeil, bgRim, blur * 0.7f, 0.18f, selected ? 0.14f : 0.06f, 1f);

                bool showText = !string.IsNullOrEmpty(label) && rect.width >= 58f;
                float orbSize = Mathf.Clamp(Mathf.Min(rect.height - 10f, showText ? 18f : rect.width - 10f), 12f, 26f);
                Rect orbRect = showText
                    ? new Rect(rect.x + 8f, rect.y + (rect.height - orbSize) * 0.5f, orbSize, orbSize)
                    : new Rect(rect.x + (rect.width - orbSize) * 0.5f, rect.y + (rect.height - orbSize) * 0.5f, orbSize, orbSize);

                // Solid, vibrant sRGB paint orb (converted accurately inside shader without 0.5 vertex alpha!)
                DrawCircleShape(orbRect,
                    new Color(swatchColor.r, swatchColor.g, swatchColor.b, 1f),
                    Color.clear,
                    selected ? new Color(1f, 1f, 1f, 0.98f) : new Color(1f, 1f, 1f, 0.60f),
                    sheen: 0.24f, alphaMul: 1f, useBackdrop: false);

                if (showText)
                {
                    Color prev = GUI.color;
                    Rect txtRect = new Rect(orbRect.xMax + 6f, rect.y, rect.xMax - orbRect.xMax - 10f, rect.height);
                    swatchLabelStyle.fontStyle = selected ? FontStyle.Bold : FontStyle.Normal;
                    swatchLabelStyle.normal.textColor = selected ? Color.white : new Color(0.92f, 0.94f, 0.97f, 0.90f);
                    DrawShadowedLabel(txtRect, label, swatchLabelStyle);
                    GUI.color = prev;
                }
            }

            return clicked;
        }

        public static void DrawGlassProgressBar(Rect rect, float value01, Color fillColor)
        {
            EnsureInitialized();
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            float t = Mathf.Clamp01(value01);
            float radius = rect.height * 0.5f;

            DrawGlassShape(rect, radius, 0.85f,
                new Color(1f, 1f, 1f, 0.11f), new Color(0.03f, 0.04f, 0.06f, 0.28f),
                new Color(1f, 1f, 1f, 0.28f), SafeBlur * 0.4f, 0.1f, 0.05f, 1f);

            if (t > 0.005f)
            {
                float fillW = Mathf.Clamp(rect.width * t, Mathf.Min(rect.height, rect.width), rect.width);
                Rect fillRect = new Rect(rect.x, rect.y, fillW, rect.height);
                float a = Mathf.Clamp01(fillColor.a <= 0f ? 0.95f : fillColor.a);
                DrawGlassShape(fillRect, radius, 0.85f,
                    new Color(fillColor.r, fillColor.g, fillColor.b, a), Color.clear,
                    new Color(1f, 1f, 1f, 0.86f), 0f, 0f, 0.16f, 1f, forceNoBackdrop: true);
            }
        }

        public static void DrawGlassDivider(Rect rect)
        {
            EnsureInitialized();
            if (Event.current == null || Event.current.type != EventType.Repaint || dividerTex == null) return;
            Rect line = new Rect(rect.x, rect.y + (rect.height - 1f) * 0.5f, rect.width, Mathf.Max(1f, Mathf.Min(2f, rect.height)));
            Color prev = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(line, dividerTex);
            GUI.color = prev;
        }

        public static void DrawStatusDot(Rect rect, Color color)
        {
            EnsureInitialized();
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            DrawCircleShape(rect,
                new Color(color.r, color.g, color.b, 1f),
                Color.clear,
                new Color(1f, 1f, 1f, 0.68f),
                sheen: 0.22f, alphaMul: 1f, useBackdrop: false);
        }

        public static void DrawShadowedLabel(Rect rect, string text, GUIStyle style)
        {
            if (string.IsNullOrEmpty(text) || style == null) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            Color origTextColor = style.normal.textColor;
            Color prevGui = GUI.color;

            style.normal.textColor = new Color(0.01f, 0.015f, 0.025f, 0.78f * origTextColor.a);
            GUI.Label(new Rect(rect.x, rect.y + 1f, rect.width, rect.height), text, style);

            style.normal.textColor = origTextColor;
            GUI.Label(rect, text, style);
            GUI.color = prevGui;
        }

        private static Vector4 ToVec4(Color c) => new Vector4(c.r, c.g, c.b, c.a);

        private static void DrawGlassShape(
            Rect rect, float radius, float borderPx,
            Color fillColor, Color darkVeil, Color rimColor,
            float blurAmount, float refract, float sheen, float alphaMul,
            bool forceNoBackdrop = false, Vector4 touchLight = default, bool isCircle = false)
        {
            if (rect.width <= 0.5f || rect.height <= 0.5f) return;

            if (glassMaterial == null)
            {
                if (whiteTex != null)
                {
                    float opacity = Mathf.Clamp01(fillColor.a + darkVeil.a);
                    Color mixed = Color.Lerp(darkVeil, fillColor, fillColor.a / Mathf.Max(.001f, opacity));
                    mixed.a = opacity * alphaMul;
                    GUI.DrawTexture(rect, whiteTex, ScaleMode.StretchToFill, true, 0f, mixed, 0f, radius);
                }
                return;
            }

            Vector2 origin = RootOriginStack.Count > 0 ? RootOriginStack.Peek() : Vector2.zero;
            Vector2 tl = GUIUtility.GUIToScreenPoint(new Vector2(rect.xMin, rect.yMin)) - origin;
            Vector2 br = GUIUtility.GUIToScreenPoint(new Vector2(rect.xMax, rect.yMax)) - origin;

            float physW = Mathf.Max(1f, br.x - tl.x);
            float physH = Mathf.Max(1f, br.y - tl.y);
            float scale = physW / Mathf.Max(1f, rect.width);

            float sw = Mathf.Max(1f, Screen.width);
            float sh = Mathf.Max(1f, Screen.height);
            Vector4 screenUv = new Vector4(
                tl.x / sw,
                1f - br.y / sh,
                physW / sw,
                physH / sh);

            bool settingsOpen = AuroraSettingsOverlay.IsOpen;
            Texture settingsBackdrop = settingsOpen ? AuroraGlassBackdrop.SettingsBackdrop : null;
            bool hasBackdrop = !forceNoBackdrop &&
                (settingsOpen ? settingsBackdrop != null : AuroraGlassBackdrop.HasValidBackdrop);
            Texture cleanTex = hasBackdrop ? settingsBackdrop ?? AuroraGlassBackdrop.CleanTexture : Texture2D.blackTexture;
            Texture blurTex = hasBackdrop ? settingsBackdrop ?? AuroraGlassBackdrop.BlurredTexture : Texture2D.blackTexture;
            // When clean and blur point to the exact same texture (e.g. Settings backdrop), force blur=1
            // so AuroraLiquidGlassUI.shader takes the single-sample path instead of fetching it twice.
            float effectiveBlur = (hasBackdrop && ReferenceEquals(cleanTex, blurTex)) ? 1f : Mathf.Clamp01(blurAmount);

            glassMaterial.SetTexture(CleanBackdropTexId, cleanTex);
            glassMaterial.SetTexture(BackdropTexId, blurTex);
            glassMaterial.SetVector(RectParamsId, new Vector4(physW, physH, radius * scale, borderPx * Mathf.Max(0.85f, scale * 0.9f)));
            glassMaterial.SetVector(BackdropUvId, screenUv);
            // Use SetVector so sRGB values pass raw without Unity automatic sRGB->Linear mutation
            glassMaterial.SetVector(FillColorId, ToVec4(fillColor));
            glassMaterial.SetVector(DarkVeilColorId, ToVec4(darkVeil));
            glassMaterial.SetVector(RimColorId, ToVec4(rimColor));
            glassMaterial.SetVector(SpecParamsId, new Vector4(effectiveBlur, refract, sheen, Mathf.Clamp01(alphaMul)));
            glassMaterial.SetFloat(HasBackdropId, hasBackdrop ? 1f : 0f);
            glassMaterial.SetFloat(IsCircleId, isCircle ? 1f : 0f);
            glassMaterial.SetVector(TouchLightId, touchLight);

            Graphics.DrawTexture(rect, whiteTex != null ? whiteTex : Texture2D.whiteTexture, glassMaterial);
        }

        private static void DrawCircleShape(
            Rect rect, Color fillColor, Color darkVeil, Color rimColor,
            float sheen, float alphaMul, bool useBackdrop)
        {
            DrawGlassShape(rect, Mathf.Min(rect.width, rect.height) * .5f, 1f, fillColor, darkVeil, rimColor,
                0f, 0f, sheen, alphaMul, forceNoBackdrop: !useBackdrop, isCircle: true);
        }

        private static void EnsureInitialized()
        {
            if (initialized && whiteTex != null && titleStyle != null && glassMaterial != null) return;
            initialized = true;

            if (whiteTex == null)
            {
                whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
                {
                    name = "Aurora Glass White",
                    hideFlags = HideFlags.DontSave
                };
                whiteTex.SetPixel(0, 0, Color.white);
                whiteTex.Apply(false, true);
            }

            if (glassMaterial == null)
            {
                Shader glassShader = Resources.Load<Shader>("Shaders/AuroraLiquidGlassUI");
                if (glassShader == null) glassShader = Shader.Find("Aurora/LiquidGlassUI");
                if (glassShader != null && glassShader.isSupported)
                {
                    glassMaterial = new Material(glassShader)
                    {
                        name = "Aurora Liquid Glass SDF Material",
                        hideFlags = HideFlags.DontSave
                    };
                }
            }

            if (dividerTex == null)
            {
                dividerTex = BuildDividerTex(128);
            }

            if (titleStyle == null)
            {
                heroStyle = MakeTextStyle(30, FontStyle.Bold, new Color(1.00f, 1.00f, 1.00f, 1f), TextAnchor.MiddleLeft);
                titleStyle = MakeTextStyle(20, FontStyle.Bold, new Color(0.99f, 0.995f, 1f, 1f), TextAnchor.MiddleLeft);
                subtitleStyle = MakeTextStyle(12, FontStyle.Normal, new Color(0.88f, 0.91f, 0.95f, 0.92f), TextAnchor.MiddleLeft);
                headerStyle = MakeTextStyle(14, FontStyle.Bold, new Color(0.98f, 0.99f, 1f, 0.99f), TextAnchor.MiddleLeft);
                labelStyle = MakeTextStyle(13, FontStyle.Normal, new Color(0.98f, 0.99f, 1f, 0.98f), TextAnchor.MiddleLeft);
                mutedStyle = MakeTextStyle(12, FontStyle.Normal, new Color(0.86f, 0.89f, 0.94f, 0.90f), TextAnchor.MiddleLeft);
                valueStyle = MakeTextStyle(13, FontStyle.Bold, new Color(0.99f, 0.995f, 1f, 0.99f), TextAnchor.MiddleRight);
                speedStyle = MakeTextStyle(48, FontStyle.Bold, new Color(1.00f, 1.00f, 1.00f, 1f), TextAnchor.MiddleRight);
                badgeStyle = MakeTextStyle(11, FontStyle.Bold, new Color(0.98f, 0.99f, 1f, 0.99f), TextAnchor.MiddleCenter);
                keycapStyle = MakeTextStyle(11, FontStyle.Bold, new Color(0.98f, 0.99f, 1f, 0.99f), TextAnchor.MiddleCenter);

                buttonLabelStyle = MakeTextStyle(13, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
                buttonSubLabelStyle = MakeTextStyle(11, FontStyle.Normal, new Color(0.90f, 0.93f, 0.97f, 0.90f), TextAnchor.UpperLeft);
                segmentedLabelStyle = MakeTextStyle(12, FontStyle.Normal, Color.white, TextAnchor.MiddleCenter);
                swatchLabelStyle = MakeTextStyle(12, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            }
        }

        private static GUIStyle MakeTextStyle(int size, FontStyle fontStyle, Color color, TextAnchor align)
        {
            var style = new GUIStyle
            {
                fontSize = size,
                fontStyle = fontStyle,
                alignment = align,
                wordWrap = false,
                clipping = TextClipping.Clip,
                richText = false
            };
            style.normal.textColor = color;
            return style;
        }

        private static Texture2D BuildDividerTex(int width)
        {
            var tex = new Texture2D(width, 2, TextureFormat.RGBA32, false)
            {
                name = "Aurora Glass Divider",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color[] pixels = new Color[width * 2];
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                float fade = Mathf.Sin(u * Mathf.PI);
                fade = Mathf.Pow(Mathf.Clamp01(fade), 0.7f);
                pixels[x] = new Color(0.02f, 0.025f, 0.035f, fade * 0.22f);
                pixels[width + x] = new Color(1.0f, 1.0f, 1.0f, fade * 0.28f);
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }
    }
}
