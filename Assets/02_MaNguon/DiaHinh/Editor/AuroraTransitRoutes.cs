using System.Collections.Generic;
using System.Linq;
using TeslaRoadster.UI;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using Lane = TeslaRoadster.UI.AuroraStreetTraffic.Lane;
using Gate = TeslaRoadster.UI.AuroraStreetTraffic.Gate;

namespace TeslaRoadster.EditorTools
{
    internal static partial class AuroraTownTrafficAuthoring
    {
        private static Lane ServiceRoute(int line, List<Route> routes, Vector3 depot)
        {
            var b = new LaneBuilder();
            Route trunk = routes[0], city = routes[2], port = routes[5];
            Route ring = routes.Find(r => r.Kind == Surface.CoastalRing);
            Route airport = routes.Find(r => r.Name == AirportRoadName);
            Route west = routes.Find(r => r.Name == "Đường ngang Tây Vịnh");
            const float lat = OuterLaneCenter;
            float cityPort = port.FindExactStation(Point(3650, -210));
            float ringPort = ring.FindExactStation(Point(3650, -210));
            float ringAirport = ring.FindExactStation(AirportRingJunction);
            float ringWest = ring.FindExactStation(Point(-4232, 0));
            float ringNorth = ring.FindExactStation(Point(-1420, 6330));
            float ringSouth = ring.FindExactStation(Point(-1520, -6920));
            float trunkCity = trunk.FindExactStation(Point(240, -210));
            float trunkSport = trunk.FindExactStation(Point(-880, -4150));
            float cityIn = city.FindStation(Point(depot.x - 108, -210));
            float cityOut = city.FindStation(Point(depot.x + 108, -210));
            Vector3 gateIn = city.At(cityIn, out Vector3 ri) + ri * lat, gateOut = city.At(cityOut, out Vector3 ro) + ro * lat;
            Vector3 berth = depot + new Vector3(0, 0, 13 - (line - 1) * 14);
            // Same-direction entry and exit. Each service has its own overnight stand.
            b.AddBezier(gateIn, Vector3.right, berth - Vector3.right * 35, Vector3.right, 24);
            b.AddPoint(berth);
            b.AddBezier(berth + Vector3.right * 35, Vector3.right, gateOut, Vector3.right, 24);
            for (int i = 0; i < b.Points.Count; i++)
            {
                var p = b.Points[i];
                p.y = ApronHeight(p, city, depot);
                b.Points[i] = p;
            }
            b.AddRouteSpan(city, cityOut + 2, city.Distance - 8, lat, 16);
            AddAvenueEastboundWithGates(b, lat, false);
            b.AddRouteSpan(port, 8, cityPort - 34, lat, 15);
            void Turn(Route from, float s, int dir, Route to, float next, int dir2, int junction)
                => AddJunctionTurnGate(b, from, s, dir, lat * dir, 32, 15, to, next, dir2, lat * dir2, 32, 15, junction, 11);
            void Ring(float a, float z, int dir)
            {
                float dist = ring.WrapStation((z - a) * dir);
                int samples = Mathf.CeilToInt(dist / 16);
                for (int i = 0; i <= samples; i++)
                {
                    Vector3 p = ring.AtWrapped(a + dir * dist * i / samples, out var right);
                    b.AddPoint(p + right * (lat * dir));
                }
            }
            if (line == 1)
            {
                AddStraightTurnGate(b, port, cityPort, lat, 303, true);
                b.AddRouteSpan(port, cityPort + 24, port.Distance - 1, lat, 16);
                Vector3 end = port.At(port.Distance, out var right), forward = Vector3.Cross(right, Vector3.up).normalized;
                b.AddBezier(end + right * lat, forward, end + forward * 24, -right, 12);
                b.AddBezier(end + forward * 24, -right, end - right * lat, -forward, 12, false);
                b.AddRouteSpan(port, port.Distance - 1, cityPort + 24, -lat, 16);
                AddStraightTurnGate(b, port, cityPort, -lat, 303, false);
                b.AddRouteSpan(port, cityPort - 24, 8, -lat, 16);
                AddAvenueWestboundWithGates(b, lat, false);
                b.AddRouteSpan(city, city.Distance - 8, 28, -lat, 16);
                AddEndpointUTurnGate(b, city, 26, 14, 3.5f, lat, 304, false);
            }
            else if (line == 2)
            {
                Turn(port, cityPort, 1, ring, ringPort, 1, 303);
                Ring(ringPort + 34, ringNorth - 24, 1);
                AddStraightTurnGate(b, ring, ringNorth, lat, 302, true);
                Ring(ringNorth + 24, ringWest - 34, 1);
                Turn(ring, ringWest, 1, west, 0, 1, 306);
                float cursor = 34;
                foreach (var cross in new[] { (-3320, 315), (-3150, 308), (-2660, 309), (-2440, 313) })
                {
                    float s = west.FindExactStation(Point(cross.Item1, 0));
                    b.AddRouteSpan(west, cursor, s - 24, lat, 16);
                    AddStraightTurnGate(b, west, s, lat, cross.Item2, true);
                    cursor = s + 24;
                }
                b.AddRouteSpan(west, cursor, west.Distance - 34, lat, 16);
                Turn(west, west.Distance, 1, city, 0, 1, 304);
            }
            else
            {
                Turn(port, cityPort, 1, ring, ringPort, -1, 303);
                Ring(ringPort - 34, ringAirport + 34, -1);
                Turn(ring, ringAirport, -1, airport, 0, 1, 305);
                float th = airport.Distance - 24;
                b.AddRouteSpan(airport, 34, th, lat, 16);
                AddFreeUTurn(b, airport, th, airport.Distance - 10, lat);
                b.AddRouteSpan(airport, th, 34, -lat, 16);
                Turn(airport, 0, -1, ring, ringAirport, -1, 305);
                Ring(ringAirport - 34, ringSouth + 34, -1);
                Turn(ring, ringSouth, -1, trunk, 0, 1, 301);
                b.AddRouteSpan(trunk, 34, trunkSport - 24, lat, 16);
                AddStraightTurnGate(b, trunk, trunkSport, lat, 307, true);
                b.AddRouteSpan(trunk, trunkSport + 24, trunkCity - 34, lat, 16);
                Turn(trunk, trunkCity, 1, city, 0, 1, 304);
            }
            b.AddRouteSpan(city, 34, cityIn - 2, lat, 18);
            var lane = b.Build(line switch
            {
                1 => "A01 · Phố ven vịnh – Bến phà",
                2 => "A02 · Bờ Bắc – Tây Vịnh",
                _ => "A03 · Sân bay – Bờ Nam"
            }, false, true, line == 1 ? 11.2f : 16f, 1);
            lane.serviceLine = line;
            lane.laneFromMedian = 4;
            return lane;
        }

