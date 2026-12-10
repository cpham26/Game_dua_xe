using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraRaceSession : IDisposable
    {
        private const float StartDelay = 3f;
        private const float GridSpacing = 8f;
        private const float MaxGpsStep = 12f;
        private const float DirtEndMargin = 44f;
        private const float UpsideDownDelay = .28f;
        private const float CurvatureStep = 6f;
        private const float DirtHeightStep = 2f;
        private const float DnfTimeoutSeconds = 90f;
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly string[] WheelNames = { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR" };
        private static readonly Color[] Liveries =
        {
            new Color(0.18f, 0.44f, 0.92f), new Color(0.94f, 0.24f, 0.15f),
            new Color(0.90f, 0.64f, 0.10f), new Color(0.23f, 0.78f, 0.50f),
            new Color(0.67f, 0.32f, 0.86f)
        };

        private sealed class Rival
        {
            public Rigidbody Body;
            public BoxCollider Hitbox;
            public Transform[] Wheels;
            public Transform[] FrontSteerPivots;
            public Material HeadlightMat;
            public Material TaillightMat;
            public Vector2 LastGps;
            public float Distance, Speed, Offset, TargetOffset, TopSpeed, Acceleration, Braking, Grip;
            public float FlipTime;
            public float Boost = 1f;
            public float BoostCooldown;
            public float StoppingDistance;
            public float Finish = float.PositiveInfinity;
            public int Style; // 0=ApexHunter, 1=LateBraker, 2=DraftMaster, 3=Defender
            public float LaneDecisionCooldown;
            public float SlipstreamBonus;
            public float VisualSteer;
            public bool LastBraking;
            public bool LastHeadlights;
            public bool LightsInitialized;
        }

        internal readonly struct RaceStanding
        {
            public readonly int Position;
            public readonly string DriverName;
            public readonly float FinishTime;
            public readonly bool IsPlayer;

            public RaceStanding(int position, string driverName, float finishTime, bool isPlayer)
            {
                Position = position;
                DriverName = driverName;
                FinishTime = finishTime;
                IsPlayer = isPlayer;
            }
        }

        private readonly AuroraGameModeController.SampledSpline2D route;
        private readonly RoadsterIslandDrive driver;
        private readonly Collider dirt;
        private readonly BoxCollider playerHitbox;
        private readonly GameObject root;
        private readonly Rival[] rivals;
        private readonly List<Material> ownedMaterials = new List<Material>(12);
        private readonly float[] curvatureTable;
        private readonly float[] bendSignTable;
        private readonly float[] dirtCenterY;
        private readonly float[] dirtCrossSlope;
        private readonly float start, length, level, corridor, lane, safeLateral;
        private readonly bool street, circuit;
        private readonly AuroraRaceDifficulty difficulty;
        private readonly float[] sectorSplits = { float.NaN, float.NaN, float.NaN, float.NaN };
        private float playerDistance = -4f;
        private float playerFlipTime;
        private float playerSlipstreamBonus;
        private Vector2 lastGpsPosition;
        private int announcedMilestones;
        private int classifiedRivals = -1;
        private float finishTime = float.PositiveInfinity;
        private int playerFinishPosition;
        private RaceStanding[] provisionalStandings = Array.Empty<RaceStanding>();
        private RaceStanding[] resultStandings = Array.Empty<RaceStanding>();
        private bool resultsReady;

        public float Countdown { get; private set; } = StartDelay;
        public float Elapsed { get; private set; }
        public float Time => Finished ? finishTime : Elapsed;
        public float Progress => Finished ? 1f : Mathf.Clamp01(playerDistance / length);
        public bool Finished => !float.IsPositiveInfinity(finishTime);
        public int FieldSize => rivals.Length + 1;
        public bool ResultsReady => resultsReady;
        public string CarName { get; }
        public string DifficultyName => difficulty switch
        {
            AuroraRaceDifficulty.Easy => "Dễ",
            AuroraRaceDifficulty.Hard => "Khó",
            _ => "Vừa"
        };
        public IReadOnlyList<float> SectorSplits => sectorSplits;
        public int CompletedSectorCount { get; private set; }
        public IReadOnlyList<RaceStanding> ProvisionalStandings => provisionalStandings;
        public IReadOnlyList<RaceStanding> ResultStandings => resultStandings;
        public IReadOnlyList<Vector2> MapPath { get; }
        public Vector2 FinishPoint => MapPath[MapPath.Count - 1];
        public Vector2 MapStart => route.SampleAt(start + Mathf.Clamp(playerDistance, -MaxGpsStep, length), out _);
        public float RemainingDistance => Finished ? 0f : Mathf.Max(0f, length - playerDistance);
        public int NextMapSample => Mathf.Clamp(Mathf.CeilToInt(Progress * (MapPath.Count - 1)), 0, MapPath.Count - 1);

        public Vector2 GuidePoint(float lookAhead) =>
            route.SampleAt(start + Mathf.Min(length, playerDistance + lookAhead), out _);

        public int Position
        {
            get
            {
                if (Finished) return playerFinishPosition;
                int position = 1;
                foreach (Rival rival in rivals)
                {
                    if (!float.IsPositiveInfinity(rival.Finish) || rival.Distance > playerDistance)
                        position++;
                }
                return position;
            }
        }

        public AuroraRaceSession(AuroraGameModeController.SampledSpline2D route, RoadsterIslandDrive driver,
            AuroraPlayMode mode, float start, float length, Collider dirt, AuroraRaceDifficulty difficulty)
        {
            this.route = route;
            this.driver = driver;
            this.start = start;
            this.length = length;
            this.dirt = dirt;
            this.difficulty = difficulty;
            CarName = driver != null ? driver.ModelName : "Roadster";
            playerHitbox = driver.GetComponent<BoxCollider>();
            street = mode == AuroraPlayMode.RaceStreet;
            circuit = mode == AuroraPlayMode.RaceCircuit;
            level = circuit ? 23.20f : 19.50f;
            corridor = circuit ? 17f : street ? 10.5f : AuroraGameModeController.DirtRaceHalfWidth + 4f;
            safeLateral = Mathf.Max(0f, (circuit ? 10.5f : street ? 6.1f : AuroraGameModeController.DirtRaceHalfWidth - .6f) - driver.VehicleModel.Size.x * .5f);
            lane = circuit ? 3.1f : street ? 2.4f : 2.65f;
            int mapSegments = Mathf.Max(1, Mathf.CeilToInt(length / 4f));
            var mapPoints = new Vector2[mapSegments + 1];
            for (int i = 0; i <= mapSegments; i++)
                mapPoints[i] = route.SampleAt(start + length * i / mapSegments, out _);
            MapPath = mapPoints;

            // Precompute spline curvature & bend sign once so Advance() avoids ~600 binary searches per FixedUpdate.
            int curveCount = Mathf.Max(2, Mathf.CeilToInt(route.TotalLength / CurvatureStep) + 1);
            curvatureTable = new float[curveCount];
            bendSignTable = new float[curveCount];
            for (int i = 0; i < curveCount; i++)
            {
                float s = i * CurvatureStep;
                route.SampleAt(s - 4f, out Vector2 incoming);
                route.SampleAt(s + 4f, out Vector2 outgoing);
                curvatureTable[i] = Mathf.Abs(Vector2.SignedAngle(incoming, outgoing)) * Mathf.Deg2Rad / 8f;
                float bendRight = Vector2.Dot(outgoing, new Vector2(incoming.y, -incoming.x));
                bendSignTable[i] = Mathf.Abs(bendRight) > .08f ? Mathf.Sign(bendRight) : 0f;
            }

            // Pre-sample Dirt Pass elevation & cross-slope once so FixedUpdate avoids 12-21 MeshCollider raycasts/tick.
            if (dirt != null)
            {
                int elevCount = Mathf.Max(2, Mathf.CeilToInt(route.TotalLength / DirtHeightStep) + 1);
                dirtCenterY = new float[elevCount];
                dirtCrossSlope = new float[elevCount];
                for (int i = 0; i < elevCount; i++)
                {
                    Vector2 c = route.SampleAt(i * DirtHeightStep, out Vector2 t);
                    Vector2 r = new Vector2(t.y, -t.x);
                    float yCenter = SampleDirtSurfaceY(c);
                    float yLeft = SampleDirtSurfaceY(c - r * 4f);
                    float yRight = SampleDirtSurfaceY(c + r * 4f);
                    dirtCenterY[i] = yCenter;
                    dirtCrossSlope[i] = Mathf.Clamp((yRight - yLeft) / 8f, -0.35f, 0.35f);
                }
            }

            root = new GameObject("Aurora Race");
            Pose(playerDistance, -lane, out Vector3 playerPose, out Quaternion heading);
            driver.TeleportToRaceRoad(playerPose, heading * Vector3.forward);
            lastGpsPosition = Flat(driver.transform.position);
            driver.SetRaceStartHold(true);
            AuroraAudioSystem.Instance?.PlayRaceCountdown(3);

            rivals = new Rival[circuit ? 5 : 3];
            for (int i = 0; i < rivals.Length; i++)
            {
                float distance = -4f - (i + 1) / 2 * GridSpacing;
                float offset = i % 2 == 0 ? lane : -lane;
                float skill = Mathf.Lerp(.88f, 1.03f, (i * 3 % 5) / 4f);
                (float speed, float acceleration, float brake, float grip) = difficulty switch
                {
                    AuroraRaceDifficulty.Easy => (.69f, 5.6f, 6.5f, 5.4f),
                    AuroraRaceDifficulty.Hard => (1.08f, 13.8f, 14.2f, 13.8f),
                    _ => (.88f, 8.6f, 9.0f, 8.0f),
                };
                float roadSpeed = circuit ? 1f : street ? .84f : .77f;
                float roadGrip = circuit ? 1f : street ? .87f : .79f;
                rivals[i] = CreateRival(i, distance, offset, driver.NaturalTopSpeed * speed * roadSpeed * skill,
                    acceleration * skill, brake * Mathf.Lerp(.85f, 1f, roadGrip), grip * roadGrip * skill);
            }
        }

        public bool Step(float dt)
        {
            if (Countdown > 0f)
            {
                int previousCount = Mathf.CeilToInt(Countdown - .001f);
                Countdown = Mathf.Max(0f, Countdown - dt);
                if (Countdown <= 0f)
                {
                    driver.SetRaceStartHold(false);
                    AuroraAudioSystem.Instance?.PlayRaceGo();
                }
                else
                {
                    int nextCount = Mathf.CeilToInt(Countdown - .001f);
                    if (nextCount < previousCount) AuroraAudioSystem.Instance?.PlayRaceCountdown(nextCount);
                }
                return false;
            }

            Elapsed += dt;
            foreach (Rival rival in rivals) Advance(rival, dt);
            if (Finished)
            {
                UpdateStandings();
                return false;
            }

            Vector3 player = driver.transform.position;
            Vector2 gps = Flat(player);
            float previous = playerDistance;
            bool discontinuous = (gps - lastGpsPosition).sqrMagnitude > MaxGpsStep * MaxGpsStep;
            float distance;
            float error;
            if (!discontinuous)
            {
                // Fast local-window projection avoids scanning 470-1200 spline segments every FixedUpdate.
                distance = ClosestCourseDistance(gps, previous - 24f, previous + 24f, out error);
                if (error > corridor * corridor)
                {
                    route.Project(gps, out _, out float station, out error, out _);
                    distance = UnwrapDistance(station);
                    if (Mathf.Abs(distance - previous) > MaxGpsStep)
                        distance = ClosestCourseDistance(gps, previous - MaxGpsStep, previous + MaxGpsStep, out error);
                }
            }
            else
            {
                route.Project(gps, out _, out float station, out error, out _);
                distance = UnwrapDistance(station);
            }

            playerFlipTime = UpdateFlipTimer(playerFlipTime, driver.transform.up, dt);
            if (playerFlipTime >= UpsideDownDelay || discontinuous || error > corridor * corridor || !InsideCourseEnds(distance) ||
                player.y < RoadPoint(distance, 0f).y - 3f)
            {
                playerSlipstreamBonus = 0f;
                driver.ExternalSlipstreamBonus = 0f;
                RecoverPlayerAt(discontinuous ? lastGpsPosition : gps);
                return true;
            }

            lastGpsPosition = gps;
            playerDistance = distance;
            float playerSlip = ComputePlayerSlipstreamFactor();
            playerSlipstreamBonus = Mathf.MoveTowards(playerSlipstreamBonus, playerSlip * 0.075f, dt * 0.12f);
            driver.ExternalSlipstreamBonus = playerSlipstreamBonus;
            float step = distance - previous;
            if (step > 0f)
            {
                while (CompletedSectorCount < sectorSplits.Length)
                {
                    float gate = length * (CompletedSectorCount + 1) / sectorSplits.Length;
                    if (previous >= gate || distance < gate) break;
                    float gateTime = InterpolateCrossingTime(Elapsed, dt, previous, distance, gate);
                    sectorSplits[CompletedSectorCount] = gateTime;
                    CompletedSectorCount++;
                }
            }
            if (step > 0f && previous < length && distance >= length)
            {
                playerSlipstreamBonus = 0f;
                driver.ExternalSlipstreamBonus = 0f;
                finishTime = InterpolateCrossingTime(Elapsed, dt, previous, distance, length);
                sectorSplits[sectorSplits.Length - 1] = finishTime;
                CompletedSectorCount = sectorSplits.Length;
                playerFinishPosition = CalculateFinishPosition(finishTime, GetRivalFinishTimes());
                Collider[] playerColliders = driver != null ? driver.GetComponentsInChildren<Collider>(true) : Array.Empty<Collider>();
                foreach (Rival rival in rivals)
                {
                    if (rival.Hitbox == null) continue;
                    foreach (Collider pc in playerColliders)
                    {
                        if (pc != null) Physics.IgnoreCollision(pc, rival.Hitbox);
                    }
                }
                UpdateStandings();
                AuroraAudioSystem.Instance?.PlayFinish();
            }
            else
            {
                int milestone = Mathf.Min(3, Mathf.FloorToInt(Progress * 4f));
                if (milestone > announcedMilestones)
                {
                    announcedMilestones = milestone;
                    AuroraAudioSystem.Instance?.PlayCheckpoint();
                }
            }
            return false;
        }

        public void RecoverPlayer() => RecoverPlayerAt(Flat(driver.transform.position));

        private void RecoverPlayerAt(Vector2 gps)
        {
            playerDistance = RejoinDistance(gps, playerDistance, null, false);
            Pose(playerDistance, 0f, out Vector3 position, out Quaternion rotation);
            driver.TeleportToRaceRoad(position, rotation * Vector3.forward);
            playerFlipTime = 0f;
            lastGpsPosition = Flat(driver.transform.position);
        }

        private float RejoinDistance(Vector2 gps, float progress, Rival recovering, bool finished)
        {
            // Rejoin the nearby part of the current lap, including at folded or parallel sections.
            // Limit forward placement so leaving the course cannot award a shortcut or finish.
            float first = progress - corridor * 3f;
            float last = progress;
            if (!route.Closed)
            {
                float lower = DirtEndMargin + 2f - start;
                float upper = route.TotalLength - DirtEndMargin - 2f - start;
                first = Mathf.Clamp(first, lower, upper);
                last = Mathf.Clamp(last, lower, upper);
            }
            if (!finished) last = Mathf.Max(first, Mathf.Min(last, length - .5f));
            float distance = ClosestCourseDistance(gps, first, last, out _);
            float width = driver.VehicleModel.Size.x + .26f;
            float lengthClearance = driver.VehicleModel.Size.z + .45f;
            for (float candidate = distance; candidate >= first; candidate -= 5.5f)
            {
                Vector2 center = route.SampleAt(start + candidate, out Vector2 tangent);
                Vector2 right = new Vector2(tangent.y, -tangent.x);
                bool BlocksCentre(Vector3 position)
                {
                    Vector2 delta = Flat(position) - center;
                    return Mathf.Abs(Vector2.Dot(delta, right)) < width && Mathf.Abs(Vector2.Dot(delta, tangent)) < lengthClearance;
                }
                if (recovering != null && !Finished && BlocksCentre(driver.transform.position)) continue;
                bool clear = true;
                foreach (Rival rival in rivals)
                    if (rival != recovering && BlocksCentre(rival.Body.position)) { clear = false; break; }
                if (clear) return candidate;
            }
            return distance;
        }

        private static float UpdateFlipTimer(float previous, Vector3 up, float dt) =>
            Vector3.Dot(up, Vector3.up) < .35f ? previous + dt : 0f;

        private float UnwrapDistance(float station)
        {
            float distance = station - start;
            if (route.Closed) distance += Mathf.Round((playerDistance - distance) / route.TotalLength) * route.TotalLength;
            return distance;
        }

        private bool InsideCourseEnds(float distance) =>
            route.Closed || (distance + start >= DirtEndMargin && distance + start <= route.TotalLength - DirtEndMargin);

        private float ClosestCourseDistance(Vector2 point, float first, float last, out float error)
        {
            if (!route.Closed)
            {
                first = Mathf.Clamp(first, -start, route.TotalLength - start);
                last = Mathf.Clamp(last, first, route.TotalLength - start);
            }
            Vector2 a = route.SampleAt(start + first, out _);
            float nearest = first;
            error = (point - a).sqrMagnitude;
            for (float s = first; s < last;)
            {
                float next = Mathf.Min(s + 2f, last);
                Vector2 b = route.SampleAt(start + next, out _);
                Vector2 segment = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / Mathf.Max(.0001f, segment.sqrMagnitude));
                float candidateError = (point - (a + segment * t)).sqrMagnitude;
                if (candidateError < error)
                {
                    error = candidateError;
                    nearest = Mathf.Lerp(s, next, t);
                }
                a = b;
                s = next;
            }
            return nearest;
        }

        private static Vector2 Flat(Vector3 point) => new Vector2(point.x, point.z);

        internal static float InterpolateCrossingTime(float elapsedAtStepEnd, float stepSeconds,
            float distanceAtStepStart, float distanceAtStepEnd, float gateDistance)
        {
            float distanceStep = distanceAtStepEnd - distanceAtStepStart;
            if (distanceStep <= 0f || stepSeconds <= 0f) return elapsedAtStepEnd;
            float crossingFraction = Mathf.Clamp01((distanceAtStepEnd - gateDistance) / distanceStep);
            return elapsedAtStepEnd - stepSeconds * crossingFraction;
        }

        private void Advance(Rival rival, float dt)
        {
            Rigidbody body = rival.Body;
            if (body.isKinematic)
            {
                body.isKinematic = false;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }
            float previous = rival.Distance;
            Vector2 gps = Flat(body.position);
            bool discontinuous = (gps - rival.LastGps).sqrMagnitude > MaxGpsStep * MaxGpsStep;
            float observed = ClosestCourseDistance(gps, previous - 8f, previous + MaxGpsStep, out float error);
            Vector2 center = route.SampleAt(start + observed, out Vector2 tangent);
            float offset = Vector2.Dot(gps - center, new Vector2(tangent.y, -tangent.x));
            Vector3 ground = RoadPoint(observed, Mathf.Clamp(offset, -safeLateral, safeLateral));
            bool finished = float.IsFinite(rival.Finish);
            rival.FlipTime = UpdateFlipTimer(rival.FlipTime, body.rotation * Vector3.up, dt);
            if (discontinuous || rival.FlipTime >= UpsideDownDelay || error > corridor * corridor ||
                !InsideCourseEnds(observed) || body.position.y < ground.y - 3f)
            {
                float station = RejoinDistance(discontinuous ? rival.LastGps : gps, previous, rival, finished);
                Pose(station, 0f, out Vector3 rejoin, out Quaternion facing);
                body.position = rejoin + Vector3.up * .12f;
                body.rotation = facing;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                rival.LastGps = Flat(rejoin);
                rival.Distance = station;
                rival.Offset = rival.TargetOffset = rival.Speed = rival.FlipTime = 0f;
                return;
            }
            rival.LastGps = gps;
            rival.Offset = offset;
            rival.Distance = observed;
            Vector3 velocity = body.linearVelocity;
            Vector3 planarVelocity = Vector3.ProjectOnPlane(velocity, Vector3.up);
            rival.Speed = planarVelocity.magnitude;
            float step = observed - previous;
            if (!finished && previous < length && observed >= length)
            {
                rival.Finish = Elapsed - dt * Mathf.Clamp01((observed - length) / Mathf.Max(.001f, step));
                finished = true;
            }

            float target = float.PositiveInfinity;
            float wetGrip = AuroraEnvironmentController.Current != null
                ? AuroraEnvironmentController.Current.WetGripMultiplier : 1f;
            float lookAhead = Mathf.Clamp(rival.Speed * rival.Speed / (2f * rival.Braking) + 20f, 25f, 360f);
            float apexBendSign = 0f;
            float apexBendStrength = 0f;
            float totalLen = Mathf.Max(0.01f, route.TotalLength);
            int tableMax = curvatureTable.Length - 1;
            for (float look = 0f; look <= lookAhead; look += CurvatureStep)
            {
                float s = start + rival.Distance + look;
                float wrappedS = route.Closed ? Mathf.Repeat(s, totalLen) : Mathf.Clamp(s, 0f, totalLen);
                int idx = Mathf.Clamp(Mathf.RoundToInt(wrappedS / CurvatureStep), 0, tableMax);
                float curvature = curvatureTable[idx];
                float localBendSign = bendSignTable[idx];
                if (look >= 12f && look <= 42f && curvature > apexBendStrength && localBendSign != 0f)
                {
                    apexBendSign = localBendSign;
                    apexBendStrength = curvature;
                }
                if (curvature < .0005f) continue;
                float cornerBonus = 1f;
                if (localBendSign != 0f && Mathf.Sign(rival.Offset) == localBendSign && Mathf.Abs(rival.Offset) > lane * .25f)
                {
                    cornerBonus = difficulty == AuroraRaceDifficulty.Hard ? 1.09f
                        : (difficulty == AuroraRaceDifficulty.Normal ? 1.045f : 1f);
                }
                if (rival.Style == 1 && look < 28f && difficulty != AuroraRaceDifficulty.Easy) cornerBonus += .02f;
                float cornerSpeedSquared = rival.Grip * wetGrip * cornerBonus / curvature;
                target = Mathf.Min(target, Mathf.Sqrt(cornerSpeedSquared + 2f * rival.Braking * look));
            }

            rival.LaneDecisionCooldown = Mathf.Max(0f, rival.LaneDecisionCooldown - dt);
            float gap = GapAhead(rival, rival.TargetOffset);
            float slipstream = ComputeSlipstreamFactor(rival);
            float maxDraft = (difficulty == AuroraRaceDifficulty.Easy ? .015f
                : (difficulty == AuroraRaceDifficulty.Normal ? .045f : .075f))
                + (rival.Style == 2 ? .015f : 0f);
            rival.SlipstreamBonus = Mathf.MoveTowards(rival.SlipstreamBonus, slipstream * maxDraft, dt * .09f);

            float passTrigger = Mathf.Max(14f, rival.Speed * (slipstream > .25f ? .98f : .90f));
            if (!finished && Mathf.Abs(rival.Offset - rival.TargetOffset) < .65f && gap < passTrigger)
            {
                float bestGap = Mathf.Max(12f, gap + 6f);
                float nextOffset = rival.TargetOffset;
                int maxColumn = circuit || difficulty != AuroraRaceDifficulty.Easy ? 2 : 1;
                for (int column = -maxColumn; column <= maxColumn; column++)
                {
                    float alternative = column * lane;
                    if (Mathf.Abs(alternative) > safeLateral || Mathf.Approximately(alternative, rival.TargetOffset)) continue;
                    if (IsSideBySideOccupied(rival, alternative)) continue;
                    float space = GapAhead(rival, alternative, checkBehind: true);
                    if (space <= bestGap) continue;
                    if (Mathf.Abs(alternative - rival.Offset) > lane * 1.25f)
                    {
                        float midOffset = (alternative + rival.Offset) * .5f;
                        if (IsSideBySideOccupied(rival, midOffset) || GapAhead(rival, midOffset, checkBehind: true) < 10f) continue;
                    }
                    bestGap = space;
                    nextOffset = alternative;
                }
                if (!Mathf.Approximately(nextOffset, rival.TargetOffset))
                {
                    rival.TargetOffset = nextOffset;
                    rival.LaneDecisionCooldown = 1.4f;
                }
            }
            else if (!finished && rival.LaneDecisionCooldown <= 0f && gap > 22f)
            {
                if (!street && apexBendSign != 0f && apexBendStrength > .0035f)
                {
                    float apexGain = difficulty == AuroraRaceDifficulty.Easy ? .15f
                        : (difficulty == AuroraRaceDifficulty.Normal ? .60f : .95f);
                    if (rival.Style == 0) apexGain = Mathf.Min(1.05f, apexGain + .12f);
                    float desiredOffset = Mathf.Clamp(apexBendSign * safeLateral * .80f * apexGain, -safeLateral, safeLateral);
                    if (!IsSideBySideOccupied(rival, desiredOffset) && GapAhead(rival, desiredOffset, checkBehind: true) > 16f)
                    {
                        rival.TargetOffset = Mathf.MoveTowards(rival.TargetOffset, desiredOffset, lane * .85f);
                        rival.LaneDecisionCooldown = .65f;
                    }
                }
                else if (rival.Style == 3 && difficulty != AuroraRaceDifficulty.Easy && !Finished && IsPlayerDraftingClose(rival, out float playerSideOffset))
                {
                    float defendOffset = Mathf.Clamp(playerSideOffset, -safeLateral * .75f, safeLateral * .75f);
                    if (!IsSideBySideOccupied(rival, defendOffset) && GapAhead(rival, defendOffset, checkBehind: true) > 18f)
                    {
                        rival.TargetOffset = defendOffset;
                        rival.LaneDecisionCooldown = 2.4f;
                    }
                }
            }

            gap = GapAhead(rival, rival.Offset);
            float acceleration = rival.Acceleration * (1f + rival.SlipstreamBonus * 1.4f);
            if (finished)
            {
                // Finishers clear the line, then roll to a stop.
                float coast = Mathf.Max(0f, rival.StoppingDistance - rival.Distance);
                target = Mathf.Min(target, Mathf.Min(15f, Mathf.Sqrt(2f * rival.Braking * coast)));
            }
            else
            {
                float limit = rival.TopSpeed * (1f + rival.SlipstreamBonus);
                if ((circuit || difficulty == AuroraRaceDifficulty.Hard) && rival.Distance > 5f)
                {
                    rival.BoostCooldown = Mathf.Max(0f, rival.BoostCooldown - dt);
                    if (target > limit * 1.05f && gap > 35f && rival.Speed > limit * .52f && rival.Boost > .09f)
                    {
                        limit *= difficulty == AuroraRaceDifficulty.Hard ? 1.20f : 1.13f;
                        acceleration += difficulty == AuroraRaceDifficulty.Hard ? 4.5f : 2.5f;
                        rival.Boost = Mathf.Max(0f, rival.Boost - .23f * dt);
                        rival.BoostCooldown = 1.1f;
                    }
                    else if (rival.BoostCooldown <= 0f)
                    {
                        rival.Boost = Mathf.Clamp01(rival.Boost + .15f * dt);
                    }
                }
                target = Mathf.Min(target, limit);
            }

            if (gap < 45f && !finished)
            {
                float timeGap = difficulty == AuroraRaceDifficulty.Hard ? .48f : .70f;
                target = Mathf.Min(target, Mathf.Max(0f, (gap - 4.6f) / timeGap));
            }
            DriveRival(rival, ground, target, acceleration, wetGrip, dt, finished);
            float radius = (driver.VehicleModel.FrontRadius + driver.VehicleModel.RearRadius) * .5f;
            float spinDelta = rival.Speed * dt * Mathf.Rad2Deg / radius;
            foreach (Transform wheel in rival.Wheels) wheel.Rotate(Vector3.right, spinDelta, Space.Self);
        }

        private void DriveRival(Rival rival, Vector3 ground, float speedTarget, float acceleration, float grip, float dt, bool finished)
        {
            Rigidbody body = rival.Body;
            Vector3 velocity = body.linearVelocity;
            float heightError = ground.y - body.position.y;
            if (heightError < -.65f || heightError > 1.2f || rival.FlipTime > 0f) return;

            float look = Mathf.Clamp(rival.Speed * .24f + 4f, 4f, 22f);
            Vector3 toTarget = RoadPoint(rival.Distance + look, rival.TargetOffset) - body.position;
            Vector3 direction = Vector3.ProjectOnPlane(toTarget, Vector3.up).normalized;
            if (direction.sqrMagnitude < .5f) return;
            Vector3 right = Vector3.Cross(Vector3.up, direction);
            float forward = Vector3.Dot(velocity, direction);
            float gas = Mathf.Clamp((speedTarget - forward) * 3.4f, -rival.Braking, acceleration);
            float steeringGrip = rival.Grip * grip;
            float lateral = Mathf.Clamp(-Vector3.Dot(velocity, right) * 6f, -steeringGrip, steeringGrip);
            Vector3 slope = RoadPoint(rival.Distance + 2f, rival.Offset) - RoadPoint(rival.Distance - 2f, rival.Offset);
            float grade = slope.y / Mathf.Max(1f, Vector3.ProjectOnPlane(slope, Vector3.up).magnitude);
            float suspension = Mathf.Clamp(-Physics.gravity.y + heightError * 74f + (forward * grade - velocity.y) * 11f, -27f, 59f);
            body.AddForce(direction * gas + right * lateral + Vector3.up * suspension, ForceMode.Acceleration);

            Vector3 front = Vector3.ProjectOnPlane(body.rotation * Vector3.forward, Vector3.up).normalized;
            float turn = Vector3.SignedAngle(front, direction, Vector3.up) * Mathf.Deg2Rad;
            Vector3 angular = body.angularVelocity;
            float yaw = Mathf.Clamp(turn * 20f - angular.y * 6f, -19f, 19f);
            Vector3 roadUp = (Vector3.up - direction * grade).normalized;
            Vector3 level = Vector3.Cross(body.rotation * Vector3.up, roadUp) * 18f - Vector3.ProjectOnPlane(angular, Vector3.up) * 4.5f;
            body.AddTorque(level + Vector3.up * yaw, ForceMode.Acceleration);

            // Steer rival front wheel pivots smoothly into turns
            float targetSteer = Mathf.Clamp(turn * Mathf.Rad2Deg * 0.85f, -26f, 26f);
            rival.VisualSteer = Mathf.MoveTowards(rival.VisualSteer, targetSteer, dt * 160f);
            if (rival.FrontSteerPivots != null)
            {
                Quaternion steerQ = Quaternion.Euler(0f, rival.VisualSteer, 0f);
                for (int p = 0; p < rival.FrontSteerPivots.Length; p++)
                    if (rival.FrontSteerPivots[p] != null) rival.FrontSteerPivots[p].localRotation = steerQ;
            }

            // Drive each rival's own brake lights and night headlights independently of the player
            bool brakingNow = gas < -1.4f || (finished && rival.Speed > 1.2f);
            bool headlightsNow = AuroraEnvironmentController.Current != null && AuroraEnvironmentController.Current.ShouldAutoHeadlights;
            if (!rival.LightsInitialized || brakingNow != rival.LastBraking || headlightsNow != rival.LastHeadlights)
            {
                rival.LightsInitialized = true;
                rival.LastBraking = brakingNow;
                rival.LastHeadlights = headlightsNow;
                if (rival.TaillightMat != null)
                {
                    float tailMul = brakingNow ? 3.4f : (headlightsNow ? 1.35f : 0.25f);
                    rival.TaillightMat.SetColor(EmissionColorId, new Color(0.98f, 0.04f, 0.05f) * tailMul);
                }
                if (rival.HeadlightMat != null)
                {
                    float headMul = headlightsNow ? 2.6f : 0.18f;
                    rival.HeadlightMat.SetColor(EmissionColorId, new Color(0.95f, 0.96f, 0.99f) * headMul);
                }
            }
        }

        private float[] GetRivalFinishTimes()
        {
            var times = new float[rivals.Length];
            for (int i = 0; i < rivals.Length; i++) times[i] = rivals[i].Finish;
            return times;
        }

        private void UpdateStandings()
        {
            if (resultsReady || !Finished) return;
            int completed = 0;
            foreach (Rival rival in rivals)
                if (float.IsFinite(rival.Finish)) completed++;
            bool timedOut = (Elapsed - finishTime) >= DnfTimeoutSeconds;
            if (completed == classifiedRivals && !timedOut) return;

            classifiedRivals = completed;
            provisionalStandings = BuildStandings(finishTime, GetRivalFinishTimes());
            if (completed != rivals.Length && !timedOut) return;
            resultStandings = provisionalStandings;
            resultsReady = true;
        }

        internal static int CalculateFinishPosition(float playerTime, float[] rivalTimes)
        {
            int position = 1;
            if (rivalTimes == null) return position;
            for (int i = 0; i < rivalTimes.Length; i++)
                if (float.IsFinite(rivalTimes[i]) && rivalTimes[i] < playerTime) position++;
            return position;
        }

        internal static RaceStanding[] BuildStandings(float playerTime, float[] rivalTimes)
        {
            int rivalCount = rivalTimes != null ? rivalTimes.Length : 0;
            var entries = new List<(string name, float time, bool player, int order)>(rivalCount + 1);
            entries.Add(("Bạn", playerTime, true, -1));
            for (int i = 0; i < rivalCount; i++)
            {
                float time = float.IsFinite(rivalTimes[i]) ? rivalTimes[i] : float.PositiveInfinity;
                entries.Add(($"Tay đua {i + 1}", time, false, i));
            }
            entries.Sort((a, b) =>
            {
                int byTime = a.time.CompareTo(b.time);
                if (byTime != 0) return byTime;
                if (a.player != b.player) return a.player ? -1 : 1;
                return a.order.CompareTo(b.order);
            });

            var standings = new RaceStanding[entries.Count];
            for (int i = 0; i < entries.Count; i++)
                standings[i] = new RaceStanding(float.IsPositiveInfinity(entries[i].time) ? 0 : i + 1,
                    entries[i].name, entries[i].time, entries[i].player);
            return standings;
        }

        private float ComputePlayerSlipstreamFactor()
        {
            if (driver == null || driver.SpeedKmh < 72f) return 0f;
            Vector3 pPos = driver.transform.position;
            Vector3 pFwd = driver.transform.forward;
            Vector3 pRight = driver.transform.right;
            float best = 0f;
            for (int i = 0; i < rivals.Length; i++)
            {
                Rival other = rivals[i];
                if (other == null || other.Body == null) continue;
                Vector3 delta = other.Body.position - pPos;
                if (delta.sqrMagnitude > 30f * 30f) continue;
                float ahead = Vector3.Dot(delta, pFwd);
                float side = Vector3.Dot(delta, pRight);
                if (ahead >= 5f && ahead <= 28f && Mathf.Abs(side) <= 1.75f)
                    best = Mathf.Max(best, 1f - Mathf.InverseLerp(5f, 28f, ahead));
            }
            return best;
        }

        private float ComputeSlipstreamFactor(Rival rival)
        {
            if (rival.Speed < 20f) return 0f;
            float best = 0f;
            foreach (Rival other in rivals)
            {
                if (other == rival) continue;
                float distAhead = other.Distance - rival.Distance;
                if (distAhead < 5f || distAhead > 28f || Mathf.Abs(other.Offset - rival.Offset) > 1.65f) continue;
                best = Mathf.Max(best, 1f - Mathf.InverseLerp(5f, 28f, distAhead));
            }
            if (!Finished && driver != null)
            {
                Vector3 playerDelta = driver.transform.position - rival.Body.position;
                if (playerDelta.sqrMagnitude < 30f * 30f)
                {
                    Vector3 forward = rival.Body.rotation * Vector3.forward;
                    Vector3 right = rival.Body.rotation * Vector3.right;
                    float ahead = Vector3.Dot(playerDelta, forward);
                    float side = Vector3.Dot(playerDelta, right);
                    if (ahead >= 5f && ahead <= 28f && Mathf.Abs(side) <= 1.75f)
                    {
                        best = Mathf.Max(best, 1f - Mathf.InverseLerp(5f, 28f, ahead));
                    }
                }
            }
            return best;
        }

        private bool IsSideBySideOccupied(Rival rival, float candidateOffset)
        {
            foreach (Rival other in rivals)
            {
                if (other == rival) continue;
                if (Mathf.Abs(other.Distance - rival.Distance) < 6.0f &&
                    Mathf.Abs(other.Offset - candidateOffset) < 2.35f) return true;
            }
            if (!Finished && driver != null)
            {
                Vector3 playerDelta = driver.transform.position - rival.Body.position;
                if (playerDelta.sqrMagnitude < 14f * 14f)
                {
                    Vector3 forward = rival.Body.rotation * Vector3.forward;
                    Vector3 right = rival.Body.rotation * Vector3.right;
                    float ahead = Vector3.Dot(playerDelta, forward);
                    float worldLateral = Vector3.Dot(playerDelta, right) + rival.Offset;
                    if (Mathf.Abs(ahead) < 6.0f && Mathf.Abs(worldLateral - candidateOffset) < 2.45f) return true;
                }
            }
            return false;
        }

        private bool IsPlayerDraftingClose(Rival rival, out float playerSideOffset)
        {
            playerSideOffset = 0f;
            if (driver == null) return false;
            Vector3 playerDelta = driver.transform.position - rival.Body.position;
            if (playerDelta.sqrMagnitude > 22f * 22f) return false;
            Vector3 forward = rival.Body.rotation * Vector3.forward;
            Vector3 right = rival.Body.rotation * Vector3.right;
            float ahead = Vector3.Dot(playerDelta, forward);
            if (ahead > -7f || ahead < -20f) return false;
            playerSideOffset = Vector3.Dot(playerDelta, right) + rival.Offset;
            return Mathf.Abs(playerSideOffset) <= safeLateral;
        }

        private float GapAhead(Rival rival, float offset, bool checkBehind = false)
        {
            float gap = float.PositiveInfinity;
            foreach (Rival other in rivals)
            {
                if (other == rival || Mathf.Abs(other.Offset - offset) > 2.05f &&
                    Mathf.Abs(other.TargetOffset - offset) > 2.05f) continue;
                float distance = other.Distance - rival.Distance;
                if (distance >= 0f) gap = Mathf.Min(gap, distance);
                else if (checkBehind && distance > -8f) gap = 0f;
            }

            // A player held at the line by the results panel must not prevent rival classification.
            if (Finished) return gap;
            Vector3 playerDelta = driver.transform.position - rival.Body.position;
            if (playerDelta.sqrMagnitude < 60f * 60f)
            {
                Vector3 forward = rival.Body.rotation * Vector3.forward;
                Vector3 right = rival.Body.rotation * Vector3.right;
                float side = Vector3.Dot(playerDelta, right) + rival.Offset - offset;
                float ahead = Vector3.Dot(playerDelta, forward);
                float playerLateralLimit = street ? Mathf.Max(2.05f, lane + .15f) : 2.05f;
                if (Mathf.Abs(side) < playerLateralLimit && ahead >= (checkBehind ? -8f : 0f))
                    gap = Mathf.Min(gap, Mathf.Max(0f, ahead));
            }
            return gap;
        }

        private Rival CreateRival(int i, float distance, float offset, float top, float acceleration, float braking, float grip)
        {
            var rival = new Rival
            {
                Distance = distance, Offset = offset, TargetOffset = offset,
                TopSpeed = top, Acceleration = acceleration, Braking = braking, Grip = grip,
                Style = i % 4,
                StoppingDistance = length + (route.Closed ? 150f : 90f) - i * 11f
            };
            var car = new GameObject("Đối thủ " + (i + 1));
            car.transform.SetParent(root.transform, false);
            var wheels = new List<Transform>(4);
            var steerPivots = new List<Transform>(2);
            Transform shell = driver.transform.Find("TeslaRoadster_3D_Mesh");
            if (shell != null)
            {
                foreach (MeshFilter part in shell.GetComponentsInChildren<MeshFilter>())
                    CopyVisual(part, car.transform, Liveries[i], rival);
            }

            for (int w = 0; w < WheelNames.Length; w++)
            {
                string name = WheelNames[w];
                Transform spin = driver.transform.Find(name + "/Wheel_SpinRoot");
                if (spin != null && spin.TryGetComponent(out MeshFilter filter))
                {
                    Transform parentForWheel = car.transform;
                    if (w < 2)
                    {
                        var pivot = new GameObject("SteerPivot_" + name).transform;
                        pivot.SetParent(car.transform, false);
                        pivot.localPosition = driver.transform.InverseTransformPoint(spin.position);
                        pivot.localRotation = Quaternion.identity;
                        steerPivots.Add(pivot);
                        parentForWheel = pivot;
                    }
                    Transform wheel = CopyVisual(filter, parentForWheel, Liveries[i], rival);
                    if (wheel != null)
                    {
                        if (w < 2) wheel.localPosition = Vector3.zero;
                        wheels.Add(wheel);
                        Transform tread = spin.Find("Tyre_Tread");
                        if (tread != null && tread.gameObject.activeSelf && tread.TryGetComponent(out MeshFilter treadFilter))
                        {
                            Transform visual = CopyVisual(treadFilter, car.transform, Liveries[i], rival);
                            if (visual != null) visual.SetParent(wheel, true);
                        }
                    }
                }
            }
            rival.Wheels = wheels.ToArray();
            rival.FrontSteerPivots = steerPivots.ToArray();
            var collider = car.AddComponent<BoxCollider>();
            rival.Hitbox = collider;
            AuroraPlayerCar model = driver.VehicleModel;
            collider.center = model.OffRoad ? model.ChassisCenter : new Vector3(0f, .64f, 0f);
            collider.size = model.OffRoad ? model.ChassisSize : new Vector3(1.85f, 1.1f, 4.35f);
            if (playerHitbox != null) collider.sharedMaterial = playerHitbox.sharedMaterial;
            Transform wheelGuards = driver != null ? driver.transform.Find("Vehicle_WheelGuards_Underbody") : null;
            if (wheelGuards != null)
            {
                foreach (Collider guard in wheelGuards.GetComponentsInChildren<Collider>(true))
                {
                    if (guard != null) Physics.IgnoreCollision(guard, collider);
                }
            }
            rival.Body = car.AddComponent<Rigidbody>();
            Rigidbody playerBody = driver.GetComponent<Rigidbody>();
            rival.Body.mass = playerBody != null ? playerBody.mass * (.94f + i % 3 * .03f) : 1450f;
            rival.Body.centerOfMass = new Vector3(0f, .51f + model.RideLift * .65f, 0f);
            rival.Body.isKinematic = true;
            rival.Body.interpolation = RigidbodyInterpolation.Interpolate;
            Pose(distance, offset, out Vector3 position, out Quaternion rotation);
            car.transform.SetPositionAndRotation(position, rotation);
            rival.Body.position = position;
            rival.Body.rotation = rotation;
            rival.LastGps = Flat(position);
            return rival;
        }

        private Transform CopyVisual(MeshFilter source, Transform parent, Color livery, Rival rival)
        {
            if (source.sharedMesh == null || !source.TryGetComponent(out MeshRenderer renderer)) return null;
            string n = source.name;
            if (n == "FrontTrunk_LinedTray") return null;

            var part = new GameObject(n);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = driver.transform.InverseTransformPoint(source.transform.position);
            part.transform.localRotation = Quaternion.Inverse(driver.transform.rotation) * source.transform.rotation;
            part.transform.localScale = source.transform.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
            MeshRenderer target = part.AddComponent<MeshRenderer>();

            Material[] mats = renderer.sharedMaterials;
            if (n.IndexOf("Headlight", StringComparison.OrdinalIgnoreCase) >= 0 && mats != null && mats.Length > 0 && mats[0] != null)
            {
                if (rival.HeadlightMat == null)
                {
                    rival.HeadlightMat = new Material(mats[0]) { name = "Mat_Rival_Headlight", hideFlags = HideFlags.DontSave };
                    ownedMaterials.Add(rival.HeadlightMat);
                }
                target.sharedMaterial = rival.HeadlightMat;
            }
            else if (n.IndexOf("Taillight", StringComparison.OrdinalIgnoreCase) >= 0 && mats != null && mats.Length > 0 && mats[0] != null)
            {
                if (rival.TaillightMat == null)
                {
                    rival.TaillightMat = new Material(mats[0]) { name = "Mat_Rival_Taillight", hideFlags = HideFlags.DontSave };
                    ownedMaterials.Add(rival.TaillightMat);
                }
                target.sharedMaterial = rival.TaillightMat;
            }
            else
            {
                target.sharedMaterials = mats;
            }

            if (IsPaintedPartName(n))
            {
                var tint = new MaterialPropertyBlock();
                tint.SetColor(ColorId, livery);
                target.SetPropertyBlock(tint);
            }
            return part.transform;
        }

        private static bool IsPaintedPartName(string name) =>
            name == "TeslaRoadster_Body" ||
            name == "DriverDoor_Paint" ||
            name == "PassengerDoor_Paint" ||
            name == "FrontTrunk_Paint" ||
            name == "Wing_Paint" ||
            name.StartsWith("Body_", StringComparison.Ordinal);

        private float SampleDirtSurfaceY(Vector2 point)
        {
            var ray = new Ray(new Vector3(point.x, 900f, point.y), Vector3.down);
            if (dirt != null && dirt.Raycast(ray, out RaycastHit hit, 1100f)) return hit.point.y;
            if (Terrain.activeTerrain != null)
                return Terrain.activeTerrain.SampleHeight(ray.origin) + Terrain.activeTerrain.transform.position.y;
            return level;
        }

        private Vector3 RoadPoint(float distance, float offset)
        {
            float s = start + distance;
            Vector2 point = route.SampleAt(s, out Vector2 tangent);
            point += new Vector2(tangent.y, -tangent.x) * offset;
            float y = level;
            if (dirtCenterY != null && dirtCenterY.Length >= 2)
            {
                float clamped = route.Closed
                    ? Mathf.Repeat(s, Mathf.Max(0.01f, route.TotalLength))
                    : Mathf.Clamp(s, 0f, route.TotalLength);
                float f = clamped / DirtHeightStep;
                int i0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, dirtCenterY.Length - 2);
                float u = Mathf.Clamp01(f - i0);
                float centerY = Mathf.Lerp(dirtCenterY[i0], dirtCenterY[i0 + 1], u);
                float crossSlope = Mathf.Lerp(dirtCrossSlope[i0], dirtCrossSlope[i0 + 1], u);
                y = centerY + crossSlope * Mathf.Clamp(offset, -corridor, corridor);
            }
            return new Vector3(point.x, y + .06f, point.y);
        }

        private void Pose(float distance, float offset, out Vector3 position, out Quaternion rotation)
        {
            float last = route.Closed ? distance : Mathf.Min(distance, route.TotalLength - start - 3f);
            position = RoadPoint(last, offset);
            Vector3 forward = RoadPoint(last + 2f, offset) - RoadPoint(last - 2f, offset);
            rotation = Quaternion.LookRotation(forward.sqrMagnitude > .01f ? forward : Vector3.forward);
        }

        public void Dispose()
        {
            if (driver != null)
            {
                driver.ExternalSlipstreamBonus = 0f;
                driver.SetRaceStartHold(false);
            }
            for (int i = 0; i < ownedMaterials.Count; i++)
            {
                if (ownedMaterials[i] != null) Object.Destroy(ownedMaterials[i]);
            }
            ownedMaterials.Clear();
            if (root != null)
            {
                root.SetActive(false);
                Object.Destroy(root);
            }
        }
    }
}
