// Run with Run-AuroraNavigationAuditRegression.ps1. Never added to Assets.
// The production Map/Hud sources are compiled unchanged. Substitutes below
// exercise managed routing/input logic; they do not validate Unity rendering.
#if AURORA_NAVIGATION_AUDIT_STANDALONE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TeslaRoadster.UI;
using UnityEngine;

internal static class AuroraNavigationAuditRegression
{
    private static int passed, failed;
    private static readonly Vector2[] Line = { new Vector2(0, 0), new Vector2(1000, 0) };
    private static readonly (int a, int b)[] LineEdges = { (0, 1) };

    private static int Main(string[] args)
    {
        Test("malformed graphs fail with controlled data errors", TestMalformedGraphs);
        Test("all-pairs routes agree with independent Floyd-Warshall distances", TestShortestPaths);
        Test("disconnected roads and leaving the road never produce a false route", TestDisconnectedRoads);
        Test("turn guidance includes the off-road approach and has the correct handedness", TestTurnDistance);
        Test("route progression uses unscaled time and clearing removes stale guidance", TestProgression);
        Test("snap limits and invalid coordinates preserve the existing destination", TestSnapLimits);
        Test("finite extreme GPS coordinates cannot create NaN routes", TestExtremeCoordinates);
        Test("bad graph resources leave the HUD usable and emit one warning", TestHudGraphFailure);
        Test("map transforms round-trip at translated frames and multiple zoom levels", TestMapTransforms);
        Test("scroll zoom preserves its world anchor", TestZoomAnchor);
        Test("dragging pans without choosing a destination", TestPan);
        Test("reopening the map releases pointer capture", TestReopen);
        Test("stolen pointer capture does not disable map scrolling", TestStolenCapture);
        Test("race turn guidance agrees with north/east world coordinates", TestRaceGuidance);
        Test("restricted race mode clears and blocks free-roam destinations", TestRestrictedMode);
        if (args.Length > 0)
        {
            Test("every shipped road belongs to one connected graph component", () => TestShippedConnectivity(args[0]));
            Test("shipped graph connects the town to the airport parking marker", () => TestAirport(args[0]));
        }
        Console.WriteLine($"Navigation audit: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
    }

    private static void Test(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + ": " + error.GetBaseException().Message); }
        finally { GUIUtility.hotControl = 0; AuroraGameModeController.Current = null; }
    }

    private static byte[] Pack(Vector2[] points, params (int a, int b)[] edges)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(AuroraNavigationMap.GraphVersion);
        writer.Write(points.Length);
        foreach (Vector2 point in points) { writer.Write(point.x); writer.Write(point.y); }
        writer.Write(edges.Length);
        foreach (var edge in edges) { writer.Write(edge.a); writer.Write(edge.b); }
        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] WithInt(byte[] data, int offset, int value)
    {
        byte[] changed = (byte[])data.Clone();
        Array.Copy(BitConverter.GetBytes(value), 0, changed, offset, 4);
        return changed;
    }

    private static AuroraNavigationMap Map(Vector2[] points, params (int a, int b)[] edges) =>
        new AuroraNavigationMap(new TextAsset(Pack(points, edges)));

    private static void TestMalformedGraphs()
    {
        byte[] valid = Pack(Line, LineEdges);
        var invalid = new List<byte[]>
        {
            Array.Empty<byte>(), valid.Take(11).ToArray(), valid.Take(valid.Length - 1).ToArray(),
            valid.Concat(new byte[] { 0 }).ToArray(), WithInt(valid, 0, 99),
            WithInt(valid, 4, -1), WithInt(valid, 4, 100), WithInt(valid, 24, -1), WithInt(valid, 24, 100),
            Pack(Array.Empty<Vector2>()), Pack(Line), Pack(Line, (-1, 1)), Pack(Line, (0, 2)),
            Pack(Line, (0, 0)), Pack(Line, (0, 1), (1, 0)),
            Pack(new[] { Vector2.zero, Vector2.zero }, (0, 1)),
            Pack(new[] { new Vector2(float.NaN, 0), Vector2.up }, (0, 1)),
            Pack(new[] { new Vector2(0, float.PositiveInfinity), Vector2.up }, (0, 1)),
            Pack(new[] { new Vector2(float.MaxValue, 0), new Vector2(-float.MaxValue, 0) }, (0, 1))
        };
        for (int i = 0; i < invalid.Count; i++)
        {
            try { _ = new AuroraNavigationMap(new TextAsset(invalid[i])); }
            catch (InvalidDataException) { continue; }
            catch (Exception error) { throw new Exception($"case {i} threw {error.GetType().Name} instead of InvalidDataException"); }
            throw new Exception($"case {i} accepted invalid graph data");
        }
    }

    private static void TestShortestPaths()
    {
        const int n = 14;
        var random = new Random(27183);
        var points = new Vector2[n];
        var edges = new HashSet<(int a, int b)>();
        var distances = new double[n, n];
        for (int i = 0; i < n; i++)
        {
            points[i] = new Vector2(i * 83f, (float)random.NextDouble() * 1300f);
            for (int j = 0; j < n; j++) distances[i, j] = i == j ? 0 : double.PositiveInfinity;
            if (i > 0) edges.Add((i - 1, i));
        }
        for (int i = 0; i < 35; i++)
        {
            int a = random.Next(n), b = random.Next(n);
            if (a != b) edges.Add((Math.Min(a, b), Math.Max(a, b)));
        }
        foreach (var edge in edges) distances[edge.a, edge.b] = distances[edge.b, edge.a] =
            Vector2.Distance(points[edge.a], points[edge.b]);
        for (int k = 0; k < n; k++)
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++) distances[i, j] = Math.Min(distances[i, j], distances[i, k] + distances[k, j]);
        var map = Map(points, edges.ToArray());
        for (int a = 0; a < n; a++)
        for (int b = 0; b < n; b++)
        {
            Check(map.SetDestination(points[b], .01f, points[a]) && map.HasRoute, $"missing route {a}->{b}");
            Near(map.Distance, (float)distances[a, b], .01f, $"route {a}->{b}");
            if (map.Arrived) continue;
            float length = 0;
            for (int i = 1; i < map.Path.Count; i++) length += Vector2.Distance(map.Path[i - 1], map.Path[i]);
            Near(length, map.Distance, .01f, "drawn route length");
        }
        Check(map.SetDestination(new Vector2(800, 0), 1, new Vector2(100, 0)) == false,
            "far-off-road target unexpectedly snapped");
        var straight = Map(Line, LineEdges);
        Check(straight.SetDestination(new Vector2(725, 0), 1, new Vector2(125, 0)), "same-edge target");
        Near(straight.Distance, 600, .001f, "same-edge route must not detour through endpoints");
    }

    private static void TestDisconnectedRoads()
    {
        var map = Map(new[] { Vector2.zero, new Vector2(200, 0), new Vector2(500, 0), new Vector2(700, 0) }, (0, 1), (2, 3));
        Check(map.SetDestination(new Vector2(100, 0), 1, new Vector2(500, 0)), "destination should remain selectable");
        Check(!map.HasRoute && float.IsPositiveInfinity(map.Distance) && map.Path.Count == 0, "fabricated disconnected route");
        map.UpdatePosition(new Vector2(50, 0), true);
        Near(map.Distance, 50, .001f, "route on rejoining target component");
        map.UpdatePosition(new Vector2(50, 300), true);
        Check(!map.HasRoute && map.Path.Count == 0 && map.TurnDirection == 0, "stale off-road route");
    }

    private static void TestTurnDistance()
    {
        var map = Map(new[] { new Vector2(-100, 0), Vector2.zero, new Vector2(0, 100), new Vector2(100, 0) }, (0, 1), (1, 2), (1, 3));
        Check(map.SetDestination(new Vector2(0, 90), 1, new Vector2(-50, 30)), "turn route");
        Near(map.Distance, 170, .001f, "total approach distance");
        Near(map.TurnDistance, 80, .001f, "distance to turn must include 30 m back to the road");
        Check(map.TurnDirection == -1, "east-to-north must announce a left turn");
        map.Clear();
        Check(map.TurnDirection == 0 && map.TurnDistance == 0 && float.IsPositiveInfinity(map.Distance), "stale cleared turn");
    }

    private static void TestProgression()
    {
        Time.unscaledTime = 0;
        var map = Map(Line, LineEdges);
        Check(map.SetDestination(new Vector2(900, 0), 1, Vector2.zero), "progression target");
        Time.unscaledTime = .1f;
        map.UpdatePosition(new Vector2(300, 0));
        Near(map.Distance, 900, .001f, "update throttle");
        Time.unscaledTime = .3f;
        map.UpdatePosition(new Vector2(300, 0));
        Near(map.Distance, 600, .001f, "progression");
        Time.timeScale = 0;
        Time.unscaledTime = .6f;
        map.UpdatePosition(new Vector2(500, 0));
        Near(map.Distance, 400, .001f, "unscaled progression");
        map.UpdatePosition(new Vector2(880, 0), true);
        Check(map.Arrived && map.Path.Count == 0, "arrival must clear the route line");
        map.Clear();
        Check(!map.HasDestination && !map.HasRoute && !map.Arrived, "clear flags");
        Time.timeScale = 1;
    }

    private static void TestSnapLimits()
    {
        var map = Map(Line, LineEdges);
        Check(map.SetDestination(new Vector2(700, 0), 0, Vector2.zero), "an exact road point must snap at range zero");
        Check(map.SetDestination(new Vector2(700, 10), 10, Vector2.zero), "snap range boundary must be inclusive");
        foreach (Vector2 invalid in new[] { new Vector2(float.NaN, 0), new Vector2(0, float.NegativeInfinity) })
        {
            Check(!map.SetDestination(invalid, 100, Vector2.zero), "nonfinite destination accepted");
            Near(map.Destination, new Vector2(700, 0), .001f, "invalid target must preserve existing destination");
            map.UpdatePosition(invalid, true);
            Check(!map.HasRoute && map.Path.Count == 0 && float.IsPositiveInfinity(map.Distance), "invalid GPS poisoned the route");
        }
        Check(!map.SetDestination(new Vector2(700, 0), -1, Vector2.zero), "negative snap range accepted");
        Check(!map.SetDestination(new Vector2(700, 0), float.NaN, Vector2.zero), "NaN snap range accepted");
    }

    private static AuroraNavigationHud Hud()
    {
        Resources.Graph = new TextAsset(Pack(Line, LineEdges));
        return new AuroraNavigationHud();
    }

    private static void TestExtremeCoordinates()
    {
        var map = Map(new[] { Vector2.zero, new Vector2(1000, -1000) }, (0, 1));
        Check(map.SetDestination(new Vector2(300, -300), 1, Vector2.zero), "diagonal target");
        var extreme = new Vector2(float.MaxValue, float.MaxValue);
        map.UpdatePosition(extreme, true);
        Check(!map.HasRoute && float.IsPositiveInfinity(map.Distance) && map.Path.Count == 0,
            "overflow in the projection dot product produced a NaN route");
        Check(!map.SetDestination(extreme, 100, Vector2.zero), "overflowed projection became a destination");
        Near(map.Destination, new Vector2(300, -300), .001f, "overflow must preserve the old destination");
    }

    private static void TestHudGraphFailure()
    {
        Debug.Warnings.Clear();
        Resources.Graph = new TextAsset(Pack(Line, (0, 2)));
        var hud = new AuroraNavigationHud();
        Check(Field(hud, "navigation") == null && Debug.Warnings.Count == 1, "invalid graph did not degrade gracefully");
        hud.OpenOverview();
    }

    private static Type ViewType => typeof(AuroraNavigationHud).GetNestedType("MapView", BindingFlags.NonPublic);
    private static object View(Rect frame, Vector2 center, float scale) => Activator.CreateInstance(ViewType, frame, center, scale);
    private static Vector2 Transform(object view, string method, Vector2 point) => (Vector2)ViewType.GetMethod(method).Invoke(view, new object[] { point });

    private static void TestMapTransforms()
    {
        foreach (float scale in new[] { .025f, .2f, 2f })
        {
            object view = View(new Rect(170, 91, 530, 410), new Vector2(-2000, 3000), scale);
            foreach (Vector2 point in new[] { new Vector2(-5800, -8800), new Vector2(1776, -2530), new Vector2(5800, 8800) })
                Near(Transform(view, "ToWorld", Transform(view, "ToGui", point)), point, .03f, "world/GUI inverse");
            Near(Transform(view, "ToGui", new Vector2(-2000, 3000)), new Vector2(435, 296), .001f, "frame center");
        }
    }

    private static void Pointer(AuroraNavigationHud hud, Rect map, float fit, EventType type, Vector2 position, Vector2 delta = default)
    {
        Event.current = new Event { type = type, mousePosition = position, delta = delta };
        Call(hud, "HandleMapPointer", map, fit, new UnityEngine.Transform());
    }

    private static void TestZoomAnchor()
    {
        var hud = Hud();
        var map = new Rect(200, 100, 580, 500);
        var pointer = map.center + new Vector2(60, -30);
        Set(hud, "overviewZoom", 3f);
        object before = View(map, Vector2.zero, .03f * 3);
        Vector2 anchor = Transform(before, "ToWorld", pointer);
        Pointer(hud, map, .03f, EventType.ScrollWheel, pointer, new Vector2(0, -1));
        object after = View(map, (Vector2)Field(hud, "overviewCenter"), .03f * (float)Field(hud, "overviewZoom"));
        Near(Transform(after, "ToWorld", pointer), anchor, .01f, "scroll anchor");
    }

    private static void TestPan()
    {
        var hud = Hud();
        var map = new Rect(200, 100, 580, 500);
        Set(hud, "overviewZoom", 3f);
        Pointer(hud, map, .03f, EventType.MouseDown, map.center);
        Pointer(hud, map, .03f, EventType.MouseDrag, map.center + new Vector2(90, -45));
        Pointer(hud, map, .03f, EventType.MouseUp, map.center + new Vector2(90, -45));
        Near((Vector2)Field(hud, "overviewCenter"), new Vector2(-1000, -500), .01f, "drag world displacement");
        Check(!((AuroraNavigationMap)Field(hud, "navigation")).HasDestination, "drag selected a destination");
        Check(GUIUtility.hotControl == 0, "drag retained pointer capture");
    }

    private static void TestReopen()
    {
        var hud = Hud();
        var map = new Rect(100, 100, 580, 500);
        Pointer(hud, map, .03f, EventType.MouseDown, map.center);
        Check(GUIUtility.hotControl != 0, "map did not capture the press");
        hud.OpenOverview();
        Check(GUIUtility.hotControl == 0 && (int)Field(hud, "mapControl") == 0, "reopened map kept stale pointer capture");
    }

    private static void TestStolenCapture()
    {
        var hud = Hud();
        var map = new Rect(100, 100, 580, 500);
        Pointer(hud, map, .03f, EventType.MouseDown, map.center);
        GUIUtility.hotControl = 0;
        Pointer(hud, map, .03f, EventType.ScrollWheel, map.center, new Vector2(0, -1));
        Check((float)Field(hud, "overviewZoom") > 1f, "stale map control suppressed scroll input");
    }

    private static void TestRaceGuidance()
    {
        var race = new AuroraRaceSession { RemainingDistance = 1000 };
        var car = new UnityEngine.Transform { forward = Vector3.forward };
        race.GuideTarget = new Vector2(100, 0);
        Check((string)Call(null, "RaceGuidance", race, car, 40f) == "Rẽ phải", "north-to-east turn");
        race.GuideTarget = new Vector2(-100, 0);
        Check((string)Call(null, "RaceGuidance", race, car, 40f) == "Rẽ trái", "north-to-west turn");
        race.GuideTarget = new Vector2(0, -100);
        Check((string)Call(null, "RaceGuidance", race, car, 40f) == "Quay đầu", "reverse heading");
    }

    private static void TestRestrictedMode()
    {
        var hud = Hud();
        var map = (AuroraNavigationMap)Field(hud, "navigation");
        Check(map.SetDestination(new Vector2(700, 0), 1, Vector2.zero), "initial free-roam destination");
        AuroraGameModeController.Current = new AuroraGameModeController
        {
            Mode = AuroraPlayMode.RaceCircuit,
            ActiveRace = new AuroraRaceSession { Countdown = 3, Finished = false, NextMapSample = 0,
                MapStart = Vector2.zero, FinishPoint = new Vector2(100, 0) }
        };
        hud.UpdatePosition(new UnityEngine.Transform());
        Check(!map.HasDestination, "race mode kept the old GPS route");
        hud.OpenOverview();
        Near((Vector2)Field(hud, "overviewCenter"), new Vector2(690, -5100), .001f, "circuit home view");
        Call(hud, "PickDestination", View(new Rect(0, 0, 500, 500), Vector2.zero, 1f), Vector2.zero, Vector2.zero);
        Check(!map.HasDestination, "race mode accepted a free-roam map click");
    }

    private static void TestShippedConnectivity(string file)
    {
        using var reader = new BinaryReader(File.OpenRead(file));
        reader.ReadInt32();
        int n = reader.ReadInt32();
        reader.BaseStream.Position += n * 8L;
        int edgeCount = reader.ReadInt32();
        var neighbors = new List<int>[n];
        for (int i = 0; i < n; i++) neighbors[i] = new List<int>();
        for (int i = 0; i < edgeCount; i++)
        {
            int a = reader.ReadInt32(), b = reader.ReadInt32();
            neighbors[a].Add(b);
            neighbors[b].Add(a);
        }
        int visited = 0;
        var seen = new bool[n];
        var queue = new Queue<int>();
        queue.Enqueue(0);
        seen[0] = true;
        while (queue.Count > 0)
        {
            int node = queue.Dequeue();
            visited++;
            foreach (int next in neighbors[node])
                if (!seen[next]) { seen[next] = true; queue.Enqueue(next); }
        }
        Check(visited == n, $"only {visited}/{n} nodes belong to the main road component");
    }

    private static void TestAirport(string file)
    {
        var map = new AuroraNavigationMap(new TextAsset(File.ReadAllBytes(file)));
        var airport = new Vector2(1776, -2530);
        Check(map.SetDestination(airport, 240, new Vector2(240, -210)) && map.HasRoute && !map.Arrived,
            "town-to-airport route missing");
        Near(map.Destination, airport, 1f, "airport marker must snap to public parking");
        Check(map.Distance > 1000 && map.Path.Count > 2, "invalid airport route length");
    }

    private static object Field(object target, string name) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    private static object Call(object target, string name, params object[] args) => typeof(AuroraNavigationHud).GetMethod(name,
        BindingFlags.NonPublic | (target == null ? BindingFlags.Static : BindingFlags.Instance)).Invoke(target, args);
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Near(float actual, float expected, float tolerance, string message) =>
        Check(!float.IsNaN(actual) && Math.Abs(actual - expected) <= tolerance, $"{message}: expected {expected}, got {actual}");
    private static void Near(Vector2 actual, Vector2 expected, float tolerance, string message) =>
        Near(Vector2.Distance(actual, expected), 0, tolerance, message);
}

