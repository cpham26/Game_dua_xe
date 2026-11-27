using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;

namespace TeslaRoadster.UI
{
    // All distances are metres along closed paths. Each actor owns one persistent body for the scene lifetime.
    public sealed class AuroraStreetTraffic : MonoBehaviour
    {
        [Serializable]
        public struct Gate
        {
            public int entryPoint, exitPoint, junction;
            public int signalOffset; // -1 for an uncontrolled crossing
            public bool eastWest, turning, busStop;
        }

        [Serializable]
        public sealed class Lane
        {
            public string label;
            public Vector3[] points;
            public Gate[] gates;
            public bool walking;
            public bool highway;
            public int population;
            public float speed;
            [NonSerialized] public float[] stations;
            [NonSerialized] public int[] gateUids;
            [NonSerialized] public float[] roadHeights;
            public float Length => stations[stations.Length - 1];

            public void Measure()
            {
                roadHeights = null;
                stations = new float[points.Length + 1];
                for (int i = 0; i < points.Length; i++)
                    stations[i + 1] = stations[i] + Vector3.Distance(points[i], points[(i + 1) % points.Length]);
            }

            public Vector3 At(double distance, out Vector3 tangent)
            {
                float s = (float)(distance % Length);
                if (s < 0f) s += Length;
                int lo = 0, hi = points.Length;
                while (hi - lo > 1)
                {
                    int mid = (hi + lo) / 2;
                    if (stations[mid] <= s) lo = mid;
                    else hi = mid;
                }
                Vector3 delta = points[(lo + 1) % points.Length] - points[lo];
                float length = stations[lo + 1] - stations[lo];
                tangent = length > 1e-5f ? delta / length : Vector3.forward;
                Vector3 position = points[lo] + tangent * (s - stations[lo]);
                if (roadHeights != null)
                {
                    float sample = s * (roadHeights.Length - 1) / Length;
                    int index = Mathf.Min(Mathf.FloorToInt(sample), roadHeights.Length - 2);
                    float a = roadHeights[index], b = roadHeights[index + 1];
                    if (!float.IsNaN(a) && !float.IsNaN(b))
                    {
                        position.y = Mathf.Lerp(a, b, sample - index);
                        tangent.y = (b - a) * (roadHeights.Length - 1) / Length;
                        tangent.Normalize();
                    }
                }
                return position;
            }
        }

        private struct ActiveReservation
        {
            internal int gateUid;
            internal double releaseDistance;
        }

        private struct GateMeta
        {
            internal Lane lane;
            internal Gate gate;
            internal float halfWidth;
        }

        private sealed class Actor
        {
            internal Lane lane;
            internal Transform root;
            internal Rigidbody body;
            internal AuroraTravellerVisuals visuals;
            internal Vector3 position, forward;
            internal double distance, gateDistance;
            internal float speed, cruise, halfLength, halfWidth, dwellUntil;
            internal Vector3 probeCenter, probeHalfExtents;
            internal double obstacleStation = double.PositiveInfinity;
            internal float nextObstacleCheck, yieldUntil;
            internal int priority;
            internal int gateIndex, pendingGateUid;
            internal long ticket;
            internal bool isBus, dwelling;
            internal readonly List<ActiveReservation> reservations = new List<ActiveReservation>(3);
        }

        [SerializeField] private Lane[] lanes;
        [SerializeField] private GameObject[] vehicles, people;
        private readonly List<Actor> actors = new List<Actor>();
        private readonly HashSet<Rigidbody> actorBodies = new HashSet<Rigidbody>();
        private readonly AuroraTrafficAvoidance avoidance = new AuroraTrafficAvoidance();
        private const float CellSize = 72f;
        private readonly Dictionary<Vector2Int, List<Actor>> cells = new Dictionary<Vector2Int, List<Actor>>();
        private readonly List<Actor> neighbours = new List<Actor>();
        private Transform viewCamera;
        private GateMeta[] gateMetas = Array.Empty<GateMeta>();
        private int[][] conflictingGateUids = Array.Empty<int[]>();
        private int[] activeReservationCounts = Array.Empty<int>();
        private long nextTicket;
        private RoadsterIslandDrive player;
        private Rigidbody playerBody;
        private BoxCollider playerChassis;
        private bool raceClosed;

        public void SetRaceClosed(bool closed)
        {
            if (raceClosed == closed) return;
            raceClosed = closed;
            foreach (Actor actor in actors) actor.root.gameObject.SetActive(!closed);
        }

        public void SetPlayer(RoadsterIslandDrive driver)
        {
            player = driver;
            playerBody = driver != null ? driver.GetComponent<Rigidbody>() : null;
            playerChassis = driver != null ? driver.GetComponent<BoxCollider>() : null;
        }

        public void Configure(Lane[] paths, GameObject[] roadModels, GameObject[] pedestrianModels)
        {
            lanes = paths;
            vehicles = roadModels;
            people = pedestrianModels;
        }

        // Migrate legacy walking loops before measuring stations or spawning actors.
        public static void AlignSharedWalkingDirections(Lane[] paths)
        {
            if (paths == null) return;
            SeparateSchoolLibraryApproach(paths);
            foreach (Lane lane in paths)
            {
                if (lane == null || !lane.walking || lane.points == null || lane.points.Length < 2 ||
                    (lane.gates != null && lane.gates.Length != 0)) continue;
                bool same = false, opposite = false;
                foreach (Lane other in paths)
                {
                    if (other == null || other == lane || !other.walking || other.points == null) continue;
                    for (int i = 0; i < lane.points.Length && !(same && opposite); i++)
                    for (int j = 0; j < other.points.Length && !(same && opposite); j++)
                    {
                        int direction = SharedWalkingDirection(lane.points[i], lane.points[(i + 1) % lane.points.Length],
                            other.points[j], other.points[(j + 1) % other.points.Length]);
                        same |= direction > 0;
                        opposite |= direction < 0;
                    }
                    if (same && opposite) break;
                }
                // A mixed-direction route needs different geometry; reversing it would create another head-on segment.
                if (!opposite || same) continue;
                var reversed = (Vector3[])lane.points.Clone();
                Array.Reverse(reversed, 1, reversed.Length - 1); // Keep the lap origin and every sidewalk point.
                lane.points = reversed;
                lane.stations = null;
            }
        }

