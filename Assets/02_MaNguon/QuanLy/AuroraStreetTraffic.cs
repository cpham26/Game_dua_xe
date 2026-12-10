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
            public AuroraBusStop stop;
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
            public int serviceLine;
            public int laneFromMedian; // One-based; zero for legacy/unclassified routes.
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

        private enum PedestrianPersonality
        {
            Relaxed,
            Commuter,
            Cautious,
            Friendly,
            Jogger,
            Tourist
        }

        private enum DriverPersonality
        {
            Cautious,
            Normal,
            Assertive
        }

        private sealed class Actor
        {
            internal Lane lane;
            internal Transform root;
            internal Transform visualRoot;
            internal Rigidbody body;
            internal AuroraTravellerVisuals visuals;
            internal AuroraTrafficDriver trafficDriver;
            internal Vector3 position, forward;
            internal double distance, gateDistance;
            internal float speed, cruise, halfLength, halfWidth, dwellUntil;
            internal Vector3 probeCenter, probeHalfExtents;
            internal double obstacleStation = double.PositiveInfinity;
            internal float nextObstacleCheck, yieldUntil;
            internal int priority;
            internal int densityTier;
            internal int gateIndex, pendingGateUid;
            internal long ticket;
            internal bool isBus, isEmergency, dwelling, readyForGate;
            internal float accelRate = 2.5f, comfortBrake = 4.5f, timeHeadway = 1.15f;
            internal float startDelay;
            internal float laneChangeStartOffset, laneChangeElapsed, laneChangeDuration;
            internal float laneChangeLength;
            internal float laneChangeDelay;
            internal int laneChangeSide;
            internal Lane returnLane;
            internal string modelName;
            internal Lane indicatedLane;
            internal float indicateSince, indicationExpiry;
            internal int indicatedSide;
            internal AuroraBusBoarding busService;
            internal PedestrianPersonality pedPersonality;
            internal DriverPersonality driverPersonality;
            internal float hornPitch = 1f;
            internal float panicJogUntil, waveUntil, startleUntil, scenicPauseUntil, scenicPauseCooldown;
            internal float blockedByPlayerTime, nextHornTime, highBeamFlashUntil;
            internal float scanPhase, driftPhase;
            internal Vector3 lastRenderedPosition;
            internal float lookYaw, lookPitch, visualLateralShift;
            internal bool posing, shieldRain, waving, startled, holdUmbrella, holdPhone, photoTaking;
            internal float visualStepAccum, lastAccelMs2;
            internal bool lastBraking;
            internal int lastTurnSignal;
            internal MeshRenderer emergencyBeaconL, emergencyBeaconR;
            internal bool emergencyBeaconLitL, emergencyBeaconLitR;
            internal readonly List<ActiveReservation> reservations = new List<ActiveReservation>(3);
        }

        private struct AdjacentTarget
        {
            internal Lane lane;
            internal float station;
            internal float lateral;
        }

        private sealed class LaneAdjacency
        {
            internal float step;
            internal AdjacentTarget[] left;
            internal AdjacentTarget[] right;
        }

        private struct VehicleProfile
        {
            internal float cruiseMultiplier;
            internal float accel;
            internal float brake;
            internal float headway;
        }

        [SerializeField] private Lane[] lanes;
        [SerializeField] private GameObject[] vehicles, people;
        private readonly List<Actor> actors = new List<Actor>();
        private readonly List<Actor> dormantVehicles = new List<Actor>();
        private readonly HashSet<Rigidbody> actorBodies = new HashSet<Rigidbody>();
        private readonly AuroraTrafficAvoidance avoidance = new AuroraTrafficAvoidance();
        private const float CellSize = 72f;
        private const float AdjacencySampleStep = 6f;
        private const float LaneChangeDuration = 1.8f;
        private const float VehicleStandstillGap = 2.1f;
        private const float MaxObstacleLookAhead = 72f;
        private const float WalkingObstacleSegment = .75f;
        private const float VehicleObstacleSegment = 3f;
        private readonly Dictionary<Vector2Int, List<Actor>> cells = new Dictionary<Vector2Int, List<Actor>>();
        private readonly List<Actor> neighbours = new List<Actor>();
        private readonly Dictionary<int, List<Actor>> junctionWaiters = new Dictionary<int, List<Actor>>();
        private readonly Dictionary<Lane, LaneAdjacency> laneAdjacencies = new Dictionary<Lane, LaneAdjacency>();
        // An actor checks several obstacles against the same path before committing its move.
        private readonly Vector3[] obstacleRouteSamples = new Vector3[(int)(MaxObstacleLookAhead / WalkingObstacleSegment)];
        private int obstacleRouteSampleCount;
        private Transform viewCamera;
        private GateMeta[] gateMetas = Array.Empty<GateMeta>();
        private sbyte[] gateTurnSigns = Array.Empty<sbyte>();
        private int[][] conflictingGateUids = Array.Empty<int[]>();
        private int[] activeReservationCounts = Array.Empty<int>();
        private long nextTicket;
        private RoadsterIslandDrive player;
        private Rigidbody playerBody;
        private BoxCollider playerChassis;
        private CharacterController footPlayer;
        private bool footPlayerPresent;
        private Vector3 footPosition, footVelocity, footForward;
        private int appliedPedestrianDensity = -1;
        private int appliedTrafficDensity = -1;
        private int simTickCounter;
        private bool junctionWaitersActive;
        private List<GameObject> activePeoplePool;
        private List<GameObject> activeVehiclePool;
        private List<GameObject> cachedHighwayVehicles;
        private Material emergencyRedMat, emergencyBlueMat;
        private Mesh sharedBeaconCube;
        private bool raceClosed;
        private bool laneAdjacencyBuilt;
        private float signalTime;
        private float trafficClock;

        internal static AuroraStreetTraffic Current { get; private set; }
        internal IReadOnlyList<GameObject> SharedPeoplePool => GetActivePeoplePool();
