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
            Route access = routes[1];
            Route city = routes[2];
            Route harbour = routes[5];
            Route ring = routes.Find(r => r.Kind == Surface.CoastalRing)
                ?? throw new InvalidOperationException("Missing 08 · Đường vành đai ven biển Aurora route.");
            Route airportAccess = routes.Find(r => r.Name == AirportRoadName)
                ?? throw new InvalidOperationException("Missing " + AirportRoadName + " route.");

            Physics.SyncTransforms();

            var lanes = new List<AuroraStreetTraffic.Lane>();

            // 1. Coastal Ring: all 8 lanes (4 CW, 4 CCW), 100 vehicles across 5 coastal junctions.
            foreach (bool clockwise in new[] { false, true })
            {
                string direction = clockwise ? "Chiều ngược" : "Chiều thuận";
                for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
                    lanes.Add(BuildCoastalRingLoop($"Vành đai ven biển · {direction} · Làn {lane + 1}", ring,
                        clockwise, BoulevardLaneCenter(lane), speed: 19.0f + lane * 0.4f, population: lane % 2 == 0 ? 13 : 12));
            }

            // 2. Trunk Highway & Regional Loops (80 vehicles across lanes 0..3).
            lanes.Add(BuildNorthRegionalLoop("Liên vùng Bắc · Trục–Phố–Vành đai", trunk, city, harbour, ring, lane: 0, population: 12));
            lanes.Add(BuildNorthRegionalLoop("Liên vùng Bắc · Tuyến nhanh Làn 3", trunk, city, harbour, ring, lane: 2, population: 10));
            lanes.Add(BuildSouthRegionalLoop("Liên vùng Nam · Trục–Phố–Vành đai", trunk, city, harbour, ring, lane: 1, population: 12));
            lanes.Add(BuildSouthRegionalLoop("Liên vùng Nam · Tuyến nhanh Làn 4", trunk, city, harbour, ring, lane: 3, population: 10));
            for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
                lanes.Add(BuildTrunkWestRingLoop($"Trục Bắc–Nam · Vành đai Tây · Làn {lane + 1}", trunk, ring, lane, population: 9));

            // 3. Central Avenue & Harbour Quay transit / bus loop (outer lane, stops at Bus_Shelter bays).
            lanes.Add(BuildCentralTransitLoop(harbour));

            // 4. Town 8-Lane Grid loops across ALL 4 lanes per direction (140 grid + 14 transit = 154 urban vehicles).
            for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
            {
                lanes.Add(BuildGridLoop($"Phố ven vịnh · Vòng ngoài thuận · Làn {lane + 1}",
                    new[] { (0, 0), (0, 4), (5, 4), (5, 0) }, lane, 10.6f + lane * 0.35f, population: 6));
                lanes.Add(BuildGridLoop($"Phố ven vịnh · Vòng ngoài ngược · Làn {lane + 1}",
                    new[] { (0, 0), (5, 0), (5, 4), (0, 4) }, lane, 10.6f + lane * 0.35f, population: 6));
                lanes.Add(BuildGridLoop($"Khu học đường & Bệnh viện · Làn {lane + 1}",
                    new[] { (1, 1), (1, 3), (3, 3), (3, 1) }, lane, 9.8f + lane * 0.35f, population: 6));
                lanes.Add(BuildGridLoop($"Khu Aurora Plaza & Thư viện · Làn {lane + 1}",
                    new[] { (2, 1), (4, 1), (4, 3), (2, 3) }, lane, 10.0f + lane * 0.35f, population: 6));
            }
            foreach (int lane in new[] { 0, 2 })
            {
                lanes.Add(BuildGridLoop($"Khu phố Tây–Nam · Làn {lane + 1}",
                    new[] { (1, 0), (3, 0), (3, 2), (1, 2) }, lane, 9.8f + lane * 0.35f, population: 5));
                lanes.Add(BuildGridLoop($"Trục ven vịnh Đông–Nam · Làn {lane + 1}",
                    new[] { (3, 0), (5, 0), (5, 3), (3, 3) }, lane, 10.2f + lane * 0.35f, population: 6));
            }
            foreach (int lane in new[] { 1, 3 })
            {
                lanes.Add(BuildGridLoop($"Trục ven vịnh Đông–Bắc · Làn {lane + 1}",
                    new[] { (2, 2), (2, 4), (5, 4), (5, 2) }, lane, 10.2f + lane * 0.35f, population: 6));
                lanes.Add(BuildGridLoop($"Hành lang Tây–Bắc · Làn {lane + 1}",
                    new[] { (0, 2), (0, 4), (2, 4), (2, 2) }, lane, 10.0f + lane * 0.35f, population: 5));
            }

            // 5. Airport 8-Lane Boulevard (36 vehicles across lanes 0..3).
            for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
                lanes.Add(BuildAirportBoulevardLoop($"Đại lộ Sân bay Aurora · Làn {lane + 1}", airportAccess, lane, population: 9));

            // 6. West District 8-Lane Network (56 vehicles connecting Trunk 304 and West Coastal Ring 306).
            BuildWestDistrictLoops(lanes, routes);

            // 7. Circuit Access 8-Lane Boulevard (18 vehicles from Trunk 307 turning before paddock gate).
            for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
                lanes.Add(BuildCircuitAccessLoop($"Đường vào trường đua · Làn {lane + 1}", access, lane, population: lane % 2 == 0 ? 5 : 4));

            // 8. Pedestrian sidewalk, crosswalk, park, quay, coastal, West District & Airport loops.
            BuildPedestrianLoops(lanes, routes);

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

        private static AuroraStreetTraffic.Lane BuildCoastalRingLoop(string label, Route ring, bool clockwise, float laneCenter,
            float speed, int population)
        {
            var b = new LaneBuilder();
            float sSouth = ring.FindExactStation(Point(-1520f, -6920f));
            float sNorth = ring.FindExactStation(Point(-1420f, 6330f));
            float sHarbour = ring.FindExactStation(Point(3650f, -210f));
            float sAirport = ring.FindExactStation(AirportRingJunction);
            float sWest = ring.FindExactStation(Point(-4232f, 0f));

            var crossings = new List<(float s, int jid)>
            {
                (sSouth, 301),
                (sNorth, 302),
                (sHarbour, 303),
                (sAirport, 305),
                (sWest, 306),
            };

            const float step = 28f;
            float lat = clockwise ? -laneCenter : laneCenter;
            int totalSamples = Mathf.CeilToInt(ring.Distance / step);

            if (!clockwise)
            {
                crossings.Sort((a, c) => a.s.CompareTo(c.s));
                int nextCross = 0;
                for (int i = 0; i < totalSamples; i++)
                {
                    float s = i * step;
                    while (nextCross < crossings.Count && s > crossings[nextCross].s - 24f)
                    {
                        float cs = crossings[nextCross].s;
                        int jid = crossings[nextCross].jid;
                        Vector3 pIn = ring.AtWrapped(cs - 21f, out Vector3 rIn);
                        int entry = b.AddPointIndexed(pIn + rIn * lat);
                        Vector3 pMid = ring.AtWrapped(cs, out Vector3 rMid);
                        b.AddPoint(pMid + rMid * lat);
                        Vector3 pOut = ring.AtWrapped(cs + 21f, out Vector3 rOut);
                        int exit = b.AddPointIndexed(pOut + rOut * lat);
                        b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = entry, exitPoint = exit, junction = jid, signalOffset = -1 });
                        nextCross++;
                    }
                    if (nextCross > 0 && Mathf.Abs(s - crossings[nextCross - 1].s) <= 25f) continue;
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
                    while (nextCross < crossings.Count && s < crossings[nextCross].s + 24f)
                    {
                        float cs = crossings[nextCross].s;
                        int jid = crossings[nextCross].jid;
                        Vector3 pIn = ring.AtWrapped(cs + 21f, out Vector3 rIn);
                        int entry = b.AddPointIndexed(pIn + rIn * lat);
                        Vector3 pMid = ring.AtWrapped(cs, out Vector3 rMid);
                        b.AddPoint(pMid + rMid * lat);
                        Vector3 pOut = ring.AtWrapped(cs - 21f, out Vector3 rOut);
                        int exit = b.AddPointIndexed(pOut + rOut * lat);
                        b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = entry, exitPoint = exit, junction = jid, signalOffset = -1 });
                        nextCross++;
                    }
                    if (nextCross > 0 && Mathf.Abs(s - crossings[nextCross - 1].s) <= 25f) continue;
                    Vector3 pos = ring.AtWrapped(s, out Vector3 r);
                    b.AddPoint(pos + r * lat);
                }
            }
            return b.Build(label, walking: false, highway: true, speed: speed, population: population);
        }

        private static void AddStraightTrunkGate(LaneBuilder b, Route trunk, float station, float lat, int jid, bool southbound)
        {
            float d = southbound ? -22f : 22f;
            Vector3 pIn = trunk.At(station - d, out Vector3 rIn);
            int entry = b.AddPointIndexed(pIn + rIn * lat);
            Vector3 pMid = trunk.At(station, out Vector3 rMid);
            b.AddPoint(pMid + rMid * lat);
            Vector3 pOut = trunk.At(station + d, out Vector3 rOut);
            int exit = b.AddPointIndexed(pOut + rOut * lat);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = entry, exitPoint = exit, junction = jid, signalOffset = -1 });
        }

        private static void AddAvenueEastboundWithGates(LaneBuilder b, float laneCenter, bool stopAtShelters)
        {
            float z = StreetsZ[2] - laneCenter;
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

                if (stopAtShelters && i < StreetsX.Length - 1 && i != 3)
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

        private static void AddAvenueWestboundWithGates(LaneBuilder b, float laneCenter, bool stopAtShelters)
        {
            float z = StreetsZ[2] + laneCenter;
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

        private static AuroraStreetTraffic.Lane BuildNorthRegionalLoop(string label, Route trunk, Route city, Route harbour,
            Route ring, int lane, int population)
        {
            var b = new LaneBuilder();
            float lat = BoulevardLaneCenter(lane);
            float sTrunkCity = trunk.FindExactStation(Point(240f, -210f));
            float sTrunkNorth = trunk.FindExactStation(Point(-1420f, 6330f));
            float sHarbourRing = harbour.FindExactStation(Point(3650f, -210f));
            float sRingHarbour = ring.FindExactStation(Point(3650f, -210f));
            float sRingNorth = ring.FindExactStation(Point(-1420f, 6330f));

            // 1. Trunk -> City merge turn (junction 304)
            Vector3 pTrunkBefore = trunk.At(sTrunkCity + 24f, out Vector3 rT0) + rT0 * (-lat);
            Vector3 tTrunkSouth = -Vector3.Cross(rT0, Vector3.up);
            Vector3 pCityStart = city.At(24f, out Vector3 rC0) + rC0 * lat;
            Vector3 tCityEast = Vector3.Cross(rC0, Vector3.up);
            int g304In = b.AddPointIndexed(pTrunkBefore);
            b.AddBezier(pTrunkBefore, tTrunkSouth, pCityStart, tCityEast, 6, includeStart: false);
            int g304Out = b.AddPointIndexed(pCityStart);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g304In, exitPoint = g304Out, junction = 304, signalOffset = -1, turning = true });

            // 2. City highway Eastbound + Central Avenue Eastbound + Harbour West half Eastbound
            b.AddRouteSpan(city, 30f, city.Distance - 8f, lat, 24f);
            AddAvenueEastboundWithGates(b, lat, stopAtShelters: false);
            b.AddRouteSpan(harbour, 8f, sHarbourRing - 24f, lat, 22f);

            // 3. Harbour Eastbound -> Ring Northbound (junction 303)
            Vector3 pH0 = harbour.At(sHarbourRing - 22f, out Vector3 rH0) + rH0 * lat;
            Vector3 tHEast = Vector3.Cross(rH0, Vector3.up);
            Vector3 pR0 = ring.AtWrapped(sRingHarbour + 24f, out Vector3 rR0) + rR0 * lat;
            Vector3 tRNorth = Vector3.Cross(rR0, Vector3.up);
            int g303In = b.AddPointIndexed(pH0);
            b.AddBezier(pH0, tHEast, pR0, tRNorth, 6, includeStart: false);
            int g303Out = b.AddPointIndexed(pR0);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g303In, exitPoint = g303Out, junction = 303, signalOffset = -1, turning = true });

            // 4. Ring NE coast -> North Trunk (junction 302)
            b.AddRingSpan(ring, sRingHarbour + 28f, sRingNorth - 24f, lat, 28f);
            Vector3 pR1 = ring.AtWrapped(sRingNorth - 22f, out Vector3 rR1) + rR1 * lat;
            Vector3 tRWest = Vector3.Cross(rR1, Vector3.up);
            Vector3 pTNorth = trunk.At(sTrunkNorth - 24f, out Vector3 rTN) + rTN * (-lat);
            Vector3 tTSouth = -Vector3.Cross(rTN, Vector3.up);
            int g302In = b.AddPointIndexed(pR1);
            b.AddBezier(pR1, tRWest, pTNorth, tTSouth, 6, includeStart: false);
            int g302Out = b.AddPointIndexed(pTNorth);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g302In, exitPoint = g302Out, junction = 302, signalOffset = -1, turning = true });

            // 5. Trunk Southbound back down to (240, -210)
            b.AddRouteSpan(trunk, sTrunkNorth - 28f, sTrunkCity + 28f, -lat, 28f);

            return b.Build(label, walking: false, highway: true, speed: 15.5f + lane * 0.4f, population: population);
        }

        private static AuroraStreetTraffic.Lane BuildSouthRegionalLoop(string label, Route trunk, Route city, Route harbour,
            Route ring, int lane, int population)
        {
            var b = new LaneBuilder();
            float lat = BoulevardLaneCenter(lane);
            float sTrunkCity = trunk.FindExactStation(Point(240f, -210f));
            float sTrunkCircuit = trunk.FindExactStation(Point(-880f, -4150f));
            float sTrunkSouth = trunk.FindExactStation(Point(-1520f, -6920f));
            float sHarbourRing = harbour.FindExactStation(Point(3650f, -210f));
            float sRingHarbour = ring.FindExactStation(Point(3650f, -210f));
            float sRingAirport = ring.FindExactStation(AirportRingJunction);
            float sRingSouth = ring.FindExactStation(Point(-1520f, -6920f));

            // 1. Harbour Westbound -> Central Avenue Westbound -> City Westbound
            Vector3 pH0 = harbour.At(sHarbourRing - 24f, out Vector3 rH0) + rH0 * (-lat);
            b.AddPoint(pH0);
            b.AddRouteSpan(harbour, sHarbourRing - 26f, 8f, -lat, 22f);
            AddAvenueWestboundWithGates(b, lat, stopAtShelters: false);
            b.AddRouteSpan(city, city.Distance - 8f, 26f, -lat, 24f);

            // 2. City Westbound -> Trunk Southbound (junction 304)
            Vector3 pCEnd = city.At(22f, out Vector3 rCEnd) + rCEnd * (-lat);
            Vector3 tCWest = -Vector3.Cross(rCEnd, Vector3.up);
            Vector3 pTSouthStart = trunk.At(sTrunkCity - 24f, out Vector3 rTS) + rTS * (-lat);
            Vector3 tTSouth = -Vector3.Cross(rTS, Vector3.up);
            int g304In = b.AddPointIndexed(pCEnd);
            b.AddBezier(pCEnd, tCWest, pTSouthStart, tTSouth, 6, includeStart: false);
            int g304Out = b.AddPointIndexed(pTSouthStart);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g304In, exitPoint = g304Out, junction = 304, signalOffset = -1, turning = true });

            // 3. Trunk Southbound -> Circuit Access gate (307) -> South Coast Ring (junction 301)
            b.AddRouteSpan(trunk, sTrunkCity - 28f, sTrunkCircuit + 26f, -lat, 28f);
            AddStraightTrunkGate(b, trunk, sTrunkCircuit, -lat, 307, southbound: true);
            b.AddRouteSpan(trunk, sTrunkCircuit - 26f, sTrunkSouth + 24f, -lat, 28f);

            Vector3 pTSouthEnd = trunk.At(sTrunkSouth + 22f, out Vector3 rTEnd) + rTEnd * (-lat);
            Vector3 tTSouthEnd = -Vector3.Cross(rTEnd, Vector3.up);
            Vector3 pRSouth = ring.AtWrapped(sRingSouth + 24f, out Vector3 rRS) + rRS * lat;
            Vector3 tRSouthEast = Vector3.Cross(rRS, Vector3.up);
            int g301In = b.AddPointIndexed(pTSouthEnd);
            b.AddBezier(pTSouthEnd, tTSouthEnd, pRSouth, tRSouthEast, 6, includeStart: false);
            int g301Out = b.AddPointIndexed(pRSouth);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g301In, exitPoint = g301Out, junction = 301, signalOffset = -1, turning = true });

            // 4. Ring SE coast -> Airport gate (305) -> Harbour Westbound (junction 303)
            b.AddRingSpan(ring, sRingSouth + 28f, sRingAirport - 26f, lat, 28f);
            Vector3 pAirIn = ring.AtWrapped(sRingAirport - 21f, out Vector3 rAirIn) + rAirIn * lat;
            int g305In = b.AddPointIndexed(pAirIn);
            b.AddPoint(ring.AtWrapped(sRingAirport, out Vector3 rAirMid) + rAirMid * lat);
            Vector3 pAirOut = ring.AtWrapped(sRingAirport + 21f, out Vector3 rAirOut) + rAirOut * lat;
            int g305Out = b.AddPointIndexed(pAirOut);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g305In, exitPoint = g305Out, junction = 305, signalOffset = -1 });

            b.AddRingSpan(ring, sRingAirport + 26f, sRingHarbour - 24f, lat, 28f);
            Vector3 pRHarbour = ring.AtWrapped(sRingHarbour - 22f, out Vector3 rRH) + rRH * lat;
            Vector3 tRNorth = Vector3.Cross(rRH, Vector3.up);
            Vector3 pHWest = harbour.At(sHarbourRing - 24f, out Vector3 rHW) + rHW * (-lat);
            Vector3 tHWest = -Vector3.Cross(rHW, Vector3.up);
            int g303In = b.AddPointIndexed(pRHarbour);
            b.AddBezier(pRHarbour, tRNorth, pHWest, tHWest, 6, includeStart: false);
            int g303Out = b.AddPointIndexed(pHWest);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g303In, exitPoint = g303Out, junction = 303, signalOffset = -1, turning = true });

            return b.Build(label, walking: false, highway: true, speed: 15.5f + lane * 0.4f, population: population);
        }

        private static AuroraStreetTraffic.Lane BuildTrunkWestRingLoop(string label, Route trunk, Route ring, int lane, int population)
        {
            var b = new LaneBuilder();
            float lat = BoulevardLaneCenter(lane);
            float sTrunkNorth = trunk.FindExactStation(Point(-1420f, 6330f));
            float sTrunkCity = trunk.FindExactStation(Point(240f, -210f));
            float sTrunkCircuit = trunk.FindExactStation(Point(-880f, -4150f));
            float sTrunkSouth = trunk.FindExactStation(Point(-1520f, -6920f));
            float sRingSouth = ring.FindExactStation(Point(-1520f, -6920f));
            float sRingWest = ring.FindExactStation(Point(-4232f, 0f));
            float sRingNorth = ring.FindExactStation(Point(-1420f, 6330f));

            // 1. Trunk Southbound: North (302) -> City/West (304) -> Circuit (307) -> South (301)
            b.AddRouteSpan(trunk, sTrunkNorth - 26f, sTrunkCity + 26f, -lat, 28f);
            AddStraightTrunkGate(b, trunk, sTrunkCity, -lat, 304, southbound: true);
            b.AddRouteSpan(trunk, sTrunkCity - 26f, sTrunkCircuit + 26f, -lat, 28f);
            AddStraightTrunkGate(b, trunk, sTrunkCircuit, -lat, 307, southbound: true);
            b.AddRouteSpan(trunk, sTrunkCircuit - 26f, sTrunkSouth + 26f, -lat, 28f);

            // 2. South Trunk -> Ring West Coast Northbound (junction 301, clockwise = -lat on ring)
            Vector3 pTSouth = trunk.At(sTrunkSouth + 22f, out Vector3 rTS) + rTS * (-lat);
            Vector3 tTSouth = -Vector3.Cross(rTS, Vector3.up);
            Vector3 pRSouth = ring.AtWrapped(sRingSouth - 24f, out Vector3 rRS) + rRS * (-lat);
            Vector3 tRWest = -Vector3.Cross(rRS, Vector3.up);
            int g301In = b.AddPointIndexed(pTSouth);
            b.AddBezier(pTSouth, tTSouth, pRSouth, tRWest, 6, includeStart: false);
            int g301Out = b.AddPointIndexed(pRSouth);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g301In, exitPoint = g301Out, junction = 301, signalOffset = -1, turning = true });

            // 3. Ring West Coast Northbound (decreasing station) past West Blvd (306) to North Trunk (302)
            float spanToWest = sRingSouth - sRingWest;
            int steps1 = Mathf.Max(4, Mathf.CeilToInt((spanToWest - 50f) / 28f));
            for (int i = 0; i <= steps1; i++)
            {
                float s = Mathf.Lerp(sRingSouth - 26f, sRingWest + 26f, (float)i / steps1);
                Vector3 pos = ring.AtWrapped(s, out Vector3 r);
                b.AddPoint(pos + r * (-lat));
            }
            int g306In = b.AddPointIndexed(ring.AtWrapped(sRingWest + 21f, out Vector3 rW0) + rW0 * (-lat));
            b.AddPoint(ring.AtWrapped(sRingWest, out Vector3 rWM) + rWM * (-lat));
            int g306Out = b.AddPointIndexed(ring.AtWrapped(sRingWest - 21f, out Vector3 rW1) + rW1 * (-lat));
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g306In, exitPoint = g306Out, junction = 306, signalOffset = -1 });

            float spanToNorth = sRingWest - sRingNorth;
            int steps2 = Mathf.Max(4, Mathf.CeilToInt((spanToNorth - 50f) / 28f));
            for (int i = 0; i <= steps2; i++)
            {
                float s = Mathf.Lerp(sRingWest - 26f, sRingNorth + 26f, (float)i / steps2);
                Vector3 pos = ring.AtWrapped(s, out Vector3 r);
                b.AddPoint(pos + r * (-lat));
            }

            // 4. Ring West -> Trunk Southbound (junction 302)
            Vector3 pRNorth = ring.AtWrapped(sRingNorth + 22f, out Vector3 rRN) + rRN * (-lat);
            Vector3 tREast = -Vector3.Cross(rRN, Vector3.up);
            Vector3 pTNorth = trunk.At(sTrunkNorth - 24f, out Vector3 rTN) + rTN * (-lat);
            Vector3 tTSouth0 = -Vector3.Cross(rTN, Vector3.up);
            int g302In = b.AddPointIndexed(pRNorth);
            b.AddBezier(pRNorth, tREast, pTNorth, tTSouth0, 6, includeStart: false);
            int g302Out = b.AddPointIndexed(pTNorth);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g302In, exitPoint = g302Out, junction = 302, signalOffset = -1, turning = true });

            return b.Build(label, walking: false, highway: true, speed: 17.5f + lane * 0.5f, population: population);
        }

        private static AuroraStreetTraffic.Lane BuildCentralTransitLoop(Route harbour)
        {
            var b = new LaneBuilder();
            float sHarbourRing = harbour.FindExactStation(Point(3650f, -210f));
            float quayS = harbour.Distance;
            Vector3 quayPos = harbour.At(quayS, out Vector3 qRight);
            Vector3 qFwd = Vector3.Cross(qRight, Vector3.up).normalized;

            float laneLat = OuterLaneCenter; // Curbside lane 3 next to Bus_Shelter bays
            float aveEastZ = StreetsZ[2] - laneLat;
            float aveWestZ = StreetsZ[2] + laneLat;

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

            // Harbour Eastbound -> Quay Turnaround -> Harbour Westbound (8-lane outer lane)
            b.AddRouteSpan(harbour, 8f, sHarbourRing - 24f, laneLat, 20f);
            int g303EIn = b.AddPointIndexed(harbour.At(sHarbourRing - 21f, out Vector3 rE0) + rE0 * laneLat);
            b.AddPoint(harbour.At(sHarbourRing, out Vector3 rEM) + rEM * laneLat);
            int g303EOut = b.AddPointIndexed(harbour.At(sHarbourRing + 21f, out Vector3 rE1) + rE1 * laneLat);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g303EIn, exitPoint = g303EOut, junction = 303, signalOffset = -1 });
            b.AddRouteSpan(harbour, sHarbourRing + 24f, quayS - 4f, laneLat, 20f);

            Vector3 pStart = quayPos + qRight * laneLat;
            Vector3 pSouth = quayPos + qFwd * 16f + qRight * 10f;
            Vector3 pTip = quayPos + qFwd * 28f;
            Vector3 pNorth = quayPos + qFwd * 16f - qRight * 10f;
            Vector3 pEnd = quayPos - qRight * laneLat;
            b.AddBezier(pStart, qFwd, pSouth, (pTip - pStart).normalized, 4, includeStart: false);
            b.AddBezier(pSouth, (pTip - pStart).normalized, pTip, -qRight, 4, includeStart: false);
            b.AddBezier(pTip, -qRight, pNorth, (pEnd - pTip).normalized, 4, includeStart: false);
            b.AddBezier(pNorth, (pEnd - pTip).normalized, pEnd, -qFwd, 4, includeStart: false);

            b.AddRouteSpan(harbour, quayS - 4f, sHarbourRing + 24f, -laneLat, 20f);
            int g303WIn = b.AddPointIndexed(harbour.At(sHarbourRing + 21f, out Vector3 rW0) + rW0 * (-laneLat));
            b.AddPoint(harbour.At(sHarbourRing, out Vector3 rWM) + rWM * (-laneLat));
            int g303WOut = b.AddPointIndexed(harbour.At(sHarbourRing - 21f, out Vector3 rW1) + rW1 * (-laneLat));
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = g303WIn, exitPoint = g303WOut, junction = 303, signalOffset = -1 });
            b.AddRouteSpan(harbour, sHarbourRing - 24f, 8f, -laneLat, 20f);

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
            AppendGridTurn(b, (2, 2), (1, 2), (1, 1), lane: 3);
            AppendGridEdgeAndGates(b, 1, 2, 1, 1, lane: 3);
            AppendGridTurn(b, (1, 2), (1, 1), (0, 1), lane: 3);
            AppendGridEdgeAndGates(b, 1, 1, 0, 1, lane: 3);
            AppendGridTurn(b, (1, 1), (0, 1), (0, 2), lane: 3);
            AppendGridEdgeAndGates(b, 0, 1, 0, 2, lane: 3);
            AppendGridTurn(b, (0, 1), (0, 2), (1, 2), lane: 3);

            return b.Build("Đại lộ Trung tâm · Buýt & Bến cảng", walking: false, highway: false, speed: 10.8f, population: 14);
        }

        private static AuroraStreetTraffic.Lane BuildGridLoop(string label, (int x, int z)[] corners, int lane, float speed, int population)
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
                AppendGridTurn(b, (xPrev, zPrev), (xCurr, zCurr), (xNext, zNext), lane);
                AppendGridEdgeAndGates(b, xCurr, zCurr, xNext, zNext, lane);
            }
            return b.Build(label, walking: false, highway: false, speed: speed, population: population);
        }

        private static void AppendGridTurn(LaneBuilder b, (int x, int z) prev, (int x, int z) curr, (int x, int z) next, int lane)
        {
            Vector3 inDir = DirVec(curr.x - prev.x, curr.z - prev.z);
            Vector3 outDir = DirVec(next.x - curr.x, next.z - curr.z);
            bool inAlongX = Mathf.Abs(inDir.x) > .5f;
            bool outAlongX = Mathf.Abs(outDir.x) > .5f;

            float lat = BoulevardLaneCenter(lane);
            float jHalfX = HalfWidth(NorthSouth(curr.x));
            float jHalfZ = HalfWidth(EastWest(curr.z));
            float inStopBack = (inAlongX ? jHalfX : jHalfZ) + 5.3f;
            float outClearFwd = (outAlongX ? jHalfX : jHalfZ) + 4.9f;

            Vector3 center = new Vector3(StreetsX[curr.x], Town, StreetsZ[curr.z]);
            Vector3 pEntry = center - inDir * inStopBack + RightOf(inDir) * lat;
            Vector3 pExit = center + outDir * outClearFwd + RightOf(outDir) * lat;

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

        private static void AppendGridEdgeAndGates(LaneBuilder b, int x0, int z0, int x1, int z1, int lane)
        {
            // Insert uncontrolled crosswalk gate if traversing School Zebra Crosswalk on row 1, block 3 (x = 2905m).
            if (z0 == 1 && z1 == 1 && ((x0 == 3 && x1 == 4) || (x0 == 4 && x1 == 3)))
            {
                float crossX = CivicLots[0].CrossingX;
                bool eastbound = x1 > x0;
                float lat = BoulevardLaneCenter(lane);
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

        private static AuroraStreetTraffic.Lane BuildAirportBoulevardLoop(string label, Route access, int lane, int population)
        {
            var b = new LaneBuilder();
            float lat = BoulevardLaneCenter(lane);
            float turnStart = access.Distance - 40f;
            float turnApex = access.Distance - 25f - lane * 1.1f; // Terminal throat (median stops 42f before end)

            // Outbound from Coastal Ring (305) down airportAccess
            b.AddRouteSpan(access, 28f, turnStart, lat, 24f);

            Vector3 pOut = access.At(turnStart, out Vector3 rOut);
            Vector3 fwdOut = Vector3.Cross(rOut, Vector3.up).normalized;
            Vector3 p0 = pOut + rOut * lat;
            Vector3 pTip = access.At(turnApex, out Vector3 rTip);
            Vector3 tTip = -rTip;
            Vector3 p1 = pOut - rOut * lat;
            b.AddBezier(p0, fwdOut, pTip, tTip, 5, includeStart: false);
            b.AddBezier(pTip, tTip, p1, -fwdOut, 5, includeStart: false);

            // Return NE back to Coastal Ring (305)
            b.AddRouteSpan(access, turnStart - 4f, 28f, -lat, 24f);

            // Junction 305 turnaround at Coastal Ring mouth (yields to Coastal Ring lanes via jid 305)
            Vector3 pRingIn = access.At(26f, out Vector3 rR0) - rR0 * lat;
            Vector3 fwdIn = -Vector3.Cross(rR0, Vector3.up).normalized;
            Vector3 pRingApex = access.At(4f, out Vector3 rRM);
            Vector3 pRingOut = access.At(26f, out Vector3 rR1) + rR1 * lat;
            Vector3 fwdOut2 = Vector3.Cross(rR1, Vector3.up).normalized;
            int gIn = b.AddPointIndexed(pRingIn);
            b.AddBezier(pRingIn, fwdIn, pRingApex, rRM, 4, includeStart: false);
            b.AddBezier(pRingApex, rRM, pRingOut, fwdOut2, 4, includeStart: false);
            int gOut = b.AddPointIndexed(pRingOut);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = gIn, exitPoint = gOut, junction = 305, signalOffset = -1, turning = true });

            return b.Build(label, walking: false, highway: true, speed: 15.8f + lane * 0.45f, population: population);
        }

        private static void BuildWestDistrictLoops(List<AuroraStreetTraffic.Lane> lanes, List<Route> routes)
        {
            Route blvd = routes.Find(r => r.Name == "Đường ngang Tây Vịnh")
                ?? throw new InvalidOperationException("Missing Đường ngang Tây Vịnh route.");
            Route stadiumAccess = routes.Find(r => r.Name == "Đường vào khu thể thao")
                ?? throw new InvalidOperationException("Missing Đường vào khu thể thao route.");
            Route stadiumFrontage = routes.Find(r => r.Name == "Đường trước sân vận động")
                ?? throw new InvalidOperationException("Missing Đường trước sân vận động route.");
            Route homesAccess = routes.Find(r => r.Name == "Lối vào khu dân cư Tây Vịnh")
                ?? throw new InvalidOperationException("Missing Lối vào khu dân cư Tây Vịnh route.");
            Route homesStreet = routes.Find(r => r.Name == "Phố nhà vườn Tây Vịnh")
                ?? throw new InvalidOperationException("Missing Phố nhà vườn Tây Vịnh route.");

            float sStadiumOnBlvd = blvd.FindExactStation(Point(-3150f, 0f));
            float sHomesOnBlvd = blvd.FindExactStation(Point(-2660f, 0f));
            float sFrontageOnAccess = stadiumAccess.FindExactStation(Point(-3150f, WestFrontageZ));
            float sHomesOnAccess = homesAccess.FindExactStation(Point(-2660f, WestHomesZ));

            // 1. West Boulevard Express (306 <-> 304) across all 4 lanes per direction (28 vehicles)
            for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
            {
                var b = new LaneBuilder();
                float lat = BoulevardLaneCenter(lane);

                b.AddRouteSpan(blvd, 28f, sStadiumOnBlvd - 24f, lat, 24f);
                AddStraightTurnGate(b, blvd, sStadiumOnBlvd, lat, 308, forward: true);
                b.AddRouteSpan(blvd, sStadiumOnBlvd + 24f, sHomesOnBlvd - 24f, lat, 24f);
                AddStraightTurnGate(b, blvd, sHomesOnBlvd, lat, 309, forward: true);
                b.AddRouteSpan(blvd, sHomesOnBlvd + 24f, blvd.Distance - 28f, lat, 24f);

                // U-turn inside Trunk 304 junction mouth
                AddEndpointUTurnGate(b, blvd, blvd.Distance - 26f, blvd.Distance - 4f, lat, 304, atEnd: true);

                b.AddRouteSpan(blvd, blvd.Distance - 28f, sHomesOnBlvd + 24f, -lat, 24f);
                AddStraightTurnGate(b, blvd, sHomesOnBlvd, -lat, 309, forward: false);
                b.AddRouteSpan(blvd, sHomesOnBlvd - 24f, sStadiumOnBlvd + 24f, -lat, 24f);
                AddStraightTurnGate(b, blvd, sStadiumOnBlvd, -lat, 308, forward: false);
                b.AddRouteSpan(blvd, sStadiumOnBlvd - 24f, 28f, -lat, 24f);

                // U-turn inside West Coastal Ring 306 junction mouth
                AddEndpointUTurnGate(b, blvd, 26f, 4f, lat, 306, atEnd: false);

                lanes.Add(b.Build($"Tây Vịnh · Trục Đông–Tây · Làn {lane + 1}",
                    walking: false, highway: true, speed: 16.0f + lane * 0.4f, population: 7));
            }

            // 2. Sports & Stadium Loop (306 -> 308 -> 310 -> Stadium U-turn -> 310 -> 308 -> 306, 14 vehicles)
            for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
            {
                var b = new LaneBuilder();
                float lat = BoulevardLaneCenter(lane);

                b.AddRouteSpan(blvd, 28f, sStadiumOnBlvd - 24f, lat, 22f);
                AddConnectionTurnGate(b, blvd, sStadiumOnBlvd - 22f, +1, lat, stadiumAccess, 22f, +1, lat, 308);
                b.AddRouteSpan(stadiumAccess, 24f, sFrontageOnAccess - 24f, lat, 20f);
                AddConnectionTurnGate(b, stadiumAccess, sFrontageOnAccess - 22f, +1, lat, stadiumFrontage, 22f, +1, lat, 310);
                b.AddRouteSpan(stadiumFrontage, 24f, stadiumFrontage.Distance - 34f, lat, 22f);

                // Open turnaround before end of stadiumFrontage (median stops 30f before end)
                AddFreeUTurn(b, stadiumFrontage, stadiumFrontage.Distance - 32f, stadiumFrontage.Distance - 14f - lane * 0.9f, lat);

                b.AddRouteSpan(stadiumFrontage, stadiumFrontage.Distance - 34f, 24f, -lat, 22f);
                AddConnectionTurnGate(b, stadiumFrontage, 22f, -1, -lat, stadiumAccess, sFrontageOnAccess - 22f, -1, -lat, 310);
                b.AddRouteSpan(stadiumAccess, sFrontageOnAccess - 24f, 24f, -lat, 20f);
                AddConnectionTurnGate(b, stadiumAccess, 22f, -1, -lat, blvd, sStadiumOnBlvd - 22f, -1, -lat, 308);
                b.AddRouteSpan(blvd, sStadiumOnBlvd - 24f, 28f, -lat, 22f);
                AddEndpointUTurnGate(b, blvd, 26f, 4f, lat, 306, atEnd: false);

                lanes.Add(b.Build($"Tây Vịnh · Khu Thể thao · Làn {lane + 1}",
                    walking: false, highway: true, speed: 12.2f + lane * 0.35f, population: lane % 2 == 0 ? 4 : 3));
            }

            // 3. Garden Homes Loop (306 -> 309 -> 311 -> Garden Homes U-turn -> 311 -> 309 -> 306, 14 vehicles)
            for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
            {
                var b = new LaneBuilder();
                float lat = BoulevardLaneCenter(lane);

                b.AddRouteSpan(blvd, 28f, sStadiumOnBlvd - 24f, lat, 22f);
                AddStraightTurnGate(b, blvd, sStadiumOnBlvd, lat, 308, forward: true);
                b.AddRouteSpan(blvd, sStadiumOnBlvd + 24f, sHomesOnBlvd - 24f, lat, 22f);
                AddConnectionTurnGate(b, blvd, sHomesOnBlvd - 22f, +1, lat, homesAccess, 22f, +1, lat, 309);
                b.AddRouteSpan(homesAccess, 24f, sHomesOnAccess - 24f, lat, 20f);
                AddConnectionTurnGate(b, homesAccess, sHomesOnAccess - 22f, +1, lat, homesStreet, 22f, +1, lat, 311);
                b.AddRouteSpan(homesStreet, 24f, homesStreet.Distance - 34f, lat, 22f);

                // Open turnaround before end of homesStreet (median stops 30f before end)
                AddFreeUTurn(b, homesStreet, homesStreet.Distance - 32f, homesStreet.Distance - 14f - lane * 0.9f, lat);

                b.AddRouteSpan(homesStreet, homesStreet.Distance - 34f, 24f, -lat, 22f);
                AddConnectionTurnGate(b, homesStreet, 22f, -1, -lat, homesAccess, sHomesOnAccess - 22f, -1, -lat, 311);
                b.AddRouteSpan(homesAccess, sHomesOnAccess - 24f, 24f, -lat, 20f);
                AddConnectionTurnGate(b, homesAccess, 22f, -1, -lat, blvd, sHomesOnBlvd - 22f, -1, -lat, 309);
                b.AddRouteSpan(blvd, sHomesOnBlvd - 24f, sStadiumOnBlvd + 24f, -lat, 22f);
                AddStraightTurnGate(b, blvd, sStadiumOnBlvd, -lat, 308, forward: false);
                b.AddRouteSpan(blvd, sStadiumOnBlvd - 24f, 28f, -lat, 22f);
                AddEndpointUTurnGate(b, blvd, 26f, 4f, lat, 306, atEnd: false);

                lanes.Add(b.Build($"Tây Vịnh · Phố Nhà vườn · Làn {lane + 1}",
                    walking: false, highway: true, speed: 12.0f + lane * 0.35f, population: lane % 2 == 0 ? 4 : 3));
            }
        }

        private static void AddStraightTurnGate(LaneBuilder b, Route route, float station, float lat, int jid, bool forward)
        {
            float d = forward ? 21f : -21f;
            int gIn = b.AddPointIndexed(route.At(station - d, out Vector3 r0) + r0 * lat);
            b.AddPoint(route.At(station, out Vector3 rM) + rM * lat);
            int gOut = b.AddPointIndexed(route.At(station + d, out Vector3 r1) + r1 * lat);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = gIn, exitPoint = gOut, junction = jid, signalOffset = -1 });
        }

        private static void AddConnectionTurnGate(LaneBuilder b, Route from, float fromS, int fromDir, float fromLat,
            Route to, float toS, int toDir, float toLat, int jid)
        {
            Vector3 p0 = from.At(fromS, out Vector3 r0) + r0 * fromLat;
            Vector3 t0 = Vector3.Cross(r0, Vector3.up).normalized * fromDir;
            Vector3 p1 = to.At(toS, out Vector3 r1) + r1 * toLat;
            Vector3 t1 = Vector3.Cross(r1, Vector3.up).normalized * toDir;
            int gIn = b.AddPointIndexed(p0);
            b.AddBezier(p0, t0, p1, t1, 5, includeStart: false);
            int gOut = b.AddPointIndexed(p1);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = gIn, exitPoint = gOut, junction = jid, signalOffset = -1, turning = true });
        }

        private static void AddEndpointUTurnGate(LaneBuilder b, Route route, float edgeS, float apexS, float lat, int jid, bool atEnd)
        {
            float inLat = atEnd ? lat : -lat;
            float outLat = -inLat;
            Vector3 pIn = route.At(edgeS, out Vector3 r0) + r0 * inLat;
            Vector3 tIn = Vector3.Cross(r0, Vector3.up).normalized * (atEnd ? 1f : -1f);
            Vector3 pApex = route.At(apexS, out Vector3 rM);
            Vector3 tApex = (atEnd ? -rM : rM);
            Vector3 pOut = route.At(edgeS, out Vector3 r1) + r1 * outLat;
            Vector3 tOut = -tIn;
            int gIn = b.AddPointIndexed(pIn);
            b.AddBezier(pIn, tIn, pApex, tApex, 4, includeStart: false);
            b.AddBezier(pApex, tApex, pOut, tOut, 4, includeStart: false);
            int gOut = b.AddPointIndexed(pOut);
            b.Gates.Add(new AuroraStreetTraffic.Gate { entryPoint = gIn, exitPoint = gOut, junction = jid, signalOffset = -1, turning = true });
        }

        private static void AddFreeUTurn(LaneBuilder b, Route route, float startS, float apexS, float lat)
        {
            Vector3 p0 = route.At(startS, out Vector3 r0) + r0 * lat;
            Vector3 fwd = Vector3.Cross(r0, Vector3.up).normalized;
            Vector3 pApex = route.At(apexS, out Vector3 rM);
            Vector3 p1 = route.At(startS, out Vector3 r1) - r1 * lat;
            b.AddBezier(p0, fwd, pApex, -rM, 4, includeStart: false);
            b.AddBezier(pApex, -rM, p1, -fwd, 4, includeStart: false);
        }

        private static AuroraStreetTraffic.Lane BuildCircuitAccessLoop(string label, Route access, int lane, int population)
        {
            var b = new LaneBuilder();
            float lat = BoulevardLaneCenter(lane);
            // Turn around ~90m before the circuit paddock gate (median ends 140f before access.Distance)
            float uTurnStart = access.Distance - 138f;
            float uTurnApex = access.Distance - 122f - lane * 0.9f;

            b.AddRouteSpan(access, 28f, uTurnStart, lat, 22f);
            AddFreeUTurn(b, access, uTurnStart, uTurnApex, lat);
            b.AddRouteSpan(access, uTurnStart - 4f, 28f, -lat, 22f);
            AddEndpointUTurnGate(b, access, 26f, 4f, lat, 307, atEnd: false);

            return b.Build(label, walking: false, highway: true, speed: 14.8f + lane * 0.4f, population: population);
        }

        private static void BuildPedestrianLoops(List<AuroraStreetTraffic.Lane> lanes, Route harbour) =>
            BuildPedestrianLoops(lanes, new List<Route> { harbour });

        private static void BuildPedestrianLoops(List<AuroraStreetTraffic.Lane> lanes, List<Route> routes)
        {
            Route harbour = routes.Find(r => r != null && r.Name.Contains("bến ven vịnh")) ?? routes[0];
            Route ring = routes.Find(r => r != null && r.Kind == Surface.CoastalRing);
            Route airportAccess = routes.Find(r => r != null && r.Name == AirportRoadName);
            Route westHomes = routes.Find(r => r != null && r.Name == "Phố nhà vườn Tây Vịnh");

            // 1. Central & Core Town sidewalk loops (0 opposing shared centerline segments, signal-pole & Bus_Shelter detours)
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Công viên Trung tâm", 1, 1, clockwise: true, population: 7));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Khu Phố Tây", 0, 1, clockwise: false, population: 6));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Bệnh viện & Quảng trường", 2, 1, clockwise: true, population: 7));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Thư viện & Plaza", 3, 1, clockwise: false, population: 7));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Trung tâm Thương mại Đông", 4, 1, clockwise: true, population: 7));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Ven Vịnh Bắc", 4, 2, clockwise: true, population: 6));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Đại lộ Tây–Bắc", 1, 2, clockwise: true, population: 6));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Phố Trung tâm Bắc", 2, 2, clockwise: true, population: 6));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Phố Thư viện Bắc", 3, 2, clockwise: false, population: 6));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Khu Phố Tây Bắc", 0, 2, clockwise: true, population: 6, allowCross: false));

            // 2. Remaining South & North Town Blocks (all independent perimeters, zero cross-street sharing)
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Khu Nam Tây", 0, 0, clockwise: true, population: 6, allowCross: false));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Phố Nam Công viên", 1, 0, clockwise: false, population: 6, allowCross: false));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Khu Nam Trung tâm", 2, 0, clockwise: true, population: 6, allowCross: false));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Phố Nam Học đường", 3, 0, clockwise: false, population: 6, allowCross: false));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Ven Vịnh Nam", 4, 0, clockwise: true, population: 6, allowCross: false));

            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Khu Bắc Tây", 0, 3, clockwise: false, population: 6, allowCross: false));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Phố Bắc Trung tâm", 1, 3, clockwise: true, population: 6, allowCross: false));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Khu Bắc Quảng trường", 2, 3, clockwise: false, population: 6, allowCross: false));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Phố Bắc Plaza", 3, 3, clockwise: true, population: 6, allowCross: false));
            lanes.Add(BuildSidewalkBlockLoop("Đi bộ · Ven Vịnh Đông Bắc", 4, 3, clockwise: false, population: 6, allowCross: false));

            // 3. School Zebra Crosswalk figure loop (1.45m separated from Library loop, rounded ends, 2 gates at jid 250)
            lanes.Add(BuildSchoolCrossingLoop());

            // 4. Town Parks & Harbour Quay Promenades
            lanes.Add(BuildCentralParkPromenadeLoop());
            lanes.Add(BuildSchoolParkPromenadeLoop());
            lanes.Add(BuildBayfrontParkPromenadeLoop());
            lanes.Add(BuildHarbourQuayPedestrianLoop(harbour));

            // 5. Eastern Coastal Ring PublicSidewalk loops
            if (ring != null)
            {
                float sAirport = ring.FindExactStation(AirportRingJunction);
                float sHarbour = ring.FindExactStation(Point(3650f, -210f));
                lanes.Add(BuildPublicSidewalkLoop("Đi bộ · Vành đai Đông Nam", ring,
                    sAirport + 90f, sHarbour - 90f, side: 1f, population: 12));
                lanes.Add(BuildPublicSidewalkLoop("Đi bộ · Vành đai Đông Bắc", ring,
                    sHarbour + 90f, sHarbour + 990f, side: 1f, population: 12));
            }

            // 6. West District Stadium Promenade & Garden Homes PublicSidewalk
            lanes.Add(BuildWestStadiumPromenadeLoop());
            if (westHomes != null)
                lanes.Add(BuildPublicSidewalkLoop("Đi bộ · Phố Nhà vườn Tây Vịnh", westHomes,
                    48f, westHomes.Distance - 48f, side: -1f, population: 10));

            // 7. Airport Boulevard PublicSidewalk
            if (airportAccess != null)
                lanes.Add(BuildPublicSidewalkLoop("Đi bộ · Đại lộ Sân bay Aurora", airportAccess,
                    90f, airportAccess.Distance - 60f, side: -1f, population: 12));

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

        private static float GroundPedestrianY(Vector3 pos, float fallbackLift) =>
            GroundElevationY(Town, pos, fallbackLift);

        private static float GroundElevationY(float baseY, Vector3 pos, float fallbackLift)
        {
            if (Physics.Raycast(new Vector3(pos.x, baseY + 2.5f, pos.z), Vector3.down, out RaycastHit hit, 5.0f, ~0, QueryTriggerInteraction.Ignore) &&
                hit.normal.y > .75f && hit.point.y >= baseY - .50f && hit.point.y <= baseY + .60f)
                return hit.point.y;
            return baseY + fallbackLift;
        }

        private static AuroraStreetTraffic.Lane BuildSidewalkBlockLoop(string label, int bx, int bz, bool clockwise,
            int population, bool allowCross = true)
        {
            int bx1 = bx + 1;
            int bz1 = bz + 1;

            float xW = StreetsX[bx] + HalfWidth(NorthSouth(bx)) + UrbanSidewalkOffset;
            float xE = StreetsX[bx1] - HalfWidth(NorthSouth(bx1)) - UrbanSidewalkOffset;
            float zS = StreetsZ[bz] + HalfWidth(EastWest(bz)) + UrbanSidewalkOffset;
            float zN = StreetsZ[bz1] - HalfWidth(EastWest(bz1)) - UrbanSidewalkOffset;

            var b = new LaneBuilder();
            bool crossNorth = allowCross && bz1 == 2 && HasMarkedCrosswalk(bx, 2) && HasMarkedCrosswalk(bx1, 2);
            bool crossEast = allowCross && !crossNorth && bx1 <= 4 && HasMarkedCrosswalk(bx1, bz) && HasMarkedCrosswalk(bx1, bz1);

            if (crossNorth)
            {
                float zTop = StreetsZ[bz1 + 1] - HalfWidth(EastWest(bz1 + 1)) - UrbanSidewalkOffset;
                float aveCurbS = StreetsZ[2] - HalfWidth(EastWest(2)) - .55f;
                float aveCurbN = StreetsZ[2] + HalfWidth(EastWest(2)) + .55f;
                float sigStep = 1.55f;
                float xCrossW = bx >= 1 ? xW + sigStep : xW;
                float xCrossE = bx1 >= 1 ? xE - sigStep : xE;

                void AddSchoolFrontageEastbound()
                {
                    if (bx == 3 && bz == 1)
                    {
                        AddSidewalkPt(b, 2868f, zS);
                        AddSidewalkPt(b, 2874f, zS - .90f);
                        AddSidewalkPt(b, 2880f, zS - .90f);
                        AddSidewalkPt(b, 2910f, zS - .90f);
                        AddSidewalkPt(b, 2916f, zS);
                    }
                    else
                    {
                        AddSidewalkPt(b, (xW + xE) * .5f, zS);
                    }
                }

                if (clockwise)
                {
                    AddSidewalkPt(b, xE, zS);
                    AddSidewalkPt(b, (xW + xE) * .5f, zS);
                    AddSidewalkPt(b, xW, zS);
                    AddSidewalkPt(b, xW, StreetsZ[2] - 24f);
                    AddSidewalkPt(b, xCrossW, StreetsZ[2] - 18.50f);
                    AddCrosswalkSegment(b,
                        new Vector3(xCrossW, Town, aveCurbS),
                        new Vector3(xCrossW, Town, aveCurbN),
                        JunctionIdFromGrid(bx, 2), bx == 0 ? -1 : (bx - 1) * 4, eastWest: false);
                    AddSidewalkPt(b, xCrossW, StreetsZ[2] + 18.50f);
                    AddSidewalkPt(b, xW, StreetsZ[2] + 24f);
                    AddSidewalkPt(b, xW, zTop);
                    AddSidewalkPt(b, (xW + xE) * .5f, zTop);
                    AddSidewalkPt(b, xE, zTop);
                    AddSidewalkPt(b, xE, StreetsZ[2] + 24f);
                    AddSidewalkPt(b, xCrossE, StreetsZ[2] + 18.50f);
                    AddCrosswalkSegment(b,
                        new Vector3(xCrossE, Town, aveCurbN),
                        new Vector3(xCrossE, Town, aveCurbS),
                        JunctionIdFromGrid(bx1, 2), (bx1 - 1) * 4, eastWest: false);
                    AddSidewalkPt(b, xCrossE, StreetsZ[2] - 18.50f);
                    AddSidewalkPt(b, xE, StreetsZ[2] - 24f);
                }
                else
                {
                    AddSidewalkPt(b, xW, zS);
                    AddSchoolFrontageEastbound();
                    AddSidewalkPt(b, xE, zS);
                    AddSidewalkPt(b, xE, StreetsZ[2] - 24f);
                    AddSidewalkPt(b, xCrossE, StreetsZ[2] - 18.50f);
                    AddCrosswalkSegment(b,
                        new Vector3(xCrossE, Town, aveCurbS),
                        new Vector3(xCrossE, Town, aveCurbN),
                        JunctionIdFromGrid(bx1, 2), (bx1 - 1) * 4, eastWest: false);
                    AddSidewalkPt(b, xCrossE, StreetsZ[2] + 18.50f);
                    AddSidewalkPt(b, xE, StreetsZ[2] + 24f);
                    AddSidewalkPt(b, xE, zTop);
                    AddSidewalkPt(b, (xW + xE) * .5f, zTop);
                    AddSidewalkPt(b, xW, zTop);
                    AddSidewalkPt(b, xW, StreetsZ[2] + 24f);
                    AddSidewalkPt(b, xCrossW, StreetsZ[2] + 18.50f);
                    AddCrosswalkSegment(b,
                        new Vector3(xCrossW, Town, aveCurbN),
                        new Vector3(xCrossW, Town, aveCurbS),
                        JunctionIdFromGrid(bx, 2), bx == 0 ? -1 : (bx - 1) * 4, eastWest: false);
                    AddSidewalkPt(b, xCrossW, StreetsZ[2] - 18.50f);
                    AddSidewalkPt(b, xW, StreetsZ[2] - 24f);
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
                // Single-block perimeter sidewalk stroll (detouring cleanly around signalized corners, benches & bus shelters)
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
                        AddBlockCornerWithSignalDetour(b, bx, bz, cx0, cz0);
                        if (bx == 3 && bz == 0 && Mathf.Abs(cz0 - zN) < .01f && Mathf.Abs(cz1 - zN) < .01f)
                        {
                            // Step cleanly onto School south return track (-0.85f, codirectional E->W) to avoid head-on conflict with School outbound (+0.85f).
                            float cxSchool = CivicLots[0].CrossingX;
                            AddSidewalkPt(b, cxSchool + 40f, cz0);
                            AddSidewalkPt(b, cxSchool + 33f, cz0 - .85f);
                            AddSidewalkPt(b, cxSchool - 2f, cz0 - .85f);
                            AddSidewalkPt(b, cxSchool - 10f, cz0);
                        }
                        else
                        {
                            AddSidewalkPt(b, Mathf.Lerp(cx0, cx1, .5f), Mathf.Lerp(cz0, cz1, .5f));
                        }
                    }
                }
            }

            return b.Build(label, walking: true, highway: false, speed: 1.38f, population: population);
        }

        private static void AddBlockCornerWithSignalDetour(LaneBuilder b, int bx, int bz, float x, float z)
        {
            bool onAvenueEdge = Mathf.Abs(z - StreetsZ[2]) < 24f;
            int streetX = Mathf.Abs(x - StreetsX[bx]) < Mathf.Abs(x - StreetsX[bx + 1]) ? bx : bx + 1;
            if (!onAvenueEdge || streetX < 1)
            {
                AddSidewalkPt(b, x, z);
                return;
            }
            float signX = Mathf.Sign(x - StreetsX[streetX]);
            float signZ = Mathf.Sign(z - StreetsZ[2]);
            AddSidewalkPt(b, StreetsX[streetX] + signX * 18.50f, StreetsZ[2] + signZ * 18.50f);
        }

        private static void AddAvenueSidewalkSpan(LaneBuilder b, int block, float sign, float xStart, float xEnd)
        {
            float aveHalf = HalfWidth(EastWest(2));
            float zCorner = StreetsZ[2] + sign * (aveHalf + UrbanSidewalkOffset);
            float zMid = StreetsZ[2] + sign * (aveHalf + 1.28f);
            float zShelter = StreetsZ[2] + sign * (aveHalf + .36f);
            float dir = Mathf.Sign(xEnd - xStart);
            float minX = Mathf.Min(xStart, xEnd), maxX = Mathf.Max(xStart, xEnd);

            int startStreetX = xStart < xEnd ? block : block + 1;
            if (startStreetX >= 1)
                AddSidewalkPt(b, StreetsX[startStreetX] + dir * 18.50f, StreetsZ[2] + sign * 18.50f);
            else
                AddSidewalkPt(b, xStart, zCorner);

            if (maxX - minX > 12f)
                AddSidewalkPt(b, xStart + dir * 4.5f, zMid);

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
                AddSidewalkPt(b, xEnd - dir * 4.5f, zMid);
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

            const float northOutbound = -.90f;
            const float northReturn = .55f;
            const float northRadius = (northReturn - northOutbound) * .5f; // .725m (1.45m total separation)
            const float southRadius = .85f;

            // West rounded return on north sidewalk -> Eastbound approach (codirectional with Library loop)
            AddSidewalkPt(b, cx - 28f + northRadius, zWalkN + northOutbound);
            AddSidewalkPt(b, cx - .9f, zWalkN + northOutbound);
            AddCrosswalkSegment(b, new Vector3(cx - .9f, Town, zRoadN), new Vector3(cx - .9f, Town, zRoadS), 250, -1, eastWest: false);

            // South sidewalk rounded east return
            AddSidewalkPt(b, cx - .9f, zWalkS + southRadius);
            float southTurnX = cx + 32f - southRadius;
            AddSidewalkPt(b, southTurnX, zWalkS + southRadius);
            for (int i = 1; i <= 4; i++)
            {
                float ang = i * Mathf.PI / 4f;
                AddSidewalkPt(b, southTurnX + Mathf.Sin(ang) * southRadius, zWalkS + Mathf.Cos(ang) * southRadius);
            }
            AddSidewalkPt(b, cx + .9f, zWalkS - southRadius);

            // Return crossing South -> North -> Westbound along north return (+0.55f) -> rounded west turn
            AddCrosswalkSegment(b, new Vector3(cx + .9f, Town, zRoadS), new Vector3(cx + .9f, Town, zRoadN), 250, -1, eastWest: false);
            AddSidewalkPt(b, cx + .9f, zWalkN + northReturn);
            float northTurnX = cx - 28f + northRadius;
            float northTurnZ = zWalkN + (northOutbound + northReturn) * .5f;
            AddSidewalkPt(b, northTurnX, zWalkN + northReturn);
            for (int i = 1; i < 4; i++)
            {
                float ang = i * Mathf.PI / 4f;
                AddSidewalkPt(b, northTurnX - Mathf.Sin(ang) * northRadius, northTurnZ + Mathf.Cos(ang) * northRadius);
            }
            return b.Build("Đi bộ · Cổng Trường & Vạch qua đường", walking: true, highway: false, speed: 1.32f, population: 8);
        }

        private static AuroraStreetTraffic.Lane BuildCentralParkPromenadeLoop()
        {
            var b = new LaneBuilder();
            float cx = 2120f;
            float cz = StreetsZ[2] - HalfWidth(EastWest(2)) - SidewalkWidth - CentralParkDepth * .5f;
            float rx = 6.55f, rz = 6.55f;
            const int steps = 20;
            for (int i = 0; i < steps; i++)
            {
                float ang = i * Mathf.PI * 2f / steps;
                Vector3 p = new Vector3(cx + Mathf.Cos(ang) * rx, Town + .045f, cz + Mathf.Sin(ang) * rz);
                p.y = GroundPedestrianY(p, .045f);
                b.AddPoint(p);
            }
            return b.Build("Đi bộ · Công viên Trung tâm Vòi phun", walking: true, highway: false, speed: 1.24f, population: 5);
        }

        private static AuroraStreetTraffic.Lane BuildSchoolParkPromenadeLoop()
        {
            var b = new LaneBuilder();
            float schoolSouthEdge = StreetsZ[1] - HalfWidth(EastWest(1)) - SidewalkWidth;
            float x0 = 2822f + 1.25f;
            float x1 = 2948f - 1.25f;
            float z0 = schoolSouthEdge - 42f + 1.80f;
            float z1 = schoolSouthEdge - 0.85f;
            var corners = new[]
            {
                (x0, z0), (x0, z1), (x1, z1), (x1, z0),
            };
            for (int i = 0; i < corners.Length; i++)
            {
                (float ax, float az) = corners[i];
                (float bx, float bz) = corners[(i + 1) % corners.Length];
                AddParkPt(b, ax, az);
                AddParkPt(b, Mathf.Lerp(ax, bx, .5f), Mathf.Lerp(az, bz, .5f));
            }
            return b.Build("Đi bộ · Công viên Học đường", walking: true, highway: false, speed: 1.24f, population: 6);
        }

        private static AuroraStreetTraffic.Lane BuildBayfrontParkPromenadeLoop()
        {
            var b = new LaneBuilder();
            float townEastEdge = StreetsX[5] + HalfWidth(NorthSouth(5)) + SidewalkWidth;
            float x0 = townEastEdge + 2.0f;
            float x1 = townEastEdge + 14.0f + 6.5f;
            const float z0 = 141.0f;
            const float z1 = 228.5f;
            var corners = new[]
            {
                (x0, z0), (x0, z1), (x1, z1), (x1, z0),
            };
            for (int i = 0; i < corners.Length; i++)
            {
                (float ax, float az) = corners[i];
                (float bx, float bz) = corners[(i + 1) % corners.Length];
                AddParkPt(b, ax, az);
                AddParkPt(b, Mathf.Lerp(ax, bx, .5f), Mathf.Lerp(az, bz, .5f));
            }
            return b.Build("Đi bộ · Công viên Ven Vịnh", walking: true, highway: false, speed: 1.26f, population: 6);
        }

        private static void AddParkPt(LaneBuilder b, float x, float z)
        {
            var raw = new Vector3(x, Town + .146f, z);
            raw.y = GroundElevationY(Town, raw, .146f);
            b.AddPoint(raw);
        }

        private static AuroraStreetTraffic.Lane BuildHarbourQuayPedestrianLoop(Route harbour)
        {
            Vector3 q = harbour.At(harbour.Distance, out Vector3 qRight);
            Vector3 qFwd = Vector3.Cross(qRight, Vector3.up).normalized;
            Vector3 qBase = new Vector3(q.x, q.y - .01f, q.z);
            var b = new LaneBuilder();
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

        private static AuroraStreetTraffic.Lane BuildPublicSidewalkLoop(string label, Route route, float startS, float endS,
            float side, int population)
        {
            var b = new LaneBuilder();
            float innerTrack = side * (route.Half + 1.05f);
            float outerTrack = side * (route.Half + 3.10f);
            float midTrack = (innerTrack + outerTrack) * .5f;
            float span = Mathf.Max(20f, endS - startS);
            int steps = Mathf.Max(6, Mathf.CeilToInt(span / 24f));

            void AddSidewalkStation(float s, float lat)
            {
                Vector3 pos = route.AtWrapped(s, out Vector3 right);
                Vector3 p = pos + right * lat;
                p.y = GroundElevationY(pos.y, p, .13f);
                b.AddPoint(p);
            }

            // Outbound along inner sidewalk track
            for (int i = 0; i <= steps; i++)
                AddSidewalkStation(Mathf.Lerp(startS, endS, (float)i / steps), innerTrack);

            // Rounded far turnaround
            AddSidewalkStation(endS + 1.0f, midTrack);

            // Return along outer sidewalk track (2.05m lateral separation)
            for (int i = 0; i <= steps; i++)
                AddSidewalkStation(Mathf.Lerp(endS, startS, (float)i / steps), outerTrack);

            // Rounded near turnaround
            AddSidewalkStation(startS - 1.0f, midTrack);

            return b.Build(label, walking: true, highway: false, speed: 1.34f, population: population);
        }

        private static AuroraStreetTraffic.Lane BuildWestStadiumPromenadeLoop()
        {
            var b = new LaneBuilder();
            const float x0 = -3112f;
            const float x1 = -2618f;
            const float zSouth = 225.3f;
            const float zNorth = 226.9f;
            const float zMid = (zSouth + zNorth) * .5f;

            void AddWestPt(float x, float z)
            {
                var p = new Vector3(x, WestLevel + .18f, z);
                p.y = GroundElevationY(WestLevel, p, .18f);
                b.AddPoint(p);
            }

            const int steps = 18;
            for (int i = 0; i <= steps; i++)
                AddWestPt(Mathf.Lerp(x0, x1, (float)i / steps), zSouth);
            AddWestPt(x1 + 1.5f, zMid);
            for (int i = 0; i <= steps; i++)
                AddWestPt(Mathf.Lerp(x1, x0, (float)i / steps), zNorth);
            AddWestPt(x0 - 1.5f, zMid);

            return b.Build("Đi bộ · Quảng trường Sân vận động Tây Vịnh", walking: true, highway: false, speed: 1.32f, population: 10);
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