        private static int SharedWalkingDirection(Vector3 a, Vector3 aEnd, Vector3 b, Vector3 bEnd)
        {
            if (Mathf.Abs(a.y - b.y) > .20f || Mathf.Abs(aEnd.y - bEnd.y) > .20f) return 0;
            Vector2 delta = new Vector2(aEnd.x - a.x, aEnd.z - a.z);
            Vector2 other = new Vector2(bEnd.x - b.x, bEnd.z - b.z);
            float length = delta.magnitude, otherLength = other.magnitude;
            if (length < .10f || otherLength < .10f) return 0;
            Vector2 forward = delta / length;
            float alignment = Vector2.Dot(forward, other / otherLength);
            if (Mathf.Abs(alignment) < .9999f) return 0;
            Vector2 start = new Vector2(b.x - a.x, b.z - a.z);
            Vector2 end = new Vector2(bEnd.x - a.x, bEnd.z - a.z);
            if (Mathf.Abs(start.x * forward.y - start.y * forward.x) > .02f ||
                Mathf.Abs(end.x * forward.y - end.y * forward.x) > .02f) return 0;
            float from = Vector2.Dot(start, forward), to = Vector2.Dot(end, forward);
            if (Mathf.Min(length, Mathf.Max(from, to)) - Mathf.Max(0f, Mathf.Min(from, to)) < .10f) return 0;
            return alignment > 0f ? 1 : -1;
        }

        // Split the school's retraced sidewalk stubs into parallel legs with
        // rounded ends. The eastbound north leg still shares the library's
        // direction; its westbound return stays beside it on the same sidewalk.
        private static void SeparateSchoolLibraryApproach(Lane[] paths)
        {
            Lane school = null, library = null;
            foreach (Lane lane in paths)
            {
                if (lane == null || !lane.walking || lane.points == null) continue;
                if (lane.label == "Đi bộ · Cổng Trường & Vạch qua đường")
                {
                    if (school != null) return;
                    school = lane;
                }
                else if (lane.label == "Đi bộ · Thư viện & Plaza")
                {
                    if (library != null) return;
                    library = lane;
                }
            }
            if (!IsSchoolLibraryApproachCandidate(school, library)) return;

            // Keep the north return clear of the school fence at z=-478.01.
            // The 1.45 m separation clears two .60 m bodies plus predictive
            // padding; both centres stay on the original sidewalk. The south
            // stub has no fence, so retain its wider 1.70 m rounded return.
            const float radius = .85f;
            const float northOutbound = -.90f, northReturn = .55f;
            const float northRadius = (northReturn - northOutbound) * .5f;
            Vector3[] old = school.points;
            var points = new List<Vector3>(24);
            var indices = new int[old.Length];
            points.Add(old[0] + new Vector3(northRadius, 0f, northOutbound));
            void AddOriginal(int i, float dz = 0f)
            {
                indices[i] = points.Count;
                points.Add(old[i] + Vector3.forward * dz);
            }
            AddOriginal(1, northOutbound);
            for (int i = 2; i <= 6; i++) AddOriginal(i);
            AddOriginal(7, radius);
            Vector3 southTurn = old[8] - Vector3.right * radius;
            points.Add(southTurn + Vector3.forward * radius);
            for (int i = 1; i <= 4; i++)
            {
                float angle = i * Mathf.PI / 4f;
                points.Add(southTurn + new Vector3(Mathf.Sin(angle) * radius, 0f, Mathf.Cos(angle) * radius));
            }
            AddOriginal(9, -radius);
            for (int i = 10; i <= 14; i++) AddOriginal(i);
            AddOriginal(15, northReturn);
            Vector3 northTurn = old[0] + new Vector3(northRadius, 0f, (northOutbound + northReturn) * .5f);
            points.Add(northTurn + Vector3.forward * northRadius);
            for (int i = 1; i < 4; i++)
            {
                float angle = i * Mathf.PI / 4f;
                points.Add(northTurn + new Vector3(-Mathf.Sin(angle) * northRadius, 0f, Mathf.Cos(angle) * northRadius));
            }
            RemapWalkingPoints(school, points, indices);

            old = library.points;
            points = new List<Vector3>(32);
            indices = new int[old.Length];
            void AddLibrary(int i, float dx = 0f, float dz = 0f)
            {
                indices[i] = points.Count;
                points.Add(old[i] + new Vector3(dx, 0f, dz));
            }
            void AddApproach(float x, float dz)
            {
                int i = x <= old[1].x ? 0 : 1;
                Vector3 p = Vector3.Lerp(old[i], old[i + 1], (x - old[i].x) / (old[i + 1].x - old[i].x));
                p.z += dz;
                points.Add(p);
            }
            AddLibrary(0);
            // Only this short, lamp-free driveway frontage needs the offset.
            AddApproach(2868f, 0f);
            AddApproach(2874f, northOutbound);
            AddLibrary(1, dz: northOutbound);
            AddApproach(2910f, northOutbound);
            AddApproach(2916f, 0f);
            AddLibrary(2);

            // Step inland across the paved corners, around each signal pole.
            // Crossing endpoints and the entire gated crossing stay in place.
            const float inland = 2.6f;
            points.Add(new Vector3(old[3].x, old[3].y, -226f));
            // The south corners have shop fronts immediately behind them.
            // Stay beside the bookstore until its north facade is cleared.
            points.Add(new Vector3(old[3].x - 1.4f, old[3].y, -219.15f));
            AddLibrary(3, -1.4f, old[4].z - old[3].z);
            for (int i = 4; i <= 8; i++) AddLibrary(i);
            AddLibrary(9, -inland, old[8].z - old[9].z);
            points.Add(new Vector3(old[9].x - inland, old[9].y, -198f));
            points.Add(new Vector3(old[9].x, old[9].y, -194f));
            for (int i = 10; i <= 12; i++) AddLibrary(i);
            points.Add(new Vector3(old[13].x, old[13].y, -194f));
            points.Add(new Vector3(old[13].x + inland, old[13].y, -198f));
            AddLibrary(13, inland, old[14].z - old[13].z);
            for (int i = 14; i <= 18; i++) AddLibrary(i);
            AddLibrary(19, 2.2f, old[18].z - old[19].z);
            points.Add(new Vector3(old[19].x + .9f, old[19].y, -219.1f));
            points.Add(new Vector3(old[19].x, old[19].y, -226f));
            RemapWalkingPoints(library, points, indices);
        }

