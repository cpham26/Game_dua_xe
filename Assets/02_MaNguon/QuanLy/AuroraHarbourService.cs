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

        public void Configure(Vector3[] points, float cruise, float dwell, Transform rotor, Transform tail)
        {
            path = points;
            cruiseSpeed = cruise;
            dwellSeconds = dwell;
            mainRotor = rotor;
            tailRotor = tail;
            PlaceAtBerth();
        }

        private void PlaceAtBerth()
        {
            transform.SetPositionAndRotation(path[0], Quaternion.LookRotation(path[1] - path[path.Length - 2]));
        }

        private void Awake()
        {
            metres = new float[path.Length];
            for (int i = 1; i < path.Length; i++)
                metres[i] = metres[i - 1] + Vector3.Distance(path[i - 1], path[i]);
            waiting = dwellSeconds;
            PlaceAtBerth();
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
            speed = Mathf.MoveTowards(speed, target, acceleration * dt);
            station += speed * dt;
            if (station >= length || (dwellSeconds > 0f && length - station < .02f))
            {
                station = dwellSeconds > 0f ? 0f : Mathf.Repeat(station, length);
                if (dwellSeconds > 0f) { speed = 0f; waiting = dwellSeconds; }
            }
            Vector3 direction = PointAt(station + 2f) - PointAt(station - 2f);
            transform.SetPositionAndRotation(PointAt(station), Quaternion.LookRotation(direction));
        }
    }
}
