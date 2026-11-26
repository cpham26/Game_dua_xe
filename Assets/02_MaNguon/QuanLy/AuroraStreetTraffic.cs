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
            public float Length => stations[stations.Length - 1];

            public void Measure()
            {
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
                return points[lo] + tangent * (s - stations[lo]);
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
            internal int gateIndex, pendingGateUid;
            internal long ticket;
            internal bool isBus, dwelling;
            internal readonly List<ActiveReservation> reservations = new List<ActiveReservation>(3);
        }

        [SerializeField] private Lane[] lanes;
        [SerializeField] private GameObject[] vehicles, people;
        private readonly List<Actor> actors = new List<Actor>();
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
            playerBody = driver.GetComponent<Rigidbody>();
        }

        public void Configure(Lane[] paths, GameObject[] roadModels, GameObject[] pedestrianModels)
        {
            lanes = paths;
            vehicles = roadModels;
            people = pedestrianModels;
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

            foreach (Lane lane in lanes) lane.Measure();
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
            actor.body = root.AddComponent<Rigidbody>();
            actor.body.isKinematic = true;
            actor.body.useGravity = false;
            actor.body.interpolation = RigidbodyInterpolation.Interpolate;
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
            if (playerBody != null && player.gameObject.activeInHierarchy)
                gap = Mathf.Min(gap, PlayerGap(actor));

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
            Vector3 offset = playerBody.worldCenterOfMass - actor.position;
            if (offset.sqrMagnitude > 70f * 70f || Mathf.Abs(offset.y) > 4f) return float.PositiveInfinity;
            Vector3 forward = actor.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            float side = Mathf.Abs(Vector3.Dot(offset, right));
            float ahead = Vector3.Dot(offset, forward);
            float alongPlayer = Mathf.Abs(Vector3.Dot(player.transform.forward, forward));
            float crossPlayer = Mathf.Abs(Vector3.Dot(player.transform.forward, right));
            float length = 2.45f * alongPlayer + 1.05f * crossPlayer;
            float width = 1.05f * alongPlayer + 2.45f * crossPlayer;
            if (ahead < 0f || side > width + actor.halfWidth + .25f) return float.PositiveInfinity;
            return Mathf.Max(0f, ahead - length - actor.halfLength - (actor.lane.walking ? .65f : 2.1f));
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
            if (playerBody != null && player.gameObject.activeInHierarchy)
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