        private static void RemapWalkingPoints(Lane lane, List<Vector3> points, int[] indices)
        {
            lane.points = points.ToArray();
            for (int i = 0; i < lane.gates.Length; i++)
            {
                Gate gate = lane.gates[i];
                gate.entryPoint = indices[gate.entryPoint];
                gate.exitPoint = indices[gate.exitPoint];
                lane.gates[i] = gate;
            }
            lane.stations = null;
        }

        private static bool IsSchoolLibraryApproachCandidate(Lane school, Lane library)
        {
            if (school == null || library == null || school.points.Length != 16 ||
                library.points.Length != 20 || school.gates == null || school.gates.Length != 2 ||
                library.gates == null || library.gates.Length != 2) return false;
            if (school.gates[0].entryPoint != 2 || school.gates[0].exitPoint != 6 ||
                school.gates[1].entryPoint != 10 || school.gates[1].exitPoint != 14 ||
                school.gates[0].junction != 250 || school.gates[1].junction != 250) return false;
            if (library.gates[0].entryPoint != 4 || library.gates[0].exitPoint != 8 ||
                library.gates[1].entryPoint != 14 || library.gates[1].exitPoint != 18) return false;

            int last = school.points.Length - 1;
            Vector3 p0 = school.points[0], p1 = school.points[1], pLast = school.points[last];
            // Match only the original straight shared approach. The offset
            // breaks collinearity, so repeated initialization is idempotent.
            if (Mathf.Abs(p0.x - 2877f) > .10f || Mathf.Abs(p1.x - 2904.1f) > .10f ||
                Mathf.Abs(pLast.x - 2905.9f) > .10f || Mathf.Abs(p0.z + 479.35f) > .03f ||
                Mathf.Abs(p0.z - p1.z) > .03f || Mathf.Abs(pLast.z - p0.z) > .03f ||
                Mathf.Abs(p0.y - p1.y) > .20f || Mathf.Abs(pLast.y - p0.y) > .20f) return false;
            for (int i = 0; i < 3; i++)
                if (Mathf.Abs(library.points[i].z - p0.z) > .03f) return false;
            if (Mathf.Abs(library.points[0].x - 2690.65f) > .10f ||
                Mathf.Abs(library.points[1].x - 2880f) > .10f ||
                Mathf.Abs(library.points[2].x - 3069.35f) > .10f ||
                Mathf.Abs(school.points[7].z + 490.65f) > .03f ||
                Mathf.Abs(school.points[8].x - 2937f) > .10f ||
                Mathf.Abs(school.points[9].z + 490.65f) > .03f) return false;
            float[] expectedZ = { -479.35f, -479.35f, -480.4f, -481.32f, -485f, -488.68f, -489.6f, -490.65f,
                -490.65f, -490.65f, -489.6f, -488.68f, -485f, -481.32f, -480.4f, -479.35f };
            for (int i = 0; i < school.points.Length; i++)
            {
                float x = i == 0 ? 2877f : i == 8 ? 2937f : i < 8 ? 2904.1f : 2905.9f;
                if (Mathf.Abs(school.points[i].x - x) > .03f || Mathf.Abs(school.points[i].z - expectedZ[i]) > .03f)
                    return false;
            }
            float[] libraryZ = { -479.35f, -479.35f, -479.35f, -219f, -217.95f, -216.36f, -210f,
                -203.64f, -202.05f, -201f, 109.35f, 109.35f, 109.35f, -201f, -202.05f, -203.64f,
                -210f, -216.36f, -217.95f, -219f };
            for (int i = 0; i < library.points.Length; i++)
            {
                float x = i == 1 || i == 11 ? 2880f : i >= 2 && i <= 10 ? 3069.35f : 2690.65f;
                if (Mathf.Abs(library.points[i].x - x) > .03f || Mathf.Abs(library.points[i].z - libraryZ[i]) > .03f)
                    return false;
            }
            for (int j = 0; j < library.points.Length; j++)
            {
                Vector3 a = library.points[j], b = library.points[(j + 1) % library.points.Length];
                if (SharedWalkingDirection(pLast, p0, a, b) < 0 || SharedWalkingDirection(p0, p1, a, b) < 0)
                    return true;
            }
            return false;
        }

        // A repaired road mesh can have a newer grade than serialized traffic
        // points. Cache its surface once, only for highway lanes with a measured
        // mismatch. No terrain/props or per-frame physics queries affect height.
        private static void AlignHighwayGround(Lane[] paths, MeshCollider[] surfaces)
        {
            if (paths == null || surfaces == null) return;
            surfaces = Array.FindAll(surfaces, surface => surface != null && surface.enabled && !surface.isTrigger &&
                surface.gameObject.activeInHierarchy && surface.sharedMesh != null && surface.sharedMesh.name == "AsphaltMesh");
            if (surfaces.Length == 0) return;
            foreach (Lane lane in paths)
            {
                if (lane == null || lane.walking || !lane.highway || lane.stations == null || lane.roadHeights != null) continue;
                bool stale = false;
                foreach (Vector3 point in lane.points)
                    if (TryRoadHeight(point, surfaces, out float y) && Mathf.Abs(y - point.y) > .10f)
                    { stale = true; break; }
                if (!stale) continue;

                int count = Mathf.CeilToInt(lane.Length / 3f);
                var heights = new float[count + 1];
                for (int i = 0; i < count; i++)
                {
                    Vector3 point = lane.At(lane.Length * ((double)i / count), out _);
                    heights[i] = TryRoadHeight(point, surfaces, out float y) ? y : float.NaN;
                }
                heights[count] = heights[0];
                lane.roadHeights = heights;
            }
        }