        private static float ApronHeight(Vector3 p, Route city, Vector3 depot)
        {
            float y = city.At(city.FindStation(Point(p.x, -210)), out _).y;
            float inward = -210 - p.z - OuterLaneCenter;
            return Mathf.Lerp(y + .15f * Mathf.Clamp01(inward / 3), depot.y, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(3, 17, inward)));
        }

        private static float Project(Lane lane, Vector3 point, Vector3 direction, out float distance)
        {
            float best = float.MaxValue, station = 0;
            for (int i = 0; i < lane.points.Length; i++)
            {
                var a = lane.points[i]; var d = lane.points[(i + 1) % lane.points.Length] - a;
                float len = d.magnitude;
                if (len < .01f || Vector3.Dot(d / len, direction) < .94f) continue;
                float t = Mathf.Clamp01(Vector3.Dot(point - a, d) / (len * len));
                float err = (point - a - t * d).sqrMagnitude;
                if (err < best) { best = err; station = lane.stations[i] + t * len; }
            }
            distance = Mathf.Sqrt(best);
            return station;
        }

        private static void BakeStops(Lane lane, List<(float station, AuroraBusStop stop)> visits)
        {
            var items = lane.points.Select((p, i) => (s: lane.stations[i], p, old: i, stop: (AuroraBusStop)null)).ToList();
            foreach (var visit in visits)
                items.Add((visit.station, lane.At(visit.station, out _), -1, visit.stop));
            items.Sort((a, b) => a.s.CompareTo(b.s));
            int[] remap = new int[lane.points.Length];
            var pts = new List<Vector3>(); var stops = new List<(int index, AuroraBusStop stop)>();
            foreach (var item in items)
            {
                if (pts.Count == 0 || (pts[pts.Count - 1] - item.p).sqrMagnitude > .001f) pts.Add(item.p);
                int index = pts.Count - 1;
                if (item.old >= 0) remap[item.old] = index;
                if (item.stop) stops.Add((index, item.stop));
            }
            var gates = lane.gates.Select(g => { g.entryPoint = remap[g.entryPoint]; g.exitPoint = remap[g.exitPoint]; return g; }).ToList();
            foreach (var v in stops) gates.Add(new Gate
            {
                entryPoint = v.index,
                exitPoint = (v.index + 1) % pts.Count,
                junction = 8000 + v.index,
                signalOffset = -1,
                busStop = true,
                stop = v.stop
            });
            lane.points = pts.ToArray(); lane.gates = gates.OrderBy(g => g.entryPoint).ToArray(); lane.Measure();
        }
    }
}