namespace UnityEngine
{
    public enum RuntimeInitializeLoadType { SubsystemRegistration }
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType) { }
    }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero => default;
        public static Vector2 up => new Vector2(0, 1);
        public float sqrMagnitude => x * x + y * y;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public Vector2 normalized => magnitude > 1e-5f ? this / magnitude : zero;
        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        public static Vector2 operator *(Vector2 a, float b) => new Vector2(a.x * b, a.y * b);
        public static Vector2 operator *(float a, Vector2 b) => b * a;
        public static Vector2 operator /(Vector2 a, float b) => new Vector2(a.x / b, a.y / b);
        public static bool operator ==(Vector2 a, Vector2 b) => a.x == b.x && a.y == b.y;
        public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);
        public override bool Equals(object obj) => obj is Vector2 other && this == other;
        public override int GetHashCode() => HashCode.Combine(x, y);
        public static float Dot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;
        public static float Distance(Vector2 a, Vector2 b) => (a - b).magnitude;
        public static Vector2 Lerp(Vector2 a, Vector2 b, float t) => a + (b - a) * Mathf.Clamp01(t);
        public static float SignedAngle(Vector2 a, Vector2 b)
        {
            float denominator = MathF.Sqrt(a.sqrMagnitude * b.sqrMagnitude);
            if (denominator < 1e-15f) return 0;
            return MathF.Acos(Mathf.Clamp(Dot(a, b) / denominator, -1, 1)) * Mathf.Rad2Deg *
                (a.x * b.y - a.y * b.x >= 0 ? 1 : -1);
        }
    }
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 forward => new Vector3(0, 0, 1);
    }
    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float x, float y, float width, float height) { this.x = x; this.y = y; this.width = width; this.height = height; }
        public float xMin => x;
        public float xMax => x + width;
        public float yMin => y;
        public float yMax => y + height;
        public Vector2 center { get => new Vector2(x + width / 2, y + height / 2); set { x = value.x - width / 2; y = value.y - height / 2; } }
        public Vector2 max => new Vector2(xMax, yMax);
        public bool Contains(Vector2 point) => point.x >= xMin && point.x < xMax && point.y >= yMin && point.y < yMax;
        public static Rect MinMaxRect(float a, float b, float c, float d) => new Rect(a, b, c - a, d - b);
    }
    public static class Mathf
    {
        public const float Rad2Deg = 180f / MathF.PI;
        public static float Min(float a, float b) => MathF.Min(a, b);
        public static int Min(int a, int b) => Math.Min(a, b);
        public static float Max(float a, float b) => MathF.Max(a, b);
        public static int Max(int a, int b) => Math.Max(a, b);
        public static float Abs(float a) => MathF.Abs(a);
        public static float Clamp(float a, float b, float c) => Math.Clamp(a, b, c);
        public static float Clamp01(float a) => Clamp(a, 0, 1);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float Pow(float a, float b) => MathF.Pow(a, b);
        public static float Atan2(float a, float b) => MathF.Atan2(a, b);
        public static int RoundToInt(float a) => (int)MathF.Round(a);
        public static int FloorToInt(float a) => (int)MathF.Floor(a);
    }
    public struct Color
    {
        public Color(float r, float g, float b, float a = 1) { }
        public static Color white => default;
    }
    public struct Color32
    {
        public Color32(byte r, byte g, byte b, byte a) { }
        public static implicit operator Color(Color32 c) => default;
    }
    public sealed class TextAsset { public byte[] bytes; public TextAsset(byte[] bytes) { this.bytes = bytes; } }
    public sealed class Texture2D { public static Texture2D whiteTexture => null; }
    public sealed class Transform
    {
        public Vector3 position;
        public Vector3 forward = Vector3.forward;
        public T GetComponentInParent<T>() where T : class => null;
    }
    public static class Resources { public static TextAsset Graph; public static T Load<T>(string path) where T : class => path == "AuroraMap/Roads" ? Graph as T : null; }
    public static class Debug { public static readonly List<string> Warnings = new List<string>(); public static void LogWarning(string message) => Warnings.Add(message); }
    public static class PlayerPrefs
    {
        private static readonly Dictionary<string, float> floats = new Dictionary<string, float>();
        public static float GetFloat(string key, float defaultValue = 0) => floats.TryGetValue(key, out float value) ? value : defaultValue;
        public static void SetFloat(string key, float value) => floats[key] = value;
        public static void Save() { }
    }
    public static class Time { public static float unscaledTime, timeScale = 1, deltaTime; }
    public static class Input { public static bool GetMouseButton(int button) => true; }
    public enum EventType { Repaint, MouseDown, MouseDrag, MouseUp, ScrollWheel, Used }
    public sealed class Event
    {
        public static Event current = new Event();
        public EventType type;
        public int button;
        public Vector2 mousePosition, delta;
        public EventType GetTypeForControl(int control) => type;
        public void Use() => type = EventType.Used;
    }
    public enum FocusType { Passive }
    public enum TextAnchor { MiddleLeft, UpperLeft, MiddleCenter }
    public enum TextClipping { Clip }
    public enum ScaleMode { ScaleAndCrop, StretchToFill }
    public struct Matrix4x4 { }
    public sealed class GUIContent { public string text; public GUIContent(string text) { this.text = text; } public static GUIContent none => new GUIContent(""); }
    public sealed class GUIStyleState { public Color textColor; }
    public sealed class GUIStyle
    {
        public int fontSize;
        public TextAnchor alignment;
        public TextClipping clipping;
        public bool wordWrap;
        public GUIStyleState normal = new GUIStyleState();
        public GUIStyle() { }
        public GUIStyle(GUIStyle source) { }
        public Vector2 CalcSize(GUIContent content) => new Vector2(content.text.Length * 6, 14);
        public static GUIStyle none => new GUIStyle();
    }
    public static class GUIUtility
    {
        public static int hotControl;
        public static int GetControlID(FocusType focus, Rect rect) => 123;
        public static void RotateAroundPivot(float angle, Vector2 pivot) { }
    }
    public static class GUI
    {
        public static Matrix4x4 matrix;
        public static void Label(Rect rect, string text, GUIStyle style) { }
        public static bool Button(Rect rect, GUIContent content, GUIStyle style) => false;
        public static void BeginGroup(Rect rect) { }
        public static void EndGroup() { }
        public static void DrawTexture(Rect rect, Texture2D texture, ScaleMode scale, bool alpha) { }
        public static void DrawTexture(Rect rect, Texture2D texture, ScaleMode scale, bool alpha, float aspect, Color color, float border, float radius) { }
        public static void DrawTextureWithTexCoords(Rect rect, Texture2D texture, Rect uv, bool alpha) { }
    }
}