        private static bool TryRoadHeight(Vector3 point, MeshCollider[] surfaces, out float height)
        {
            height = point.y;
            float closest = float.PositiveInfinity;
            var ray = new Ray(point + Vector3.up * 8f, Vector3.down);
            foreach (MeshCollider surface in surfaces)
            {
                if (surface == null || !surface.enabled || surface.isTrigger || !surface.gameObject.activeInHierarchy ||
                    surface.sharedMesh == null || surface.sharedMesh.name != "AsphaltMesh") continue;
                if (!surface.Raycast(ray, out RaycastHit hit, 16f) || hit.normal.y < .80f) continue;
                float delta = Mathf.Abs(hit.point.y - point.y);
                if (delta >= closest) continue;
                height = hit.point.y;
                closest = delta;
            }
            return !float.IsPositiveInfinity(closest);
        }

        private void Start()
        {
            if (lanes == null || lanes.Length == 0) return;
            var camera = Camera.main;
            if (camera != null) viewCamera = camera.transform;

            var highwayVehicles = new List<GameObject>();
            if (vehicles != null)
            {
                foreach (var model in vehicles)
                    if (model != null && model.name != "Bicycle" && model.name != "Scooter")
                        highwayVehicles.Add(model);
                if (highwayVehicles.Count == 0) highwayVehicles.AddRange(vehicles);
            }

            AlignSharedWalkingDirections(lanes);
            foreach (Lane lane in lanes) lane.Measure();
            AlignHighwayGround(lanes, FindObjectsByType<MeshCollider>());
            BuildGateConflictGraph();

            int urbanRoadIndex = 0, highwayRoadIndex = 0, personIndex = 0;
            foreach (Lane lane in lanes)
            {
                for (int i = 0; i < lane.population; i++)
                {
                    GameObject model;
                    if (lane.walking)
                    {
                        model = people[personIndex++ % people.Length];
                    }
                    else if (lane.highway)
                    {
                        model = highwayVehicles[highwayRoadIndex++ % highwayVehicles.Count];
                    }
                    else
                    {
                        model = vehicles[urbanRoadIndex++ % vehicles.Length];
                    }
                    // Start spread out on the closed lane, clear of junctions and existing actors.
                    double distance = lane.Length * ((i + .39) / lane.population);
                    float step = lane.walking ? 2.1f : 9.7f;
                    int attempts = Mathf.Clamp(Mathf.CeilToInt(lane.Length / step), 40, 260);
                    bool clear = ClearStart(lane, distance);
                    for (int attempt = 0; attempt < attempts && !clear; attempt++)
                    {
                        distance = (distance + step) % lane.Length;
                        clear = ClearStart(lane, distance);
                    }
                    if (!clear) throw new InvalidOperationException("No safe start on " + lane.label);
                    Spawn(lane, model, distance, i);
                }
            }
        }

        private void BuildGateConflictGraph()
        {
            var metaList = new List<GateMeta>();
            foreach (Lane lane in lanes)
            {
                if (lane.gates == null || lane.gates.Length == 0)
                {
                    lane.gateUids = Array.Empty<int>();
                    continue;
                }
                lane.gateUids = new int[lane.gates.Length];
                for (int i = 0; i < lane.gates.Length; i++)
                {
                    lane.gateUids[i] = metaList.Count;
                    metaList.Add(new GateMeta
                    {
                        lane = lane,
                        gate = lane.gates[i],
                        halfWidth = lane.walking ? .28f : (lane.highway ? 1.30f : 1.42f),
                    });
                }
            }

            gateMetas = metaList.ToArray();
            activeReservationCounts = new int[gateMetas.Length];
            var conflictLists = new List<int>[gateMetas.Length];
            for (int i = 0; i < gateMetas.Length; i++) conflictLists[i] = new List<int>();

            var byJunction = new Dictionary<int, List<int>>();
            for (int uid = 0; uid < gateMetas.Length; uid++)
            {
                if (gateMetas[uid].gate.busStop) continue;
                int jid = gateMetas[uid].gate.junction;
                if (!byJunction.TryGetValue(jid, out List<int> list))
                    byJunction[jid] = list = new List<int>();
                list.Add(uid);
            }

            foreach (List<int> group in byJunction.Values)
            {
                for (int a = 0; a < group.Count; a++)
                for (int b = a + 1; b < group.Count; b++)
                {
                    int ua = group[a], ub = group[b];
                    GateMeta ma = gateMetas[ua], mb = gateMetas[ub];
                    float minSq = PolylineMinDistanceSqXZ(
                        ma.lane, ma.gate.entryPoint, ma.gate.exitPoint,
                        mb.lane, mb.gate.entryPoint, mb.gate.exitPoint);
                    float limit = ma.halfWidth + mb.halfWidth + .60f;
                    if (minSq <= limit * limit)
                    {
                        conflictLists[ua].Add(ub);
                        conflictLists[ub].Add(ua);
                    }
                }
            }

            conflictingGateUids = new int[gateMetas.Length][];
            for (int i = 0; i < gateMetas.Length; i++)
                conflictingGateUids[i] = conflictLists[i].ToArray();
        }

        private static float PolylineMinDistanceSqXZ(Lane a, int entryA, int exitA, Lane b, int entryB, int exitB)
        {
            float best = float.PositiveInfinity;
            int nA = a.points.Length, nB = b.points.Length;
            int stepsA = ((exitA - entryA) % nA + nA) % nA;
            int stepsB = ((exitB - entryB) % nB + nB) % nB;
            if (stepsA == 0) stepsA = 1;
            if (stepsB == 0) stepsB = 1;

            int ia = entryA;
            for (int sa = 0; sa < stepsA; sa++)
            {
                int na = (ia + 1) % nA;
                Vector3 pa0 = a.points[ia], pa1 = a.points[na];
                int ib = entryB;
                for (int sb = 0; sb < stepsB; sb++)
                {
                    int nb = (ib + 1) % nB;
                    float sq = SegmentDistanceSqXZ(
                        new Vector2(pa0.x, pa0.z), new Vector2(pa1.x, pa1.z),
                        new Vector2(b.points[ib].x, b.points[ib].z), new Vector2(b.points[nb].x, b.points[nb].z));
                    if (sq < best) best = sq;
                    ib = nb;
                }
                ia = na;
            }
            return best;
        }

