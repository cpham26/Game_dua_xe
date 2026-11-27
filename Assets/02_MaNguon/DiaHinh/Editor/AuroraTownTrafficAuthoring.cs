using System;
using System.Collections.Generic;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraTownTrafficAuthoring
    {
        internal const string TrafficArt = "Assets/03_Xe/Resources/AuroraTraffic";
        private const float UrbanSidewalkOffset = 1.60f;
        private const float CurbHeight = .15f;

        private static readonly string[] RoadModelIds =
        {
            "Bicycle", "Scooter", "Motorcycle", "Sedan", "Suv", "Taxi",
            "PoliceCar", "DeliveryVan", "Ambulance", "Bus", "Truck", "FireEngine",
        };

        private static readonly string[] PersonModelIds = { "NPC_Duy", "NPC_Lan", "NPC_Khoa" };

        private sealed class LaneBuilder
        {
            internal readonly List<Vector3> Points = new List<Vector3>();
            internal readonly List<AuroraStreetTraffic.Gate> Gates = new List<AuroraStreetTraffic.Gate>();

            internal void AddPoint(Vector3 p)
            {
                if (Points.Count > 0 && (Points[Points.Count - 1] - p).sqrMagnitude < .04f) return;
                Points.Add(p);
            }

            internal int AddPointIndexed(Vector3 p)
            {
                if (Points.Count > 0 && (Points[Points.Count - 1] - p).sqrMagnitude < .04f)
                    return Points.Count - 1;
                Points.Add(p);
                return Points.Count - 1;
            }

            internal void AddBezier(Vector3 p0, Vector3 t0, Vector3 p1, Vector3 t1, int steps, bool includeStart = true)
            {
                float span = Vector2.Distance(new Vector2(p0.x, p0.z), new Vector2(p1.x, p1.z));
                float handle = Mathf.Clamp(span * .42f, 2f, 22f);
                Vector3 c0 = p0 + t0.normalized * handle;
                Vector3 c1 = p1 - t1.normalized * handle;
                for (int i = includeStart ? 0 : 1; i <= steps; i++)
                {
                    float u = (float)i / steps;
                    float omt = 1f - u;
                    Vector3 pt = omt * omt * omt * p0
                        + 3f * omt * omt * u * c0
                        + 3f * omt * u * u * c1
                        + u * u * u * p1;
                    AddPoint(pt);
                }
            }

            internal void AddRouteSpan(Route route, float startS, float endS, float lateralOffset, float stepMetres)
            {
                float delta = endS - startS;
                int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(delta) / stepMetres));
                for (int i = 0; i <= steps; i++)
                {
                    float s = Mathf.Lerp(startS, endS, (float)i / steps);
                    Vector3 pos = route.At(s, out Vector3 right);
                    AddPoint(pos + right * lateralOffset);
                }
            }

            internal void AddRingSpan(Route ring, float startS, float endSWrapped, float lateralOffset, float stepMetres)
            {
                float span = endSWrapped >= startS ? (endSWrapped - startS) : (ring.Distance - startS + endSWrapped);
                int steps = Mathf.Max(4, Mathf.CeilToInt(span / stepMetres));
                for (int i = 0; i <= steps; i++)
                {
                    float s = ring.WrapStation(startS + span * ((float)i / steps));
                    Vector3 pos = ring.At(s, out Vector3 right);
                    AddPoint(pos + right * lateralOffset);
                }
            }

            internal AuroraStreetTraffic.Lane Build(string label, bool walking, bool highway, float speed, int population)
            {
                if (Points.Count > 2 && (Points[0] - Points[Points.Count - 1]).sqrMagnitude < .25f)
                {
                    int last = Points.Count - 1;
                    bool usedByGate = false;
                    foreach (var g in Gates)
                        if (g.entryPoint == last || g.exitPoint == last) { usedByGate = true; break; }
                    if (!usedByGate) Points.RemoveAt(last);
                }

                // Deduplicate and order gates strictly along increasing point indices.
                Gates.Sort((a, b) => a.entryPoint.CompareTo(b.entryPoint));
                for (int i = 0; i < Gates.Count; i++)
                {
                    AuroraStreetTraffic.Gate g = Gates[i];
                    if (g.entryPoint < 0 || g.entryPoint >= Points.Count || g.exitPoint < 0 || g.exitPoint >= Points.Count ||
                        g.entryPoint == g.exitPoint)
                        throw new InvalidOperationException($"Invalid gate on lane {label}: {g.entryPoint}->{g.exitPoint}");
                    if (i > 0 && Gates[i - 1].entryPoint == g.entryPoint)
                        throw new InvalidOperationException($"Duplicate gate entry {g.entryPoint} on lane {label}");
                }

                return new AuroraStreetTraffic.Lane
                {
                    label = label,
                    points = Points.ToArray(),
                    gates = Gates.ToArray(),
                    walking = walking,
                    highway = highway,
                    speed = speed,
                    population = population,
                };
            }
        }

        internal static void Build(List<Route> routes)
        {
            GameObject[] roadModels = LoadModels(TrafficArt, RoadModelIds);
            GameObject[] peopleModels = LoadModels(AuroraIslandAuthoring.PersonArt, PersonModelIds);

            Route trunk = routes[0];
            Route city = routes[2];
            Route harbour = routes[5];
            Route ring = routes.Find(r => r.Kind == Surface.CoastalRing)
                ?? throw new InvalidOperationException("Missing 08 · Đường vành đai ven biển Aurora route.");

            Physics.SyncTransforms();

            var lanes = new List<AuroraStreetTraffic.Lane>();

            // 1. Continuous bidirectional coastal ring highway loops (37.36 km).
            lanes.Add(BuildCoastalRingLoop("Vành đai ven biển · Chiều thuận", ring, clockwise: false, speed: 18.5f, population: 26));
            lanes.Add(BuildCoastalRingLoop("Vành đai ven biển · Chiều ngược", ring, clockwise: true, speed: 18.5f, population: 26));

            // 2. Inter-regional island highway loops connecting Trunk, City Avenue, Harbour & Coastal Ring.
            lanes.Add(BuildNorthRegionalLoop(trunk, city, harbour, ring));
            lanes.Add(BuildSouthRegionalLoop(trunk, city, harbour, ring));

            // 3. Central Avenue & Harbour Quay transit / bus loop (stops at Bus_Shelter bays).
            lanes.Add(BuildCentralTransitLoop(harbour));

            // 4. Urban grid loops (all 12 road vehicle classes circulating smoothly through town blocks & school crossing).
            lanes.Add(BuildGridLoop("Phố ven vịnh · Vòng ngoài thuận", new[] { (0, 0), (0, 4), (5, 4), (5, 0) }, 10.6f, 11));
            lanes.Add(BuildGridLoop("Phố ven vịnh · Vòng ngoài ngược", new[] { (0, 0), (5, 0), (5, 4), (0, 4) }, 10.6f, 11));
            lanes.Add(BuildGridLoop("Khu học đường & Bệnh viện", new[] { (1, 1), (1, 3), (3, 3), (3, 1) }, 9.8f, 9));
            lanes.Add(BuildGridLoop("Khu phố Tây–Nam", new[] { (1, 0), (3, 0), (3, 2), (1, 2) }, 9.8f, 9));
            lanes.Add(BuildGridLoop("Khu Aurora Plaza & Thư viện", new[] { (2, 1), (2, 4), (4, 4), (4, 1) }, 10.2f, 10));
            lanes.Add(BuildGridLoop("Trục ven vịnh Đông–Nam", new[] { (3, 0), (5, 0), (5, 3), (3, 3) }, 10.2f, 10));

            // 5. Pedestrian sidewalk, crosswalk, park & quay loops.
            BuildPedestrianLoops(lanes, harbour);

            // Validate every pedestrian waypoint is clear of static buildings & solid obstacles.
            ValidatePedestrianPaths(lanes);

            var controller = new GameObject("Giao thông đô thị và vành đai").AddComponent<AuroraStreetTraffic>();
            controller.Configure(lanes.ToArray(), roadModels, peopleModels);
        }

        private static GameObject[] LoadModels(string folder, string[] ids)
        {
            var models = new GameObject[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                string path = $"{folder}/{ids[i]}.fbx";
                models[i] = AssetDatabase.LoadAssetAtPath<GameObject>(path)
                    ?? throw new InvalidOperationException("Missing traffic/pedestrian model: " + path);
            }
            return models;
        }

        private static int JunctionIdFromGrid(int ix, int iz) => 100 + iz * 10 + ix;

        private static float AvenueMidX(int block)
        {
            float a = StreetsX[block] + HalfWidth(NorthSouth(block));
            float b = StreetsX[block + 1] - HalfWidth(NorthSouth(block + 1));
            return (a + b) * .5f;
        }

        private static Vector3 DirVec(int dx, int dz) => new Vector3(dx, 0f, dz).normalized;
        private static Vector3 RightOf(Vector3 fwd) => new Vector3(fwd.z, 0f, -fwd.x);

        private static float LaneCenterOffset(int streetIndex, bool isXAxis, bool outerPreferred)
        {
            Surface surf = isXAxis ? NorthSouth(streetIndex) : EastWest(streetIndex);
            return surf == Surface.Avenue ? (outerPreferred ? 5.20f : 1.82f) : 2.02f;
        }

        private static AuroraStreetTraffic.Lane BuildCoastalRingLoop(string label, Route ring, bool clockwise, float speed, int population)
        {
            var b = new LaneBuilder();
            float sSouth = ring.FindExactStation(Point(-1520f, -6920f));
            float sNorth = ring.FindExactStation(Point(-1420f, 6330f));
            float sHarbour = ring.FindExactStation(Point(3650f, -210f));

            var crossings = new List<(float s, int jid)>
            {
                (sSouth, 301),
                (sNorth, 302),
                (sHarbour, 303),
            };

            const float step = 28f;
            float lat = clockwise ? -2.62f : 2.62f;
            int totalSamples = Mathf.CeilToInt(ring.Distance / step);

            if (!clockwise)
            {
                crossings.Sort((a, c) => a.s.CompareTo(c.s));
                int nextCross = 0;
                for (int i = 0; i < totalSamples; i++)
                {
                    float s = i * step;
                    while (nextCross < crossings.Count && s > crossings[nextCross].s - 20f)
                    {
                        float cs = crossings[nextCross].s;
                        int jid = crossings[nextCross].jid;
                        Vector3 pIn = ring.AtWrapped(cs - 18f, out Vector3 rIn);
                        int entry = b.AddPointIndexed(pIn + rIn * lat);
                        Vector3 pMid = ring.AtWrapped(cs, out Vector3 rMid);
                        b.AddPoint(pMid + rMid * lat);
                        Vector3 pOut = ring.AtWrapped(cs + 18f, out Vector3 rOut);
                        int exit = b.AddPointIndexed(pOut + rOut * lat);
                        b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = entry, exitPoint = exit, junction = jid, signalOffset = -1 });
                        nextCross++;
                    }
                    if (nextCross > 0 && Mathf.Abs(s - crossings[nextCross - 1].s) <= 21f) continue;
                    Vector3 pos = ring.AtWrapped(s, out Vector3 r);
                    b.AddPoint(pos + r * lat);
                }
            }
            else
            {
                crossings.Sort((a, c) => c.s.CompareTo(a.s));
                int nextCross = 0;
                for (int i = 0; i < totalSamples; i++)
                {
                    float s = ring.Distance - i * step;
                    while (nextCross < crossings.Count && s < crossings[nextCross].s + 20f)
                    {
                        float cs = crossings[nextCross].s;
                        int jid = crossings[nextCross].jid;
                        Vector3 pIn = ring.AtWrapped(cs + 18f, out Vector3 rIn);
                        int entry = b.AddPointIndexed(pIn + rIn * lat);
                        Vector3 pMid = ring.AtWrapped(cs, out Vector3 rMid);
                        b.AddPoint(pMid + rMid * lat);
                        Vector3 pOut = ring.AtWrapped(cs - 18f, out Vector3 rOut);
                        int exit = b.AddPointIndexed(pOut + rOut * lat);
                        b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = entry, exitPoint = exit, junction = jid, signalOffset = -1 });
                        nextCross++;
                    }
                    if (nextCross > 0 && Mathf.Abs(s - crossings[nextCross - 1].s) <= 21f) continue;
                    Vector3 pos = ring.AtWrapped(s, out Vector3 r);
                    b.AddPoint(pos + r * lat);
                }
            }
            return b.Build(label, walking: false, highway: true, speed: speed, population: population);
        }

        private static void AddAvenueEastboundWithGates(LaneBuilder b, bool innerLane, bool stopAtShelters)
        {
            float z = StreetsZ[2] - (innerLane ? 1.82f : 5.20f);
            float aveHalf = HalfWidth(EastWest(2));
            for (int i = 0; i < StreetsX.Length; i++)
            {
                float x = StreetsX[i];
                float wHalf = HalfWidth(NorthSouth(i));
                int entry = b.AddPointIndexed(new Vector3(x - wHalf - 5.3f, Town, z));
                b.AddPoint(new Vector3(x, Town, z));
                int exit = b.AddPointIndexed(new Vector3(x + wHalf + 4.9f, Town, z));
                b.Gates.Add(new AuroraStreetTraffic.Gate
                {
                    entryPoint = entry,
                    exitPoint = exit,
                    junction = JunctionIdFromGrid(i, 2),
                    signalOffset = i == 0 ? -1 : (i - 1) * 4,
                    eastWest = true,
                });

                if (stopAtShelters && i < StreetsX.Length - 1)
                {
                    // Place Bus_Shelter stop on South side for blocks 0, 1, 2, 4 (all have South Bus_Shelter!).
                    if (i != 3)
                    {
                        float shelterX = AvenueMidX(i) + 24f;
                        int sEntry = b.AddPointIndexed(new Vector3(shelterX - 2.5f, Town, z));
                        int sExit = b.AddPointIndexed(new Vector3(shelterX + 2.5f, Town, z));
                        b.Gates.Add(new AuroraStreetTraffic.Gate
                        {
                            entryPoint = sEntry,
                            exitPoint = sExit,
                            junction = 400 + i,
                            signalOffset = -1,
                            busStop = true,
                        });
                    }
                }
            }
        }

        private static void AddAvenueWestboundWithGates(LaneBuilder b, bool innerLane, bool stopAtShelters)
        {
            float z = StreetsZ[2] + (innerLane ? 1.82f : 5.20f);
            for (int i = StreetsX.Length - 1; i >= 0; i--)
            {
                float x = StreetsX[i];
                float wHalf = HalfWidth(NorthSouth(i));
                int entry = b.AddPointIndexed(new Vector3(x + wHalf + 5.3f, Town, z));
                b.AddPoint(new Vector3(x, Town, z));
                int exit = b.AddPointIndexed(new Vector3(x - wHalf - 4.9f, Town, z));
                b.Gates.Add(new AuroraStreetTraffic.Gate
                {
                    entryPoint = entry,
                    exitPoint = exit,
                    junction = JunctionIdFromGrid(i, 2),
                    signalOffset = i == 0 ? -1 : (i - 1) * 4,
                    eastWest = true,
                });

                if (stopAtShelters && i > 0)
                {
                    int block = i - 1;
                    // North side Bus_Shelter exists where civic(row=2, block, side=+1) == null -> blocks 0, 1, 4.
                    if (block == 0 || block == 1 || block == 4)
                    {
                        float shelterX = AvenueMidX(block) + 24f;
                        int sEntry = b.AddPointIndexed(new Vector3(shelterX + 2.5f, Town, z));
                        int sExit = b.AddPointIndexed(new Vector3(shelterX - 2.5f, Town, z));
                        b.Gates.Add(new AuroraStreetTraffic.Gate
                        {
                            entryPoint = sEntry,
                            exitPoint = sExit,
                            junction = 410 + block,
                            signalOffset = -1,
                            busStop = true,
                        });
                    }
                }
            }
        }

        private static AuroraStreetTraffic.Lane BuildNorthRegionalLoop(Route trunk, Route city, Route harbour, Route ring)
        {
            var b = new LaneBuilder();
            float sTrunkCity = trunk.FindExactStation(Point(240f, -210f));
            float sTrunkNorth = trunk.FindExactStation(Point(-1420f, 6330f));
            float sHarbourRing = harbour.FindExactStation(Point(3650f, -210f));
            float sRingHarbour = ring.FindExactStation(Point(3650f, -210f));
            float sRingNorth = ring.FindExactStation(Point(-1420f, 6330f));

            // 1. Trunk -> City merge turn (junction 304)
            Vector3 pTrunkBefore = trunk.At(sTrunkCity + 24f, out Vector3 rT0) + rT0 * (-2.32f);
            Vector3 tTrunkSouth = -Vector3.Cross(rT0, Vector3.up);
            Vector3 pCityStart = city.At(24f, out Vector3 rC0) + rC0 * 2.32f;
            Vector3 tCityEast = Vector3.Cross(rC0, Vector3.up);
            int g304In = b.AddPointIndexed(pTrunkBefore);
            b.AddBezier(pTrunkBefore, tTrunkSouth, pCityStart, tCityEast, 6, includeStart: false);
            int g304Out = b.AddPointIndexed(pCityStart);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g304In, exitPoint = g304Out, junction = 304, signalOffset = -1, turning = true });

            // 2. City highway Eastbound + Central Avenue inner Eastbound + Harbour West half Eastbound
            b.AddRouteSpan(city, 30f, city.Distance, 2.32f, 24f);
            AddAvenueEastboundWithGates(b, innerLane: true, stopAtShelters: false);
            b.AddRouteSpan(harbour, 0f, sHarbourRing - 24f, 2.32f, 22f);

            // 3. Harbour Eastbound -> Ring Northbound (junction 303)
            Vector3 pH0 = harbour.At(sHarbourRing - 22f, out Vector3 rH0) + rH0 * 2.32f;
            Vector3 tHEast = Vector3.Cross(rH0, Vector3.up);
            Vector3 pR0 = ring.AtWrapped(sRingHarbour + 24f, out Vector3 rR0) + rR0 * 2.62f;
            Vector3 tRNorth = Vector3.Cross(rR0, Vector3.up);
            int g303In = b.AddPointIndexed(pH0);
            b.AddBezier(pH0, tHEast, pR0, tRNorth, 6, includeStart: false);
            int g303Out = b.AddPointIndexed(pR0);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g303In, exitPoint = g303Out, junction = 303, signalOffset = -1, turning = true });

            // 4. Ring NE coast -> North Trunk (junction 302)
            b.AddRingSpan(ring, sRingHarbour + 28f, sRingNorth - 24f, 2.62f, 28f);
            Vector3 pR1 = ring.AtWrapped(sRingNorth - 22f, out Vector3 rR1) + rR1 * 2.62f;
            Vector3 tRWest = Vector3.Cross(rR1, Vector3.up);
            Vector3 pTNorth = trunk.At(sTrunkNorth - 24f, out Vector3 rTN) + rTN * (-2.32f);
            Vector3 tTSouth = -Vector3.Cross(rTN, Vector3.up);
            int g302In = b.AddPointIndexed(pR1);
            b.AddBezier(pR1, tRWest, pTNorth, tTSouth, 6, includeStart: false);
            int g302Out = b.AddPointIndexed(pTNorth);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g302In, exitPoint = g302Out, junction = 302, signalOffset = -1, turning = true });

            // 5. Trunk Southbound back down to (240, -210)
            b.AddRouteSpan(trunk, sTrunkNorth - 28f, sTrunkCity + 28f, -2.32f, 28f);

            return b.Build("Liên vùng Bắc · Trục–Phố–Vành đai", walking: false, highway: true, speed: 15.0f, population: 16);
        }

        private static AuroraStreetTraffic.Lane BuildSouthRegionalLoop(Route trunk, Route city, Route harbour, Route ring)
        {
            var b = new LaneBuilder();
            float sTrunkCity = trunk.FindExactStation(Point(240f, -210f));
            float sTrunkSouth = trunk.FindExactStation(Point(-1520f, -6920f));
            float sHarbourRing = harbour.FindExactStation(Point(3650f, -210f));
            float sRingHarbour = ring.FindExactStation(Point(3650f, -210f));
            float sRingSouth = ring.FindExactStation(Point(-1520f, -6920f));

            // 1. Harbour Westbound -> Central Avenue inner Westbound -> City Westbound
            Vector3 pH0 = harbour.At(sHarbourRing - 24f, out Vector3 rH0) + rH0 * (-2.32f);
            b.AddPoint(pH0);
            b.AddRouteSpan(harbour, sHarbourRing - 26f, 0f, -2.32f, 22f);
            AddAvenueWestboundWithGates(b, innerLane: true, stopAtShelters: false);
            b.AddRouteSpan(city, city.Distance, 26f, -2.32f, 24f);

            // 2. City Westbound -> Trunk Southbound (junction 304)
            Vector3 pCEnd = city.At(22f, out Vector3 rCEnd) + rCEnd * (-2.32f);
            Vector3 tCWest = -Vector3.Cross(rCEnd, Vector3.up);
            Vector3 pTSouthStart = trunk.At(sTrunkCity - 24f, out Vector3 rTS) + rTS * (-2.32f);
            Vector3 tTSouth = -Vector3.Cross(rTS, Vector3.up);
            int g304In = b.AddPointIndexed(pCEnd);
            b.AddBezier(pCEnd, tCWest, pTSouthStart, tTSouth, 6, includeStart: false);
            int g304Out = b.AddPointIndexed(pTSouthStart);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g304In, exitPoint = g304Out, junction = 304, signalOffset = -1, turning = true });

            // 3. Trunk Southbound -> South Coast Ring (junction 301)
            b.AddRouteSpan(trunk, sTrunkCity - 28f, sTrunkSouth + 24f, -2.32f, 28f);
            Vector3 pTSouthEnd = trunk.At(sTrunkSouth + 22f, out Vector3 rTEnd) + rTEnd * (-2.32f);
            Vector3 tTSouthEnd = -Vector3.Cross(rTEnd, Vector3.up);
            Vector3 pRSouth = ring.AtWrapped(sRingSouth + 24f, out Vector3 rRS) + rRS * 2.62f;
            Vector3 tRSouthEast = Vector3.Cross(rRS, Vector3.up);
            int g301In = b.AddPointIndexed(pTSouthEnd);
            b.AddBezier(pTSouthEnd, tTSouthEnd, pRSouth, tRSouthEast, 6, includeStart: false);
            int g301Out = b.AddPointIndexed(pRSouth);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g301In, exitPoint = g301Out, junction = 301, signalOffset = -1, turning = true });

            // 4. Ring SE Coast -> Harbour Westbound (junction 303)
            b.AddRingSpan(ring, sRingSouth + 28f, sRingHarbour - 24f, 2.62f, 28f);
            Vector3 pRHarbour = ring.AtWrapped(sRingHarbour - 22f, out Vector3 rRH) + rRH * 2.62f;
            Vector3 tRNorth = Vector3.Cross(rRH, Vector3.up);
            Vector3 pHWest = harbour.At(sHarbourRing - 24f, out Vector3 rHW) + rHW * (-2.32f);
            Vector3 tHWest = -Vector3.Cross(rHW, Vector3.up);
            int g303In = b.AddPointIndexed(pRHarbour);
            b.AddBezier(pRHarbour, tRNorth, pHWest, tHWest, 6, includeStart: false);
            int g303Out = b.AddPointIndexed(pHWest);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g303In, exitPoint = g303Out, junction = 303, signalOffset = -1, turning = true });

            return b.Build("Liên vùng Nam · Trục–Phố–Vành đai", walking: false, highway: true, speed: 15.0f, population: 16);
        }

        private static AuroraStreetTraffic.Lane BuildCentralTransitLoop(Route harbour)
        {
            var b = new LaneBuilder();
            float sHarbourRing = harbour.FindExactStation(Point(3650f, -210f));
            float quayS = harbour.Distance;
            Vector3 quayPos = harbour.At(quayS, out Vector3 qRight);
            Vector3 qFwd = Vector3.Cross(qRight, Vector3.up).normalized;

            float aveEastZ = StreetsZ[2] - 5.20f;
            float aveWestZ = StreetsZ[2] + 5.20f;

            // Block 0 shelter (after exiting x=0), then junctions x=1..5 Eastbound + shelters
            for (int i = 0; i < StreetsX.Length - 1; i++)
            {
                if (i != 3)
                {
                    float shelterX = AvenueMidX(i) + 24f;
                    int sEntry = b.AddPointIndexed(new Vector3(shelterX - 2.5f, Town, aveEastZ));
                    int sExit = b.AddPointIndexed(new Vector3(shelterX + 2.5f, Town, aveEastZ));
                    b.Gates.Add(new AuroraStreetTraffic.Gate
                    {
                        entryPoint = sEntry,
                        exitPoint = sExit,
                        junction = 400 + i,
                        signalOffset = -1,
                        busStop = true,
                    });
                }
                int nx = i + 1;
                float x = StreetsX[nx];
                float wHalf = HalfWidth(NorthSouth(nx));
                int entry = b.AddPointIndexed(new Vector3(x - wHalf - 5.3f, Town, aveEastZ));
                b.AddPoint(new Vector3(x, Town, aveEastZ));
                int exit = b.AddPointIndexed(new Vector3(x + wHalf + 4.9f, Town, aveEastZ));
                b.Gates.Add(new AuroraStreetTraffic.Gate
                {
                    entryPoint = entry,
                    exitPoint = exit,
                    junction = JunctionIdFromGrid(nx, 2),
                    signalOffset = (nx - 1) * 4,
                    eastWest = true,
                });
            }

            // Harbour Eastbound -> Quay Turnaround -> Harbour Westbound
            b.AddRouteSpan(harbour, 0f, sHarbourRing - 18f, 2.32f, 20f);
            int g303EIn = b.AddPointIndexed(harbour.At(sHarbourRing - 16f, out Vector3 rE0) + rE0 * 2.32f);
            int g303EOut = b.AddPointIndexed(harbour.At(sHarbourRing + 16f, out Vector3 rE1) + rE1 * 2.32f);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g303EIn, exitPoint = g303EOut, junction = 303, signalOffset = -1 });
            b.AddRouteSpan(harbour, sHarbourRing + 20f, quayS, 2.32f, 20f);

            Vector3 pStart = quayPos + qRight * 2.32f;
            Vector3 pSouth = quayPos + qFwd * 20f + qRight * 5.8f;
            Vector3 pTip = quayPos + qFwd * 36f;
            Vector3 pNorth = quayPos + qFwd * 20f - qRight * 5.8f;
            Vector3 pEnd = quayPos - qRight * 2.32f;
            b.AddBezier(pStart, qFwd, pSouth, (pTip - pStart).normalized, 4, includeStart: false);
            b.AddBezier(pSouth, (pTip - pStart).normalized, pTip, -qRight, 4, includeStart: false);
            b.AddBezier(pTip, -qRight, pNorth, (pEnd - pTip).normalized, 4, includeStart: false);
            b.AddBezier(pNorth, (pEnd - pTip).normalized, pEnd, -qFwd, 4, includeStart: false);

            b.AddRouteSpan(harbour, quayS - 4f, sHarbourRing + 18f, -2.32f, 20f);
            int g303WIn = b.AddPointIndexed(harbour.At(sHarbourRing + 16f, out Vector3 rW0) + rW0 * (-2.32f));
            int g303WOut = b.AddPointIndexed(harbour.At(sHarbourRing - 16f, out Vector3 rW1) + rW1 * (-2.32f));
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g303WIn, exitPoint = g303WOut, junction = 303, signalOffset = -1 });
            b.AddRouteSpan(harbour, sHarbourRing - 20f, 0f, -2.32f, 20f);

            // Westbound Avenue x=5 -> x=2 + shelters in blocks 4 & 1
            for (int i = StreetsX.Length - 1; i >= 2; i--)
            {
                float x = StreetsX[i];
                float wHalf = HalfWidth(NorthSouth(i));
                int entry = b.AddPointIndexed(new Vector3(x + wHalf + 5.3f, Town, aveWestZ));
                b.AddPoint(new Vector3(x, Town, aveWestZ));
                int exit = b.AddPointIndexed(new Vector3(x - wHalf - 4.9f, Town, aveWestZ));
                b.Gates.Add(new AuroraStreetTraffic.Gate
                {
                    entryPoint = entry,
                    exitPoint = exit,
                    junction = JunctionIdFromGrid(i, 2),
                    signalOffset = (i - 1) * 4,
                    eastWest = true,
                });
                int block = i - 1;
                if (block == 1 || block == 4)
                {
                    float shelterX = AvenueMidX(block) + 24f;
                    int sEntry = b.AddPointIndexed(new Vector3(shelterX + 2.5f, Town, aveWestZ));
                    int sExit = b.AddPointIndexed(new Vector3(shelterX - 2.5f, Town, aveWestZ));
                    b.Gates.Add(new AuroraStreetTraffic.Gate
                    {
                        entryPoint = sEntry,
                        exitPoint = sExit,
                        junction = 410 + block,
                        signalOffset = -1,
                        busStop = true,
                    });
                }
            }

            // West turnaround: (1,2) -> (1,1) -> (0,1) -> (0,2) back onto Eastbound aveEastZ
            AppendGridTurn(b, (2, 2), (1, 2), (1, 1), outerPreferred: true, 10.8f);
            AppendGridEdgeAndGates(b, 1, 2, 1, 1, outerPreferred: true);
            AppendGridTurn(b, (1, 2), (1, 1), (0, 1), outerPreferred: true, 10.8f);
            AppendGridEdgeAndGates(b, 1, 1, 0, 1, outerPreferred: true);
            AppendGridTurn(b, (1, 1), (0, 1), (0, 2), outerPreferred: true, 10.8f);
            AppendGridEdgeAndGates(b, 0, 1, 0, 2, outerPreferred: true);
            AppendGridTurn(b, (0, 1), (0, 2), (1, 2), outerPreferred: true, 10.8f);

            return b.Build("Đại lộ Trung tâm · Buýt & Bến cảng", walking: false, highway: false, speed: 10.8f, population: 14);
        }

        private static AuroraStreetTraffic.Lane BuildGridLoop(string label, (int x, int z)[] corners, float speed, int population)
        {
            var expanded = new List<(int x, int z)>();
            for (int k = 0; k < corners.Length; k++)
            {
                (int x0, int z0) = corners[k];
                (int x1, int z1) = corners[(k + 1) % corners.Length];
                int dx = Math.Sign(x1 - x0), dz = Math.Sign(z1 - z0);
                if (dx != 0 && dz != 0) throw new InvalidOperationException("Diagonal grid corner in " + label);
                int steps = Mathf.Abs(x1 - x0) + Mathf.Abs(z1 - z0);
                for (int s = 0; s < steps; s++)
                    expanded.Add((x0 + dx * s, z0 + dz * s));
            }

            var b = new LaneBuilder();
            for (int i = 0; i < expanded.Count; i++)
            {
                (int xPrev, int zPrev) = expanded[(i - 1 + expanded.Count) % expanded.Count];
                (int xCurr, int zCurr) = expanded[i];
                (int xNext, int zNext) = expanded[(i + 1) % expanded.Count];
                AppendGridTurn(b, (xPrev, zPrev), (xCurr, zCurr), (xNext, zNext), outerPreferred: true, speed);
                AppendGridEdgeAndGates(b, xCurr, zCurr, xNext, zNext, outerPreferred: true);
            }
            return b.Build(label, walking: false, highway: false, speed: speed, population: population);
        }

        private static void AppendGridTurn(LaneBuilder b, (int x, int z) prev, (int x, int z) curr, (int x, int z) next,
            bool outerPreferred, float _)
        {
            Vector3 inDir = DirVec(curr.x - prev.x, curr.z - prev.z);
            Vector3 outDir = DirVec(next.x - curr.x, next.z - curr.z);
            bool inAlongX = Mathf.Abs(inDir.x) > .5f;
            bool outAlongX = Mathf.Abs(outDir.x) > .5f;

            float inLat = LaneCenterOffset(inAlongX ? curr.z : curr.x, isXAxis: !inAlongX, outerPreferred);
            float outLat = LaneCenterOffset(outAlongX ? curr.z : curr.x, isXAxis: !outAlongX, outerPreferred);

            float jHalfX = HalfWidth(NorthSouth(curr.x));
            float jHalfZ = HalfWidth(EastWest(curr.z));
            float inStopBack = (inAlongX ? jHalfX : jHalfZ) + 5.3f;
            float outClearFwd = (outAlongX ? jHalfX : jHalfZ) + 4.9f;

            Vector3 center = new Vector3(StreetsX[curr.x], Town, StreetsZ[curr.z]);
            Vector3 pEntry = center - inDir * inStopBack + RightOf(inDir) * inLat;
            Vector3 pExit = center + outDir * outClearFwd + RightOf(outDir) * outLat;

            bool turning = Vector3.Dot(inDir, outDir) < .5f;
            int entry = b.AddPointIndexed(pEntry);
            b.AddBezier(pEntry, inDir, pExit, outDir, turning ? 6 : 2, includeStart: false);
            int exit = b.AddPointIndexed(pExit);

            bool hasSignal = curr.z == 2 && curr.x >= 1;
            b.Gates.Add(new AuroraStreetTraffic.Gate
            {
                entryPoint = entry,
                exitPoint = exit,
                junction = JunctionIdFromGrid(curr.x, curr.z),
                signalOffset = hasSignal ? (curr.x - 1) * 4 : -1,
                eastWest = inAlongX,
                turning = turning,
            });
        }

        private static void AppendGridEdgeAndGates(LaneBuilder b, int x0, int z0, int x1, int z1, bool outerPreferred)
        {
            // Insert uncontrolled crosswalk gate if traversing School Zebra Crosswalk on row 1, block 3 (x = 2905m).
            if (z0 == 1 && z1 == 1 && ((x0 == 3 && x1 == 4) || (x0 == 4 && x1 == 3)))
            {
                float crossX = CivicLots[0].CrossingX;
                bool eastbound = x1 > x0;
                float lat = LaneCenterOffset(1, isXAxis: false, outerPreferred);
                float z = StreetsZ[1] + (eastbound ? -lat : lat);
                float dir = eastbound ? 1f : -1f;
                int cEntry = b.AddPointIndexed(new Vector3(crossX - dir * 3.8f, Town, z));
                int cExit = b.AddPointIndexed(new Vector3(crossX + dir * 3.8f, Town, z));
                b.Gates.Add(new AuroraStreetTraffic.Gate
                {
                    entryPoint = cEntry,
                    exitPoint = cExit,
                    junction = 250,
                    signalOffset = -1,
                });
            }
        }

        private static void BuildPedestrianLoops(List<AuroraStreetTraffic.Lane> lanes, Route harbour)
        {
            // Ground every town pedestrian loop onto actual sidewalk / crosswalk / plaza geometry!
            // Crossings happen ONLY on marked intersections (z == 2 && x >= 1) || (x == 5 && z != 0) || (x + 2 * z) % 5 == 2
            // and the School Zebra Crosswalk (row 1, block 3).
            // Build perimeter block loops around interior walkable blocks that sit at marked crossings!

            // Loop 1: Block (1, 1) -> (2, 1) -> (2, 2) -> (1, 2) outer/inner sidewalk promenade (walks right past Central Park!)
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Công viên Trung tâm", 1, 1, clockwise: true, population: 7));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Khu Phố Tây", 0, 1, clockwise: false, population: 5));
            // Block (2, 2) (Island_Hospital side) & (2, 1) (Aurora Tower & Library/Fire)
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Bệnh viện & Quảng trường", 2, 1, clockwise: true, population: 6));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Thư viện & Plaza", 3, 1, clockwise: false, population: 7));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Trung tâm Thương mại Đông", 4, 1, clockwise: true, population: 6));
            // This nested block shares three sidewalks with the clockwise East Shopping loop above.
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Ven Vịnh Bắc", 4, 2, clockwise: true, population: 6));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Đại lộ Tây–Bắc", 1, 2, clockwise: true, population: 5));

            // School Zebra Crosswalk figure loop connecting Island_School & School Park across StreetsZ[1] at x = 2905
            lanes.Add(BuildSchoolCrossingLoop());

            // Central Park interior Marble Fountain Promenade loop (no street crossings)
            lanes.Add(BuildCentralParkPromenadeLoop());

            // Harbour Quay Waterfront Promenade loop (strictly East of terminal/market & vehicle turnaround)
            lanes.Add(BuildHarbourQuayPedestrianLoop(harbour));
            // Match serialized-scene repairs: local school passing legs and
            // inland signal-corner detours, without shifting lamp-lined blocks.
            AuroraStreetTraffic.AlignSharedWalkingDirections(lanes.ToArray());
        }

        private static bool HasMarkedCrosswalk(int ix, int iz) =>
            (iz == 2 && ix >= 1) || (ix == 5 && iz != 0) || (ix + 2 * iz) % 5 == 2;

        private static void AddCrosswalkSegment(LaneBuilder b, Vector3 nearCurb, Vector3 farCurb, int junction, int signalOffset, bool eastWest)
        {
            nearCurb.y = GroundPedestrianY(nearCurb, CurbHeight);
            farCurb.y = GroundPedestrianY(farCurb, CurbHeight);
            Vector3 rampIn = Vector3.Lerp(nearCurb, farCurb, .10f);
            rampIn.y = Town + .015f;
            Vector3 mid = Vector3.Lerp(nearCurb, farCurb, .50f);
            mid.y = Town + .015f;
            Vector3 rampOut = Vector3.Lerp(nearCurb, farCurb, .90f);
            rampOut.y = Town + .015f;
            int entry = b.AddPointIndexed(nearCurb);
            b.AddPoint(rampIn);
            b.AddPoint(mid);
            b.AddPoint(rampOut);
            int exit = b.AddPointIndexed(farCurb);
            b.Gates.Add(new AuroraStreetTraffic.Gate
            {
                entryPoint = entry,
                exitPoint = exit,
                junction = junction,
                signalOffset = signalOffset,
                eastWest = eastWest,
            });
        }

        private static float GroundPedestrianY(Vector3 pos, float fallbackLift)
        {
            if (Physics.Raycast(new Vector3(pos.x, Town + 1.8f, pos.z), Vector3.down, out RaycastHit hit, 3.6f, ~0, QueryTriggerInteraction.Ignore) &&
                hit.normal.y > .75f && hit.point.y >= Town - .06f && hit.point.y <= Town + .32f)
                return hit.point.y;
            return Town + fallbackLift;
        }

        private static AuroraStreetTraffic.Lane BuildSidewalkBlockLoop(string label, int bx, int bz, bool clockwise, int population)
        {
            int bx1 = bx + 1;
            int bz1 = bz + 1;

            float xW = StreetsX[bx] + HalfWidth(NorthSouth(bx)) + UrbanSidewalkOffset;
            float xE = StreetsX[bx1] - HalfWidth(NorthSouth(bx1)) - UrbanSidewalkOffset;
            float zS = StreetsZ[bz] + HalfWidth(EastWest(bz)) + UrbanSidewalkOffset;
            float zN = StreetsZ[bz1] - HalfWidth(EastWest(bz1)) - UrbanSidewalkOffset;

            var b = new LaneBuilder();
            bool crossNorth = bz1 == 2 && HasMarkedCrosswalk(bx, 2) && HasMarkedCrosswalk(bx1, 2);
            bool crossEast = !crossNorth && bx1 <= 4 && HasMarkedCrosswalk(bx1, bz) && HasMarkedCrosswalk(bx1, bz1);

            if (crossNorth)
            {
                float zTop = StreetsZ[bz1 + 1] - HalfWidth(EastWest(bz1 + 1)) - UrbanSidewalkOffset;
                float aveCornerS = StreetsZ[2] - HalfWidth(EastWest(2)) - UrbanSidewalkOffset;
                float aveCornerN = StreetsZ[2] + HalfWidth(EastWest(2)) + UrbanSidewalkOffset;
                float aveCurbS = StreetsZ[2] - HalfWidth(EastWest(2)) - .55f;
                float aveCurbN = StreetsZ[2] + HalfWidth(EastWest(2)) + .55f;

                if (clockwise)
                {
                    AddSidewalkPt(b, xE, zS);
                    AddSidewalkPt(b, (xW + xE) * .5f, zS);
                    AddSidewalkPt(b, xW, zS);
                    AddSidewalkPt(b, xW, aveCornerS);
                    AddCrosswalkSegment(b,
                        new Vector3(xW, Town, aveCurbS),
                        new Vector3(xW, Town, aveCurbN),
                        JunctionIdFromGrid(bx, 2), bx == 0 ? -1 : (bx - 1) * 4, eastWest: false);
                    AddSidewalkPt(b, xW, aveCornerN);
                    AddSidewalkPt(b, xW, zTop);
                    AddSidewalkPt(b, (xW + xE) * .5f, zTop);
                    AddSidewalkPt(b, xE, zTop);
                    AddSidewalkPt(b, xE, aveCornerN);
                    AddCrosswalkSegment(b,
                        new Vector3(xE, Town, aveCurbN),
                        new Vector3(xE, Town, aveCurbS),
                        JunctionIdFromGrid(bx1, 2), (bx1 - 1) * 4, eastWest: false);
                    AddSidewalkPt(b, xE, aveCornerS);
                }
                else
                {
                    AddSidewalkPt(b, xW, zS);
                    AddSidewalkPt(b, (xW + xE) * .5f, zS);
                    AddSidewalkPt(b, xE, zS);
                    AddSidewalkPt(b, xE, aveCornerS);
                    AddCrosswalkSegment(b,
                        new Vector3(xE, Town, aveCurbS),
                        new Vector3(xE, Town, aveCurbN),
                        JunctionIdFromGrid(bx1, 2), (bx1 - 1) * 4, eastWest: false);
                    AddSidewalkPt(b, xE, aveCornerN);
                    AddSidewalkPt(b, xE, zTop);
                    AddSidewalkPt(b, (xW + xE) * .5f, zTop);
                    AddSidewalkPt(b, xW, zTop);
                    AddSidewalkPt(b, xW, aveCornerN);
                    AddCrosswalkSegment(b,
                        new Vector3(xW, Town, aveCurbN),
                        new Vector3(xW, Town, aveCurbS),
                        JunctionIdFromGrid(bx, 2), bx == 0 ? -1 : (bx - 1) * 4, eastWest: false);
                    AddSidewalkPt(b, xW, aveCornerS);
                }
            }
            else if (crossEast)
            {
                float xFarE = StreetsX[bx1 + 1] - HalfWidth(NorthSouth(bx1 + 1)) - UrbanSidewalkOffset;
                float curbW = StreetsX[bx1] - HalfWidth(NorthSouth(bx1)) - .55f;
                float curbE = StreetsX[bx1] + HalfWidth(NorthSouth(bx1)) + .55f;
                int sigN = bz1 == 2 ? (bx1 - 1) * 4 : -1;
                int sigS = bz == 2 ? (bx1 - 1) * 4 : -1;

                AddSidewalkPt(b, xW, zS);
                AddSidewalkPt(b, xW, zN);
                AddCrosswalkSegment(b, new Vector3(curbW, Town, zN), new Vector3(curbE, Town, zN),
                    JunctionIdFromGrid(bx1, bz1), sigN, eastWest: true);
                AddSidewalkPt(b, xFarE, zN);
                AddSidewalkPt(b, xFarE, zS);
                AddCrosswalkSegment(b, new Vector3(curbE, Town, zS), new Vector3(curbW, Town, zS),
                    JunctionIdFromGrid(bx1, bz), sigS, eastWest: true);
            }
            else
            {
                // Single-block perimeter sidewalk stroll (detouring cleanly around Central Avenue benches/bins/bus shelters)
                var corners = clockwise
                    ? new[] { (xW, zS), (xW, zN), (xE, zN), (xE, zS) }
                    : new[] { (xW, zS), (xE, zS), (xE, zN), (xW, zN) };
                for (int c = 0; c < corners.Length; c++)
                {
                    (float cx0, float cz0) = corners[c];
                    (float cx1, float cz1) = corners[(c + 1) % corners.Length];
                    bool alongAveSouth = bz1 == 2 && Mathf.Abs(cz0 - zN) < .01f && Mathf.Abs(cz1 - zN) < .01f;
                    bool alongAveNorth = bz == 2 && Mathf.Abs(cz0 - zS) < .01f && Mathf.Abs(cz1 - zS) < .01f;
                    if (alongAveSouth || alongAveNorth)
                    {
                        AddAvenueSidewalkSpan(b, bx, alongAveNorth ? 1f : -1f, cx0, cx1);
                    }
                    else
                    {
                        AddSidewalkPt(b, cx0, cz0);
                        AddSidewalkPt(b, Mathf.Lerp(cx0, cx1, .5f), Mathf.Lerp(cz0, cz1, .5f));
                    }
                }
            }

            return b.Build(label, walking: true, highway: false, speed: 1.38f, population: population);
        }

        private static void AddAvenueSidewalkSpan(LaneBuilder b, int block, float sign, float xStart, float xEnd)
        {
            float aveHalf = HalfWidth(EastWest(2));
            float zCorner = StreetsZ[2] + sign * (aveHalf + UrbanSidewalkOffset);
            float zMid = StreetsZ[2] + sign * (aveHalf + 1.28f);
            float zShelter = StreetsZ[2] + sign * (aveHalf + .36f);
            float dir = Mathf.Sign(xEnd - xStart);
            float minX = Mathf.Min(xStart, xEnd), maxX = Mathf.Max(xStart, xEnd);

            AddSidewalkPt(b, xStart, zCorner);
            if (maxX - minX > 12f)
                AddSidewalkPt(b, xStart + dir * 4.0f, zMid);

            CivicLot civic = Array.Find(CivicLots, p => p.Row == 2 && p.Block == block && p.Side == sign);
            float east = StreetsX[block + 1];
            float shelterX = AvenueMidX(block) + 24f;
            if (civic == null && shelterX < east - 34f && shelterX > minX + 8f && shelterX < maxX - 8f)
            {
                AddSidewalkPt(b, shelterX - dir * 4.4f, zMid);
                AddSidewalkPt(b, shelterX - dir * 2.7f, zShelter);
                AddSidewalkPt(b, shelterX, zShelter);
                AddSidewalkPt(b, shelterX + dir * 2.7f, zShelter);
                AddSidewalkPt(b, shelterX + dir * 4.4f, zMid);
            }
            else
            {
                AddSidewalkPt(b, Mathf.Lerp(xStart, xEnd, .5f), zMid);
            }

            if (maxX - minX > 12f)
                AddSidewalkPt(b, xEnd - dir * 4.0f, zMid);
        }

        private static void AddSidewalkPt(LaneBuilder b, float x, float z)
        {
            var raw = new Vector3(x, Town + CurbHeight, z);
            raw.y = GroundPedestrianY(raw, CurbHeight);
            b.AddPoint(raw);
        }

        private static AuroraStreetTraffic.Lane BuildSchoolCrossingLoop()
        {
            var b = new LaneBuilder();
            CivicLot school = CivicLots[0]; // Island_School at row 1, block 3, side +1
            float cx = school.CrossingX;
            float zRoadS = StreetsZ[1] - HalfWidth(EastWest(1)) - .55f;
            float zRoadN = StreetsZ[1] + HalfWidth(EastWest(1)) + .55f;
            float zWalkS = StreetsZ[1] - HalfWidth(EastWest(1)) - UrbanSidewalkOffset;
            float zWalkN = StreetsZ[1] + HalfWidth(EastWest(1)) + UrbanSidewalkOffset;
            AddSidewalkPt(b, cx - 28f, zWalkN);
            AddSidewalkPt(b, cx - .9f, zWalkN);
            AddCrosswalkSegment(b, new Vector3(cx - .9f, Town, zRoadN), new Vector3(cx - .9f, Town, zRoadS), 250, -1, eastWest: false);
            AddSidewalkPt(b, cx - .9f, zWalkS);
            AddSidewalkPt(b, cx + 32f, zWalkS);
            AddSidewalkPt(b, cx + .9f, zWalkS);
            AddCrosswalkSegment(b, new Vector3(cx + .9f, Town, zRoadS), new Vector3(cx + .9f, Town, zRoadN), 250, -1, eastWest: false);
            AddSidewalkPt(b, cx + .9f, zWalkN);
            return b.Build("Đi bộ · Cổng Trường & Vạch qua đường", walking: true, highway: false, speed: 1.32f, population: 6);
        }

        private static AuroraStreetTraffic.Lane BuildCentralParkPromenadeLoop()
        {
            // Central Park plaza is centered at (2120, -276.5). Park_Fountain AABB spans +-4.2m (corner r=5.94m),
            // Benches sit at +-7.6m along axes, and Flowerbeds at (+-10, +-10) -> r = 6.55m clears everything cleanly.
            var b = new LaneBuilder();
            float cx = 2120f, cz = -276.5f;
            float rx = 6.55f, rz = 6.55f;
            const int steps = 20;
            for (int i = 0; i < steps; i++)
            {
                float ang = i * Mathf.PI * 2f / steps;
                Vector3 p = new Vector3(cx + Mathf.Cos(ang) * rx, Town + .045f, cz + Mathf.Sin(ang) * rz);
                p.y = GroundPedestrianY(p, .045f);
                b.AddPoint(p);
            }
            return b.Build("Đi bộ · Công viên Trung tâm Vòi phun", walking: true, highway: false, speed: 1.24f, population: 4);
        }

        private static AuroraStreetTraffic.Lane BuildHarbourQuayPedestrianLoop(Route harbour)
        {
            Vector3 q = harbour.At(harbour.Distance, out Vector3 qRight);
            Vector3 qFwd = Vector3.Cross(qRight, Vector3.up).normalized;
            Vector3 qBase = new Vector3(q.x, q.y - .01f, q.z);
            var b = new LaneBuilder();
            // Broad waterfront promenade rectangle at East apron [quay + 56 .. 71] x [z - 12 .. +12]
            // (completely clear of Terminal, Market, Cafe, lamps at x=+54, benches at z=+-15, and vehicle U-turn max +42!)
            Vector3[] corners =
            {
                qBase + qFwd * 56.5f - qRight * 11.5f,
                qBase + qFwd * 71.0f - qRight * 11.5f,
                qBase + qFwd * 71.0f + qRight * 11.5f,
                qBase + qFwd * 56.5f + qRight * 11.5f,
            };
            for (int i = 0; i < corners.Length; i++)
            {
                b.AddPoint(corners[i]);
                b.AddPoint(Vector3.Lerp(corners[i], corners[(i + 1) % corners.Length], .5f));
            }
            return b.Build("Đi bộ · Bến cảng Aurora", walking: true, highway: false, speed: 1.26f, population: 5);
        }

        private static void ValidatePedestrianPaths(List<AuroraStreetTraffic.Lane> lanes)
        {
            Physics.SyncTransforms();
            var failures = new List<string>();
            foreach (AuroraStreetTraffic.Lane lane in lanes)
            {
                if (!lane.walking) continue;
                for (int i = 0; i < lane.points.Length; i++)
                {
                    Vector3 a = lane.points[i];
                    Vector3 b = lane.points[(i + 1) % lane.points.Length];
                    float dist = Vector3.Distance(a, b);
                    if (dist < .05f) continue;
                    int steps = Mathf.Max(1, Mathf.CeilToInt(dist / .75f));
                    for (int s = 0; s < steps; s++)
                    {
                        Vector3 p = Vector3.Lerp(a, b, (float)s / steps);
                        Vector3 low = p + Vector3.up * .45f;
                        Vector3 high = p + Vector3.up * 1.45f;
                        Collider[] hits = Physics.OverlapCapsule(low, high, .26f, ~0, QueryTriggerInteraction.Ignore);
                        foreach (Collider col in hits)
                        {
                            if (col is TerrainCollider || col.attachedRigidbody != null) continue;
                            string n = col.gameObject.name;
                            if (n.Contains("Vỉa hè") || n.Contains("Bó vỉa") || n.Contains("Mặt nhựa") ||
                                n.Contains("Lối vào") || n.Contains("Đảo") || n.Contains("Thảm cỏ") ||
                                n.Contains("Mạch vỉa hè")) continue;
                            failures.Add($"Pedestrian lane '{lane.label}' seg {i} ({p:F2}) overlaps static collider '{n}' ({col.transform.position:F2}).");
                            break;
                        }
                        if (failures.Count >= 30) break;
                    }
                    if (failures.Count >= 30) break;
                }
            }
            if (failures.Count > 0)
                throw new InvalidOperationException("Pedestrian path collisions:\n  " + string.Join("\n  ", failures));
        }
    }
}