#if UNITY_EDITOR
        public Lane[] BakedLanes => lanes;
        public void SetBakedLanes(Lane[] value) => lanes = value;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null;
        }

        private Vector3 lastPlayerHornPos;
        private Vector3 lastPlayerHornForward = Vector3.forward;
        private float lastPlayerHornTime = -99f;
        private float globalNpcHornCooldown;

        internal void NotifyPlayerHorn(Vector3 position, Vector3 forward)
        {
            lastPlayerHornPos = position;
            lastPlayerHornForward = forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
            lastPlayerHornTime = Time.time;
        }

        private const int NpcHeadlightPoolSize = 6;
        private const int NpcHeadlightShadowCount = 2;
        private const float NpcHeadlightMaxDistance = 85f;
        private Transform npcHeadlightRoot;
        private Light[] npcHeadlightPool;
        private readonly Actor[] nearestHeadlightActors = new Actor[NpcHeadlightPoolSize];
        private readonly float[] nearestHeadlightDistSq = new float[NpcHeadlightPoolSize];

        public void SetRaceClosed(bool closed)
        {
            if (raceClosed == closed) return;
            raceClosed = closed;
            foreach (Actor actor in actors)
                actor.root.gameObject.SetActive(!closed);
        }

        public void SetPlayer(RoadsterIslandDrive driver)
        {
            player = driver;
            playerBody = driver != null ? driver.GetComponent<Rigidbody>() : null;
            playerChassis = driver != null ? driver.GetComponent<BoxCollider>() : null;
        }

        internal void SetFootPlayer(CharacterController walker) => footPlayer = walker;

        public void Configure(Lane[] paths, GameObject[] roadModels, GameObject[] pedestrianModels)
        {
            lanes = paths;
            vehicles = roadModels;
            people = pedestrianModels;
            activePeoplePool = null;
            activeVehiclePool = null;
            laneAdjacencyBuilt = false;
            laneAdjacencies.Clear();
        }

        private List<GameObject> GetActiveVehiclePool()
        {
            if (activeVehiclePool != null) return activeVehiclePool;
            activeVehiclePool = new List<GameObject>();
            bool hasShippedFleet = false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (vehicles != null)
            {
                foreach (GameObject v in vehicles)
                {
                    if (v == null) continue;
                    activeVehiclePool.Add(v);
                    seen.Add(v.name);
                    if (v.name == "Sedan" || v.name == "Taxi" || v.name == "Suv")
                        hasShippedFleet = true;
                }
                if (hasShippedFleet)
                {
                    GameObject[] extended = Resources.LoadAll<GameObject>("AuroraTraffic");
                    Array.Sort(extended, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
                    foreach (GameObject v in extended)
                    {
                        if (v == null) continue;
                        if (v.name == "Ferry" || v.name == "FishingBoat" || v.name == "Helicopter") continue;
                        if (seen.Add(v.name))
                            activeVehiclePool.Add(v);
                    }
                }
            }
            return activeVehiclePool;
        }

        private static readonly string[] UrbanTrafficSchedule =
        {
            "Sedan", "Scooter", "Hatchback", "Taxi", "Suv", "Coupe",
            "Motorcycle", "Pickup", "Minivan", "Hatchback", "Scooter", "Sedan",
            "DeliveryVan", "Convertible", "Bicycle", "Taxi", "PoliceCar", "Suv",
            "Bus", "Motorcycle", "Sedan", "Hatchback", "Ambulance", "Pickup",
            "Truck", "Supercar", "FireEngine", "Minivan", "Bicycle", "Coupe"
        };

        private static readonly string[] HighwayTrafficSchedule =
        {
            "Sedan", "Suv", "Hatchback", "Pickup", "Minivan", "Coupe",
            "DeliveryVan", "Truck", "Convertible", "Taxi", "Sedan", "Motorcycle",
            "Supercar", "Suv", "Bus", "Pickup", "PoliceCar", "Hatchback",
            "Sedan", "Ambulance", "Truck", "Coupe", "FireEngine", "Minivan"
        };

        private static GameObject PickTrafficModel(List<GameObject> pool, int index, bool highway)
        {
            if (pool == null || pool.Count == 0) return null;
            if (pool.Count >= 12)
            {
                string[] schedule = highway ? HighwayTrafficSchedule : UrbanTrafficSchedule;
                string desired = schedule[Mathf.Abs(index) % schedule.Length];
                for (int i = 0; i < pool.Count; i++)
                {
                    if (pool[i] != null && pool[i].name == desired)
                        return pool[i];
                }
            }
            return pool[Mathf.Abs(index) % pool.Count];
        }

        private static bool Permitted(string model, Lane lane)
        {
            if (model == "Bus") return lane.serviceLine > 0;
            if (lane.serviceLine > 0) return false;
            if (lane.laneFromMedian == 0) return true;
            if (model == "Bicycle") return !lane.highway && lane.laneFromMedian == 4;
            if (model == "Scooter" || model == "Motorcycle") return lane.laneFromMedian >= 3;
            if (model == "Truck" || model == "DeliveryVan") return lane.laneFromMedian >= 2;
            return true;
        }

        private static GameObject PickLaneVehicle(List<GameObject> pool, int index, Lane lane)
        {
            if (lane.serviceLine > 0) return pool.Find(m => m && m.name == "Bus");
            var pick = PickTrafficModel(pool,index,lane.highway);
            if (!pick || Permitted(pick.name,lane)) return pick;
            for (int i=0;i<pool.Count;i++)
            {
                var candidate = pool[(index+i)%pool.Count];
                if (candidate && Permitted(candidate.name,lane)) return candidate;
            }
            return null;
        }

        private List<GameObject> GetActivePeoplePool()
        {
            if (activePeoplePool != null) return activePeoplePool;
            activePeoplePool = new List<GameObject>();
            bool hasShippedResidents = false;
            if (people != null)
            {
                var seenPeople = new HashSet<string>(StringComparer.Ordinal);
                foreach (GameObject person in people)
                {
                    if (person == null) continue;
                    activePeoplePool.Add(person);
                    seenPeople.Add(person.name);
                    if (person.name == "NPC_Duy" || person.name == "NPC_Lan" || person.name == "NPC_Khoa")
                        hasShippedResidents = true;
                }
                if (hasShippedResidents)
                {
                    GameObject[] extended = Resources.LoadAll<GameObject>("AuroraStreetNPCs");
                    Array.Sort(extended, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
                    foreach (GameObject person in extended)
                    {
                        if (person != null && seenPeople.Add(person.name))
                            activePeoplePool.Add(person);
                    }
                }
            }
            return activePeoplePool;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            AuroraGameSettings.Changed -= RefreshDensitySettings;
            foreach (Actor actor in actors)
            {
                actor.trafficDriver?.Dispose();
                actor.trafficDriver = null;
                actor.visuals?.Dispose();
                actor.visuals = null;
            }
            foreach (Actor actor in dormantVehicles)
            {
                actor.trafficDriver?.Dispose();
                actor.trafficDriver = null;
                actor.visuals?.Dispose();
                actor.visuals = null;
            }
            actors.Clear();
            dormantVehicles.Clear();
            actorBodies.Clear();
            cells.Clear();
            junctionWaiters.Clear();
            laneAdjacencies.Clear();
            neighbours.Clear();
            if (npcHeadlightRoot != null)
            {
                RoadsterQuickSetup.SafeDestroy(npcHeadlightRoot.gameObject);
                npcHeadlightRoot = null;
            }
            npcHeadlightPool = null;
            if (emergencyRedMat != null) { RoadsterQuickSetup.SafeDestroy(emergencyRedMat); emergencyRedMat = null; }
            if (emergencyBlueMat != null) { RoadsterQuickSetup.SafeDestroy(emergencyBlueMat); emergencyBlueMat = null; }
            sharedBeaconCube = null;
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
            float southShift = old[4].z + 217.95f;
            float northShift = old[8].z + 202.05f;
            points.Add(new Vector3(old[3].x, old[3].y, -226f + southShift));
            // The south corners have shop fronts immediately behind them.
            // Stay beside the bookstore until its north facade is cleared.
            points.Add(new Vector3(old[3].x - 1.4f, old[3].y, -219.15f + southShift));
            AddLibrary(3, -1.4f, old[4].z - old[3].z);
            for (int i = 4; i <= 8; i++) AddLibrary(i);
            AddLibrary(9, -inland, old[8].z - old[9].z);
            points.Add(new Vector3(old[9].x - inland, old[9].y, -198f + northShift));
            points.Add(new Vector3(old[9].x, old[9].y, -194f + northShift));
            for (int i = 10; i <= 12; i++) AddLibrary(i);
            points.Add(new Vector3(old[13].x, old[13].y, -194f + northShift));
            points.Add(new Vector3(old[13].x + inland, old[13].y, -198f + northShift));
            AddLibrary(13, inland, old[14].z - old[13].z);
            for (int i = 14; i <= 18; i++) AddLibrary(i);
            AddLibrary(19, 2.2f, old[18].z - old[19].z);
            points.Add(new Vector3(old[19].x + .9f, old[19].y, -219.1f + southShift));
            points.Add(new Vector3(old[19].x, old[19].y, -226f + southShift));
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
            float south = library.points[4].z, north = library.points[8].z;
            const float avenueCenter = -210f;
            if (south > -217.9f || south < -227f || Mathf.Abs((south + north) * .5f - avenueCenter) > .03f) return false;
            float southRamp = Mathf.Lerp(south, north, .10f), northRamp = Mathf.Lerp(south, north, .90f);
            float[] libraryZ = { -479.35f, -479.35f, -479.35f, south - 1.05f, south, southRamp, avenueCenter,
                northRamp, north, north + 1.05f, 109.35f, 109.35f, 109.35f, north + 1.05f, north, northRamp,
                avenueCenter, southRamp, south, south - 1.05f };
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

        private static bool IsRoadSurfaceMesh(MeshCollider surface) =>
            surface != null && surface.enabled && !surface.isTrigger &&
            surface.gameObject.activeInHierarchy && surface.sharedMesh != null &&
            (surface.sharedMesh.name == "AsphaltMesh" || surface.sharedMesh.name == "AirportAccessMesh");

        // A repaired road mesh can have a newer grade than serialized traffic
        // points. Cache its surface once, only for highway lanes with a measured
        // mismatch. No terrain/props or per-frame physics queries affect height.
        private static void AlignHighwayGround(Lane[] paths, MeshCollider[] surfaces)
        {
            if (paths == null || surfaces == null) return;
            surfaces = Array.FindAll(surfaces, IsRoadSurfaceMesh);
            if (surfaces.Length == 0) return;
            var roadSurfaces = new (MeshCollider collider, Vector3 min, Vector3 max)[surfaces.Length];
            for (int i = 0; i < surfaces.Length; i++)
            {
                Bounds bounds = surfaces[i].bounds;
                bounds.Expand(.02f);
                roadSurfaces[i] = (surfaces[i], bounds.min, bounds.max);
            }
            foreach (Lane lane in paths)
            {
                if (lane == null || lane.walking || !lane.highway || lane.stations == null || lane.roadHeights != null) continue;
                bool stale = false;
                foreach (Vector3 point in lane.points)
                    if (TryRoadHeight(point, roadSurfaces, out float y) && Mathf.Abs(y - point.y) > .10f)
                    { stale = true; break; }
                if (!stale) continue;

                int count = Mathf.CeilToInt(lane.Length / 3f);
                var heights = new float[count + 1];
                for (int i = 0; i < count; i++)
                {
                    Vector3 point = lane.At(lane.Length * ((double)i / count), out _);
                    heights[i] = TryRoadHeight(point, roadSurfaces, out float y) ? y : float.NaN;
                }
                heights[count] = heights[0];
                lane.roadHeights = heights;
            }
        }

        private static bool TryRoadHeight(Vector3 point,
            (MeshCollider collider, Vector3 min, Vector3 max)[] surfaces, out float height)
        {
            height = point.y;
            float closest = float.PositiveInfinity;
            var ray = new Ray(point + Vector3.up * 8f, Vector3.down);
            foreach (var surface in surfaces)
            {
                if (point.x < surface.min.x || point.x > surface.max.x || point.z < surface.min.z || point.z > surface.max.z)
                    continue;
                if (!surface.collider.Raycast(ray, out RaycastHit hit, 16f) || hit.normal.y < .80f) continue;
                float delta = Mathf.Abs(hit.point.y - point.y);
                if (delta >= closest) continue;
                height = hit.point.y;
                closest = delta;
            }
            return !float.IsPositiveInfinity(closest);
        }

        private void Start()
        {
            Current = this;
            if (lanes == null || lanes.Length == 0) return;
            var camera = Camera.main;
            if (camera != null) viewCamera = camera.transform;

            List<GameObject> activeVehicles = GetActiveVehiclePool();
            var highwayVehicles = new List<GameObject>();
            if (activeVehicles.Count > 0)
            {
                foreach (var model in activeVehicles)
                    if (model != null && model.name != "Bicycle" && model.name != "Scooter")
                        highwayVehicles.Add(model);
                if (highwayVehicles.Count == 0) highwayVehicles.AddRange(activeVehicles);
            }
            cachedHighwayVehicles = highwayVehicles;

            AlignSharedWalkingDirections(lanes);
            foreach (Lane lane in lanes) lane.Measure();
            AlignHighwayGround(lanes, FindObjectsByType<MeshCollider>());
            BuildGateConflictGraph();
            BuildLaneAdjacency();

            List<GameObject> activePeople = GetActivePeoplePool();
            bool hasVehicles = activeVehicles.Count > 0;
            bool hasHighwayVehicles = highwayVehicles.Count > 0;
            bool hasPeople = activePeople.Count > 0;
            int urbanRoadIndex = 0, highwayRoadIndex = 0, personIndex = 0;
            foreach (Lane lane in lanes)
            {
                if (lane == null || lane.population <= 0) continue;
                if (lane.walking && !hasPeople) continue;
                if (!lane.walking && (!hasVehicles || (lane.highway && !hasHighwayVehicles))) continue;
                for (int i = 0; i < lane.population; i++)
                {
                    GameObject model;
                    if (lane.walking)
                    {
                        model = activePeople[personIndex++ % activePeople.Count];
                    }
                    else if (lane.highway)
                    {
                        model = PickLaneVehicle(highwayVehicles, highwayRoadIndex++, lane);
                    }
                    else
                    {
                        model = PickLaneVehicle(activeVehicles, urbanRoadIndex++, lane);
                    }
                    if (model == null) continue;
                    // Start spread out on the closed lane, clear of junctions and existing actors.
                    double distance = lane.Length * ((i + .39) / lane.population);
                    if (lane.serviceLine > 0)
                    {
                        var first = Array.Find(lane.gates, g=>g.stop && g.stop.firstLine == lane.serviceLine &&
                            (AuroraBusStop.OnDuty ? !g.stop.depot : g.stop.depot));
                        distance = lane.stations[first.entryPoint] - (AuroraBusStop.OnDuty ? 32f : .04f);
                        if (distance<0) distance+=lane.Length;
                    }
                    float step = lane.walking ? 2.1f : 9.7f;
                    int attempts = Mathf.Clamp(Mathf.CeilToInt(lane.Length / step), 40, 260);
                    bool clear = (lane.serviceLine > 0 && !AuroraBusStop.OnDuty) || ClearStart(lane, distance);
                    for (int attempt = 0; attempt < attempts && !clear; attempt++)
                    {
                        distance = (distance + step) % lane.Length;
                        clear = ClearStart(lane, distance);
                    }
                    if (!clear) throw new InvalidOperationException("No safe start on " + lane.label);
                    Spawn(lane, model, distance, i);
                    if (!lane.walking) actors[actors.Count - 1].densityTier = (i & 1) == 0 ? 0 : 1;
                }
            }
            RefreshDensitySettings();
            AuroraGameSettings.Changed += RefreshDensitySettings;
            Transform initialCam = ResolveViewCamera();
            if (initialCam != null) UpdateVehicleVisuals(0.016f, initialCam);
        }

        private void RefreshDensitySettings()
        {
            RefreshPedestrianDensity();
            RefreshTrafficDensity();
        }

        private void RefreshPedestrianDensity()
        {
            AuroraGameSettings settings = AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance : null;
            int density = settings != null ? settings.PedestrianDensity : 1;
            List<GameObject> activePeople = GetActivePeoplePool();
            if (density == appliedPedestrianDensity || activePeople.Count == 0) return;
            int previous = Mathf.Max(0, appliedPedestrianDensity);
            appliedPedestrianDensity = density;
            for (int i = actors.Count - 1; i >= 0; i--)
            {
                Actor actor = actors[i];
                if (!actor.lane.walking || actor.densityTier <= density) continue;
                RemoveAndDestroyActor(i);
            }
            if (density <= previous) return;

            for (int tier = previous + 1; tier <= density; tier++)
            for (int laneIndex = 0; laneIndex < lanes.Length; laneIndex++)
            {
                Lane lane = lanes[laneIndex];
                int count = BaySidewalkBonus(lane);
                for (int i = 0; i < count; i++)
                {
                    double distance = lane.Length * ((i + .22d + tier * .19d) / count);
                    int attempt = 0;
                    while (attempt < 100 && !ClearStart(lane, distance))
                    {
                        distance = (distance + 3.1d) % lane.Length;
                        attempt++;
                    }
                    if (attempt == 100) continue;
                    int variety = lane.population + laneIndex + i + tier * 3;
                    Spawn(lane, activePeople[variety % activePeople.Count], distance, variety);
                    actors[actors.Count - 1].densityTier = tier;
                }
            }
        }

        private void RefreshTrafficDensity()
        {
            List<GameObject> activeVehicles = GetActiveVehiclePool();
            if (lanes == null || lanes.Length == 0 || activeVehicles.Count == 0) return;
            AuroraGameSettings settings = AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance : null;
            int density = settings != null ? settings.TrafficDensity : 1;
            if (density == appliedTrafficDensity) return;
            appliedTrafficDensity = density;

            // Remove bonus tier-2 vehicles when dropping below High density.
            if (density < 2)
            {
                for (int i = actors.Count - 1; i >= 0; i--)
                {
                    Actor actor = actors[i];
                    if (!actor.lane.walking && actor.densityTier >= 2) RemoveAndDestroyActor(i);
                }
            }

            if (density == 0)
            {
                // Park tier-1 base vehicles off the active actor list so CheckTrafficOpen stays invariant.
                for (int i = actors.Count - 1; i >= 0; i--)
                {
                    Actor actor = actors[i];
                    if (actor.lane.walking || actor.densityTier != 1) continue;
                    ReleaseActorReservations(actor);
                    if (cells.TryGetValue(CellAt(actor.position), out var cellList)) cellList.Remove(actor);
                    if (actor.body != null) actorBodies.Remove(actor.body);
                    if (actor.root != null) actor.root.gameObject.SetActive(false);
                    actors.RemoveAt(i);
                    dormantVehicles.Add(actor);
                }
            }
            else if (dormantVehicles.Count > 0)
            {
                for (int i = dormantVehicles.Count - 1; i >= 0; i--)
                {
                    Actor actor = dormantVehicles[i];
                    dormantVehicles.RemoveAt(i);
                    if (actor.root == null) continue;
                    actor.speed = 0f;
                    actor.nextObstacleCheck = Time.time + (actor.priority % 10) * .02f;
                    SyncActorGate(actor, actor.lane, actor.distance);
                    actor.root.gameObject.SetActive(!raceClosed);
                    if (actor.body != null) actorBodies.Add(actor.body);
                    AddToCell(CellAt(actor.position), actor);
                    actors.Add(actor);
                }
            }

            if (density >= 2)
            {
                bool hasTier2 = false;
                for (int i = 0; i < actors.Count; i++)
                    if (!actors[i].lane.walking && actors[i].densityTier >= 2) { hasTier2 = true; break; }
                if (!hasTier2)
                {
                    var highwayPool = cachedHighwayVehicles != null && cachedHighwayVehicles.Count > 0
                        ? cachedHighwayVehicles : activeVehicles;
                    for (int laneIndex = 0; laneIndex < lanes.Length; laneIndex++)
                    {
                        Lane lane = lanes[laneIndex];
                        if (lane == null || lane.walking || lane.population < 5 || lane.Length < 140f) continue;
                        int bonus = Mathf.Clamp(lane.population / 3, 1, 4);
                        for (int i = 0; i < bonus; i++)
                        {
                            double distance = lane.Length * ((i + .17d) / bonus);
                            int attempt = 0;
                            while (attempt < 80 && !ClearStart(lane, distance))
                            {
                                distance = (distance + 11.3d) % lane.Length;
                                attempt++;
                            }
                            if (attempt == 80) continue;
                            int idx = lane.population + laneIndex * 3 + i;
                            GameObject model = lane.highway
                                ? PickLaneVehicle(highwayPool, idx, lane)
                                : PickLaneVehicle(activeVehicles, idx, lane);
                            if (model == null) continue;
                            Spawn(lane, model, distance, idx);
                            actors[actors.Count - 1].densityTier = 2;
                        }
                    }
                }
            }
        }

        private void ReleaseActorReservations(Actor actor)
        {
            for (int r = 0; r < actor.reservations.Count; r++)
            {
                int uid = actor.reservations[r].gateUid;
                if (uid >= 0 && uid < activeReservationCounts.Length)
                    activeReservationCounts[uid] = Mathf.Max(0, activeReservationCounts[uid] - 1);
            }
            actor.reservations.Clear();
            actor.ticket = 0;
            actor.pendingGateUid = -1;
            actor.readyForGate = false;
        }

        private void RemoveAndDestroyActor(int index)
        {
            Actor actor = actors[index];
            ReleaseActorReservations(actor);
            if (cells.TryGetValue(CellAt(actor.position), out var cellList)) cellList.Remove(actor);
            if (actor.body != null) actorBodies.Remove(actor.body);
            actor.trafficDriver?.Dispose();
            actor.trafficDriver = null;
            actor.visuals?.Dispose();
            actor.visuals = null;
            if (actor.root != null)
            {
                actor.root.gameObject.SetActive(false);
                RoadsterQuickSetup.SafeDestroy(actor.root.gameObject);
            }
            actors.RemoveAt(index);
        }

        private static int BaySidewalkBonus(Lane lane)
        {
            if (lane == null || !lane.walking || lane.population == 0 || lane.points == null || lane.points.Length == 0) return 0;
            if (lane.Length < 160f) return 0;
            Vector3 center = Vector3.zero;
            foreach (Vector3 point in lane.points) center += point;
            center /= lane.points.Length;
            if (center.x >= 2100f && center.x <= 3340f && center.z >= -540f && center.z <= -65f) return 3;
            if (center.x >= 1750f && center.x <= 3520f && center.z >= -755f && center.z <= 330f) return 2;
            return lane.Length >= 220f ? 1 : 0;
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
                        halfWidth = lane.walking ? .28f : 1.35f,
                    });
                }
            }

            gateMetas = metaList.ToArray();
            gateTurnSigns = new sbyte[gateMetas.Length];
            for (int uid = 0; uid < gateMetas.Length; uid++)
            {
                GateMeta meta = gateMetas[uid];
                if (!meta.gate.turning || meta.lane.walking || meta.lane.points == null || meta.lane.points.Length < 2) continue;
                int n = meta.lane.points.Length;
                Vector3 entryDir = meta.lane.points[(meta.gate.entryPoint + 1) % n] - meta.lane.points[meta.gate.entryPoint];
                Vector3 exitDir = meta.lane.points[(meta.gate.exitPoint + 1) % n] - meta.lane.points[meta.gate.exitPoint];
                entryDir.y = 0f;
                exitDir.y = 0f;
                if (entryDir.sqrMagnitude > 1e-4f && exitDir.sqrMagnitude > 1e-4f)
                {
                    entryDir.Normalize();
                    exitDir.Normalize();
                    float turnY = entryDir.z * exitDir.x - entryDir.x * exitDir.z;
                    gateTurnSigns[uid] = turnY > .25f ? (sbyte)1 : (turnY < -.25f ? (sbyte)-1 : (sbyte)0);
                }
            }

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
                    if (SharesVehicleMovement(ma, mb)) continue;
                    float minSq = PolylineMinDistanceSqXZ(
                        ma.lane, ma.gate.entryPoint, ma.gate.exitPoint,
                        mb.lane, mb.gate.entryPoint, mb.gate.exitPoint);
                    float limit = ma.halfWidth + mb.halfWidth + (ma.lane.walking || mb.lane.walking ? .60f : .40f);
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

        private static bool SharesVehicleMovement(GateMeta a, GateMeta b)
        {
            // Separate route loops can use the same physical lane through a junction.
            if (a.lane.walking || b.lane.walking || a.gate.turning != b.gate.turning || a.gate.eastWest != b.gate.eastWest)
                return false;
            const float toleranceSquared = .85f * .85f;
            if ((a.lane.points[a.gate.entryPoint] - b.lane.points[b.gate.entryPoint]).sqrMagnitude > toleranceSquared ||
                (a.lane.points[a.gate.exitPoint] - b.lane.points[b.gate.exitPoint]).sqrMagnitude > toleranceSquared)
                return false;

            float startA = a.lane.stations[a.gate.entryPoint];
            float startB = b.lane.stations[b.gate.entryPoint];
            float lengthA = Mathf.Repeat(a.lane.stations[a.gate.exitPoint] - startA, a.lane.Length);
            float lengthB = Mathf.Repeat(b.lane.stations[b.gate.exitPoint] - startB, b.lane.Length);
            for (int i = 1; i < 4; i++)
            {
                Vector3 pointA = a.lane.At(startA + lengthA * (i * .25f), out Vector3 directionA);
                Vector3 pointB = b.lane.At(startB + lengthB * (i * .25f), out Vector3 directionB);
                if ((pointA - pointB).sqrMagnitude > toleranceSquared || Vector3.Dot(directionA, directionB) < .97f)
                    return false;
            }
            return true;
        }

        private struct LaneSample
        {
            internal int laneIndex;
            internal float station;
            internal Vector3 position;
            internal Vector3 tangent;
        }

        private void EnsureLaneAdjacency()
        {
            if (laneAdjacencyBuilt) return;
            BuildLaneAdjacency();
        }

        private void BuildLaneAdjacency()
        {
            laneAdjacencies.Clear();
            laneAdjacencyBuilt = true;
            if (lanes == null || lanes.Length < 2) return;

            const float gridCell = 12f;
            var grid = new Dictionary<Vector2Int, List<LaneSample>>(1024);
            var sampleCounts = new int[lanes.Length];
            var sampleSteps = new float[lanes.Length];

            for (int l = 0; l < lanes.Length; l++)
            {
                Lane lane = lanes[l];
                if (lane == null || lane.walking || lane.serviceLine > 0 || lane.points == null || lane.points.Length < 2) continue;
                if (lane.stations == null) lane.Measure();
                float len = lane.Length;
                if (len < 1f) continue;

                int count = Mathf.Max(1, Mathf.CeilToInt(len / AdjacencySampleStep));
                float step = len / count;
                sampleCounts[l] = count;
                sampleSteps[l] = step;
                for (int i = 0; i < count; i++)
                {
                    float s = i * step;
                    Vector3 pos = lane.At(s, out Vector3 tan);
                    var cell = new Vector2Int(Mathf.FloorToInt(pos.x / gridCell), Mathf.FloorToInt(pos.z / gridCell));
                    if (!grid.TryGetValue(cell, out var bucket)) grid[cell] = bucket = new List<LaneSample>(8);
                    bucket.Add(new LaneSample { laneIndex = l, station = s, position = pos, tangent = tan });
                }
            }

            for (int l = 0; l < lanes.Length; l++)
            {
                int count = sampleCounts[l];
                if (count == 0) continue;
                Lane src = lanes[l];
                float step = sampleSteps[l];
                var adj = new LaneAdjacency
                {
                    step = step,
                    left = new AdjacentTarget[count],
                    right = new AdjacentTarget[count]
                };

                for (int i = 0; i < count; i++)
                {
                    float sA = i * step;
                    Vector3 pA = src.At(sA, out Vector3 tA);
                    Vector2 fA = new Vector2(tA.x, tA.z);
                    if (fA.sqrMagnitude < 1e-5f) continue;
                    fA.Normalize();
                    Vector2 rA = new Vector2(fA.y, -fA.x);

                    float bestLeft = float.PositiveInfinity, bestRight = float.PositiveInfinity;
                    int cx = Mathf.FloorToInt(pA.x / gridCell);
                    int cz = Mathf.FloorToInt(pA.z / gridCell);

                    for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue(new Vector2Int(cx + dx, cz + dz), out var bucket)) continue;
                        for (int b = 0; b < bucket.Count; b++)
                        {
                            LaneSample cand = bucket[b];
                            if (cand.laneIndex == l) continue;
                            if (Mathf.Abs(cand.position.y - pA.y) >= .65f || Vector3.Dot(tA, cand.tangent) <= .90f) continue;

                            Lane dst = lanes[cand.laneIndex];
                            float sB = cand.station;
                            Vector3 pB = cand.position;
                            Vector3 tB = cand.tangent;
                            for (int iter = 0; iter < 2; iter++)
                            {
                                sB = Mathf.Repeat(sB + Vector3.Dot(pA - pB, tB), dst.Length);
                                pB = dst.At(sB, out tB);
                            }

                            if (Mathf.Abs(pB.y - pA.y) >= .45f || Vector3.Dot(tA, tB) <= .96f) continue;
                            Vector2 d = new Vector2(pB.x - pA.x, pB.z - pA.z);
                            float lateral = Vector2.Dot(d, rA);
                            float absLat = Mathf.Abs(lateral);
                            if (absLat < 2.5f || absLat > 4.6f) continue;

                            var target = new AdjacentTarget { lane = dst, station = sB, lateral = lateral };
                            if (lateral < 0f && absLat < bestLeft)
                            {
                                bestLeft = absLat;
                                adj.left[i] = target;
                            }
                            else if (lateral > 0f && absLat < bestRight)
                            {
                                bestRight = absLat;
                                adj.right[i] = target;
                            }
                        }
                    }
                }
                laneAdjacencies[src] = adj;
            }
        }

        private bool TryGetAdjacentLane(Lane src, double srcDist, bool goRight,
            out Lane targetLane, out float targetStation, out float lateral)
        {
            targetLane = null;
            targetStation = 0f;
            lateral = 0f;
            if (src == null || !laneAdjacencies.TryGetValue(src, out LaneAdjacency adj)) return false;

            float s = Mathf.Repeat((float)(srcDist % src.Length), src.Length);
            int idx = Mathf.Clamp(Mathf.FloorToInt(s / adj.step), 0, adj.left.Length - 1);
            AdjacentTarget link = goRight ? adj.right[idx] : adj.left[idx];
            if (link.lane == null) return false;

            Vector3 pSrc = src.At(s, out Vector3 tSrc);
            Vector2 fSrc = new Vector2(tSrc.x, tSrc.z);
            if (fSrc.sqrMagnitude < 1e-5f) return false;
            fSrc.Normalize();
            Vector2 rSrc = new Vector2(fSrc.y, -fSrc.x);

            float ds = s - idx * adj.step;
            float sDst = Mathf.Repeat(link.station + ds, link.lane.Length);
            Vector3 pDst = link.lane.At(sDst, out Vector3 tDst);
            for (int iter = 0; iter < 2; iter++)
            {
                sDst = Mathf.Repeat(sDst + Vector3.Dot(pSrc - pDst, tDst), link.lane.Length);
                pDst = link.lane.At(sDst, out tDst);
            }

            if (Mathf.Abs(pDst.y - pSrc.y) >= .45f || Vector3.Dot(tSrc, tDst) <= .96f) return false;
            Vector2 d = new Vector2(pDst.x - pSrc.x, pDst.z - pSrc.z);
            lateral = Vector2.Dot(d, rSrc);
            float absLat = Mathf.Abs(lateral);
            if (absLat < 2.5f || absLat > 4.6f) return false;

            targetLane = link.lane;
            targetStation = sDst;
            return true;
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

        private static VehicleProfile GetVehicleProfile(string modelName)
        {
            switch (modelName)
            {
                case "Bicycle":     return new VehicleProfile { cruiseMultiplier = .42f, accel = 1.6f, brake = 3.5f, headway = 1.00f };
                case "Scooter":     return new VehicleProfile { cruiseMultiplier = .78f, accel = 2.4f, brake = 4.5f, headway = 1.05f };
                case "Motorcycle":  return new VehicleProfile { cruiseMultiplier = 1.08f, accel = 3.6f, brake = 5.5f, headway = .95f };
                case "Hatchback":   return new VehicleProfile { cruiseMultiplier = .98f, accel = 2.7f, brake = 4.8f, headway = 1.15f };
                case "Sedan":       return new VehicleProfile { cruiseMultiplier = 1.00f, accel = 2.8f, brake = 4.8f, headway = 1.20f };
                case "Coupe":       return new VehicleProfile { cruiseMultiplier = 1.08f, accel = 3.2f, brake = 5.2f, headway = 1.12f };
                case "Convertible": return new VehicleProfile { cruiseMultiplier = 1.06f, accel = 3.1f, brake = 5.1f, headway = 1.14f };
                case "Supercar":    return new VehicleProfile { cruiseMultiplier = 1.22f, accel = 4.2f, brake = 6.2f, headway = 1.08f };
                case "Suv":         return new VehicleProfile { cruiseMultiplier = .98f, accel = 2.5f, brake = 4.5f, headway = 1.25f };
                case "Minivan":     return new VehicleProfile { cruiseMultiplier = .92f, accel = 2.2f, brake = 4.3f, headway = 1.32f };
                case "Pickup":      return new VehicleProfile { cruiseMultiplier = .95f, accel = 2.4f, brake = 4.4f, headway = 1.30f };
                case "Taxi":        return new VehicleProfile { cruiseMultiplier = 1.04f, accel = 2.9f, brake = 4.9f, headway = 1.10f };
                case "PoliceCar":   return new VehicleProfile { cruiseMultiplier = 1.14f, accel = 3.5f, brake = 5.8f, headway = 1.05f };
                case "DeliveryVan": return new VehicleProfile { cruiseMultiplier = .88f, accel = 2.0f, brake = 4.0f, headway = 1.45f };
                case "Ambulance":   return new VehicleProfile { cruiseMultiplier = 1.12f, accel = 3.2f, brake = 5.2f, headway = 1.15f };
                case "Bus":         return new VehicleProfile { cruiseMultiplier = .82f, accel = 1.7f, brake = 3.6f, headway = 1.65f };
                case "Truck":       return new VehicleProfile { cruiseMultiplier = .78f, accel = 1.5f, brake = 3.3f, headway = 1.80f };
                case "FireEngine":  return new VehicleProfile { cruiseMultiplier = 1.05f, accel = 2.6f, brake = 4.4f, headway = 1.40f };
                default:            return new VehicleProfile { cruiseMultiplier = 1.00f, accel = 2.5f, brake = 4.5f, headway = 1.15f };
            }
        }

        private static void SyncActorGate(Actor actor, Lane lane, double distance)
        {
            actor.ticket = 0;
            actor.pendingGateUid = -1;
            actor.readyForGate = false;
            actor.gateIndex = 0;
            actor.gateDistance = 0d;
            if (lane.gates == null || lane.gates.Length == 0) return;
            float s = Mathf.Repeat((float)(distance % lane.Length), lane.Length);
            while (actor.gateIndex < lane.gates.Length && lane.stations[lane.gates[actor.gateIndex].entryPoint] <= s)
                actor.gateIndex++;
            if (actor.gateIndex == lane.gates.Length) actor.gateIndex = 0;
            actor.gateDistance = lane.stations[lane.gates[actor.gateIndex].entryPoint];
            if (actor.gateDistance <= s) actor.gateDistance += lane.Length;
            actor.gateDistance += distance - s;
        }

        private void Spawn(Lane lane, GameObject model, double distance, int index)
        {
            var root = new GameObject(model.name + " · " + lane.label + " " + (index + 1));
            root.transform.SetParent(transform, false);
            var visual = Instantiate(model, root.transform, false);
            int seed = index * 17 + actors.Count * 31;
            var pedP = (PedestrianPersonality)(Math.Abs(seed) % 6);
            var drvP = (DriverPersonality)(Math.Abs(seed + 1) % 3);
            float cadence = lane.walking ? (.90f + ((index * 5) % 12) * (.22f / 11f)) : 1f;
            if (lane.walking)
            {
                if (pedP == PedestrianPersonality.Jogger && lane.Length >= 160f) cadence *= 1.42f;
                else if (pedP == PedestrianPersonality.Tourist) cadence *= 0.90f;
            }
            VehicleProfile profile = lane.walking ? default : GetVehicleProfile(model.name);
            bool emergency = !lane.walking && (model.name == "PoliceCar" || model.name == "Ambulance" || model.name == "FireEngine");
            float hornTone = model.name == "Bus" || model.name == "Truck" || model.name == "FireEngine"
                ? 0.72f
                : (model.name == "Motorcycle" || model.name == "Scooter" ? 1.28f : 0.94f + (Math.Abs(seed) % 5) * 0.04f);

            var actor = new Actor
            {
                lane = lane,
                root = root.transform,
                visualRoot = visual.transform,
                distance = distance,
                isBus = model.name == "Bus",
                modelName = model.name,
                isEmergency = emergency,
                pedPersonality = pedP,
                driverPersonality = drvP,
                hornPitch = hornTone,
                scanPhase = (Math.Abs(seed) % 37) * 0.27f,
                driftPhase = (Math.Abs(seed + 5) % 29) * 0.31f,
                scenicPauseCooldown = Time.time + 16f + (Math.Abs(seed) % 19) * 2.2f,
                cruise = lane.walking
                    ? lane.speed * cadence
                    : lane.speed * profile.cruiseMultiplier * (.94f + .02f * (index % 7)),
                accelRate = lane.walking ? 1.5f : profile.accel * (drvP == DriverPersonality.Cautious ? 0.94f : (drvP == DriverPersonality.Assertive ? 1.08f : 1f)),
                comfortBrake = lane.walking ? 3f : profile.brake,
                timeHeadway = lane.walking ? .5f : profile.headway * (drvP == DriverPersonality.Cautious ? 1.12f : (drvP == DriverPersonality.Assertive ? 0.92f : 1f))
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
            if (lane.walking)
            {
                actor.visuals.ApplyOutfitTint(index);
                actor.visuals.SetCadenceScale(cadence, actor.scanPhase + 1f);
                actor.visuals.SetUmbrellaVariant(Math.Abs(seed));
            }
            else
            {
                actor.visuals.ApplyTrafficMaterialsAndPaint(model.name, index);
                if (model.name != "Bicycle")
                {
                    actor.visuals.InitVehicleIndicatorsForModel(root.transform, model.name, box.center, actor.halfWidth, actor.halfLength, box.size.y);
                    if (emergency) AttachEmergencyBeacons(actor, box.center, box.size, model.name);
                }
            }
            actor.position = lane.At(distance, out actor.forward);
            actor.root.SetPositionAndRotation(actor.position, Quaternion.LookRotation(actor.forward));
            actor.body.position = actor.position;
            actor.body.rotation = actor.root.rotation;
            if (lane.serviceLine > 0 && actor.isBus)
                actor.busService = new AuroraBusBoarding(actor.root, visual.transform, lane.serviceLine);
            if (!lane.walking)
            {
                actor.trafficDriver = new AuroraTrafficDriver(visual.transform, model.name, GetActivePeoplePool(), seed);
                if (Application.isPlaying)
                {
                    Transform cam = ResolveViewCamera();
                    if (cam != null)
                    {
                        float camDistSq = (cam.position - actor.position).sqrMagnitude;
                        actor.trafficDriver.Step(camDistSq, 0f, 0f, 0f, 0f, 0.016f, Vector3.zero, false);
                    }
                }
            }
            SyncActorGate(actor, lane, distance);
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

        private void AttachEmergencyBeacons(Actor actor, Vector3 boxCenter, Vector3 boxSize, string modelName)
        {
            if (sharedBeaconCube == null)
            {
                GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                if (tmp.TryGetComponent(out MeshFilter mf)) sharedBeaconCube = mf.sharedMesh;
                RoadsterQuickSetup.SafeDestroy(tmp);
            }
            if (sharedBeaconCube == null) return;
            if (emergencyRedMat == null)
            {
                Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
                emergencyRedMat = new Material(shader) { name = "Aurora Emergency Beacon Red", hideFlags = HideFlags.DontSave, color = new Color(1f, .12f, .10f) };
                if (emergencyRedMat.HasProperty("_EmissionColor")) { emergencyRedMat.EnableKeyword("_EMISSION"); emergencyRedMat.SetColor("_EmissionColor", new Color(2.6f, .22f, .18f)); }
                emergencyBlueMat = new Material(shader) { name = "Aurora Emergency Beacon Blue", hideFlags = HideFlags.DontSave, color = new Color(.14f, .52f, 1f) };
                if (emergencyBlueMat.HasProperty("_EmissionColor")) { emergencyBlueMat.EnableKeyword("_EMISSION"); emergencyBlueMat.SetColor("_EmissionColor", new Color(.25f, 1.35f, 2.8f)); }
            }
            Transform beaconAnchorL = null, beaconAnchorR = null;
            if (actor.visualRoot != null)
            {
                Transform[] all = actor.visualRoot.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    string n = all[i].name;
                    if (beaconAnchorL == null && n.StartsWith("Beacon_L", StringComparison.Ordinal)) beaconAnchorL = all[i];
                    else if (beaconAnchorR == null && n.StartsWith("Beacon_R", StringComparison.Ordinal)) beaconAnchorR = all[i];
                }
            }
            Material rightMat = modelName == "FireEngine" ? emergencyRedMat : emergencyBlueMat;
            if (beaconAnchorL != null && beaconAnchorR != null)
            {
                var anchorScale = new Vector3(.34f, .085f, .16f);
                actor.emergencyBeaconL = CreateBeaconMesh(beaconAnchorL, "EmergencyBeacon_L", Vector3.zero, anchorScale, emergencyRedMat, actor.root.rotation);
                actor.emergencyBeaconR = CreateBeaconMesh(beaconAnchorR, "EmergencyBeacon_R", Vector3.zero, anchorScale, rightMat, actor.root.rotation);
                return;
            }
            // Place flush on the roof lightbar top (boxSize.y already includes the roof lightbar mesh).
            float roofY = boxCenter.y + boxSize.y * .5f - .032f;
            float zOff = modelName == "FireEngine" ? boxSize.z * .28f : (modelName == "Ambulance" ? boxSize.z * .16f : -.15f);
            float xOff = Mathf.Clamp(actor.halfWidth * .28f, .18f, .42f);
            var scale = new Vector3(.34f, .072f, .15f);
            actor.emergencyBeaconL = CreateBeaconMesh(actor.root, "EmergencyBeacon_L", new Vector3(-xOff, roofY, zOff), scale, emergencyRedMat);
            actor.emergencyBeaconR = CreateBeaconMesh(actor.root, "EmergencyBeacon_R", new Vector3(xOff, roofY, zOff), scale, rightMat);
        }

        private MeshRenderer CreateBeaconMesh(Transform parent, string label, Vector3 localPos, Vector3 scale, Material mat, Quaternion? worldRotation = null)
        {
            var go = new GameObject(label) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            if (worldRotation.HasValue) go.transform.rotation = worldRotation.Value;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = sharedBeaconCube;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.enabled = false;
            return mr;
        }

        private Transform ResolveViewCamera()
        {
            if (viewCamera != null && viewCamera.gameObject.activeInHierarchy) return viewCamera;
            Camera main = Camera.main;
            viewCamera = main != null ? main.transform : null;
            return viewCamera;
        }

        private void FixedUpdate() => SimulateTraffic(Time.fixedDeltaTime, Time.timeSinceLevelLoad);

        private void LateUpdate()
        {
            Transform cam = ResolveViewCamera();
            float dt = Time.deltaTime;
            UpdatePedestrianPoses(dt, cam);
            UpdateVehicleVisuals(dt, cam);
            UpdateNpcHeadlightPool(cam);
        }

        private void UpdatePedestrianPoses(float dt, Transform cam)
        {
            if (raceClosed || dt <= 0f || actors.Count == 0 || cam == null) return;
            Vector3 view = cam.position;
            int preset = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null ? AuroraGameSettings.Instance.EffectiveQualityPreset : 2;
            float contactRange = preset <= 1 ? 20f : 38f;
            float contactRangeSq = contactRange * contactRange;
            float now = Time.time;
            for (int i = 0; i < actors.Count; i++)
            {
                Actor actor = actors[i];
                if (!actor.lane.walking || actor.root == null || !actor.root.gameObject.activeInHierarchy) continue;
                Vector3 position = actor.root.position;
                float distanceSq = (view - position).sqrMagnitude;
                if (distanceSq > 105f * 105f)
                {
                    actor.posing = false;
                    continue;
                }

                Vector3 move = position - actor.lastRenderedPosition;
                bool validMove = actor.posing && move.sqrMagnitude < 2.25f;
                float metres = validMove ? Mathf.Sqrt(move.x * move.x + move.z * move.z) : 0f;
                actor.lastRenderedPosition = position;
                actor.posing = true;
                bool close = distanceSq < 45f * 45f;
                bool propRange = distanceSq < 56f * 56f;
                if (actor.visualRoot != null)
                {
                    Vector3 lp = actor.visualRoot.localPosition;
                    float targetX = close ? actor.visualLateralShift : 0f;
                    lp.x = Mathf.MoveTowards(lp.x, targetX, dt * .85f);
                    actor.visualRoot.localPosition = lp;
                }
                actor.visuals.SetHumanActivity(
                    actor.photoTaking && propRange
                        ? HumanActivityMode.TakePhoto
                        : (actor.holdPhone && propRange ? HumanActivityMode.CheckPhone : HumanActivityMode.Walk),
                    propRange && actor.holdUmbrella,
                    propRange && actor.holdPhone,
                    now);
                actor.visuals.SetHumanExpression(close ? actor.lookYaw : 0f, close ? actor.lookPitch : 0f,
                    close && actor.shieldRain, close && actor.waving, close && actor.startled, dt);
                actor.visuals.StepHuman(metres, actor.speed, dt, distanceSq < contactRangeSq);
            }
        }

        private bool TryDriverLookTarget(Actor actor, out Vector3 lookTarget)
        {
            if (footPlayerPresent)
            {
                Vector3 toWalker = footPosition - actor.position;
                if (toWalker.sqrMagnitude < 16f * 16f && Vector3.Dot(toWalker, actor.forward) > -1.5f)
                {
                    lookTarget = footPosition + Vector3.up * 1.45f;
                    return true;
                }
            }
            if (playerBody != null && player != null && player.gameObject.activeInHierarchy)
            {
                Vector3 toPlayer = playerBody.position - actor.position;
                if (toPlayer.sqrMagnitude < 20f * 20f && Vector3.Dot(toPlayer, actor.forward) > -2f)
                {
                    lookTarget = playerBody.position + Vector3.up * 1.15f;
                    return true;
                }
            }
            lookTarget = Vector3.zero;
            return false;
        }

        private void UpdateVehicleVisuals(float dt, Transform cam)
        {
            if (raceClosed || dt <= 0f || actors.Count == 0 || cam == null) return;
            Vector3 camPos = cam.position;
            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            bool nightLights = env != null && env.ShouldAutoHeadlights;
            float indicatorRangeSq = nightLights ? (500f * 500f) : (180f * 180f);
            float now = Time.time;
            bool liveWorld = player != null;

            for (int i = 0; i < actors.Count; i++)
            {
                Actor actor = actors[i];
                if (actor.lane.walking || actor.visuals == null || actor.root == null) continue;
                float stepDist = actor.visualStepAccum;
                actor.visualStepAccum = 0f;
                float camDistSq = (camPos - actor.position).sqrMagnitude;

                float steerAngle = 0f;
                if (camDistSq < 180f * 180f)
                {
                    if (actor.speed > .05f)
                    {
                        float axle = Mathf.Clamp(actor.halfLength * .8f, .65f, 3f);
                        Vector3 middle = DrivingPosition(actor, axle);
                        Vector3 next = DrivingPosition(actor, axle * 2f);
                        steerAngle = Mathf.Clamp(Vector3.SignedAngle(middle - actor.position, next - middle, Vector3.up), -34f, 34f);
                    }
                    if (camDistSq < 75f * 75f)
                    {
                        float lateralDrift = (liveWorld && actor.laneChangeElapsed >= actor.laneChangeDuration && actor.speed > 2f)
                            ? Mathf.Sin(now * .45f + actor.driftPhase) * .07f
                            : 0f;
                        actor.visuals.ApplyVehicleBodyMotion(actor.lastAccelMs2, actor.speed, steerAngle, lateralDrift, dt);
                    }
                    actor.visuals.Step(stepDist, actor.speed, dt, steerAngle);
                }

                if (actor.trafficDriver != null)
                {
                    Vector3 lookPos = Vector3.zero;
                    bool hasLook = camDistSq < 36f * 36f && TryDriverLookTarget(actor, out lookPos);
                    actor.trafficDriver.Step(camDistSq, stepDist, actor.speed, steerAngle, actor.lastAccelMs2, dt, lookPos, hasLook);
                }

                bool showIndicators = camDistSq < indicatorRangeSq;
                bool headlightsLit = nightLights || (!nightLights && now < actor.highBeamFlashUntil);
                actor.visuals.UpdateIndicatorsWithHeadlights(actor.lastBraking, actor.lastTurnSignal, showIndicators, now, headlightsLit);

                if (actor.isEmergency && actor.emergencyBeaconL != null)
                {
                    bool beaconVisible = camDistSq < 340f * 340f;
                    bool phaseA = beaconVisible && Mathf.Repeat(now * 3.2f + (actor.priority % 7) * .17f, 1f) < .5f;
                    bool wantL = beaconVisible && phaseA;
                    bool wantR = beaconVisible && !phaseA;
                    if (actor.emergencyBeaconLitL != wantL) { actor.emergencyBeaconLitL = wantL; actor.emergencyBeaconL.enabled = wantL; }
                    if (actor.emergencyBeaconR != null && actor.emergencyBeaconLitR != wantR) { actor.emergencyBeaconLitR = wantR; actor.emergencyBeaconR.enabled = wantR; }
                }
            }
        }

        private void UpdateNpcHeadlightPool(Transform cam)
        {
            AuroraEnvironmentController env = AuroraEnvironmentController.Current;
            bool active = !raceClosed && env != null && env.ShouldAutoHeadlights;
            if (!active || cam == null || actors.Count == 0)
            {
                if (npcHeadlightPool != null)
                {
                    for (int i = 0; i < npcHeadlightPool.Length; i++)
                    {
                        if (npcHeadlightPool[i] != null && npcHeadlightPool[i].enabled) npcHeadlightPool[i].enabled = false;
                    }
                }
                return;
            }

            Vector3 camPos = cam.position;
            Vector3 camFwd = cam.forward;
            float maxDistSq = NpcHeadlightMaxDistance * NpcHeadlightMaxDistance;
            int selected = 0;
            for (int i = 0; i < actors.Count; i++)
            {
                Actor actor = actors[i];
                if (actor.lane.walking || actor.visuals == null || !actor.visuals.HasHeadlights || actor.root == null) continue;
                Vector3 d = actor.position - camPos;
                float dSq = d.x * d.x + d.y * d.y + d.z * d.z;
                if (dSq > maxDistSq) continue;
                // Prioritize vehicles in front of the camera (or very close behind so passing beams still illuminate).
                float aheadDot = d.x * camFwd.x + d.y * camFwd.y + d.z * camFwd.z;
                if (aheadDot < -10f && dSq > 22f * 22f) continue;
                float score = aheadDot >= 0f ? dSq : dSq * 2.25f;

                if (selected < NpcHeadlightPoolSize)
                {
                    int pos = selected;
                    while (pos > 0 && score < nearestHeadlightDistSq[pos - 1])
                    {
                        nearestHeadlightDistSq[pos] = nearestHeadlightDistSq[pos - 1];
                        nearestHeadlightActors[pos] = nearestHeadlightActors[pos - 1];
                        pos--;
                    }
                    nearestHeadlightDistSq[pos] = score;
                    nearestHeadlightActors[pos] = actor;
                    selected++;
                }
                else if (score < nearestHeadlightDistSq[NpcHeadlightPoolSize - 1])
                {
                    int pos = NpcHeadlightPoolSize - 1;
                    while (pos > 0 && score < nearestHeadlightDistSq[pos - 1])
                    {
                        nearestHeadlightDistSq[pos] = nearestHeadlightDistSq[pos - 1];
                        nearestHeadlightActors[pos] = nearestHeadlightActors[pos - 1];
                        pos--;
                    }
                    nearestHeadlightDistSq[pos] = score;
                    nearestHeadlightActors[pos] = actor;
                }
            }

            if (selected > 0 && npcHeadlightPool == null)
            {
                EnsureNpcHeadlightPool();
            }
            if (npcHeadlightPool == null) return;

            bool shadowsAllowed = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance.ShadowQuality >= 1;
            Quaternion pitchRot = Quaternion.Euler(10.5f, 0f, 0f);
            float now = Time.time;
            for (int i = 0; i < NpcHeadlightPoolSize; i++)
            {
                Light lt = npcHeadlightPool[i];
                if (lt == null) continue;
                if (i >= selected)
                {
                    if (lt.enabled) lt.enabled = false;
                    nearestHeadlightActors[i] = null;
                    continue;
                }

                Actor actor = nearestHeadlightActors[i];
                float dist = Vector3.Distance(actor.position, camPos);
                float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(60f, NpcHeadlightMaxDistance, dist));
                bool twoWheeler = actor.visuals.IsTwoWheeler;
                bool highBeamFlash = now < actor.highBeamFlashUntil;
                lt.transform.SetPositionAndRotation(
                    actor.root.TransformPoint(actor.visuals.HeadlightLocalPos),
                    actor.root.rotation * (highBeamFlash ? Quaternion.Euler(4.5f, 0f, 0f) : pitchRot));
                lt.intensity = (twoWheeler ? 0.85f : (highBeamFlash ? 1.95f : 1.15f)) * fade;
                lt.range = twoWheeler ? 24f : (highBeamFlash ? 46f : 34f);
                LightShadows shadowMode = (shadowsAllowed && i < NpcHeadlightShadowCount) ? LightShadows.Hard : LightShadows.None;
                if (lt.shadows != shadowMode) lt.shadows = shadowMode;
                bool wantEnabled = fade > 0.02f;
                if (lt.enabled != wantEnabled) lt.enabled = wantEnabled;
                nearestHeadlightActors[i] = null;
            }
        }

        private void EnsureNpcHeadlightPool()
        {
            if (npcHeadlightPool != null) return;
            var rootGo = new GameObject("Aurora_NpcHeadlightPool") { hideFlags = HideFlags.DontSave };
            rootGo.transform.SetParent(transform, false);
            npcHeadlightRoot = rootGo.transform;
            npcHeadlightPool = new Light[NpcHeadlightPoolSize];

            Color warmBeam = new Color(1.0f, 0.94f, 0.82f);
            for (int i = 0; i < NpcHeadlightPoolSize; i++)
            {
                var lightGo = new GameObject($"NPC_Headlight_Spot_{i:00}") { hideFlags = HideFlags.DontSave };
                lightGo.transform.SetParent(npcHeadlightRoot, false);
                Light lt = lightGo.AddComponent<Light>();
                lt.type = LightType.Spot;
                lt.color = warmBeam;
                lt.spotAngle = 54f;
                lt.innerSpotAngle = 24f;
                lt.range = 34f;
                lt.intensity = 1.15f;
                lt.shadows = LightShadows.None;
                lt.shadowStrength = 0.72f;
                lt.shadowBias = 0.04f;
                lt.shadowNormalBias = 0.35f;
                lt.shadowNearPlane = 0.3f;
                lt.renderMode = LightRenderMode.Auto;
                lt.enabled = false;
                npcHeadlightPool[i] = lt;
            }
        }

        private void SimulateTraffic(float dt, float seconds)
        {
            if (raceClosed || actors.Count == 0) return;
            EnsureLaneAdjacency();
            signalTime = seconds;
            trafficClock += dt;
            bool endBusShift = !AuroraBusStop.OnDuty;
            simTickCounter++;
            footPlayerPresent = footPlayer != null && footPlayer.enabled && footPlayer.gameObject.activeInHierarchy;
            if (footPlayerPresent)
            {
                footPosition = footPlayer.transform.position;
                footVelocity = footPlayer.velocity;
                footForward = footPlayer.transform.forward;
            }
            foreach (var list in junctionWaiters.Values) list.Clear();
            junctionWaitersActive = true;
            for (int i = 0; i < actors.Count; i++)
            {
                Actor actor = actors[i];
                if (endBusShift) actor.busService?.EndShift();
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
            for (int i = 0; i < actors.Count; i++)
            {
                Actor actor = actors[i];
                if (actor.lane.gates != null && actor.lane.gates.Length > 0)
                {
                    if (actor.ticket == 0)
                    {
                        float requestWindow = actor.lane.walking ? 2.2f : Mathf.Max(2f, actor.speed * .7f);
                        if (actor.gateDistance - actor.distance - actor.halfLength < requestWindow)
                        {
                            actor.pendingGateUid = actor.lane.gateUids[actor.gateIndex];
                            actor.ticket = ++nextTicket;
                        }
                    }
                    if (actor.ticket != 0 && actor.pendingGateUid >= 0 && actor.pendingGateUid < gateMetas.Length)
                    {
                        int jid = gateMetas[actor.pendingGateUid].gate.junction;
                        if (!junctionWaiters.TryGetValue(jid, out var bucket))
                            junctionWaiters[jid] = bucket = new List<Actor>(6);
                        bucket.Add(actor);
                    }
                }
            }

            Transform cam = Application.isPlaying ? ResolveViewCamera() : null;
            bool useDistanceLod = Application.isPlaying && cam != null;
            Vector3 camPos = useDistanceLod ? cam.position : Vector3.zero;

            for (int i = 0; i < actors.Count; i++)
            {
                Actor actor = actors[i];
                if (!useDistanceLod)
                {
                    AdvanceActor(actor, dt, skipStaticProbe: false, deferVisuals: false);
                    continue;
                }

                Vector3 d = actor.position - camPos;
                float distSq = d.x * d.x + d.y * d.y + d.z * d.z;
                if (distSq < 180f * 180f)
                {
                    AdvanceActor(actor, dt, skipStaticProbe: false, deferVisuals: true);
                }
                else if (distSq < 450f * 450f)
                {
                    if (((actor.priority + simTickCounter) & 1) == 0)
                        AdvanceActor(actor, dt * 2f, skipStaticProbe: true, deferVisuals: true);
                }
                else
                {
                    if (((actor.priority + simTickCounter) & 7) == 0)
                        AdvanceFarLod(actor, dt * 8f);
                }
            }
            junctionWaitersActive = false;
        }

        private void AdvanceFarLod(Actor actor, float dt)
        {
            bool walking = actor.lane.walking;
            obstacleRouteSampleCount = 0;
            float gap = float.PositiveInfinity;
            float target = actor.cruise;
            float gateToLine = float.PositiveInfinity;
            int intersectionUid = -1;
            actor.readyForGate = false;

            if (actor.lane.gates != null && actor.lane.gates.Length != 0)
            {
                Gate gate = actor.lane.gates[actor.gateIndex];
                int gateUid = actor.lane.gateUids[actor.gateIndex];
                float toLine = (float)(actor.gateDistance - actor.distance) - (gate.stop ? 0f : actor.halfLength + .22f);
                gateToLine = toLine;
                if (gate.busStop)
                {
                    if (gate.stop) gap = BusStopGap(actor,gate.stop,toLine,dt);
                    else if (!actor.isBus) NextGate(actor);
                    else if (actor.dwelling && Time.time >= actor.dwellUntil) { actor.dwelling = false; NextGate(actor); }
                    else
                    {
                        gap = Mathf.Max(0f, toLine);
                        if (toLine < .18f && !actor.dwelling) { actor.dwellUntil = Time.time + 5f; actor.dwelling = true; }
                    }
                }
                else intersectionUid = gateUid;
            }

            foreach (var other in Nearby(actor.position, CellSize))
            {
                if (other == actor || other.lane != actor.lane) continue;
                float alongLane = Mathf.Repeat((float)((other.distance - actor.distance) % actor.lane.Length), actor.lane.Length);
                float laneSpace = Mathf.Max(0f, alongLane - actor.halfLength - other.halfLength - (walking ? .35f : VehicleStandstillGap));
                if (laneSpace < gap) gap = laneSpace;
            }

            if (intersectionUid >= 0 && !ClearToCross(actor, intersectionUid, gateToLine, gap, float.PositiveInfinity))
                gap = Mathf.Min(gap, Mathf.Max(0f, gateToLine));

            float brake = walking ? 3f : actor.comfortBrake;
            target = Mathf.Min(target, Mathf.Sqrt(2f * brake * gap));
            actor.speed = Mathf.MoveTowards(actor.speed, target, (target < actor.speed ? brake : actor.accelRate) * dt);
            float step = Mathf.Min(actor.speed * dt, gap);
            actor.speed = dt > 1e-5f ? step / dt : 0f;
            actor.lastBraking = actor.speed < .25f && gap < 4f;
            actor.lastTurnSignal = actor.laneChangeElapsed < actor.laneChangeDuration ? actor.laneChangeSide : 0;
            if (step <= 0f) return;

            var oldCell = CellAt(actor.position);
            actor.distance += step;
            if (actor.laneChangeElapsed < actor.laneChangeDuration)
                actor.laneChangeElapsed = Mathf.Min(actor.laneChangeDuration,
                    actor.laneChangeElapsed + step * actor.laneChangeDuration / actor.laneChangeLength);
            actor.position = DrivingPosition(actor, 0f);
            float lookDist = walking ? .35f : 1.8f;
            Vector3 heading = DrivingPosition(actor, lookDist) - DrivingPosition(actor, -lookDist);
            AlignToTravel(actor,heading,step);

            var newCell = CellAt(actor.position);
            if (oldCell != newCell)
            {
                if (cells.TryGetValue(oldCell, out var list)) list.Remove(actor);
                AddToCell(newCell, actor);
            }
            // Skip kinematic Rigidbody broadphase sync beyond 450m; update transform directly.
            actor.root.SetPositionAndRotation(actor.position, Quaternion.LookRotation(actor.forward));
        }

        private void Advance(Actor actor, float dt) => AdvanceActor(actor, dt, skipStaticProbe: false, deferVisuals: false);

        private void AdvanceActor(Actor actor, float dt, bool skipStaticProbe, bool deferVisuals)
        {
            bool walking = actor.lane.walking;
            obstacleRouteSampleCount = 0;

            float gap = float.PositiveInfinity;
            float trafficAheadGap = float.PositiveInfinity;
            float target = actor.cruise;
            float trafficAheadTarget = actor.cruise;
            float leadSpeed = actor.cruise;
            float deceleration = walking ? 3f : actor.comfortBrake;
            float previousSpeed = actor.speed;
            float gateToLine = float.PositiveInfinity;
            int turnSignal = 0;
            int intersectionUid = -1;
            actor.readyForGate = false;

            if (actor.lane.gates != null && actor.lane.gates.Length != 0)
            {
                Gate gate = actor.lane.gates[actor.gateIndex];
                int gateUid = actor.lane.gateUids[actor.gateIndex];
                float toLine = (float)(actor.gateDistance - actor.distance) - (gate.stop ? 0f : actor.halfLength + .22f);
                gateToLine = toLine;
                if (gate.busStop)
                {
                    if (gate.stop)
                    {
                        gap = BusStopGap(actor,gate.stop,toLine,dt);
                        if (!float.IsPositiveInfinity(gap)) leadSpeed=0;
                    }
                    else if (!actor.isBus) NextGate(actor);
                    else if (actor.dwelling && Time.time >= actor.dwellUntil)
                    {
                        actor.dwelling = false;
                        NextGate(actor);
                    }
                    else
                    {
                        gap = Mathf.Max(0f, toLine);
                        leadSpeed = 0f;
                        if (toLine < .18f && !actor.dwelling)
                        {
                            actor.dwellUntil = Time.time + 5f;
                            actor.dwelling = true;
                        }
                    }
                }
                else
                {
                    if (gate.turning && toLine < 28f && !walking && gateUid >= 0 && gateUid < gateTurnSigns.Length)
                        turnSignal = gateTurnSigns[gateUid];
                    if (gate.turning && toLine < 20f) target = Mathf.Min(target, actor.lane.highway ? 8.5f : 5.4f);
                    intersectionUid = gateUid;
                }
            }
            if (actor.reservations.Count != 0 && !walking)
            {
                bool inTurningGate = false;
                for (int r = 0; r < actor.reservations.Count; r++)
                {
                    int resUid = actor.reservations[r].gateUid;
                    if (gateMetas[resUid].gate.turning)
                    {
                        inTurningGate = true;
                        if (turnSignal == 0 && resUid >= 0 && resUid < gateTurnSigns.Length)
                            turnSignal = gateTurnSigns[resUid];
                    }
                }
                target = Mathf.Min(target, inTurningGate ? 6.8f : (actor.lane.highway ? 18.5f : 8.5f));
            }

            // Longitudinal car-following AND cross-modal yield to pedestrians already on roadway.
            bool walkerCloseBehind = false;
            bool yieldForEmergency = false;
            foreach (var other in Nearby(actor.position, CellSize))
            {
                if (other == actor) continue;
                Vector3 offset = other.position - actor.position;
                if (offset.sqrMagnitude > 72f * 72f || Mathf.Abs(offset.y) > 3.5f) continue;

                // Exact station gaps also work on bends and across the closed-lane seam.
                if (other.lane == actor.lane)
                {
                    float alongLane = Mathf.Repeat((float)((other.distance - actor.distance) % actor.lane.Length), actor.lane.Length);
                    float behindLane = actor.lane.Length - alongLane;
                    if (walking && behindLane > .05f && behindLane < 5.5f) walkerCloseBehind = true;
                    if (!walking && !actor.isEmergency && other.isEmergency && behindLane > .5f && behindLane < 34f && other.speed > actor.speed + .5f)
                        yieldForEmergency = true;
                    float laneSpace = Mathf.Max(0f, alongLane - actor.halfLength - other.halfLength - (walking ? .35f : VehicleStandstillGap));
                    if (laneSpace < gap) { gap = laneSpace; leadSpeed = other.speed; }
                    if (laneSpace < trafficAheadGap)
                    {
                        trafficAheadGap = laneSpace;
                        trafficAheadTarget = other.speed;
                    }
                    if (walking && laneSpace < actor.speed * .95f) target = Mathf.Min(target, other.speed);
                    continue;
                }

                // Reservation holders keep priority. Physical occupancy remains a stop condition for everyone.
                bool onRoad = !other.lane.walking || walking || other.position.y < actor.position.y + .095f;
                if (onRoad)
                {
                    float routeGap = RouteObstacleGap(actor, other.position, other.forward, other.halfLength,
                        other.halfWidth, other.forward * other.speed, ShouldYieldTo(actor, other));
                    if (routeGap < gap) { gap = routeGap; leadSpeed = other.speed; }
                }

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
                        if (safeSpace < gap) { gap = safeSpace; leadSpeed = 0f; }
                    }
                    continue;
                }

                if (Vector3.Dot(actor.forward, other.forward) < .45f) continue;
                float longitudinal = Vector3.Dot(offset, actor.forward);
                float lateral = Mathf.Abs(offset.x * actor.forward.z - offset.z * actor.forward.x);
                if (longitudinal <= 0f || lateral >= actor.halfWidth + other.halfWidth + .12f) continue;
                float space = Mathf.Max(0f, longitudinal - actor.halfLength - other.halfLength - (walking ? .35f : VehicleStandstillGap));
                if (space < gap) { gap = space; leadSpeed = other.speed; }
                if (space < trafficAheadGap)
                {
                    trafficAheadGap = space;
                    trafficAheadTarget = other.speed;
                }
                if (walking && space < actor.speed * .95f) target = Mathf.Min(target, other.speed);
            }

            bool liveWorld = Application.isPlaying && player != null;
            bool playerApproachingBehind = false;
            bool playerPassingLeft = false;
            float pGap = float.PositiveInfinity;
            if (player != null && playerBody != null && player.gameObject.activeInHierarchy)
            {
                pGap = PlayerGap(actor);
                float pFwdSpeed = Mathf.Max(0f, Vector3.Dot(playerBody.linearVelocity, actor.forward));
                if (pGap < gap) { gap = pGap; leadSpeed = pFwdSpeed; }
                if (pGap < trafficAheadGap)
                {
                    trafficAheadGap = pGap;
                    trafficAheadTarget = pFwdSpeed;
                }
                if (!walking)
                {
                    Vector3 delta = playerBody.position - actor.position;
                    if (delta.sqrMagnitude <= 44f * 44f && Mathf.Abs(delta.y) < 3.5f)
                    {
                        float ahead = Vector3.Dot(delta, actor.forward);
                        Vector3 actorRight = new Vector3(actor.forward.z, 0f, -actor.forward.x);
                        float signedSide = Vector3.Dot(delta, actorRight);
                        bool playerHonkedRecently = Time.time - lastPlayerHornTime < 1.5f;
                        if (ahead < -actor.halfLength && Mathf.Abs(signedSide) < actor.halfWidth + 1.5f &&
                            (pFwdSpeed > actor.speed + 2.5f ||
                             player.NitroActive ||
                             player.HighBeamOn ||
                             playerHonkedRecently ||
                             playerBody.linearVelocity.magnitude > actor.cruise * 1.15f))
                        {
                            playerApproachingBehind = true;
                            playerPassingLeft = signedSide < 0f;
                        }
                    }
                }
            }

            if (footPlayerPresent)
            {
                float footGap = RouteObstacleGap(actor, footPosition, footForward,
                    AuroraWalkaround.FootRadius, AuroraWalkaround.FootRadius, footVelocity, true);
                if (footGap < gap) { gap = footGap; leadSpeed = 0f; }
                if (footGap < trafficAheadGap) { trafficAheadGap = footGap; trafficAheadTarget = 0f; }
            }

            if (skipStaticProbe)
            {
                actor.obstacleStation = double.PositiveInfinity;
            }
            else if (Time.time >= actor.nextObstacleCheck)
            {
                actor.nextObstacleCheck = Time.time + .20f;
                actor.obstacleStation = actor.distance + StaticObstacleGap(actor);
            }
            float obstacleGap = Mathf.Max(0f, (float)(actor.obstacleStation - actor.distance));
            if (obstacleGap < gap) { gap = obstacleGap; leadSpeed = 0f; }
            if (obstacleGap < trafficAheadGap)
            {
                trafficAheadGap = obstacleGap;
                trafficAheadTarget = 0f;
            }
            if (obstacleGap < .05f) actor.yieldUntil = Time.time + .25f;
            if (Time.time < actor.yieldUntil) { gap = 0f; leadSpeed = 0f; }

            if (intersectionUid >= 0 && !ClearToCross(actor, intersectionUid, gateToLine, gap, obstacleGap))
            {
                float gateGap = Mathf.Max(0f, gateToLine);
                if (gateGap < gap) { gap = gateGap; leadSpeed = 0f; }
            }

            // Keep the queues in their approach lanes, and pass only where the merge can finish before a crossing.
            actor.laneChangeDelay = Mathf.Max(0f, actor.laneChangeDelay - dt);
            if (!walking && !skipStaticProbe && actor.laneChangeElapsed >= actor.laneChangeDuration &&
                actor.laneChangeDelay <= 0f && actor.reservations.Count == 0 && gateToLine > 24f &&
                !actor.isBus)
            {
                float lookForPassing = Mathf.Clamp(actor.speed * 2.4f + 12f, 18f, 65f);
                bool impeded = trafficAheadGap < lookForPassing && trafficAheadTarget < actor.cruise - 1.8f;
                bool yielding = playerApproachingBehind || yieldForEmergency;
                bool returning = !impeded && !yielding && actor.returnLane != null;
                if (impeded || yielding || returning)
                {
                    actor.laneChangeDelay = .18f + (actor.priority % 5) * .025f;
                    if (TryEvaluateLaneChange(actor, trafficAheadGap, returning, yielding,
                        playerApproachingBehind ? playerPassingLeft : false,
                        out float newGap, out float newLeadSpeed))
                    {
                        gap = newGap;
                        leadSpeed = newLeadSpeed;
                        target = actor.cruise;
                    }
                }
            }

            float humanLookYaw = 0f;
            float humanLookPitch = 0f;
            bool shieldRain = false;
            bool holdUmbrella = false;
            bool holdPhone = false;
            bool photoTaking = false;
            bool waving = false;
            bool startled = false;
            float lateralVisual = 0f;

            if (walking)
            {
                if (liveWorld)
                {
                    float hour = AuroraGameSettings.HasInstance && AuroraGameSettings.Instance != null
                        ? AuroraGameSettings.Instance.TimeOfDayHours
                        : 11.5f;
                    if (hour < 5.2f || hour > 22.5f) target *= 0.86f;
                    else if ((hour >= 7.0f && hour <= 9.0f) || (hour >= 16.5f && hour <= 18.5f)) target *= 1.08f;

                    float rain = AuroraEnvironmentController.Current != null ? AuroraEnvironmentController.Current.RainIntensity : 0f;
                    if (rain > .22f)
                    {
                        target *= actor.pedPersonality == PedestrianPersonality.Commuter ? 1.32f : 1.18f;
                        holdUmbrella = (actor.priority % 5) != 0;
                        shieldRain = !holdUmbrella;
                        actor.scenicPauseUntil = 0f;
                    }

                    if (actor.reservations.Count > 0)
                    {
                        int resUid = actor.reservations[0].gateUid;
                        Gate crossGate = (resUid >= 0 && resUid < gateMetas.Length)
                            ? gateMetas[resUid].gate
                            : actor.lane.gates[actor.gateIndex];
                        bool redAtCross = crossGate.signalOffset >= 0 && AuroraTrafficSignal.ColourAt(crossGate.eastWest, crossGate.signalOffset, signalTime) != 2;
                        bool fastCarNear = playerBody != null && (playerBody.position - actor.position).sqrMagnitude < 34f * 34f &&
                            playerBody.linearVelocity.magnitude > 7f;
                        if (redAtCross || fastCarNear)
                        {
                            actor.panicJogUntil = Mathf.Max(actor.panicJogUntil, Time.time + 1.2f);
                        }
                    }

                    if (Time.time - lastPlayerHornTime < 1.2f)
                    {
                        Vector3 toHorn = lastPlayerHornPos - actor.position;
                        if (toHorn.sqrMagnitude < 24f * 24f && Mathf.Abs(toHorn.y) < 4f)
                        {
                            humanLookYaw = Vector3.SignedAngle(actor.forward, Vector3.ProjectOnPlane(toHorn, Vector3.up), Vector3.up);
                            actor.startleUntil = Mathf.Max(actor.startleUntil, Time.time + .75f);
                            actor.scenicPauseUntil = 0f;
                            float fwdProject = Vector3.Dot(actor.position - lastPlayerHornPos, lastPlayerHornForward);
                            if (actor.reservations.Count > 0 || (fwdProject > 0f && fwdProject < 14f && toHorn.sqrMagnitude < 12f * 12f))
                            {
                                actor.panicJogUntil = Mathf.Max(actor.panicJogUntil, Time.time + 2.5f);
                            }
                        }
                    }

                    if (Time.time < actor.panicJogUntil)
                    {
                        target = Mathf.Max(target, 2.75f);
                    }
                    else if (rain < .20f && actor.reservations.Count == 0 && gateToLine > 10f &&
                             (actor.pedPersonality == PedestrianPersonality.Relaxed ||
                              actor.pedPersonality == PedestrianPersonality.Friendly ||
                              actor.pedPersonality == PedestrianPersonality.Tourist))
                    {
                        if (Time.time < actor.scenicPauseUntil)
                        {
                            if (walkerCloseBehind) actor.scenicPauseUntil = 0f;
                            else
                            {
                                target = 0f;
                                humanLookYaw = (actor.priority % 2 == 0 ? 44f : -44f);
                                if (actor.pedPersonality == PedestrianPersonality.Tourist)
                                {
                                    photoTaking = true;
                                    holdPhone = true;
                                }
                            }
                        }
                        else if (!walkerCloseBehind && Time.time >= actor.scenicPauseCooldown && actor.speed > .5f)
                        {
                            float trigger = actor.pedPersonality == PedestrianPersonality.Tourist ? .024f : .012f;
                            if (Mathf.Repeat(Time.time * .08f + actor.scanPhase, 1f) < trigger)
                            {
                                actor.scenicPauseUntil = Time.time + 2.6f + (actor.priority % 4) * .5f;
                                actor.scenicPauseCooldown = actor.scenicPauseUntil + 24f + (actor.priority % 7) * 3.2f;
                            }
                        }
                    }

                    if (!holdUmbrella && !photoTaking &&
                        (actor.pedPersonality == PedestrianPersonality.Commuter || actor.pedPersonality == PedestrianPersonality.Relaxed))
                    {
                        if (actor.speed < .25f && intersectionUid >= 0 && gateToLine < 4.5f)
                        {
                            holdPhone = (actor.priority % 3) != 0;
                            humanLookPitch = holdPhone ? 18f : 0f;
                        }
                        else if (Mathf.Sin(Time.time * .24f + actor.scanPhase) > .78f && actor.reservations.Count == 0)
                        {
                            holdPhone = true;
                            humanLookPitch = 16f;
                        }
                    }

                    if (intersectionUid >= 0 && gateToLine > 0f && gateToLine < 4.5f && actor.speed < .8f)
                    {
                        if (!holdPhone) humanLookYaw = Mathf.Sin(Time.time * 2.4f + actor.scanPhase) * 48f;
                    }
                    else if (footPlayerPresent)
                    {
                        Vector3 toWalker = footPosition - actor.position;
                        float distSq = toWalker.sqrMagnitude;
                        if (distSq < 7.0f * 7.0f && Mathf.Abs(toWalker.y) < 3f && Vector3.Dot(toWalker, actor.forward) > -1f)
                        {
                            humanLookYaw = Vector3.SignedAngle(actor.forward, Vector3.ProjectOnPlane(toWalker, Vector3.up), Vector3.up);
                            holdPhone = false;
                            humanLookPitch = 0f;
                            if (distSq < 4.0f * 4.0f)
                            {
                                Vector3 rightVec = new Vector3(actor.forward.z, 0f, -actor.forward.x);
                                lateralVisual = Vector3.Dot(toWalker, rightVec) >= 0f ? -.24f : .24f;
                            }
                            if (distSq < 4.2f * 4.2f &&
                                (actor.pedPersonality == PedestrianPersonality.Friendly || (actor.priority % 4) == 0) &&
                                Time.time > actor.waveUntil + 8f)
                            {
                                actor.waveUntil = Time.time + 2.1f;
                            }
                        }
                    }
                    else if (playerBody != null)
                    {
                        Vector3 toCar = playerBody.position - actor.position;
                        if (toCar.sqrMagnitude < 20f * 20f && Mathf.Abs(toCar.y) < 3f &&
                            (player.NitroActive || playerBody.linearVelocity.magnitude > 12f))
                        {
                            humanLookYaw = Vector3.SignedAngle(actor.forward, Vector3.ProjectOnPlane(toCar, Vector3.up), Vector3.up);
                            if (actor.pedPersonality == PedestrianPersonality.Tourist && !holdUmbrella)
                            {
                                photoTaking = true;
                                holdPhone = true;
                            }
                        }
                    }

                    if (lateralVisual == 0f && actor.reservations.Count == 0 && gateToLine > 6f &&
                        (actor.pedPersonality == PedestrianPersonality.Relaxed || actor.pedPersonality == PedestrianPersonality.Friendly))
                    {
                        lateralVisual = (actor.priority % 2 == 0 ? 0.13f : -0.13f);
                    }

                    waving = Time.time < actor.waveUntil;
                    startled = Time.time < actor.startleUntil;
                }

                target = Mathf.Min(target, Mathf.Sqrt(2f * deceleration * gap));
                float pedAccel = (Time.time < actor.panicJogUntil || target > 2.2f) ? 3.2f : 1.5f;
                actor.speed = Mathf.MoveTowards(actor.speed, target, (target < actor.speed ? deceleration : pedAccel) * dt);
            }
            else
            {
                float wetGrip = AuroraEnvironmentController.Current != null
                    ? Mathf.Clamp(AuroraEnvironmentController.Current.WetGripMultiplier, .55f, 1f) : 1f;
                float weatherSpeedScale = Mathf.Lerp(.85f, 1f, Mathf.InverseLerp(.75f, 1f, wetGrip));
                target *= weatherSpeedScale;

                // Smooth curvature lookahead slowing before sharp bends.
                float effectiveBrake = actor.comfortBrake * wetGrip;
                float lookSpan = Mathf.Clamp(actor.speed * 1.4f, 12f, 44f);
                for (float look = 8f; look <= lookSpan; look += 10f)
                {
                    actor.lane.At(actor.distance + look - 4f, out Vector3 tIn);
                    actor.lane.At(actor.distance + look + 4f, out Vector3 tOut);
                    Vector2 in2 = new Vector2(tIn.x, tIn.z);
                    Vector2 out2 = new Vector2(tOut.x, tOut.z);
                    if (in2.sqrMagnitude < 1e-5f || out2.sqrMagnitude < 1e-5f) continue;
                    float angleRad = Vector2.Angle(in2, out2) * Mathf.Deg2Rad;
                    float curvature = angleRad / 8f;
                    if (curvature <= .008f) continue;
                    float latAccel = (actor.lane.highway ? 5.4f : 4.2f) * wetGrip;
                    float bendSpeed = Mathf.Max(3.5f, Mathf.Sqrt(latAccel / curvature));
                    float approachSpeed = Mathf.Sqrt(bendSpeed * bendSpeed + 2f * effectiveBrake * Mathf.Max(0f, look - 4f));
                    target = Mathf.Min(target, approachSpeed);
                }

                // IDM-inspired car-following with hard kinematic stopping safety cap.
                float v = actor.speed;
                float v0 = Mathf.Max(.01f, target);
                float safeBrake = Mathf.Max(2.8f, actor.comfortBrake * 1.35f * wetGrip);
                float kinematicCap = Mathf.Sqrt(2f * safeBrake * gap);

                float accel;
                if (v > v0)
                {
                    accel = -effectiveBrake * Mathf.Clamp((v - v0) / 3f, .35f, 1.5f);
                }
                else
                {
                    float ratio = Mathf.Clamp01(v / v0);
                    float ratio2 = ratio * ratio;
                    accel = actor.accelRate * (1f - ratio2 * ratio2);
                }

                if (gap < 90f)
                {
                    float dv = v - leadSpeed;
                    float sStar = .45f + Mathf.Max(0f, v * actor.timeHeadway +
                        (v * dv) / (2f * Mathf.Sqrt(actor.accelRate * effectiveBrake)));
                    float ratio = sStar / Mathf.Max(.2f, gap);
                    accel -= actor.accelRate * ratio * ratio;
                }

                accel = Mathf.Max(-safeBrake, accel);
                // A stopped driver reacts once the gap in front actually opens.
                if (v < .25f && gap < 1.15f && leadSpeed < .8f)
                    actor.startDelay = .32f + (actor.priority % 7) * .06f;
                else actor.startDelay = Mathf.Max(0f, actor.startDelay - dt);
                actor.speed = actor.startDelay > 0f && v < .25f ? 0f : Mathf.Clamp(v + accel * dt, 0f, kinematicCap);
            }

            float step = Mathf.Min(actor.speed * dt, gap);
            actor.speed = dt > 1e-5f ? step / dt : 0f;

            if (!walking && liveWorld)
            {
                bool blockedAtGreen = pGap < 6.8f && actor.speed < 1.0f &&
                    playerBody != null && playerBody.linearVelocity.sqrMagnitude < 6.25f &&
                    (intersectionUid < 0 || CanProceedOnSignal(actor, actor.lane.gates[actor.gateIndex], gateToLine));
                if (blockedAtGreen) actor.blockedByPlayerTime += dt;
                else actor.blockedByPlayerTime = Mathf.Max(0f, actor.blockedByPlayerTime - dt * 1.5f);

                float hornWait = actor.driverPersonality == DriverPersonality.Assertive ? 1.9f
                    : (actor.driverPersonality == DriverPersonality.Normal ? 2.8f : 4.2f);
                if (actor.blockedByPlayerTime >= hornWait && Time.time >= actor.nextHornTime && Time.time >= globalNpcHornCooldown &&
                    viewCamera != null && (viewCamera.position - actor.position).sqrMagnitude < 32f * 32f)
                {
                    AuroraAudioSystem.Current?.PlayNpcHorn(actor.position, actor.hornPitch, .44f);
                    actor.nextHornTime = Time.time + 9.5f + (actor.priority % 5) * 1.4f;
                    globalNpcHornCooldown = Time.time + 2.4f;
                    if (actor.driverPersonality == DriverPersonality.Assertive)
                        actor.highBeamFlashUntil = Time.time + .55f;
                }
            }

            float accelMs2 = dt > 1e-4f ? (actor.speed - previousSpeed) / dt : 0f;
            if (walking)
            {
                actor.lookYaw = humanLookYaw;
                actor.lookPitch = humanLookPitch;
                actor.shieldRain = shieldRain;
                actor.holdUmbrella = holdUmbrella;
                actor.holdPhone = holdPhone;
                actor.photoTaking = photoTaking;
                actor.visualLateralShift = lateralVisual;
                actor.waving = waving;
                actor.startled = startled;
            }
            else
            {
                bool braking = previousSpeed - actor.speed > .8f * dt || (actor.speed < .25f && gap < 4f) || actor.dwelling;
                if (actor.laneChangeElapsed < actor.laneChangeDuration) turnSignal = actor.laneChangeSide;
                else if (actor.indicatedLane != null && trafficClock <= actor.indicationExpiry) turnSignal=actor.indicatedSide;
                actor.lastAccelMs2 = accelMs2;
                actor.lastBraking = braking;
                actor.lastTurnSignal = turnSignal;
                actor.visualStepAccum += step;

                if (!deferVisuals)
                {
                    float camDistSq = viewCamera != null ? (viewCamera.position - actor.position).sqrMagnitude : 0f;
                    bool animate = viewCamera == null || camDistSq < 180f * 180f;
                    float steerAngle = 0f;
                    if (animate)
                    {
                        if (actor.speed > .05f)
                        {
                            float axle = Mathf.Clamp(actor.halfLength * .8f, .65f, 3f);
                            Vector3 middle = DrivingPosition(actor, axle);
                            Vector3 next = DrivingPosition(actor, axle * 2f);
                            steerAngle = Mathf.Clamp(Vector3.SignedAngle(middle - actor.position, next - middle, Vector3.up), -34f, 34f);
                        }
                        if (viewCamera == null || camDistSq < 75f * 75f)
                        {
                            float lateralDrift = (liveWorld && actor.laneChangeElapsed >= actor.laneChangeDuration && actor.speed > 2f)
                                ? Mathf.Sin(Time.time * .45f + actor.driftPhase) * .07f
                                : 0f;
                            actor.visuals.ApplyVehicleBodyMotion(accelMs2, actor.speed, steerAngle, lateralDrift, dt);
                        }
                        actor.visuals.Step(step, actor.speed, dt, steerAngle);
                    }
                    if (actor.trafficDriver != null)
                    {
                        Vector3 lookPos = Vector3.zero;
                        bool hasLook = camDistSq < 36f * 36f && TryDriverLookTarget(actor, out lookPos);
                        actor.trafficDriver.Step(camDistSq, step, actor.speed, steerAngle, accelMs2, dt, lookPos, hasLook);
                    }
                    bool darkHeadlights = (AuroraEnvironmentController.Current != null && AuroraEnvironmentController.Current.ShouldAutoHeadlights)
                        || Time.time < actor.highBeamFlashUntil;
                    actor.visuals.UpdateIndicatorsWithHeadlights(braking, turnSignal, animate, Time.time, darkHeadlights);
                    actor.visualStepAccum = 0f;
                }
            }
            if (step <= 0f) return;

            var oldCell = CellAt(actor.position);
            actor.distance += step;
            // Sample both sides so heading changes smoothly, including across the lap seam.
            if (actor.laneChangeElapsed < actor.laneChangeDuration)
                actor.laneChangeElapsed = Mathf.Min(actor.laneChangeDuration,
                    actor.laneChangeElapsed + step * actor.laneChangeDuration / actor.laneChangeLength);
            float lookDist = walking ? .35f : Mathf.Clamp(actor.halfLength * .55f + actor.speed * .10f, .9f, 3f);
            actor.position = DrivingPosition(actor, 0f);
            Vector3 heading = DrivingPosition(actor, lookDist) - DrivingPosition(actor, -lookDist);
            AlignToTravel(actor,heading,step);

            var newCell = CellAt(actor.position);
            if (oldCell != newCell)
            {
                cells[oldCell].Remove(actor);
                AddToCell(newCell, actor);
            }
            actor.body.MovePosition(actor.position);
            actor.body.MoveRotation(Quaternion.LookRotation(actor.forward));
        }

        private static void AlignToTravel(Actor actor,Vector3 heading,float metres)
        {
            if (heading.sqrMagnitude<.0001f) return;
            if (actor.lane.walking) actor.forward=heading.normalized;
            else actor.forward=Vector3.RotateTowards(actor.forward,heading.normalized,
                metres/Mathf.Max(3.6f,actor.halfLength*1.55f),0).normalized;
        }

        private static Vector3 LanePosition(Lane lane, double distance, float offset, float fraction)
        {
            Vector3 point = lane.At(distance, out Vector3 tangent);
            if (offset == 0f || fraction >= 1f) return point;
            float u = Mathf.Clamp01(fraction);
            float blend = u * u * u * (u * (6f * u - 15f) + 10f);
            Vector3 right = new Vector3(tangent.z, 0f, -tangent.x).normalized;
            return point + right * (offset * (1f - blend));
        }

        private static Vector3 DrivingPosition(Actor actor, float ahead)
        {
            float fraction = actor.laneChangeDuration > 0f
                ? actor.laneChangeElapsed / actor.laneChangeDuration + ahead / actor.laneChangeLength : 1f;
            return LanePosition(actor.lane, actor.distance + ahead, actor.laneChangeStartOffset, fraction);
        }

        private bool TryEvaluateLaneChange(Actor actor, float currentGap, bool returning, bool yielding, bool playerPassingLeft,
            out float selectedLeadGap, out float selectedLeadSpeed)
        {
            selectedLeadGap = float.PositiveInfinity;
            selectedLeadSpeed = actor.cruise;

            // Prefer overtaking on the left when impeded, or moving away from a passing player.
            bool firstRight = yielding && playerPassingLeft;
            float mergeLength = Mathf.Clamp(actor.speed * 2.8f, 29f, 76f);
            float gateClearance = Mathf.Max(24f, mergeLength + 8f);
            if (NextGateDistance(actor.lane, (float)(actor.distance % actor.lane.Length), actor.halfLength) <= gateClearance)
                return false;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool goRight = attempt == 0 ? firstRight : !firstRight;
                if (!TryGetAdjacentLane(actor.lane, actor.distance, goRight, out Lane targetLane, out float targetStation, out float lateral))
                    continue;
                if (returning && targetLane != actor.returnLane) continue;
                if (!Permitted(actor.modelName,targetLane)) continue;

                if (!TryGetAdjacentLane(actor.lane, actor.distance + mergeLength, goRight, out Lane aheadLane, out _, out _) ||
                    aheadLane != targetLane)
                    continue;
                if (!TryGetAdjacentLane(actor.lane, actor.distance + mergeLength*.5f, goRight,out var middleLane,out _,out float midOffset) ||
                    middleLane!=targetLane || Mathf.Abs(midOffset-lateral)>.45f) continue;

                if (NextGateDistance(targetLane, targetStation, actor.halfLength) <= gateClearance) continue;

                Vector3 targetPos = targetLane.At(targetStation, out Vector3 targetTan);
                Vector3 targetRight = new Vector3(targetTan.z, 0f, -targetTan.x);
                if (targetRight.sqrMagnitude > 1e-5f) targetRight.Normalize();

                float leadGap = float.PositiveInfinity;
                float leadSpeed = actor.cruise;
                bool lagBlocked = false;

                foreach (var other in Nearby(targetPos, CellSize))
                {
                    if (other == actor || other.lane.walking) continue;
                    if (other.lane == targetLane)
                    {
                        float fwd = Mathf.Repeat((float)((other.distance - targetStation) % targetLane.Length), targetLane.Length);
                        float bwd = targetLane.Length - fwd;
                        if (fwd <= bwd)
                        {
                            float g = Mathf.Max(0f, fwd - actor.halfLength - other.halfLength - VehicleStandstillGap);
                            if (g < leadGap) { leadGap = g; leadSpeed = other.speed; }
                        }
                        else
                        {
                            float lagGap = bwd - actor.halfLength - other.halfLength;
                            if (lagGap < MergeRearClearance(actor.speed, other.speed)) { lagBlocked = true; break; }
                        }
                        continue;
                    }

                    Vector3 delta = other.position - targetPos;
                    if (Mathf.Abs(delta.y) > 3.5f || Vector3.Dot(targetTan, other.forward) < .65f) continue;
                    float side = Mathf.Abs(Vector3.Dot(delta, targetRight));
                    if (side >= actor.halfWidth + other.halfWidth + .65f) continue;
                    float along = Vector3.Dot(delta, targetTan);
                    if (along >= 0f)
                    {
                        float g = Mathf.Max(0f, along - actor.halfLength - other.halfLength - VehicleStandstillGap);
                        if (g < leadGap) { leadGap = g; leadSpeed = other.speed; }
                    }
                    else
                    {
                        float lagGap = -along - actor.halfLength - other.halfLength;
                        if (lagGap < MergeRearClearance(actor.speed, other.speed)) { lagBlocked = true; break; }
                    }
                }
                if (lagBlocked) continue;

                if (player != null && playerBody != null && player.gameObject.activeInHierarchy)
                {
                    Vector3 pCenter = playerChassis != null
                        ? playerChassis.transform.TransformPoint(playerChassis.center)
                        : playerBody.worldCenterOfMass;
                    Vector3 pSize = playerChassis != null
                        ? Vector3.Scale(playerChassis.size, playerChassis.transform.lossyScale) * .5f
                        : new Vector3(1.05f, .8f, 2.45f);
                    float pHalfLen = Mathf.Abs(pSize.z);
                    float pHalfWidth = Mathf.Abs(pSize.x);
                    Vector3 pVel = playerBody.linearVelocity;
                    if (MergeIntersects(actor, targetLane, targetStation, -lateral, mergeLength,
                        pCenter, player.transform.forward, pHalfLen, pHalfWidth, pVel)) continue;

                    Vector3 pDelta = pCenter - targetPos;
                    if (Mathf.Abs(pDelta.y) < 3.5f && Mathf.Abs(Vector3.Dot(pDelta, targetRight)) < actor.halfWidth + pHalfWidth + .8f)
                    {
                        float pAlong = Vector3.Dot(pDelta, targetTan);
                        float pSpeed = Mathf.Max(0f, Vector3.Dot(pVel, targetTan));
                        if (pAlong >= 0f)
                        {
                            float g = Mathf.Max(0f, pAlong - actor.halfLength - pHalfLen - VehicleStandstillGap);
                            if (g < leadGap) { leadGap = g; leadSpeed = pSpeed; }
                        }
                        else
                        {
                            float lagGap = -pAlong - actor.halfLength - pHalfLen;
                            if (lagGap < MergeRearClearance(actor.speed, pSpeed)) continue;
                        }
                    }
                }

                float safeFrontGap = Mathf.Max(10f, actor.speed * actor.timeHeadway + (actor.speed - leadSpeed) * 1.6f);
                if (leadGap < safeFrontGap || (!returning && !yielding && leadGap <= currentGap + 7f)) continue;
                if (returning && leadGap < Mathf.Max(25f, actor.speed * 2.5f)) continue;

                bool sweptClear = true;
                foreach (var other in Nearby(actor.position, mergeLength + 18f))
                {
                    if (other == actor || (other.lane.walking && other.position.y > actor.position.y + .095f)) continue;
                    if (!MergeIntersects(actor, targetLane, targetStation, -lateral, mergeLength, other.position,
                        other.forward, other.halfLength, other.halfWidth, other.forward * other.speed)) continue;
                    sweptClear = false;
                    break;
                }
                if (!sweptClear) continue;

                float staticProbeRange = Mathf.Max(returning ? 35f : 22f, mergeLength + 10f);
                float staticTargetGap = ProbeLaneStaticGap(actor, targetLane, targetStation, actor.position, staticProbeRange, -lateral, mergeLength);
                if (staticTargetGap < staticProbeRange) continue;

                if (actor.indicatedLane != targetLane || trafficClock > actor.indicationExpiry)
                {
                    actor.indicatedLane = targetLane;
                    actor.indicatedSide = goRight ? 1 : -1;
                    actor.indicateSince = trafficClock;
                }
                actor.indicationExpiry = trafficClock + .48f;
                if (trafficClock - actor.indicateSince < 1.3f) return false;
                actor.indicatedLane = null;

                // Commit smooth lane change while updating actor route & gate state cleanly.
                actor.returnLane = returning || targetLane == actor.returnLane ? null : actor.returnLane ?? actor.lane;
                actor.lane = targetLane;
                actor.distance = targetStation;
                SyncActorGate(actor, targetLane, targetStation);
                actor.obstacleStation = targetStation + staticTargetGap;
                actor.nextObstacleCheck = Time.time + .20f;
                actor.laneChangeStartOffset = -lateral;
                actor.laneChangeDuration = LaneChangeDuration;
                actor.laneChangeLength = mergeLength;
                actor.laneChangeElapsed = 0f;
                actor.laneChangeSide = goRight ? 1 : -1;
                actor.laneChangeDelay = 3.5f + ((actor.priority * 13) % 21) * .1f;

                selectedLeadGap = Mathf.Min(leadGap, staticTargetGap);
                selectedLeadSpeed = leadSpeed;
                return true;
            }
            return false;
        }

        private static float MergeRearClearance(float speed, float rearSpeed) =>
            Mathf.Max(8f, Mathf.Max(rearSpeed * .9f + 3f, (rearSpeed - speed) * 2.2f + 4f));

        private static float BusStopGap(Actor actor, AuroraBusStop stop, float toLine, float dt)
        {
            if (actor.busService == null || actor.busService.CanPass(stop)) { NextGate(actor); return float.PositiveInfinity; }
            if (!actor.dwelling && toLine > .10f && (toLine > 1.2f || actor.speed > .45f))
                return Mathf.Max(0,toLine);
            actor.dwelling = true;
            if (!actor.busService.Serve(stop,dt)) return 0f;
            actor.dwelling = false;
            NextGate(actor);
            return float.PositiveInfinity;
        }

        private static bool MergeIntersects(Actor actor, Lane lane, float station, float offset, float length,
            Vector3 obstacle, Vector3 obstacleForward, float halfLength, float halfWidth, Vector3 velocity)
        {
            float duration = Mathf.Clamp(length / Mathf.Max(2f, actor.speed), LaneChangeDuration, 3f);
            if (Mathf.Abs(obstacle.y - actor.position.y) > 3.5f ||
                (obstacle - actor.position).sqrMagnitude > Mathf.Pow(length + velocity.magnitude * duration + actor.halfLength + halfLength + 3f, 2f))
                return false;
            Vector3 start = actor.position;
            for (int i = 1; i <= 6; i++)
            {
                float fraction = i / 6f;
                Vector3 end = LanePosition(lane, station + length * fraction, offset, fraction);
                float gap = AuroraTrafficAvoidance.FootprintGap(start, end, actor.halfLength + .15f, actor.halfWidth + .15f,
                    obstacle + velocity * (duration * (i - 1) / 6f), obstacleForward, halfLength, halfWidth, velocity * (duration / 6f));
                if (!float.IsPositiveInfinity(gap)) return true;
                start = end;
            }
            return false;
        }

        private static float NextGateDistance(Lane lane, float station, float halfLength)
        {
            if (lane.gates == null || lane.gates.Length == 0 || lane.stations == null) return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            for (int i = 0; i < lane.gates.Length; i++)
            {
                if (lane.gates[i].busStop) continue;
                float entry=lane.stations[lane.gates[i].entryPoint];
                float exit=lane.stations[lane.gates[i].exitPoint];
                float travelled=Mathf.Repeat(station-entry,lane.Length);
                if (travelled <= Mathf.Repeat(exit-entry,lane.Length)+halfLength+5f) return 0f;
                float d = Mathf.Repeat(lane.stations[lane.gates[i].entryPoint] - station, lane.Length) - halfLength - .22f;
                if (d >= 0f && d < best) best = d;
            }
            return best;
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

        private static float LookAhead(Actor actor)
        {
            float speed = Mathf.Max(actor.speed, actor.cruise);
            return Mathf.Clamp(speed * speed / (actor.lane.walking ? 6f : 9f) + speed * .5f + 6f, 6f, MaxObstacleLookAhead);
        }

        private float RouteObstacleGap(Actor actor, Vector3 obstacle, Vector3 obstacleForward,
            float halfLength, float halfWidth, Vector3 velocity, bool predict)
        {
            float range = LookAhead(actor);
            if (!predict) range = Mathf.Min(range, actor.lane.walking ? .75f : 4f);
            float reach = range + actor.halfLength + halfLength + (predict ? velocity.magnitude * 2.2f : 0f);
            if ((obstacle - actor.position).sqrMagnitude > reach * reach || Mathf.Abs(obstacle.y - actor.position.y) > 3.5f)
                return float.PositiveInfinity;
            float comfort = actor.lane.walking ? .4f : 1.5f;
            float segmentLength = actor.lane.walking ? WalkingObstacleSegment : VehicleObstacleSegment;
            float predictionSpeed = Mathf.Max(.5f, actor.speed);
            bool movingObstacle = predict && velocity.sqrMagnitude > .01f;
            float gap = float.PositiveInfinity;
            Vector3 start = actor.position;
            int segment = 0;
            for (float travelled = 0f; travelled < range; travelled += segmentLength, segment++)
            {
                float fullStep = travelled + segmentLength;
                float next = Mathf.Min(range, fullStep);
                Vector3 end;
                if (next == fullStep)
                {
                    if (segment == obstacleRouteSampleCount)
                        obstacleRouteSamples[obstacleRouteSampleCount++] = DrivingPosition(actor, next);
                    end = obstacleRouteSamples[segment];
                }
                else
                {
                    end = DrivingPosition(actor, next);
                }
                float local = AuroraTrafficAvoidance.FootprintGap(start, end, actor.halfLength + .08f, actor.halfWidth + .08f,
                    obstacle, obstacleForward, halfLength, halfWidth, Vector3.zero);
                gap = Mathf.Min(gap, travelled + local);
                float time = travelled / predictionSpeed;
                if (movingObstacle && time < 2.2f)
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

        private float StaticObstacleGap(Actor actor) =>
            ProbeLaneStaticGap(actor, actor.lane, actor.distance, actor.position, LookAhead(actor),
                actor.laneChangeStartOffset, actor.laneChangeLength,
                actor.laneChangeDuration > 0f ? actor.laneChangeElapsed / actor.laneChangeDuration : 1f);

        private float ProbeLaneStaticGap(Actor actor, Lane lane, double baseDistance, Vector3 start, float range,
            float offset, float mergeLength, float fraction = 0f)
        {
            float spacing = lane.walking ? 2f : fraction < 1f && mergeLength > 0f ? 2f : 8f;
            for (float travelled = 0f; travelled < range; travelled += spacing)
            {
                float next = Mathf.Min(range, travelled + spacing);
                Vector3 end = LanePosition(lane, baseDistance + next, offset, mergeLength > 0f ? fraction + next / mergeLength : 1f);
                Vector3 direction = end - start;
                Quaternion rotation = Quaternion.LookRotation(direction.sqrMagnitude > .0001f ? direction : actor.forward);
                float local = avoidance.ObstacleGap(actor.root, start + rotation * actor.probeCenter,
                    actor.probeHalfExtents, rotation, direction, actorBodies, playerBody);
                if (!float.IsPositiveInfinity(local)) return Mathf.Max(0f, travelled + local - (lane.walking ? .4f : 1.5f));
                start = end;
            }
            return float.PositiveInfinity;
        }

        private bool ShouldYieldAtCurb(Actor actor, Gate gate)
        {
            if (player == null || playerBody == null || !player.gameObject.activeInHierarchy) return false;
            Vector3 v = playerBody.linearVelocity;
            Vector2 v2 = new Vector2(v.x, v.z);
            float playerSpeed = v2.magnitude;
            if (playerSpeed <= 8f) return false;

            Vector3 start = actor.lane.points[gate.entryPoint];
            Vector3 exit = actor.lane.points[gate.exitPoint];
            Vector3 p = playerBody.position;
            Vector3 span = exit - start;
            float t = Mathf.Clamp01(Vector3.Dot(p - start, span) / Mathf.Max(.1f, span.sqrMagnitude));
            Vector3 near = start + t * span;
            if (Mathf.Abs(p.y - near.y) >= 3.5f) return false;

            Vector2 toCross = new Vector2(near.x - p.x, near.z - p.z);
            float dist = toCross.magnitude;
            if (dist >= 38f) return false;
            float closing = dist > .01f ? Vector2.Dot(v2, toCross / dist) : playerSpeed;
            if (closing <= 4f) return false;
            return dist / closing < 2.6f;
        }

        private bool ClearToCross(Actor actor, int gateUid, float toLine, float gap, float obstacleGap)
        {
            if (toLine > LookAhead(actor)) return true;
            Gate gate = actor.lane.gates[actor.gateIndex];
            float entry = actor.lane.stations[gate.entryPoint];
            float span = Mathf.Repeat(actor.lane.stations[gate.exitPoint] - entry, actor.lane.Length);
            bool permitted = CanProceedOnSignal(actor, gate, toLine);
            float requestWindow = actor.lane.walking ? 2.2f : Mathf.Max(2f, actor.speed * .7f);
            bool approachClear = gap > Mathf.Max(0f, toLine) + (actor.lane.walking ? .12f : .75f) &&
                obstacleGap > Mathf.Max(0f, toLine) + span + actor.halfLength;
            actor.readyForGate = permitted && approachClear && toLine <= requestWindow;

            for (int i = 0; i < actor.reservations.Count; i++)
            {
                if (actor.reservations[i].gateUid != gateUid) continue;
                if (toLine <= 0f || (toLine <= .02f && permitted))
                {
                    NextGate(actor);
                    return true;
                }
                if (actor.readyForGate) return true;
                // The vehicle is still behind the stop line and can give up its place.
                actor.reservations.RemoveAt(i);
                activeReservationCounts[gateUid]--;
                break;
            }

            if (toLine > requestWindow)
                return permitted && approachClear && !HasConflictingReservation(gateUid) && HasExitSpace(actor, gate);
            if (!actor.readyForGate || !CanEnter(actor, gate, gateUid)) return false;
            activeReservationCounts[gateUid]++;
            actor.reservations.Add(new ActiveReservation
            {
                gateUid = gateUid,
                releaseDistance = actor.gateDistance + span + actor.halfLength + .45f
            });
            if (toLine <= .02f) NextGate(actor);
            return true;
        }

        private bool CanEnter(Actor actor, Gate gate, int gateUid)
        {
            if (actor.lane.walking && gate.signalOffset < 0 && ShouldYieldAtCurb(actor, gate)) return false;
            if (HasConflictingReservation(gateUid) || !HasExitSpace(actor, gate)) return false;

            int[] conflicts = conflictingGateUids[gateUid];
            if (conflicts.Length > 0)
            {
                List<Actor> candidates = actors;
                if (junctionWaitersActive)
                {
                    if (!junctionWaiters.TryGetValue(gate.junction, out candidates) || candidates.Count == 0)
                        return true;
                }
                for (int c = 0; c < candidates.Count; c++)
                {
                    Actor other = candidates[c];
                    if (other == actor || !other.readyForGate || other.ticket == 0 || other.ticket >= actor.ticket) continue;
                    bool isConflicting = false;
                    for (int i = 0; i < conflicts.Length; i++)
                        if (conflicts[i] == other.pendingGateUid) { isConflicting = true; break; }
                    if (!isConflicting) continue;

                    Gate next = other.lane.gates[other.gateIndex];
                    float otherToLine = (float)(other.gateDistance - other.distance) - other.halfLength - .22f;
                    if (CanProceedOnSignal(other, next, otherToLine) && !HasConflictingReservation(other.pendingGateUid) && HasExitSpace(other, next))
                        return false;
                }
            }
            return true;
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

        private bool CanProceedOnSignal(Actor actor, Gate gate, float toLine)
        {
            if (gate.signalOffset < 0) return true;
            int colour = AuroraTrafficSignal.ColourAt(gate.eastWest, gate.signalOffset, signalTime);
            if (colour == 2) return true;
            if (colour != 1 || actor.lane.walking || actor.speed <= 3f) return false;
            // A moving driver close enough that a comfortable stop is impossible clears the amber.
            float stoppingDistance = actor.speed * actor.speed / (2f * actor.comfortBrake);
            return toLine < Mathf.Min(stoppingDistance, actor.speed * 1.15f);
        }

        private static void NextGate(Actor actor)
        {
            actor.ticket = 0;
            actor.pendingGateUid = -1;
            actor.readyForGate = false;
            var gates = actor.lane.gates;
            int prior = actor.gateIndex;
            actor.gateIndex = (prior + 1) % gates.Length;
            float delta = actor.lane.stations[gates[actor.gateIndex].entryPoint] - actor.lane.stations[gates[prior].entryPoint];
            actor.gateDistance += delta > 0f ? delta : delta + actor.lane.Length;
        }
    }
}