        private static float SegmentDistanceSqXZ(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1)
        {
            Vector2 u = a1 - a0;
            Vector2 v = b1 - b0;
            Vector2 w = a0 - b0;
            float a = Vector2.Dot(u, u);
            float b = Vector2.Dot(u, v);
            float c = Vector2.Dot(v, v);
            float d = Vector2.Dot(u, w);
            float e = Vector2.Dot(v, w);
            float denom = a * c - b * b;
            float sc, sN, sD = denom;
            float tc, tN, tD = denom;

            if (denom < 1e-6f)
            {
                sN = 0f;
                sD = 1f;
                tN = e;
                tD = c;
            }
            else
            {
                sN = b * e - c * d;
                tN = a * e - b * d;
                if (sN < 0f) { sN = 0f; tN = e; tD = c; }
                else if (sN > sD) { sN = sD; tN = e + b; tD = c; }
            }

            if (tN < 0f)
            {
                tN = 0f;
                if (-d < 0f) sN = 0f;
                else if (-d > a) sN = sD;
                else { sN = -d; sD = a; }
            }
            else if (tN > tD)
            {
                tN = tD;
                if (-d + b < 0f) sN = 0f;
                else if (-d + b > a) sN = sD;
                else { sN = -d + b; sD = a; }
            }

            sc = Mathf.Abs(sN) < 1e-6f ? 0f : sN / sD;
            tc = Mathf.Abs(tN) < 1e-6f ? 0f : tN / tD;
            Vector2 dp = w + sc * u - tc * v;
            return dp.sqrMagnitude;
        }

        private bool ClearStart(Lane lane, double distance)
        {
            if (lane.gates != null)
            {
                foreach (var gate in lane.gates)
                {
                    float entry = lane.stations[gate.entryPoint], exit = lane.stations[gate.exitPoint];
                    float span = Mathf.Repeat(exit - entry, lane.Length);
                    float pad = lane.walking ? 1.1f : (lane.highway ? 14f : 8f);
                    if (Mathf.Repeat((float)distance - entry + pad, lane.Length) < span + 2f * pad) return false;
                }
            }
            var point = lane.At(distance, out _);
            float minSq = lane.walking ? 1.96f : (lane.highway ? 256f : 182.25f);
            foreach (var actor in actors)
            {
                if (lane.walking != actor.lane.walking) continue;
                if ((actor.position - point).sqrMagnitude < minSq) return false;
            }
            return true;
        }

        private void Spawn(Lane lane, GameObject model, double distance, int index)
        {
            var root = new GameObject(model.name + " · " + lane.label + " " + (index + 1));
            root.transform.SetParent(transform, false);
            var visual = Instantiate(model, root.transform, false);
            var actor = new Actor
            {
                lane = lane,
                root = root.transform,
                distance = distance,
                isBus = model.name == "Bus",
                cruise = lane.speed * (.91f + .025f * (index % 7))
            };
            if (model.name == "Bicycle") actor.cruise = Mathf.Min(5.3f, actor.cruise);
            else if (model.name == "Scooter") actor.cruise = Mathf.Min(11.5f, actor.cruise);
            var renderers = visual.GetComponentsInChildren<Renderer>();
            var bounds = renderers[0].bounds;
            for (int j = 1; j < renderers.Length; j++) bounds.Encapsulate(renderers[j].bounds);
            actor.halfWidth = Mathf.Clamp(bounds.extents.x, .22f, 1.35f);
            actor.halfLength = lane.walking ? .24f : Mathf.Max(.65f, bounds.extents.z);
            var box = root.AddComponent<BoxCollider>();
            box.center = bounds.center - root.transform.position;
            box.size = new Vector3(actor.halfWidth * 1.90f, Mathf.Max(.4f, bounds.size.y * .96f), actor.halfLength * 1.92f);
            // Keep the probe above the supporting road/curb; preserve the model's full horizontal footprint.
            float probeBottom = Mathf.Max(.35f, box.center.y - box.size.y * .5f + .12f);
            float probeTop = Mathf.Max(probeBottom + .3f, box.center.y + box.size.y * .5f);
            actor.probeCenter = new Vector3(box.center.x, (probeBottom + probeTop) * .5f, box.center.z);
            actor.probeHalfExtents = new Vector3(actor.halfWidth + .08f, (probeTop - probeBottom) * .5f, actor.halfLength + .08f);
            actor.priority = actors.Count;
            actor.nextObstacleCheck = Time.time + (actor.priority % 10) * .02f;
            actor.body = root.AddComponent<Rigidbody>();
            actor.body.isKinematic = true;
            actor.body.useGravity = false;
            actor.body.interpolation = RigidbodyInterpolation.Interpolate;
            actorBodies.Add(actor.body);
            actor.visuals = new AuroraTravellerVisuals(root.transform, visual.transform, lane.walking);
            actor.position = lane.At(distance, out actor.forward);
            actor.root.SetPositionAndRotation(actor.position, Quaternion.LookRotation(actor.forward));
            actor.body.position = actor.position;
            actor.body.rotation = actor.root.rotation;
            if (lane.gates != null && lane.gates.Length != 0)
            {
                while (actor.gateIndex < lane.gates.Length && lane.stations[lane.gates[actor.gateIndex].entryPoint] <= distance)
                    actor.gateIndex++;
                if (actor.gateIndex == lane.gates.Length) actor.gateIndex = 0;
                actor.gateDistance = lane.stations[lane.gates[actor.gateIndex].entryPoint];
                if (actor.gateDistance <= distance) actor.gateDistance += lane.Length;
            }
            root.SetActive(!raceClosed);
            actors.Add(actor);
            AddToCell(CellAt(actor.position), actor);
        }