namespace TeslaRoadster.UI
{
    internal enum AuroraPlayMode { FreeRoam, RaceCircuit, RaceDirtPass, RaceStreet }
    internal sealed class AuroraGameModeController
    {
        public static AuroraGameModeController Current;
        public static bool IsRestrictedMode => Current != null && Current.Mode != AuroraPlayMode.FreeRoam;
        public AuroraPlayMode Mode;
        public AuroraRaceSession ActiveRace;
        public string ActiveModeDisplayName => "Race";
    }
    internal sealed class AuroraRaceSession
    {
        public bool Finished;
        public float RemainingDistance, Countdown;
        public Vector2 GuideTarget, MapStart, FinishPoint;
        public IReadOnlyList<Vector2> MapPath = Array.Empty<Vector2>();
        public int NextMapSample;
        public Vector2 GuidePoint(float lookAhead) => GuideTarget;
    }
    internal static class AuroraLiquidGlass
    {
        public static GUIStyle TitleStyle = new GUIStyle(), HeaderStyle = new GUIStyle(), MutedStyle = new GUIStyle();
        public static void DrawGlassPanel(Rect rect, float radius, float intensity = 1, bool highlighted = false) { }
        public static void DrawGlassWell(Rect rect, float radius) { }
        public static void DrawShadowedLabel(Rect rect, string text, GUIStyle style) { }
        public static void DrawBackdropDim(Rect rect, float alpha) { }
        public static void DrawGlassPill(Rect rect, bool active, Color accent = default) { }
        public static bool GlassButton(Rect rect, string text, bool primary = false) => false;
        public static void DrawGlassDivider(Rect rect) { }
    }
}

namespace TeslaRoadster.Vehicle
{
    internal sealed class RoadsterIslandDrive { public float SpeedKmh { get; set; } }
}
#endif
