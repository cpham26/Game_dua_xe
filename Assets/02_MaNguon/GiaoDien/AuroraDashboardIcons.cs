using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.UI
{
    internal static class AuroraDashboardIcons
    {
        internal enum Symbol
        {
            Left, Right, Hazard, Headlight, HighBeam, Brake, Abs, Traction, Wing, Boost, Road, Dirt, Wet,
            TurnLeft, TurnRight, UTurn
        }
        private static readonly Dictionary<Symbol, Texture2D> Icons = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            foreach (var texture in Icons.Values)
            {
                if (texture != null) Object.Destroy(texture);
            }
            Icons.Clear();
        }

        internal static void Draw(Rect rect, Symbol symbol, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!Icons.TryGetValue(symbol, out Texture2D texture))
                Icons[symbol] = texture = Create(symbol);
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit);
            GUI.color = previous;
        }

        private static Texture2D Create(Symbol symbol)
        {
            const int size = 72;
            const float units = 24f;
            const float pixel = units / size;
            var strokes = new List<(Vector2 a, Vector2 b, float radius)>();
            void Add(float weight, params (float x, float y)[] points)
            {
                for (int i = 1; i < points.Length; i++)
                    strokes.Add((new Vector2(points[i - 1].x, points[i - 1].y),
                        new Vector2(points[i].x, points[i].y), weight * .5f));
            }
            void Line(params (float x, float y)[] points) => Add(1.6f, points);
            void Arc(float radius, float start, float end)
            {
                int steps = Mathf.CeilToInt((end - start) / 12f);
                var points = new (float, float)[steps + 1];
                for (int i = 0; i <= steps; i++)
                {
                    float angle = Mathf.Lerp(start, end, (float)i / steps) * Mathf.Deg2Rad;
                    points[i] = (12f + radius * Mathf.Cos(angle), 12f + radius * Mathf.Sin(angle));
                }
                Line(points);
            }

            switch (symbol)
            {
                case Symbol.Left:
                case Symbol.Right:
                    float X(float x) => symbol == Symbol.Left ? x : units - x;
                    Line((X(2.5f), 12), (X(9.7f), 5), (X(9.7f), 9), (X(21), 9),
                        (X(21), 15), (X(9.7f), 15), (X(9.7f), 19), (X(2.5f), 12));
                    break;
                case Symbol.Hazard:
                    Line((12, 3), (22, 20), (2, 20), (12, 3));
                    Line((12, 9), (12, 14));
                    Line((12, 17), (12, 17));
                    break;
                case Symbol.Headlight:
                    Line((11, 5), (16, 5), (19, 7), (21, 10), (21, 14), (19, 17), (16, 19), (11, 19), (11, 5));
                    Line((3, 9), (8, 7));
                    Line((3, 14), (8, 12));
                    Line((3, 19), (8, 17));
                    break;
                case Symbol.HighBeam:
                    Line((11, 5), (16, 5), (19, 7), (21, 10), (21, 14), (19, 17), (16, 19), (11, 19), (11, 5));
                    Line((2.5f, 7.5f), (8, 7.5f));
                    Line((2.5f, 12f), (8, 12f));
                    Line((2.5f, 16.5f), (8, 16.5f));
                    break;
                case Symbol.Brake:
                case Symbol.Abs:
                    Arc(7.7f, 0f, 360f);
                    Arc(10.7f, 138f, 222f);
                    Arc(10.7f, -42f, 42f);
                    if (symbol == Symbol.Brake)
                    {
                        Add(1.65f, (12, 8), (12, 13));
                        Add(1.65f, (12, 16), (12, 16));
                    }
                    else
                    {
                        Add(.87f, (6.5f, 14.1f), (7.9f, 9.8f), (9.4f, 14.1f));
                        Add(.87f, (7.1f, 12.7f), (8.9f, 12.7f));
                        Add(.87f, (10.6f, 14.1f), (10.6f, 9.8f), (12.5f, 9.8f), (13.4f, 10.7f),
                            (12.5f, 11.9f), (10.6f, 11.9f), (12.7f, 11.9f), (13.5f, 13.1f), (12.7f, 14.1f), (10.6f, 14.1f));
                        Add(.87f, (17.3f, 10.1f), (15.7f, 9.8f), (14.9f, 10.7f),
                            (15.7f, 11.6f), (17f, 12.2f), (17.3f, 13.1f), (16.6f, 14.1f), (14.9f, 13.9f));
                    }
                    break;
                case Symbol.Traction:
                    Line((4, 12), (4, 9), (6.5f, 7.5f), (8.5f, 4.5f), (16, 4.5f),
                        (18, 7.5f), (20, 9), (20, 12), (4, 12));
                    Line((8, 12), (8, 14)); Line((16, 12), (16, 14));
                    Line((6, 16), (10, 17), (9, 19), (5, 20));
                    Line((14, 16), (18, 17), (17, 19), (13, 20));
                    break;
                case Symbol.Wing:
                    Line((3, 9), (21, 6), (19, 10), (4, 12), (3, 9));
                    Line((8, 11.5f), (9, 17)); Line((17, 10.5f), (16, 17));
                    Line((4, 17), (20, 17));
                    break;
                case Symbol.Boost:
                    Line((13, 2.5f), (5, 13.5f), (11, 13.5f), (10, 21.5f),
                        (19, 10), (13, 10), (13, 2.5f));
                    break;
                case Symbol.Road:
                    Line((4, 21), (8.5f, 3)); Line((20, 21), (15.5f, 3));
                    Line((12, 19), (12, 15)); Line((12, 11), (12, 8)); Line((12, 4), (12, 3));
                    break;
                case Symbol.Dirt:
                    Line((2, 17), (8, 8), (12, 13), (16, 7), (22, 17));
                    Line((4, 20), (7, 20)); Line((11, 19), (11, 19)); Line((16, 20), (20, 20));
                    break;
                case Symbol.Wet:
                    Line((12, 3), (6, 11), (5, 15), (6, 18), (9, 20), (15, 20),
                        (18, 18), (19, 15), (18, 11), (12, 3));
                    Line((8.5f, 15), (9.5f, 17), (11.5f, 17.8f));
                    break;
                case Symbol.TurnLeft:
                case Symbol.TurnRight:
                    float TX(float x) => symbol == Symbol.TurnLeft ? x : units - x;
                    Add(2.0f, (TX(16f), 20.5f), (TX(16f), 9.5f), (TX(5.5f), 9.5f));
                    Add(2.0f, (TX(10.5f), 4.8f), (TX(5f), 9.5f), (TX(10.5f), 14.2f));
                    break;
                case Symbol.UTurn:
                    Add(2.0f, (17f, 20.5f), (17f, 9.5f), (16.6f, 7.6f), (15.5f, 6.0f), (13.9f, 4.9f),
                        (12f, 4.5f), (10.1f, 4.9f), (8.5f, 6.0f), (7.4f, 7.6f), (7f, 9.5f), (7f, 18.2f));
                    Add(2.0f, (3.6f, 14.2f), (7f, 18.8f), (10.4f, 14.2f));
                    break;
            }

            var colors = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var sample = new Vector2((x + .5f) * pixel, units - (y + .5f) * pixel);
                float coverage = 0f;
                foreach (var (a, b, radius) in strokes)
                {
                    Vector2 delta = b - a;
                    float t = delta.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(sample - a, delta) / delta.sqrMagnitude) : 0f;
                    float edge = radius - Vector2.Distance(sample, a + delta * t);
                    coverage = Mathf.Max(coverage, Mathf.Clamp01(.5f + edge / pixel));
                }
                colors[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
            }

            var result = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "Dashboard " + symbol
            };
            result.SetPixels32(colors);
            result.Apply(false, true);
            return result;
        }
    }
}