        private static Vector2Int CellAt(Vector3 p) =>
            new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));

        private void AddToCell(Vector2Int cell, Actor actor)
        {
            if (!cells.TryGetValue(cell, out var occupants)) cells.Add(cell, occupants = new List<Actor>());
            occupants.Add(actor);
        }

        private List<Actor> Nearby(Vector3 position, float radius)
        {
            neighbours.Clear();
            var min = CellAt(position - new Vector3(radius, 0f, radius));
            var max = CellAt(position + new Vector3(radius, 0f, radius));
            for (int x = min.x; x <= max.x; x++)
            for (int z = min.y; z <= max.y; z++)
                if (cells.TryGetValue(new Vector2Int(x, z), out var occupants)) neighbours.AddRange(occupants);
            return neighbours;
        }

        private void FixedUpdate()
        {
            if (raceClosed || actors.Count == 0) return;
            float dt = Time.fixedDeltaTime;
            foreach (var actor in actors)
            {
                for (int r = actor.reservations.Count - 1; r >= 0; r--)
                {
                    ActiveReservation res = actor.reservations[r];
                    if (actor.distance >= res.releaseDistance)
                    {
                        activeReservationCounts[res.gateUid] = Mathf.Max(0, activeReservationCounts[res.gateUid] - 1);
                        actor.reservations.RemoveAt(r);
                    }
                }
            }
            // Queue tickets from the same snapshot before evaluating intersection priority.
            foreach (var actor in actors)
            {
                if (actor.lane.gates == null || actor.lane.gates.Length == 0 || actor.ticket != 0) continue;
                float requestWindow = actor.lane.walking ? 3.0f : (actor.lane.highway ? 42f : 16f);
                if (actor.gateDistance - actor.distance - actor.halfLength < requestWindow)
                {
                    actor.pendingGateUid = actor.lane.gateUids[actor.gateIndex];
                    actor.ticket = ++nextTicket;
                }
            }
            foreach (var actor in actors) Advance(actor, dt);
        }

        private void Advance(Actor actor, float dt)
        {
            float gap = float.PositiveInfinity;
            float target = actor.cruise;
            bool walking = actor.lane.walking;
            float deceleration = walking ? 3f : 4.5f;
            if (actor.lane.gates != null && actor.lane.gates.Length != 0)
            {
                Gate gate = actor.lane.gates[actor.gateIndex];
                int gateUid = actor.lane.gateUids[actor.gateIndex];
                float toLine = (float)(actor.gateDistance - actor.distance) - actor.halfLength - .22f;
                if (gate.busStop)
                {
                    if (!actor.isBus) NextGate(actor);
                    else if (actor.dwelling && Time.time >= actor.dwellUntil)
                    {
                        actor.dwelling = false;
                        NextGate(actor);
                    }
                    else
                    {
                        gap = Mathf.Max(0f, toLine);
                        if (toLine < .18f && !actor.dwelling)
                        {
                            actor.dwellUntil = Time.time + 5f;
                            actor.dwelling = true;
                        }
                    }
                }
                else
                {
                    if (gate.turning && toLine < 20f) target = Mathf.Min(target, actor.lane.highway ? 8.5f : 5.4f);
                    float reserveWindow = walking ? 2.2f : (actor.lane.highway ? 34f : 12f);
                    if (toLine < reserveWindow && !AlreadyHoldsGate(actor, gateUid) && CanEnter(actor, gate, gateUid, toLine))
                    {
                        activeReservationCounts[gateUid]++;
                        float span = Mathf.Repeat(actor.lane.stations[gate.exitPoint] - actor.lane.stations[gate.entryPoint], actor.lane.Length);
                        actor.reservations.Add(new ActiveReservation
                        {
                            gateUid = gateUid,
                            releaseDistance = actor.gateDistance + span + actor.halfLength + .45f
                        });
                        NextGate(actor);
                    }
                    else
                    {
                        gap = Mathf.Max(0f, toLine);
                    }
                }
            }
            if (actor.reservations.Count != 0 && !walking)
            {
                bool inTurningGate = false;
                for (int r = 0; r < actor.reservations.Count; r++)
                    if (gateMetas[actor.reservations[r].gateUid].gate.turning) { inTurningGate = true; break; }
                target = Mathf.Min(target, inTurningGate ? 6.8f : (actor.lane.highway ? 18.5f : 8.5f));
            }

            // Longitudinal car-following AND cross-modal yield to pedestrians already on roadway.
            foreach (var other in Nearby(actor.position, CellSize))
            {
                if (other == actor) continue;
                Vector3 offset = other.position - actor.position;
                if (offset.sqrMagnitude > 72f * 72f || Mathf.Abs(offset.y) > 3.5f) continue;

                // Exact station gaps also work on bends and across the closed-lane seam.
                if (other.lane == actor.lane)
                {
                    float alongLane = Mathf.Repeat((float)((other.distance - actor.distance) % actor.lane.Length), actor.lane.Length);
                    float laneSpace = alongLane - actor.halfLength - other.halfLength - (walking ? .35f : 2.1f);
                    gap = Mathf.Min(gap, Mathf.Max(0f, laneSpace));
                    if (laneSpace < actor.speed * .95f) target = Mathf.Min(target, other.speed);
                    continue;
                }

                // Reservation holders keep priority. Physical occupancy remains a stop condition for everyone.
                bool onRoad = !other.lane.walking || walking || other.position.y < actor.position.y + .095f;
                if (onRoad)
                    gap = Mathf.Min(gap, RouteObstacleGap(actor, other.position, other.forward, other.halfLength,
                        other.halfWidth, other.forward * other.speed, ShouldYieldTo(actor, other)));

                if (walking != other.lane.walking)
                {
                    if (!walking && other.lane.walking)
                    {
                        // Vehicle safety net: yield to pedestrians currently crossing on roadway ahead.
                        float aheadPed = Vector3.Dot(offset, actor.forward);
                        if (aheadPed <= 0f || aheadPed > 24f) continue;
                        float lateralPed = Mathf.Abs(offset.x * actor.forward.z - offset.z * actor.forward.x);
                        if (lateralPed >= actor.halfWidth + other.halfWidth + .75f) continue;
                        bool onAsphalt = other.position.y < actor.position.y + .095f;
                        if (!onAsphalt) continue;
                        float safeSpace = Mathf.Max(0f, aheadPed - actor.halfLength - other.halfWidth - 1.6f);
                        gap = Mathf.Min(gap, safeSpace);
                    }
                    continue;
                }

                if (Vector3.Dot(actor.forward, other.forward) < .45f) continue;
                float longitudinal = Vector3.Dot(offset, actor.forward);
                float lateral = Mathf.Abs(offset.x * actor.forward.z - offset.z * actor.forward.x);
                if (longitudinal <= 0f || lateral >= actor.halfWidth + other.halfWidth + .12f) continue;
                float space = longitudinal - actor.halfLength - other.halfLength - (walking ? .35f : 2.1f);
                gap = Mathf.Min(gap, Mathf.Max(0f, space));
                if (space < actor.speed * .95f) target = Mathf.Min(target, other.speed);
            }
            if (player != null && playerBody != null && player.gameObject.activeInHierarchy)
                gap = Mathf.Min(gap, PlayerGap(actor));

            if (Time.time >= actor.nextObstacleCheck)
            {
                actor.nextObstacleCheck = Time.time + .20f;
                actor.obstacleStation = actor.distance + StaticObstacleGap(actor);
            }
            float obstacleGap = Mathf.Max(0f, (float)(actor.obstacleStation - actor.distance));
            gap = Mathf.Min(gap, obstacleGap);
            if (obstacleGap < .05f) actor.yieldUntil = Time.time + .25f;
            if (Time.time < actor.yieldUntil) gap = 0f;

            target = Mathf.Min(target, Mathf.Sqrt(2f * deceleration * gap));
            actor.speed = Mathf.MoveTowards(actor.speed, target, (target < actor.speed ? deceleration : walking ? 1.5f : 2.5f) * dt);
            float step = Mathf.Min(actor.speed * dt, gap);
            actor.speed = dt > 1e-5f ? step / dt : 0f;
            bool animate = viewCamera == null || (viewCamera.position - actor.position).sqrMagnitude < 180f * 180f;
            if (animate) actor.visuals.Step(step, actor.speed, dt);
            if (step <= 0f) return;
            var oldCell = CellAt(actor.position);
            actor.distance += step;
            actor.position = actor.lane.At(actor.distance, out var tangent);
            var newCell = CellAt(actor.position);
            if (oldCell != newCell)
            {
                cells[oldCell].Remove(actor);
                AddToCell(newCell, actor);
            }
            // Sample both sides so heading changes smoothly, including across the lap seam.
            float look = walking ? .35f : Mathf.Clamp(actor.halfLength * .55f, .7f, 2.2f);
            var heading = actor.lane.At(actor.distance + look, out _) - actor.lane.At(actor.distance - look, out _);
            actor.forward = heading.sqrMagnitude > .0001f ? heading.normalized : tangent;
            actor.body.MovePosition(actor.position);
            actor.body.MoveRotation(Quaternion.LookRotation(actor.forward));
        }

        private static bool AlreadyHoldsGate(Actor actor, int gateUid)
        {
            for (int i = 0; i < actor.reservations.Count; i++)
                if (actor.reservations[i].gateUid == gateUid) return true;
            return false;
        }

        private bool HasConflictingReservation(int gateUid)
        {
            int[] conflicts = conflictingGateUids[gateUid];
            for (int i = 0; i < conflicts.Length; i++)
                if (activeReservationCounts[conflicts[i]] > 0) return true;
            return false;
        }

        private float PlayerGap(Actor actor)
        {
            Vector3 center = playerChassis != null ? playerChassis.transform.TransformPoint(playerChassis.center) : playerBody.worldCenterOfMass;
            Vector3 size = playerChassis != null ? Vector3.Scale(playerChassis.size, playerChassis.transform.lossyScale) * .5f : new Vector3(1.05f, .8f, 2.45f);
            return RouteObstacleGap(actor, center, player.transform.forward, Mathf.Abs(size.z), Mathf.Abs(size.x), playerBody.linearVelocity, true);
        }

        private static bool ShouldYieldTo(Actor actor, Actor other)
        {
            if (actor.lane.walking != other.lane.walking) return other.lane.walking;
            if ((actor.reservations.Count != 0) != (other.reservations.Count != 0)) return other.reservations.Count != 0;
            if (actor.ticket != 0 && other.ticket != 0) return other.ticket < actor.ticket;
            return other.priority < actor.priority;
        }

        private static float LookAhead(Actor actor) =>
            Mathf.Clamp(Mathf.Max(actor.speed, actor.cruise) * Mathf.Max(actor.speed, actor.cruise) /
                (actor.lane.walking ? 6f : 9f) + Mathf.Max(actor.speed, actor.cruise) * .5f + 6f, 6f, 72f);

        private static float RouteObstacleGap(Actor actor, Vector3 obstacle, Vector3 obstacleForward,
            float halfLength, float halfWidth, Vector3 velocity, bool predict)
        {
            float range = LookAhead(actor);
            if (!predict) range = Mathf.Min(range, actor.lane.walking ? .75f : 4f);
            float reach = range + actor.halfLength + halfLength + (predict ? velocity.magnitude * 2.2f : 0f);
            if ((obstacle - actor.position).sqrMagnitude > reach * reach || Mathf.Abs(obstacle.y - actor.position.y) > 3.5f)
                return float.PositiveInfinity;
            float comfort = actor.lane.walking ? .4f : 1.5f;
            float segmentLength = actor.lane.walking ? .75f : 3f;
            float predictionSpeed = Mathf.Max(.5f, actor.speed);
            float gap = float.PositiveInfinity;
            Vector3 start = actor.position;
            for (float travelled = 0f; travelled < range; travelled += segmentLength)
            {
                float next = Mathf.Min(range, travelled + segmentLength);
                Vector3 end = actor.lane.At(actor.distance + next, out _);
                float local = AuroraTrafficAvoidance.FootprintGap(start, end, actor.halfLength + .08f, actor.halfWidth + .08f,
                    obstacle, obstacleForward, halfLength, halfWidth, Vector3.zero);
                gap = Mathf.Min(gap, travelled + local);
                float time = travelled / predictionSpeed;
                if (predict && time < 2.2f && velocity.sqrMagnitude > .01f)
                {
                    float duration = Mathf.Min((next - travelled) / predictionSpeed, 2.2f - time);
                    Vector3 predictedEnd = Vector3.Lerp(start, end, duration * predictionSpeed / (next - travelled));
                    local = AuroraTrafficAvoidance.FootprintGap(start, predictedEnd, actor.halfLength + .15f, actor.halfWidth + .15f,
                        obstacle + velocity * time, obstacleForward, halfLength, halfWidth, velocity * duration);
                    gap = Mathf.Min(gap, travelled + local);
                }
                if (gap <= next) break;
                start = end;
            }
            return Mathf.Max(0f, gap - comfort);
        }

        private float StaticObstacleGap(Actor actor)
        {
            float range = LookAhead(actor);
            Vector3 start = actor.position;
            float spacing = actor.lane.walking ? 2f : 8f;
            for (float travelled = 0f; travelled < range; travelled += spacing)
            {
                float next = Mathf.Min(range, travelled + spacing);
                Vector3 end = actor.lane.At(actor.distance + next, out _);
                Vector3 direction = end - start;
                Quaternion rotation = Quaternion.LookRotation(direction.sqrMagnitude > .0001f ? direction : actor.forward);
                float local = avoidance.ObstacleGap(actor.root, start + rotation * actor.probeCenter,
                    actor.probeHalfExtents, rotation, direction, actorBodies, playerBody);
                if (!float.IsPositiveInfinity(local)) return Mathf.Max(0f, travelled + local - (actor.lane.walking ? .4f : 1.5f));
                start = end;
            }
            return float.PositiveInfinity;
        }

        private bool CanEnter(Actor actor, Gate gate, int gateUid, float toLine)
        {
            if (HasConflictingReservation(gateUid) || !CanProceedOnSignal(actor, gate, toLine)) return false;

            int[] conflicts = conflictingGateUids[gateUid];
            if (conflicts.Length > 0)
            {
                foreach (var other in actors)
                {
                    if (other == actor || other.ticket == 0 || other.ticket >= actor.ticket) continue;
                    bool isConflicting = false;
                    for (int i = 0; i < conflicts.Length; i++)
                        if (conflicts[i] == other.pendingGateUid) { isConflicting = true; break; }
                    if (!isConflicting) continue;

                    Gate next = other.lane.gates[other.gateIndex];
                    float otherToLine = (float)(other.gateDistance - other.distance) - other.halfLength - .22f;
                    float otherWindow = other.lane.walking ? 1.8f : (other.lane.highway ? 20f : 7f);
                    if (otherToLine <= otherWindow && CanProceedOnSignal(other, next, otherToLine) && HasExitSpace(other, next))
                        return false;
                }
            }
            return HasExitSpace(actor, gate);
        }

        private bool HasExitSpace(Actor actor, Gate gate)
        {
            Vector3 exit = actor.lane.points[gate.exitPoint];
            Vector3 start = actor.lane.points[gate.entryPoint];
            if (player != null && playerBody != null && player.gameObject.activeInHierarchy)
            {
                Vector3 p = playerBody.position, v = playerBody.linearVelocity;
                Vector3 span = exit - start;
                float t = Mathf.Clamp01(Vector3.Dot(p - start, span) / Mathf.Max(.1f, span.sqrMagnitude));
                Vector3 near = start + t * span;
                if ((near - p).sqrMagnitude < 12.25f) return false;
                float future = Mathf.Clamp(Vector3.Dot(near - p, v) / Mathf.Max(1f, v.sqrMagnitude), 0f, 2.2f);
                if ((p + v * future - near).sqrMagnitude < 12.25f) return false;
            }
            if (actor.lane.walking) return true;
            Vector3 direction = (actor.lane.points[(gate.exitPoint + 1) % actor.lane.points.Length] - exit);
            direction = direction.sqrMagnitude > 1e-5f ? direction.normalized : actor.forward;
            foreach (var other in Nearby(exit, 22f))
            {
                if (other == actor || other.lane.walking || Vector3.Dot(other.forward, direction) < .5f) continue;
                Vector3 delta = other.position - exit;
                if (delta.sqrMagnitude > 22f * 22f) continue;
                float ahead = Vector3.Dot(delta, direction);
                float side = Mathf.Abs(delta.x * direction.z - delta.z * direction.x);
                if (side < actor.halfWidth + other.halfWidth && ahead >= 0f && ahead < actor.halfLength * 2f + other.halfLength + 2.2f)
                    return false;
            }
            return true;
        }

        private static bool CanProceedOnSignal(Actor actor, Gate gate, float toLine)
        {
            if (gate.signalOffset < 0) return true;
            int colour = AuroraTrafficSignal.ColourAt(gate.eastWest, gate.signalOffset, Time.timeSinceLevelLoad);
            if (colour == 2) return true;
            // Allow an approaching vehicle already committing inside 1.8m at >4.5 m/s to clear Amber cleanly.
            return colour == 1 && !actor.lane.walking && toLine < 1.8f && actor.speed > 4.5f;
        }

        private static void NextGate(Actor actor)
        {
            actor.ticket = 0;
            actor.pendingGateUid = -1;
            var gates = actor.lane.gates;
            int prior = actor.gateIndex;
            actor.gateIndex = (prior + 1) % gates.Length;
            float delta = actor.lane.stations[gates[actor.gateIndex].entryPoint] - actor.lane.stations[gates[prior].entryPoint];
            actor.gateDistance += delta > 0f ? delta : delta + actor.lane.Length;
        }
    }
}
