using System;
using UnityEngine;

namespace TeslaRoadster.UI
{
    // The first point on each closed route is its berth, fishing ground or patrol origin.
    public sealed class AuroraHarbourService : MonoBehaviour
    {
        [SerializeField] private Vector3[] path;
        [SerializeField] private float cruiseSpeed, dwellSeconds;
        [SerializeField] private Transform mainRotor, tailRotor;
        private float[] metres;
        private float station, speed, waiting;
        private AuroraTrafficAvoidance avoidance;
        private BoxCollider bodyCollider;
        private Rigidbody body;
        private Vector3 probeCenter, probeHalfExtents;
        private float nextObstacleCheck;
        private float cachedObstacleGap = float.PositiveInfinity;

        public void Configure(Vector3[] points, float cruise, float dwell, Transform rotor, Transform tail)
        {
            path = points;
            cruiseSpeed = cruise;
            dwellSeconds = dwell;
            mainRotor = rotor;
            tailRotor = tail;
            InitializeRoute();
        }

        private void PlaceAtBerth()
        {
            transform.SetPositionAndRotation(path[0], RotationAt(0f));
            if (body != null)
            {
                body.position = transform.position;
                body.rotation = transform.rotation;
            }
        }

        private void Awake()
        {
            avoidance = new AuroraTrafficAvoidance();
            bodyCollider = GetComponent<BoxCollider>();
            body = GetComponent<Rigidbody>();
            if (bodyCollider != null)
            {
                probeCenter = bodyCollider.center;
                probeHalfExtents = bodyCollider.size * .5f;
                probeHalfExtents.y = Mathf.Max(.2f, probeHalfExtents.y * .42f);
                probeCenter.y += bodyCollider.size.y * .08f;
            }
            InitializeRoute();
        }

        private void InitializeRoute()
        {
            station = speed = 0f;
            waiting = dwellSeconds;
            nextObstacleCheck = 0f;
            cachedObstacleGap = float.PositiveInfinity;
            metres = null;
            if (path == null || path.Length < 2) return;
            metres = new float[path.Length];
            for (int i = 1; i < path.Length; i++)
                metres[i] = metres[i - 1] + Vector3.Distance(path[i - 1], path[i]);
            if (metres[metres.Length - 1] < .0001f) { metres = null; return; }
            PlaceAtBerth();
        }

        private Quaternion RotationAt(float distance)
        {
            Vector3 direction = PointAt(distance + 2f) - PointAt(distance - 2f);
            return direction.sqrMagnitude > .0001f ? Quaternion.LookRotation(direction) : transform.rotation;
        }

        private Vector3 PointAt(float distance)
        {
            distance = Mathf.Repeat(distance, metres[metres.Length - 1]);
            int next = Array.BinarySearch(metres, distance);
            if (next >= 0) return path[next];
            next = ~next;
            return Vector3.Lerp(path[next - 1], path[next], Mathf.InverseLerp(metres[next - 1], metres[next], distance));
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || metres == null) return;
            if (mainRotor) mainRotor.Rotate(transform.up, 1080f * dt, Space.World);
            if (tailRotor) tailRotor.Rotate(transform.right, 1350f * dt, Space.World);
            if (waiting > 0f)
            {
                waiting -= dt;
                return;
            }
            float length = metres[metres.Length - 1];
            const float acceleration = .85f;
            float target = dwellSeconds > 0f ? Mathf.Min(cruiseSpeed, Mathf.Sqrt(2f * acceleration * (length - station))) : cruiseSpeed;
            if (Time.time >= nextObstacleCheck)
            {
                nextObstacleCheck = Time.time + .16f;
                cachedObstacleGap = StaticObstacleGap();
            }
            float obstacleGap = cachedObstacleGap;
            if (obstacleGap < float.PositiveInfinity)
                target = Mathf.Min(target, Mathf.Sqrt(2f * acceleration * Mathf.Max(0f, obstacleGap - 2f)));
            speed = Mathf.MoveTowards(speed, target, acceleration * dt);
            float step = Mathf.Min(speed * dt, obstacleGap);
            speed = dt > 1e-5f ? step / dt : 0f;
            cachedObstacleGap = Mathf.Max(0f, cachedObstacleGap - step);
            station += step;
            if (station >= length || (dwellSeconds > 0f && length - station < .02f))
            {
                station = dwellSeconds > 0f ? 0f : Mathf.Repeat(station, length);
                if (dwellSeconds > 0f) { speed = 0f; waiting = dwellSeconds; }
            }
            Quaternion rotation = RotationAt(station);
            transform.SetPositionAndRotation(PointAt(station), rotation);
            if (body != null)
            {
                body.position = transform.position;
                body.rotation = rotation;
            }
        }

        private float StaticObstacleGap()
        {
            if (avoidance == null || bodyCollider == null || metres == null) return float.PositiveInfinity;
            float lookAheadSpeed = Mathf.Max(speed, cruiseSpeed);
            float range = Mathf.Clamp(lookAheadSpeed * lookAheadSpeed / (2f * .85f) + lookAheadSpeed * 2f + 8f, 8f, 72f);
            Vector3 start = PointAt(station);
            for (float travelled = 0f; travelled < range; travelled += 8f)
            {
                float next = Mathf.Min(range, travelled + 8f);
                Vector3 end = PointAt(station + next);
                Vector3 direction = end - start;
                Quaternion rotation = Quaternion.LookRotation(direction.sqrMagnitude > .0001f ? direction : transform.forward);
                float gap = avoidance.ObstacleGap(transform, start + rotation * probeCenter,
                    probeHalfExtents, rotation, direction, includeTerrain: true);
                if (!float.IsPositiveInfinity(gap)) return Mathf.Max(0f, travelled + gap - 2f);
                start = end;
            }
            return float.PositiveInfinity;
        }
    }
}
