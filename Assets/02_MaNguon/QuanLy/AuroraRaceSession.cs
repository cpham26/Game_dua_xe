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
        private const int Checkpoints = 8;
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
            public Transform[] Wheels;
            public float Distance, Speed, Offset, TargetOffset, TopSpeed, Acceleration, Braking, Grip;
            public float Boost = 1f;
            public float BoostCooldown;
            public float StoppingDistance;
            public float Finish = float.PositiveInfinity;
        }

        private readonly AuroraGameModeController.SampledSpline2D route;
        private readonly RoadsterIslandDrive driver;
        private readonly Collider dirt;
        private readonly GameObject root;
        private readonly Material markerMaterial;
        private readonly Transform marker;
        private readonly Rival[] rivals;
        private readonly float start, length, level, corridor, lane;
        private readonly bool street, circuit;
        private float playerDistance = -4f;
        private int nextCheckpoint = 1;
        private float finishTime = float.PositiveInfinity;

        public float Countdown { get; private set; } = StartDelay;
        public float Elapsed { get; private set; }
        public float Time => Finished ? finishTime : Elapsed;
        public float Progress => Mathf.Clamp01(Mathf.Min(playerDistance, NextDistance) / length);
        public bool Finished => !float.IsPositiveInfinity(finishTime);
        public int FieldSize => rivals.Length + 1;
        public IReadOnlyList<Vector2> MapPath { get; }
        public Vector2 NextPoint => route.SampleAt(start + NextDistance, out _);
        private float NextDistance => length * nextCheckpoint / Checkpoints;

        public int Position
        {
            get
            {
                int position = 1;
                foreach (Rival rival in rivals)
                {
                    if (Finished ? rival.Finish < finishTime :
                        !float.IsPositiveInfinity(rival.Finish) || rival.Distance > Mathf.Min(playerDistance, NextDistance))
                        position++;
                }
                return position;
            }
        }

        public AuroraRaceSession(AuroraGameModeController.SampledSpline2D route, RoadsterIslandDrive driver,
            AuroraPlayMode mode, float start, float length, Collider dirt)
        {
            this.route = route;
            this.driver = driver;
            this.start = start;
            this.length = length;
            this.dirt = dirt;
            street = mode == AuroraPlayMode.RaceStreet;
            circuit = mode == AuroraPlayMode.RaceCircuit;
            level = circuit ? 23.20f : 19.50f;
            corridor = circuit ? 13f : street ? 7f : 8f;
            lane = circuit ? 3.1f : street ? Mathf.Max(1.6f, driver.VehicleModel.Size.x * .56f) : 1.9f;
            int mapSegments = Mathf.CeilToInt(length / 8f);
            var mapPoints = new Vector2[mapSegments + 1];
            for (int i = 0; i <= mapSegments; i++)
                mapPoints[i] = route.SampleAt(start + length * i / mapSegments, out _);
            MapPath = mapPoints;

            root = new GameObject("Aurora Race");
            Pose(playerDistance, -lane, out Vector3 playerPose, out Quaternion heading);
            driver.TeleportToPose(playerPose, heading * Vector3.forward);
            driver.SetRaceStartHold(true);

            rivals = new Rival[circuit ? 5 : 3];
            for (int i = 0; i < rivals.Length; i++)
            {
                float distance = -4f - (i + 1) / 2 * GridSpacing;
                float offset = i % 2 == 0 ? lane : -lane;
                float skill = (i * 3 % 5) / 4f;
                float setup = i % 2 == 0 ? 1f : -1f;
                rivals[i] = CreateRival(i, distance, offset, circuit
                    ? driver.NaturalTopSpeed : (street ? 54f : 58f) + setup * 5f,
                    (circuit ? 7.8f : 6.9f + setup * .65f) * Mathf.Lerp(.83f, 1f, skill),
                    Mathf.Lerp(6.1f, circuit ? 11f : 8.2f, skill),
                    (circuit ? 11f : street ? 8f - setup : 6.4f - setup) * Mathf.Lerp(.78f, 1f, skill));
            }

            markerMaterial = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
            marker = new GameObject("Điểm kiểm soát").transform;
            marker.SetParent(root.transform, false);
            float width = circuit ? 20f : street ? 7.7f : 10.2f;
            AddMarkerPart(new Vector3(0f, 3.5f, 0f), new Vector3(width, .18f, .18f));
            AddMarkerPart(new Vector3(-width * .5f, 1.75f, 0f), new Vector3(.18f, 3.5f, .18f));
            AddMarkerPart(new Vector3(width * .5f, 1.75f, 0f), new Vector3(.18f, 3.5f, .18f));
            MoveMarker();
        }

        public void Step(float dt, bool allowRecovery)
        {
            if (Countdown > 0f)
            {
                Countdown = Mathf.Max(0f, Countdown - dt);
                if (Countdown <= 0f) driver.SetRaceStartHold(false);
                return;
            }

            Elapsed += dt;
            foreach (Rival rival in rivals) Advance(rival, dt);
            if (Finished) return;

            Vector3 player = driver.transform.position;
            route.Project(new Vector2(player.x, player.z), out _, out float station, out float error, out _);
            if (error > corridor * corridor)
            {
                // A missed city turn can be recovered without restarting the whole race.
                if (street && allowRecovery && error > 22f * 22f)
                {
                    playerDistance = length * (nextCheckpoint - 1) / Checkpoints - 5f;
                    Pose(playerDistance, -lane, out Vector3 recovery, out Quaternion rotation);
                    driver.TeleportToPose(recovery, rotation * Vector3.forward);
                }
                return;
            }

            float distance = station - start;
            if (route.Closed) distance += Mathf.Round((playerDistance - distance) / route.TotalLength) * route.TotalLength;
            float previous = playerDistance;
            if (route.Closed) distance = Mathf.Max(-35f, distance);
            playerDistance = distance;
            float step = distance - previous;
            float gate = NextDistance;
            if (step <= 0f || step > 12f || previous >= gate || distance < gate) return;

            if (nextCheckpoint == Checkpoints)
                finishTime = Elapsed - dt * Mathf.Clamp01((distance - gate) / step);
            else
                nextCheckpoint++;
            MoveMarker();
        }

        private void Advance(Rival rival, float dt)
        {
            if (rival.Distance >= rival.StoppingDistance - .1f && rival.Speed <= .05f) return;
            float target = float.PositiveInfinity;
            float wetGrip = AuroraEnvironmentController.Current != null
                ? AuroraEnvironmentController.Current.WetGripMultiplier : 1f;
            float lookAhead = Mathf.Clamp(rival.Speed * rival.Speed / (2f * rival.Braking) + 20f, 25f, 360f);
            for (float look = 0f; look <= lookAhead; look += 6f)
            {
                float s = start + rival.Distance + look;
                route.SampleAt(s - 4f, out Vector2 incoming);
                route.SampleAt(s + 4f, out Vector2 outgoing);
                float curvature = Mathf.Abs(Vector2.SignedAngle(incoming, outgoing)) * Mathf.Deg2Rad / 8f;
                if (curvature < .0005f) continue;
                float cornerSpeedSquared = rival.Grip * wetGrip / curvature;
                target = Mathf.Min(target, Mathf.Sqrt(cornerSpeedSquared + 2f * rival.Braking * look));
            }

            float gap = GapAhead(rival, rival.TargetOffset);
            if (Mathf.Abs(rival.Offset - rival.TargetOffset) < .15f && gap < Mathf.Max(11f, rival.Speed * .65f))
            {
                float bestGap = Mathf.Max(12f, gap + 6f);
                float nextOffset = rival.TargetOffset;
                for (int column = -1; column <= 1; column++)
                {
                    if (column == 0 && !circuit) continue;
                    float alternative = column * lane;
                    if (Mathf.Approximately(alternative, rival.TargetOffset)) continue;
                    float space = GapAhead(rival, alternative, checkBehind: true);
                    if (space <= bestGap) continue;
                    bestGap = space;
                    nextOffset = alternative;
                }
                rival.TargetOffset = nextOffset;
            }

            rival.Offset = Mathf.MoveTowards(rival.Offset, rival.TargetOffset, dt * 2.3f);
            gap = GapAhead(rival, rival.Offset);
            bool finished = !float.IsPositiveInfinity(rival.Finish);
            float acceleration = rival.Acceleration;
            if (finished)
            {
                // Finishers clear the line, then roll to a stop.
                float coast = Mathf.Max(0f, rival.StoppingDistance - rival.Distance);
                target = Mathf.Min(target, Mathf.Min(15f, Mathf.Sqrt(2f * rival.Braking * coast)));
            }
            else
            {
                float limit = rival.TopSpeed;
                if (circuit && rival.Distance > 5f)
                {
                    rival.BoostCooldown = Mathf.Max(0f, rival.BoostCooldown - dt);
                    if (target > limit * 1.2f && gap > 35f && rival.Speed > limit * .52f && rival.Boost > .09f)
                    {
                        limit *= 1.28f;
                        acceleration += 5f;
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

            if (gap < 35f && !finished) target = Mathf.Min(target, Mathf.Max(0f, (gap - 5f) * 2.2f));
            rival.Speed = Mathf.MoveTowards(rival.Speed, target, dt * (target < rival.Speed ? rival.Braking : acceleration));
            float step = rival.Speed * dt;
            rival.Distance += step;
            if (!finished && rival.Distance >= length)
                rival.Finish = Elapsed - dt * Mathf.Clamp01((rival.Distance - length) / Mathf.Max(.001f, step));

            Pose(rival.Distance, rival.Offset, out Vector3 position, out Quaternion heading);
            rival.Body.MovePosition(position);
            rival.Body.MoveRotation(heading);
            float radius = (driver.VehicleModel.FrontRadius + driver.VehicleModel.RearRadius) * .5f;
            foreach (Transform wheel in rival.Wheels) wheel.Rotate(Vector3.right, step * Mathf.Rad2Deg / radius, Space.Self);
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

            Vector3 playerDelta = driver.transform.position - rival.Body.position;
            if (playerDelta.sqrMagnitude < 60f * 60f)
            {
                Vector3 forward = rival.Body.rotation * Vector3.forward;
                Vector3 right = rival.Body.rotation * Vector3.right;
                float side = Vector3.Dot(playerDelta, right) + rival.Offset - offset;
                float ahead = Vector3.Dot(playerDelta, forward);
                if (Mathf.Abs(side) < 2.05f && ahead >= (checkBehind ? -8f : 0f))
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
                StoppingDistance = length + (route.Closed ? 150f : 90f) - i * 11f
            };
            var car = new GameObject("Đối thủ " + (i + 1));
            car.transform.SetParent(root.transform, false);
            var wheels = new List<Transform>(4);
            Transform shell = driver.transform.Find("TeslaRoadster_3D_Mesh");
            if (shell != null)
            {
                foreach (MeshFilter part in shell.GetComponentsInChildren<MeshFilter>())
                    CopyVisual(part, car.transform, Liveries[i]);
            }

            foreach (string name in WheelNames)
            {
                Transform spin = driver.transform.Find(name + "/Wheel_SpinRoot");
                if (spin != null && spin.TryGetComponent(out MeshFilter filter))
                {
                    Transform wheel = CopyVisual(filter, car.transform, Liveries[i]);
                    if (wheel != null)
                    {
                        wheels.Add(wheel);
                        Transform tread = spin.Find("Tyre_Tread");
                        if (tread != null && tread.gameObject.activeSelf && tread.TryGetComponent(out MeshFilter treadFilter))
                        {
                            Transform visual = CopyVisual(treadFilter, car.transform, Liveries[i]);
                            if (visual != null) visual.SetParent(wheel, true);
                        }
                    }
                }
            }
            rival.Wheels = wheels.ToArray();
            var collider = car.AddComponent<BoxCollider>();
            AuroraPlayerCar model = driver.VehicleModel;
            collider.center = model.OffRoad ? model.ChassisCenter : new Vector3(0f, .64f, 0f);
            collider.size = model.OffRoad ? model.ChassisSize : new Vector3(1.85f, 1.1f, 4.35f);
            rival.Body = car.AddComponent<Rigidbody>();
            rival.Body.isKinematic = true;
            rival.Body.useGravity = false;
            rival.Body.interpolation = RigidbodyInterpolation.Interpolate;
            Pose(distance, offset, out Vector3 position, out Quaternion rotation);
            car.transform.SetPositionAndRotation(position, rotation);
            rival.Body.position = position;
            rival.Body.rotation = rotation;
            return rival;
        }

        private Transform CopyVisual(MeshFilter source, Transform car, Color livery)
        {
            if (source.sharedMesh == null || !source.TryGetComponent(out MeshRenderer renderer)) return null;
            var part = new GameObject(source.name);
            part.transform.SetParent(car, false);
            part.transform.localPosition = driver.transform.InverseTransformPoint(source.transform.position);
            part.transform.localRotation = Quaternion.Inverse(driver.transform.rotation) * source.transform.rotation;
            part.transform.localScale = source.transform.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
            MeshRenderer target = part.AddComponent<MeshRenderer>();
            target.sharedMaterials = renderer.sharedMaterials;
            if (source.name == "TeslaRoadster_Body")
            {
                var tint = new MaterialPropertyBlock();
                tint.SetColor("_Color", livery);
                target.SetPropertyBlock(tint);
            }
            return part.transform;
        }

        private Vector3 RoadPoint(float distance, float offset)
        {
            Vector2 point = route.SampleAt(start + distance, out Vector2 tangent);
            point += new Vector2(tangent.y, -tangent.x) * offset;
            float y = level;
            if (dirt != null)
            {
                var ray = new Ray(new Vector3(point.x, 900f, point.y), Vector3.down);
                if (dirt.Raycast(ray, out RaycastHit hit, 1100f)) y = hit.point.y;
                else if (Terrain.activeTerrain != null)
                    y = Terrain.activeTerrain.SampleHeight(ray.origin) + Terrain.activeTerrain.transform.position.y;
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

        private void AddMarkerPart(Vector3 position, Vector3 scale)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.GetComponent<Collider>().enabled = false;
            part.GetComponent<MeshRenderer>().sharedMaterial = markerMaterial;
            part.transform.SetParent(marker, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
        }

        private void MoveMarker()
        {
            marker.gameObject.SetActive(!Finished);
            markerMaterial.color = nextCheckpoint == Checkpoints ? new Color(.32f, 1f, .42f) : new Color(.16f, .86f, 1f);
            Pose(NextDistance, 0f, out Vector3 position, out Quaternion rotation);
            marker.SetPositionAndRotation(position, rotation);
        }

        public void Dispose()
        {
            if (driver != null) driver.SetRaceStartHold(false);
            if (root != null)
            {
                root.SetActive(false);
                Object.Destroy(root);
            }
            if (markerMaterial != null) Object.Destroy(markerMaterial);
        }
    }
}
