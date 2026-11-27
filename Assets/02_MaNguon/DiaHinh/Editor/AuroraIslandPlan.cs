using System.Collections.Generic;
using UnityEngine;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraIslandPlan
    {
        internal const float Width = 10800f;
        internal const float Length = 16800f;
        internal const float Sea = 0f;
        internal const float Floor = -44f;
        internal const float Height = 760f;
        internal const float Town = 19.50f;
        internal const float Paddock = 23.20f;
        internal const float WestLevel = 26f;
        internal static readonly Vector2 WestStadium = new Vector2(-2910f, 137f);
        internal const float WestFrontageZ = 250f;
        internal const float WestHomesZ = -170f;
        internal const string AirportRoadName = "Đường vào sân bay Aurora";
        internal const float AirportX = 1350f;
        internal const float AirportZ = -2530f;
        internal const float AirportLevel = 17.4f;
        internal static readonly Vector2 AirportRingJunction = new Vector2(3728f, -1594f);
        internal const float SidewalkWidth = 4.20f;
        internal const float MedianHalf = 1.45f;
        internal const int BoulevardLanesPerDirection = 4;
        internal const float BoulevardLaneWidth = 3.35f;
        internal const float InnerLaneCenter = MedianHalf + BoulevardLaneWidth * .5f;
        internal const float OuterLaneCenter = MedianHalf + BoulevardLaneWidth * (BoulevardLanesPerDirection - .5f);
        internal const float CentralParkDepth = 112f;
        internal static readonly float[] StreetsX = { 1650f, 1980f, 2335f, 2685f, 3075f, 3460f };
        internal static readonly float[] StreetsZ = { -785f, -485f, -210f, 115f, 405f };

        internal enum Surface { Highway, Avenue, Street, Dirt, Track, Pit, CoastalRing, District }

        internal static float HalfWidth(Surface surface)
        {
            switch (surface)
            {
                case Surface.Avenue:
                case Surface.CoastalRing:
                case Surface.Highway:
                case Surface.Street:
                case Surface.District: return MedianHalf + BoulevardLanesPerDirection * BoulevardLaneWidth + .50f;
                case Surface.Dirt: return 5.20f;
                case Surface.Track: return 11.00f;
                case Surface.Pit: return 4.50f;
                default: return MedianHalf + BoulevardLanesPerDirection * BoulevardLaneWidth + .50f;
            }
        }

        internal static Surface EastWest(int street) => street == 2 ? Surface.Avenue : Surface.Street;
        internal static Surface NorthSouth(int street) => street == 5 ? Surface.Avenue : Surface.Street;
        internal static bool IsBoulevard(Surface surface) =>
            surface == Surface.Avenue || surface == Surface.CoastalRing ||
            surface == Surface.Highway || surface == Surface.Street || surface == Surface.District;
        internal static float BoulevardLaneCenter(int lane) => InnerLaneCenter + lane * BoulevardLaneWidth;

        internal static float DirtHalfAt(Route route, float station)
        {
            float fromJunction = Mathf.Min(station, route.Distance - station);
            return Mathf.Lerp(route.Half, UI.AuroraGameModeController.DirtRaceHalfWidth,
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(40f, 114f, fromJunction)));
        }

        internal static IEnumerable<(float Start, float End)> MedianSpans(Route route)
        {
            if (!IsBoulevard(route.Kind)) yield break;
            if (route.Walkway)
            {
                if (route.Distance <= 12f) yield break;
                float walkStart = 4.95f;
                float walkEnd = route.Distance - 4.95f;
                CivicLot school = CivicFrontage(route, -1f);
                if (school != null && school.Model == "Island_School")
                {
                    float crossing = school.CrossingX - route.Positions[0].x;
                    float breakStart = Mathf.Min(walkEnd, crossing - 2.20f);
                    if (breakStart - walkStart > 1f) yield return (walkStart, breakStart);
                    walkStart = Mathf.Max(walkStart, crossing + 2.20f);
                }
                if (walkEnd - walkStart > 1f) yield return (walkStart, walkEnd);
                yield break;
            }

            if (route.MedianCuts.Count > 0)
            {
                var cuts = new List<(float s, float e)>(route.MedianCuts);
                cuts.Sort((a, b) => a.s != b.s ? a.s.CompareTo(b.s) : a.e.CompareTo(b.e));
                float cursor = 0f;
                foreach (var cut in cuts)
                {
                    float cs = Mathf.Clamp(cut.s, 0f, route.Distance);
                    float ce = Mathf.Clamp(cut.e, 0f, route.Distance);
                    if (ce <= cs) continue;
                    if (cs - cursor > 1f) yield return (cursor, cs);
                    cursor = Mathf.Max(cursor, ce);
                }
                if (route.Distance - cursor > 1f) yield return (cursor, route.Distance);
                yield break;
            }

            const float fallbackSetback = 25f;
            float start = route.Closed ? 0f : fallbackSetback;
            float endClearance = route.Name == AirportRoadName ? 25f
                : route.Name == "02 · Đường vào trường đua" ? 68f : fallbackSetback;
            float end = route.Closed ? route.Distance : route.Distance - endClearance;
            var fallbackCuts = new List<(float s, float e)>();
            foreach (float junction in route.Junctions)
                fallbackCuts.Add((junction - fallbackSetback, junction + fallbackSetback));
            if (!route.Closed)
                foreach (RingCrossing rc in route.RingCrossings)
                    fallbackCuts.Add((rc.Station - fallbackSetback, rc.Station + fallbackSetback));
            fallbackCuts.Sort((a, b) => a.s.CompareTo(b.s));
            foreach (var cut in fallbackCuts)
            {
                float before = Mathf.Min(end, cut.s);
                if (before - start > 1f) yield return (start, before);
                start = Mathf.Max(start, cut.e);
            }
            if (end - start > 1f) yield return (start, end);
        }
        internal sealed class CivicLot
        {
            internal readonly string Model, Label;
            internal readonly int Row, Block, Side;
            internal readonly float Width, Depth, DoorOffset, Setback, GateHalf;
            internal float GateX => (StreetsX[Block] + HalfWidth(NorthSouth(Block)) +
                StreetsX[Block + 1] - HalfWidth(NorthSouth(Block + 1))) * .5f;
            internal float CurbZ => StreetsZ[Row] + Side * HalfWidth(EastWest(Row));
            internal float CrossingX => GateX + 25f;
            internal float HospitalExitX => GateX + 17f;
            internal Vector3 Origin => new Vector3(GateX - DoorOffset, Town + .04f, CurbZ + Side * Setback);
            internal Vector3 Front => Vector3.back * Side;

            internal CivicLot(string model, string label, int row, int block, int side, float width,
                float depth, float doorOffset, float setback, float gateHalf)
            {
                Model = model; Label = label; Row = row; Block = block; Side = side;
                Width = width; Depth = depth; DoorOffset = doorOffset; Setback = setback; GateHalf = gateHalf;
            }
        }

        internal static readonly CivicLot[] CivicLots =
        {
            new CivicLot("Island_School", "Trường THCS", 1, 3, 1, 110f, 60f, 0f, 20.85f, 3.4f),
            new CivicLot("Island_Hospital", "Bệnh viện", 2, 2, 1, 108f, 64f, 27f, 31.0f, 4.5f),
            new CivicLot("Fire_Station", "Trạm cứu hỏa", 2, 3, -1, 75f, 49f, 5f, 23.5f, 6.2f),
            new CivicLot("Bay_Library", "Thư viện", 2, 3, 1, 62f, 45f, 0f, 14.90f, 2.3f),
        };

        internal static CivicLot CivicFrontage(Route road, float lateralSign)
        {
            Vector3 start = road.Positions[0], end = road.Positions[road.Positions.Length - 1];
            if (Mathf.Abs(start.z - end.z) > .01f) return null;
            foreach (CivicLot lot in CivicLots)
                if (lot.Side == -lateralSign && Mathf.Abs(StreetsZ[lot.Row] - start.z) < .01f &&
                    lot.GateX > start.x && lot.GateX < end.x) return lot;
            return null;
        }

        internal static Vector2 Point(float x, float z) => new Vector2(x, z);

        internal static float Coast(Vector2 p)
        {
            float x = (p.x - 190f * Mathf.Sin(p.y / 1800f)) / 4870f;
            float z = p.y / 7770f;
            float angle = Mathf.Atan2(z, x);
            float inlets = p.x > 0f ? .093f * Mathf.Exp(-Mathf.Pow((p.y + 590f) / 1170f, 2f)) : 0f;
            float radius = 1f + .052f * Mathf.Sin(3f * angle + .72f) + .030f * Mathf.Sin(7f * angle - .41f)
                             + .014f * Mathf.Sin(13f * angle + .67f) - inlets;
            return radius - Mathf.Sqrt(x * x + z * z);
        }

        internal static float NaturalHeight(Vector2 p)
        {
            float shore = Coast(p);
            float land = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(shore * 8.3f));
            float noise = Mathf.PerlinNoise(p.x / 575f + 24f, p.y / 575f + 12f) - .5f;
            float mountains = Hill(p, -830f, 4910f, 2060f, 1700f, 426f)
                            + Hill(p, 1010f, 4900f, 1680f, 1470f, 208f)
                            + Hill(p, -2420f, 3290f, 1500f, 1710f, 144f)
                            + Hill(p, -1540f, -3000f, 1690f, 2320f, 54f);
            float result = shore < 0f ? Mathf.Max(-33f, .28f + shore * 435f)
                : .28f + (15f + mountains + 15f * noise) * land;
            float city = RectangleWeight(p, 1240f, 3710f, -1060f, 700f, 410f);
            float circuit = RectangleWeight(p, -510f, 1980f, -6100f, -3800f, 330f);
            result = Mathf.Lerp(result, Town - .20f, city);
            result = Mathf.Lerp(result, Paddock - .21f, circuit);
            result = Mathf.Lerp(result, WestLevel - .20f, WestDistrictWeight(p));
            return Mathf.Lerp(result, AirportLevel - .25f, AirportGroundWeight(p));
        }

        internal static float AirportGroundWeight(Vector2 p) =>
            RectangleWeight(p, AirportX - 145f, AirportX + 630f, AirportZ - 1230f, AirportZ + 1230f, 145f);

        internal static bool AirportClearing(Vector2 p, float margin = 0f)
        {
            bool campus = p.x >= AirportX - 130f - margin && p.x <= AirportX + 623f + margin &&
                Mathf.Abs(p.y - AirportZ) <= 1195f + margin;
            bool approach = Mathf.Abs(p.x - AirportX) <= 80f + margin && Mathf.Abs(p.y - AirportZ) <= 1680f + margin;
            return campus || approach;
        }

        internal static float WestDistrictWeight(Vector2 p) =>
            RectangleWeight(p, -3520f, -2310f, -380f, 430f, 175f);

        internal static float RectangleWeight(Vector2 p, float west, float east, float south, float north, float blend)
        {
            float outside = Mathf.Max(Mathf.Max(west - p.x, p.x - east), Mathf.Max(south - p.y, p.y - north));
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(outside / blend));
        }

        private static float Hill(Vector2 p, float x, float z, float rx, float rz, float height)
        {
            return height * Mathf.Exp(-Mathf.Pow((p.x - x) / rx, 2f) - Mathf.Pow((p.y - z) / rz, 2f));
        }

        internal readonly struct RingCrossing
        {
            internal readonly float Station;
            internal readonly Vector3 Center, Normal;

            internal RingCrossing(float station, Vector3 center, Vector3 normal)
            {
                Station = station;
                Center = center;
                Normal = normal;
            }
        }

        internal sealed class Route
        {
            internal readonly string Name;
            internal readonly Surface Kind;
            internal readonly Vector3[] Positions;
            internal readonly float[] Stations;
            internal readonly bool Closed;
            internal readonly bool Walkway;
            internal readonly List<float> Junctions = new List<float>();
            internal readonly List<(float station, Route other, float otherStation)> Connections =
                new List<(float, Route, float)>();
            internal readonly List<RingCrossing> RingCrossings = new List<RingCrossing>();
            internal readonly List<(float start, float end)> MedianCuts = new List<(float, float)>();
            internal readonly List<(int side, float station, float halfWidth)> DrivewayOpenings =
                new List<(int, float, float)>();
            private readonly float[] naturalLevels;
            private float? startLevel, endLevel;
            internal float Distance => Stations[Stations.Length - 1];
            internal float Half => HalfWidth(Kind);

            internal Route(string name, Surface kind, Vector2[] points, bool closed = false,
                bool walkway = false, float? level = null)
            {
                Name = name;
                Kind = kind;
                Closed = closed;
                Walkway = walkway;
                var samples = new List<Vector2> { points[0] };
                int edges = closed ? points.Length : points.Length - 1;
                for (int i = 0; i < edges; i++)
                {
                    Vector2 a = Index(points, i - 1, closed);
                    Vector2 b = Index(points, i, closed);
                    Vector2 c = Index(points, i + 1, closed);
                    Vector2 d = Index(points, i + 2, closed);
                    int steps = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(b, c) /
                        (kind == Surface.Dirt ? 5f : kind == Surface.Pit ? 4f : 7f)));
                    for (int j = 1; j <= steps; j++)
                    {
                        float t = (float)j / steps;
                        samples.Add(points.Length == 2 ? Vector2.Lerp(b, c, t) :
                            .5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * (t * t)
                                   + (-a + 3f * b - 3f * c + d) * (t * t * t)));
                    }
                }
                Positions = new Vector3[samples.Count];
                Stations = new float[samples.Count];
                naturalLevels = new float[samples.Count];
                for (int i = 0; i < samples.Count; i++)
                {
                    Vector2 p = samples[i];
                    float y = level ?? NaturalHeight(p) + .20f;
                    Positions[i] = new Vector3(p.x, y, p.y);
                    naturalLevels[i] = y;
                    if (i != 0) Stations[i] = Stations[i - 1] + Vector2.Distance(samples[i - 1], p);
                }
                Regrade();
            }

            private static Vector2 Index(Vector2[] points, int i, bool wrap)
            {
                return points[wrap ? (i + points.Length) % points.Length : Mathf.Clamp(i, 0, points.Length - 1)];
            }

            private void Regrade()
            {
                float grade = Kind == Surface.Dirt ? .105f : .083f;
                if (startLevel.HasValue && endLevel.HasValue &&
                    Mathf.Abs(startLevel.Value - endLevel.Value) > grade * Distance)
                    throw new System.InvalidOperationException("The junction elevations cannot be connected at the chosen grade: " + Name);
                for (int i = 0; i < Positions.Length; i++)
                {
                    float startRise = grade * Stations[i];
                    float endRise = grade * (Distance - Stations[i]);
                    float min = Mathf.Max(startLevel.HasValue ? startLevel.Value - startRise : float.NegativeInfinity,
                        endLevel.HasValue ? endLevel.Value - endRise : float.NegativeInfinity);
                    float max = Mathf.Min(startLevel.HasValue ? startLevel.Value + startRise : float.PositiveInfinity,
                        endLevel.HasValue ? endLevel.Value + endRise : float.PositiveInfinity);
                    Positions[i].y = Mathf.Clamp(naturalLevels[i], min, max);
                }
                for (int i = 1; i < Positions.Length; i++)
                    LimitHeight(i, i - 1, grade * (Stations[i] - Stations[i - 1]));
                for (int i = Positions.Length - 2; i >= 0; i--)
                    LimitHeight(i, i + 1, grade * (Stations[i + 1] - Stations[i]));
                if (Kind == Surface.Dirt && Positions.Length > 2)
                {
                    var smoothed = new float[Positions.Length];
                    for (int pass = 0; pass < 12; pass++)
                    {
                        for (int i = 1; i < Positions.Length - 1; i++)
                            smoothed[i] = .25f * Positions[i - 1].y + .5f * Positions[i].y + .25f * Positions[i + 1].y;
                        for (int i = 1; i < Positions.Length - 1; i++)
                            Positions[i].y = smoothed[i];
                    }
                    for (int i = 1; i < Positions.Length; i++)
                        LimitHeight(i, i - 1, grade * (Stations[i] - Stations[i - 1]));
                    for (int i = Positions.Length - 2; i >= 0; i--)
                        LimitHeight(i, i + 1, grade * (Stations[i + 1] - Stations[i]));
                }
            }

            private void LimitHeight(int index, int reference, float rise)
            {
                float y = Positions[reference].y;
                Positions[index].y = Mathf.Clamp(Positions[index].y, y - rise, y + rise);
            }

            internal void MatchEndpoint(bool end, float height)
            {
                if (end) endLevel = height;
                else startLevel = height;
                Regrade();
            }

            // Keep the entire junction at a common elevation and blend back to the road grade.
            internal void LevelJunction(float station, float level, float flatRadius = 22f)
            {
                if (!Junctions.Contains(station)) Junctions.Add(station);
                for (int i = 0; i < Positions.Length; i++)
                {
                    float distance = Mathf.Abs(Stations[i] - station);
                    if (Closed) distance = Mathf.Min(distance, Distance - distance);
                    float rise = (Kind == Surface.Dirt ? .105f : .083f) * Mathf.Max(0f, distance - flatRadius);
                    Positions[i].y = Mathf.Clamp(Positions[i].y, level - rise, level + rise);
                }
            }

            internal float FindStation(Vector2 p)
            {
                int best = 0;
                float bestDistance = float.PositiveInfinity;
                for (int i = 0; i < Positions.Length; i++)
                {
                    float sq = (new Vector2(Positions[i].x, Positions[i].z) - p).sqrMagnitude;
                    if (sq < bestDistance) { best = i; bestDistance = sq; }
                }
                return Stations[best];
            }

            internal float FindExactStation(Vector2 p)
            {
                float bestS = 0f;
                float bestSq = float.PositiveInfinity;
                for (int i = 1; i < Positions.Length; i++)
                {
                    var a = new Vector2(Positions[i - 1].x, Positions[i - 1].z);
                    var b = new Vector2(Positions[i].x, Positions[i].z);
                    Vector2 ab = b - a;
                    float lenSq = ab.sqrMagnitude;
                    float t = lenSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
                    float sq = (p - (a + ab * t)).sqrMagnitude;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        bestS = Mathf.Lerp(Stations[i - 1], Stations[i], t);
                    }
                }
                return bestS;
            }

            internal void AddDrivewayOpening(Vector2 worldTarget, float halfWidth)
            {
                float station = FindExactStation(worldTarget);
                Vector3 c = At(station, out Vector3 r);
                int side = (worldTarget.x - c.x) * r.x + (worldTarget.y - c.z) * r.z >= 0f ? 1 : -1;
                DrivewayOpenings.Add((side, station, halfWidth));
            }

            internal float WrapStation(float distance)
            {
                if (!Closed || Distance <= 1e-4f) return Mathf.Clamp(distance, 0f, Distance);
                float wrapped = distance % Distance;
                return wrapped < 0f ? wrapped + Distance : wrapped;
            }

            internal Vector3 AtWrapped(float distance, out Vector3 right)
            {
                return At(WrapStation(distance), out right);
            }

            internal Vector3 At(float distance, out Vector3 right)
            {
                float s = Mathf.Clamp(distance, 0f, Distance);
                int lower = 0;
                int upper = Stations.Length - 1;
                while (upper - lower > 1)
                {
                    int middle = (lower + upper) / 2;
                    if (Stations[middle] > s) upper = middle; else lower = middle;
                }
                Vector3 a = Positions[lower], b = Positions[upper];
                Vector3 forward = new Vector3(b.x - a.x, 0f, b.z - a.z).normalized;
                if (Closed && (s < .0001f || Distance - s < .0001f))
                {
                    Vector3 seam = Positions[1] - Positions[Positions.Length - 2];
                    seam.y = 0f;
                    forward = seam.normalized;
                }
                right = new Vector3(forward.z, 0f, -forward.x);
                return Vector3.Lerp(a, b, Mathf.InverseLerp(Stations[lower], Stations[upper], s));
            }
        }

        internal static List<Route> Routes(bool levelPassJunctions = true)
        {
            Route trunk = new Route("01 · Đường trục Bắc–Nam", Surface.Highway, new[]
            {
                Point(-1520,-6920), Point(-1390,-6310), Point(-1160,-5590), Point(-880,-4150),
                Point(-665,-3370), Point(-207,-2180), Point(130,-1200), Point(240,-210),
                Point(185,770), Point(-180,1660), Point(-485,2600), Point(-1080,3770),
                Point(-1540,4680), Point(-1900,5350), Point(-1740,6030), Point(-1420,6330),
            });
            Route access = new Route("02 · Đường vào trường đua", Surface.Highway, new[]
            {
                Point(-880,-4150), Point(-505,-4150), Point(-180,-4115), Point(235,-4115),
                Point(385,-4165), Point(468,-4255), Point(480,-4320), Point(480,-4370),
            });
            Route city = new Route("03 · Đại lộ vào phố ven vịnh", Surface.Highway, new[]
            {
                Point(240,-210), Point(560,-210), Point(900,-210), Point(1300,-210), Point(StreetsX[0] - HalfWidth(NorthSouth(0)),-210),
            });
            Route dirt = new Route("04 · Đèo đất Rừng Thông", Surface.Dirt, new[]
            {
                Point(-1080,3770), Point(-758,3820), Point(-386,4050), Point(18,4130), Point(402,4010),
                Point(638,3910), Point(824,4040), Point(1007,4370), Point(922,4667), Point(638,4870),
                Point(385,4795), Point(245,4615), Point(20,4570), Point(-225,4710), Point(-244,4950),
                Point(-6,5180), Point(-50,5380), Point(-375,5500), Point(-855,5500), Point(-1380,5430), Point(-1900,5350),
            });
            Route track = new Route("05 · Trường đua Aurora", Surface.Track, new[]
            {
                Point(160,-4370), Point(420,-4370), Point(700,-4370), Point(980,-4370), Point(1240,-4370),
                Point(1455,-4395), Point(1625,-4510), Point(1670,-4685), Point(1560,-4840), Point(1355,-4900),
                Point(1145,-4935), Point(995,-5015), Point(945,-5145), Point(1010,-5275), Point(1165,-5350),
                Point(1370,-5385), Point(1530,-5460), Point(1600,-5600), Point(1540,-5740), Point(1385,-5820),
                Point(1110,-5845), Point(770,-5735), Point(410,-5790), Point(65,-5745), Point(-180,-5570),
                Point(-275,-5280), Point(-270,-4930), Point(-210,-4605), Point(-85,-4435), Point(25,-4382),
            }, closed: true, level: Paddock);
            Attach(trunk, access, Point(-880,-4150));
            Attach(trunk, city, Point(240,-210));
            Attach(trunk, dirt, Point(-1080,3770));
            Attach(trunk, dirt, Point(-1900,5350), true);
            Attach(track, access, Point(480,-4370), true);
            city.MatchEndpoint(true, Town);
            float trunkAccessStation = trunk.FindStation(Point(-880, -4150));
            float trunkAccessLevel = trunk.At(trunkAccessStation, out _).y;
            trunk.LevelJunction(trunkAccessStation, trunkAccessLevel, 20f);
            access.LevelJunction(0f, trunkAccessLevel + .026f, 20f);

            var roads = new List<Route> { trunk, access, city, dirt, track };
            float harbourEnd = 3800f;
            for (float x = harbourEnd; x < 4700f && Coast(Point(x, -226f)) > .037f; x += 15f)
                harbourEnd = x;
            var harbour = new Route("06 · Đường xuống bến ven vịnh", Surface.Highway, new[]
            {
                Point(StreetsX[5] + HalfWidth(NorthSouth(5)), -210f), Point(3650f, -210f),
                Point(harbourEnd - 95f, -221f), Point(harbourEnd, -226f),
            });
            harbour.MatchEndpoint(false, Town);
            harbour.Junctions.Add(0f);
            roads.Add(harbour);
            var pit = new Route("07 · Làn pit trường đua", Surface.Pit, new[]
            {
                Point(515f, -4362.0f), Point(528f, -4359.5f), Point(544f, -4353.0f), Point(558f, -4349.0f),
                Point(568f, -4348.5f), Point(588f, -4348.5f), Point(660f, -4348.5f), Point(725f, -4348.5f),
                Point(790f, -4348.5f), Point(862f, -4348.5f), Point(882f, -4348.5f), Point(892f, -4349.0f),
                Point(906f, -4353.0f), Point(922f, -4359.5f), Point(935f, -4362.0f),
            }, level: Paddock + .014f);
            pit.Junctions.Add(0f);
            pit.Junctions.Add(pit.Distance);
            pit.Connections.Add((0f, track, track.FindExactStation(Point(515f, -4362f))));
            pit.Connections.Add((pit.Distance, track, track.FindExactStation(Point(935f, -4362f))));
            roads.Add(pit);
            // A single clockwise/counterclockwise carriageway. Both ends of the old
            // north–south highway and both approaches to the harbour meet it at grade.
            Route ring = new Route("08 · Đường vành đai ven biển Aurora", Surface.CoastalRing, new[]
            {
                Point(4540,1350), Point(4680,2150), Point(4400,3100), Point(4104,3780),
                Point(3007,4797), Point(2175,6011), Point(1074,6393), Point(0,6575),
                Point(-830,6500), Point(-1420,6330), Point(-2080,6550), Point(-2520,6370),
                Point(-3206,5116), Point(-3702,3410), Point(-4242,1813), Point(-4232,0),
                Point(-4051,-1732), Point(-3748,-3452), Point(-3258,-5197), Point(-2188,-6047),
                Point(-1520,-6920), Point(-740,-7240), Point(0,-7398), Point(1180,-7027),
                Point(2021,-5586), Point(2913,-4648), Point(3615,-3330), Point(3728,-1594),
                Point(3670,-840), Point(3650,-210), Point(3710,440), Point(4150,860),
            }, closed: true);
            JoinRing(ring, trunk, Point(-1520, -6920));
            JoinRing(ring, trunk, Point(-1420, 6330));
            JoinRing(ring, harbour, Point(3650, -210));
            roads.Add(ring);
            for (int j = 0; j < StreetsZ.Length; j++)
            for (int i = 0; i < StreetsX.Length - 1; i++)
            {
                float a = StreetsX[i] + HalfWidth(NorthSouth(i));
                float b = StreetsX[i + 1] - HalfWidth(NorthSouth(i + 1));
                roads.Add(new Route($"Đường phố Đông–Tây {j + 1}.{i + 1}", EastWest(j),
                    new[] { Point(a, StreetsZ[j]), Point(b, StreetsZ[j]) }, walkway: true, level: Town));
            }
            for (int i = 0; i < StreetsX.Length; i++)
            for (int j = 0; j < StreetsZ.Length - 1; j++)
            {
                float a = StreetsZ[j] + HalfWidth(EastWest(j));
                float b = StreetsZ[j + 1] - HalfWidth(EastWest(j + 1));
                roads.Add(new Route($"Đường phố Bắc–Nam {i + 1}.{j + 1}", NorthSouth(i),
                    new[] { Point(StreetsX[i], a), Point(StreetsX[i], b) }, walkway: true, level: Town));
            }
            AddWestDistrict(roads, trunk, ring);
            var airportAccess = new Route(AirportRoadName, Surface.District, new[]
            {
                AirportRingJunction, Point(3450f, -1620f), Point(3120f, -1800f), Point(2790f, -2120f),
                Point(2470f, -2370f), Point(2200f, -2485f), Point(2070f, AirportZ), Point(AirportX + 610f, AirportZ)
            });
            airportAccess.MatchEndpoint(false, ring.At(ring.FindStation(AirportRingJunction), out _).y);
            airportAccess.MatchEndpoint(true, AirportLevel - .015f);
            JoinRing(ring, airportAccess, AirportRingJunction);
            roads.Add(airportAccess);

            float accessWestStation = access.FindExactStation(Point(-505f, -4150f));
            float accessWestMin = trunkAccessLevel + .026f - .082f * Mathf.Max(0f, accessWestStation - 40f);
            float accessWestLevel = Mathf.Max(access.At(accessWestStation, out _).y, accessWestMin);
            access.LevelJunction(accessWestStation, accessWestLevel, 20f);
            float accessEastStation = access.FindExactStation(Point(235f, -4115f));
            float accessEastLevel = access.At(accessEastStation, out _).y;
            access.LevelJunction(accessEastStation, accessEastLevel, 20f);
            var circuitWestAccess = new Route("Đường Tây Khu đô thị Trường đua", Surface.District,
                new[] { Point(-505f, -4150f), Point(-505f, -3940f) });
            var circuitNorthBlvd = new Route("Đại lộ Khu đô thị Trường đua", Surface.District,
                new[] { Point(-505f, -3940f), Point(235f, -3940f) });
            var circuitEastAccess = new Route("Đường Đông Khu đô thị Trường đua", Surface.District,
                new[] { Point(235f, -3940f), Point(235f, -4115f) });
            Attach(access, circuitWestAccess, Point(-505f, -4150f), exact: true);
            Attach(circuitWestAccess, circuitNorthBlvd, Point(-505f, -3940f), exact: true);
            Attach(circuitNorthBlvd, circuitEastAccess, Point(235f, -3940f), exact: true);
            Attach(access, circuitEastAccess, Point(235f, -4115f), atEnd: true, exact: true);
            circuitWestAccess.LevelJunction(0f, accessWestLevel + .026f, 20f);
            circuitEastAccess.LevelJunction(circuitEastAccess.Distance, accessEastLevel + .026f, 20f);
            circuitNorthBlvd.AddDrivewayOpening(Point(-135f, -3972f), 5.6f);
            roads.AddRange(new[] { circuitWestAccess, circuitNorthBlvd, circuitEastAccess });

            if (levelPassJunctions) LevelPassJunctions(trunk, dirt);
            AssignMedianCuts(roads);
            return roads;
        }

        private sealed class MedianArm
        {
            internal Route Route;
            internal float Station;
            internal int StationDir;
            internal Vector3 OutDir;
            internal float Angle;
            internal bool LeftHasCorner;
            internal bool RightHasCorner;
            internal float LeftAsphCornerT;
            internal float RightAsphCornerT;
        }

        private static float StationDistance(Route route, float a, float b)
        {
            if (route.Closed)
            {
                a = route.WrapStation(a);
                b = route.WrapStation(b);
                float d = Mathf.Abs(a - b);
                return Mathf.Min(d, route.Distance - d);
            }
            return Mathf.Abs(a - b);
        }

        private static void AssignMedianCuts(List<Route> roads)
        {
            foreach (Route route in roads) route.MedianCuts.Clear();

            var clusters = new List<(Vector3 center, List<(Route route, float station)> entries)>();
            foreach (Route route in roads)
            {
                if (route.Kind != Surface.Highway && route.Kind != Surface.CoastalRing &&
                    route.Kind != Surface.Dirt && route.Kind != Surface.District)
                    continue;
                foreach (float rawS in route.Junctions)
                {
                    float s = route.Closed ? route.WrapStation(rawS) : Mathf.Clamp(rawS, 0f, route.Distance);
                    Vector3 pos = route.AtWrapped(s, out _);
                    int match = -1;
                    for (int i = 0; i < clusters.Count; i++)
                    {
                        Vector3 c = clusters[i].center;
                        float dx = pos.x - c.x, dz = pos.z - c.z;
                        if (dx * dx + dz * dz < 1.5f * 1.5f) { match = i; break; }
                    }
                    if (match < 0)
                    {
                        clusters.Add((pos, new List<(Route, float)> { (route, s) }));
                    }
                    else
                    {
                        bool duplicate = false;
                        foreach (var e in clusters[match].entries)
                        {
                            if (ReferenceEquals(e.route, route) && StationDistance(route, e.station, s) < 2f)
                            {
                                duplicate = true;
                                break;
                            }
                        }
                        if (!duplicate) clusters[match].entries.Add((route, s));
                    }
                }
            }

            void AddCut(Route route, float a, float b)
            {
                float lo = Mathf.Min(a, b);
                float hi = Mathf.Max(a, b);
                if (hi - lo < 0.01f) return;
                if (route.Closed)
                {
                    float d = route.Distance;
                    while (lo < 0f && hi <= 0f) { lo += d; hi += d; }
                    while (lo >= d) { lo -= d; hi -= d; }
                    if (lo < 0f)
                    {
                        route.MedianCuts.Add((0f, Mathf.Min(d, hi)));
                        route.MedianCuts.Add((Mathf.Max(0f, lo + d), d));
                    }
                    else if (hi > d)
                    {
                        route.MedianCuts.Add((lo, d));
                        route.MedianCuts.Add((0f, Mathf.Min(d, hi - d)));
                    }
                    else
                    {
                        route.MedianCuts.Add((lo, hi));
                    }
                }
                else
                {
                    float s = Mathf.Clamp(lo, 0f, route.Distance);
                    float e = Mathf.Clamp(hi, 0f, route.Distance);
                    if (e > s + 0.01f) route.MedianCuts.Add((s, e));
                }
            }

            var startClustered = new HashSet<Route>();
            var endClustered = new HashSet<Route>();

            foreach (var cluster in clusters)
            {
                if (cluster.entries.Count < 2) continue;
                bool hasPaved = false;
                bool hasDirt = false;
                foreach (var e in cluster.entries)
                {
                    if (e.route.Kind == Surface.Highway || e.route.Kind == Surface.CoastalRing ||
                        e.route.Kind == Surface.District)
                        hasPaved = true;
                    else if (e.route.Kind == Surface.Dirt)
                        hasDirt = true;
                }
                if (!hasPaved) continue;

                var arms = new List<MedianArm>();
                foreach (var entry in cluster.entries)
                {
                    Route r = entry.route;
                    float s = entry.station;
                    r.AtWrapped(s, out Vector3 right);
                    Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;

                    if (r.Closed || s < r.Distance - 1.0f)
                    {
                        arms.Add(new MedianArm
                        {
                            Route = r,
                            Station = s,
                            StationDir = +1,
                            OutDir = fwd,
                            Angle = Mathf.Atan2(fwd.z, fwd.x),
                        });
                    }
                    if (r.Closed || s > 1.0f)
                    {
                        Vector3 outDir = -fwd;
                        arms.Add(new MedianArm
                        {
                            Route = r,
                            Station = s,
                            StationDir = -1,
                            OutDir = outDir,
                            Angle = Mathf.Atan2(outDir.z, outDir.x),
                        });
                    }
                }

                arms.Sort((a, b) => a.Angle.CompareTo(b.Angle));

                int armCount = arms.Count;
                for (int i = 0; i < armCount; i++)
                {
                    MedianArm a1 = arms[i];
                    MedianArm a2 = arms[(i + 1) % armCount];
                    float theta = a2.Angle - a1.Angle;
                    if (theta <= 0f) theta += Mathf.PI * 2f;
                    if (theta > 165f * Mathf.Deg2Rad) continue;

                    float sinT = Mathf.Max(0.20f, Mathf.Sin(theta));
                    float cosT = Mathf.Cos(theta);
                    float w1 = a1.Route.Half;
                    float w2 = a2.Route.Half;
                    float t1Corner = (w2 + w1 * cosT) / sinT;
                    float t2Corner = (w1 + w2 * cosT) / sinT;

                    a1.LeftHasCorner = true;
                    a1.LeftAsphCornerT = Mathf.Max(0f, t1Corner);
                    a2.RightHasCorner = true;
                    a2.RightAsphCornerT = Mathf.Max(0f, t2Corner);
                }

                for (int i = 0; i < armCount; i++)
                {
                    MedianArm arm = arms[i];
                    if (arm.Route.Kind != Surface.Highway && arm.Route.Kind != Surface.CoastalRing &&
                        arm.Route.Kind != Surface.District)
                        continue;

                    Vector3 inward = -arm.OutDir;
                    float clear = Mathf.Max(arm.LeftHasCorner ? arm.LeftAsphCornerT : 0f,
                        arm.RightHasCorner ? arm.RightAsphCornerT : 0f);
                    for (int j = 0; j < armCount; j++)
                    {
                        if (i == j) continue;
                        MedianArm other = arms[j];
                        float dotFwd = Vector3.Dot(other.OutDir, inward);
                        bool sameRouteStraight = ReferenceEquals(other.Route, arm.Route) && dotFwd > 0.50f;
                        if (!sameRouteStraight && Mathf.Abs(dotFwd) < 0.92f)
                        {
                            float sinA = Mathf.Sqrt(Mathf.Max(0.06f, 1f - dotFwd * dotFwd));
                            clear = Mathf.Max(clear, other.Route.Half / sinA);
                        }
                    }

                    float mouthClear = Mathf.Max(clear, 4.5f);
                    float cutDist = hasDirt ? (mouthClear + 3.65f) : (mouthClear + 4.35f);
                    AddCut(arm.Route, arm.Station, arm.Station + arm.StationDir * cutDist);

                    if (!arm.Route.Closed)
                    {
                        if (arm.Station <= 1.0f && arm.StationDir > 0) startClustered.Add(arm.Route);
                        if (arm.Station >= arm.Route.Distance - 1.0f && arm.StationDir < 0) endClustered.Add(arm.Route);
                    }
                }
            }

            foreach (Route route in roads)
            {
                if (route.Closed || route.Walkway || !IsBoulevard(route.Kind)) continue;
                if (!startClustered.Contains(route))
                {
                    float startCut = route.Name == "06 · Đường xuống bến ven vịnh" ? 4.95f : 25f;
                    AddCut(route, 0f, startCut);
                }
                if (!endClustered.Contains(route))
                {
                    float endCut = route.Name == "03 · Đại lộ vào phố ven vịnh" ? 4.95f
                        : route.Name == "06 · Đường xuống bến ven vịnh" ? 8.0f
                        : route.Name == "02 · Đường vào trường đua" ? 68f
                        : 25f;
                    AddCut(route, route.Distance - endCut, route.Distance);
                }
            }
        }

        private static void LevelPassJunctions(Route trunk, Route dirt)
        {
            // Ring grading runs after the original pass attachments. Resolve both
            // junctions against the final trunk, including a level crossing footprint.
            const float radius = 12f;
            foreach (var connection in trunk.Connections)
            {
                if (!ReferenceEquals(connection.other, dirt)) continue;
                float s = connection.station;
                // Lower to the existing window minimum so a plateau does not lift
                // the already constrained coastal endpoint or exceed the trunk grade.
                float level = Mathf.Min(trunk.At(s, out _).y,
                    Mathf.Min(trunk.At(s - radius, out _).y, trunk.At(s + radius, out _).y));
                trunk.LevelJunction(s, level, radius);
            }
            // MatchEndpoint regrades the entire pass, so set both ends before
            // applying their level footprints; otherwise the second resets the first.
            foreach (var connection in trunk.Connections)
                if (ReferenceEquals(connection.other, dirt))
                    dirt.MatchEndpoint(connection.otherStation > dirt.Distance * .5f,
                        trunk.At(connection.station, out _).y + .026f);
            foreach (var connection in trunk.Connections)
                if (ReferenceEquals(connection.other, dirt))
                    dirt.LevelJunction(connection.otherStation, trunk.At(connection.station, out _).y + .026f, 22f);
        }

        private static void AddWestDistrict(List<Route> roads, Route trunk, Route ring)
        {
            Vector2 ringJunction = Point(-4232f, 0f);
            Vector2 trunkJunction = Point(240f, -210f);
            var boulevard = new Route("Đường ngang Tây Vịnh", Surface.Highway, new[]
            {
                ringJunction, Point(-3830f, 0f), Point(-3420f, 0f), Point(-3320f, 0f),
                Point(-3150f, 0f), Point(-2660f, 0f), Point(-2440f, 0f), Point(-2300f, 0f),
                Point(-1840f, -12f), Point(-1380f, -62f), Point(-800f, -150f),
                Point(-410f, -204f), trunkJunction,
            });
            float ringHeight = ring.At(ring.FindStation(ringJunction), out _).y;
            boulevard.MatchEndpoint(false, ringHeight);
            Attach(trunk, boulevard, trunkJunction, true);
            JoinRing(ring, boulevard, ringJunction);

            var stadiumAccess = new Route("Đường vào khu thể thao", Surface.District,
                new[] { Point(-3150f, 0f), Point(-3150f, WestFrontageZ) }, level: WestLevel + .20f);
            var stadiumFrontage = new Route("Đường trước sân vận động", Surface.District,
                new[] { Point(-3150f, WestFrontageZ), Point(-2440f, WestFrontageZ) }, level: WestLevel + .20f);
            var stadiumEastAccess = new Route("Đường Đông khu thể thao", Surface.District,
                new[] { Point(-2440f, WestFrontageZ), Point(-2440f, 0f) }, level: WestLevel + .20f);
            Attach(boulevard, stadiumAccess, Point(-3150f, 0f));
            Attach(stadiumAccess, stadiumFrontage, Point(-3150f, WestFrontageZ), exact: true);
            Attach(stadiumFrontage, stadiumEastAccess, Point(-2440f, WestFrontageZ), exact: true);
            Attach(boulevard, stadiumEastAccess, Point(-2440f, 0f), atEnd: true);

            var neighborhoodAccess = new Route("Lối vào khu dân cư Tây Vịnh", Surface.District,
                new[] { Point(-2660f, 0f), Point(-2660f, WestHomesZ) }, level: WestLevel + .20f);
            var neighborhoodStreet = new Route("Phố nhà vườn Tây Vịnh", Surface.District,
                new[] { Point(-2660f, WestHomesZ), Point(-3320f, WestHomesZ) }, level: WestLevel + .20f);
            var neighborhoodWestAccess = new Route("Đường Tây khu dân cư", Surface.District,
                new[] { Point(-3320f, WestHomesZ), Point(-3320f, 0f) }, level: WestLevel + .20f);
            Attach(boulevard, neighborhoodAccess, Point(-2660f, 0f));
            Attach(neighborhoodAccess, neighborhoodStreet, Point(-2660f, WestHomesZ), exact: true);
            Attach(neighborhoodStreet, neighborhoodWestAccess, Point(-3320f, WestHomesZ), exact: true);
            Attach(boulevard, neighborhoodWestAccess, Point(-3320f, 0f), atEnd: true);

            stadiumFrontage.AddDrivewayOpening(Point(-2609f, 218f), 5.6f);
            stadiumFrontage.AddDrivewayOpening(Point(-2795f, 282f), 5.6f);

            roads.AddRange(new[]
            {
                boulevard, stadiumAccess, stadiumFrontage, stadiumEastAccess,
                neighborhoodAccess, neighborhoodStreet, neighborhoodWestAccess,
            });
        }

        private static void Attach(Route primary, Route branch, Vector2 point, bool atEnd = false, bool exact = false)
        {
            float station = exact ? primary.FindExactStation(point) : primary.FindStation(point);
            float branchStation = atEnd ? branch.Distance : 0f;
            primary.Junctions.Add(station);
            branch.Junctions.Add(branchStation);
            primary.Connections.Add((station, branch, branchStation));
            branch.MatchEndpoint(atEnd, primary.At(station, out _).y + .026f);
        }

        private static void JoinRing(Route ring, Route road, Vector2 point)
        {
            float station = road.FindStation(point);
            float ringStation = ring.FindStation(point);
            Vector3 center = road.At(station, out Vector3 roadRight);
            Vector3 ringCenter = ring.At(ringStation, out Vector3 ringRight);
            if ((center.x - ringCenter.x) * (center.x - ringCenter.x) +
                (center.z - ringCenter.z) * (center.z - ringCenter.z) > .01f ||
                Mathf.Abs(Vector3.Dot(roadRight, ringRight)) > .87f)
                throw new System.InvalidOperationException("Misaligned ring junction at " + point);
            const float ringFlatRadius = 48f;
            road.LevelJunction(station, center.y, ringFlatRadius);
            ring.LevelJunction(ringStation, center.y, ringFlatRadius);
            ring.Connections.Add((ringStation, road, station));
            road.RingCrossings.Add(new RingCrossing(station, center, ringRight));
        }

        internal sealed class Roadbed
        {
            private const float Cell = 112f;
            private readonly Dictionary<Vector2Int, List<Segment>> cells = new Dictionary<Vector2Int, List<Segment>>();

            private struct Segment
            {
                internal Vector3 A, B;
                internal float Half, HalfEnd;
                internal Surface Kind;
            }

            internal Roadbed(IEnumerable<Route> routes)
            {
                foreach (Route route in routes)
                for (int i = 1; i < route.Positions.Length; i++)
                {
                    Vector3 a = route.Positions[i - 1], b = route.Positions[i];
                    // Cover the full HeightAt blend, including beyond town sidewalks.
                    bool dirt = route.Kind == Surface.Dirt;
                    float halfA = dirt ? DirtHalfAt(route, route.Stations[i - 1]) : route.Half;
                    float halfB = dirt ? DirtHalfAt(route, route.Stations[i]) : route.Half;
                    float radius = Mathf.Max(halfA, halfB) + (dirt ? 42f : 63f);
                    var segment = new Segment { A = a, B = b, Half = halfA, HalfEnd = halfB, Kind = route.Kind };
                    for (int z = Index(Mathf.Min(a.z, b.z) - radius); z <= Index(Mathf.Max(a.z, b.z) + radius); z++)
                    for (int x = Index(Mathf.Min(a.x, b.x) - radius); x <= Index(Mathf.Max(a.x, b.x) + radius); x++)
                    {
                        var key = new Vector2Int(x, z);
                        if (!cells.TryGetValue(key, out List<Segment> list))
                            cells[key] = list = new List<Segment>();
                        list.Add(segment);
                    }
                }
            }

            private static int Index(float value) => Mathf.FloorToInt(value / Cell);

            internal float HeightAt(Vector2 p)
            {
                float height = NaturalHeight(p);
                return TryNearest(p, out float distance, out float road, out float half, out Surface kind)
                    ? GradeBase(height, distance, road, half, kind) : height;
            }

            internal float RaisedVergeAt(Vector2 p, float current)
            {
                if (current <= Sea + .25f) return current;
                float target = current;
                if (TryNearest(p, out float distance, out float road, out float half, out Surface kind, protectDirt: true))
                {
                    float weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(half + 11f, half + 36f, distance));
                    if (weight > 0f)
                    {
                        float baseHeight = GradeBase(NaturalHeight(p), distance, road, half, kind);
                        target = Mathf.Max(current, Mathf.Lerp(baseHeight, road - .12f, weight));
                    }
                }
                if (p.x >= AirportX + 360f && p.x <= AirportX + 667f && Mathf.Abs(p.y - AirportZ) < 140f)
                {
                    float weight = RectangleWeight(p, AirportX + 388f, AirportX + 640f, AirportZ - 112f, AirportZ + 112f, 27f);
                    target = Mathf.Max(target, Mathf.Lerp(NaturalHeight(p), AirportLevel - .12f, weight));
                }
                return target;
            }

            private bool TryNearest(Vector2 p, out float distance, out float road, out float half, out Surface kind,
                bool protectDirt = false)
            {
                distance = float.PositiveInfinity;
                road = half = 0f;
                kind = Surface.Highway;
                if (!cells.TryGetValue(new Vector2Int(Index(p.x), Index(p.y)), out List<Segment> candidates)) return false;
                float nearest = float.MaxValue;
                for (int i = 0; i < candidates.Count; i++)
                {
                    Segment segment = candidates[i];
                    var a = new Vector2(segment.A.x, segment.A.z);
                    var length = new Vector2(segment.B.x, segment.B.z) - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, length) / Mathf.Max(.001f, length.sqrMagnitude));
                    float squared = (p - (a + length * t)).sqrMagnitude;
                    float width = Mathf.Lerp(segment.Half, segment.HalfEnd, t);
                    if (protectDirt && segment.Kind == Surface.Dirt && squared < (width + 36f) * (width + 36f)) return false;
                    if (squared >= nearest) continue;
                    nearest = squared;
                    road = Mathf.Lerp(segment.A.y, segment.B.y, t);
                    half = width;
                    kind = segment.Kind;
                }
                distance = Mathf.Sqrt(nearest);
                return true;
            }

            internal static float GradeBase(float height, float fromCenter, float road, float half, Surface kind)
            {
                if (kind == Surface.Dirt)
                {
                    float cut = Mathf.Max(0f, height - road);
                    float cutBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.15f, 10f, cut));
                    float widened = Mathf.InverseLerp(HalfWidth(Surface.Dirt), UI.AuroraGameModeController.DirtRaceHalfWidth, half);
                    // The heightfield grid is coarser than the tread. Keep the nearby sample points on the same grade.
                    float inner = half + Mathf.Lerp(Mathf.Lerp(4.5f, 19f, cutBlend), 18.5f, widened);
                    float outer = half + Mathf.Lerp(Mathf.Lerp(24f, 38f, cutBlend), Mathf.Lerp(34f, 41f, cutBlend), widened);
                    float drop = Mathf.Lerp(Mathf.Lerp(.28f, .36f, cutBlend), Mathf.Lerp(.24f, .30f, cutBlend), widened);
                    float dirtWeight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(inner, outer, fromCenter));
                    return Mathf.Lerp(height, road - drop, dirtWeight);
                }
                float weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(half + 23f, half + 60f, fromCenter));
                return Mathf.Lerp(height, road - .44f, weight);
            }
        }
    }
}
