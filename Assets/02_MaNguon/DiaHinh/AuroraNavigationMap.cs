using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TeslaRoadster.UI
{
    public sealed class AuroraNavigationMap
    {
        public static readonly Rect AtlasBounds = new Rect(-5800f, -8800f, 11600f, 17600f);
        public const int GraphVersion = 1;

        private readonly struct Edge
        {
            public readonly int A, B;
            public readonly float Length;

            public Edge(int a, int b, float length)
            {
                A = a;
                B = b;
                Length = length;
            }

            public int Other(int node) => node == A ? B : A;
        }

        private readonly struct RoadPosition
        {
            public readonly int EdgeIndex;
            public readonly Vector2 Point;
            public readonly float Along;

            public RoadPosition(int edgeIndex, Vector2 point, float along)
            {
                EdgeIndex = edgeIndex;
                Point = point;
                Along = along;
            }
        }

        private readonly Vector2[] points;
        private readonly Edge[] edges;
        private readonly List<int>[] neighbors;
        private readonly float[] distanceToTarget;
        private readonly int[] nextNode;
        private readonly List<Vector2> path = new List<Vector2>();
        private readonly List<int> junctions = new List<int>();
        private RoadPosition target;
        private float nextUpdate;

        internal IReadOnlyList<Vector2> Path => path;
        internal bool HasDestination { get; private set; }
        internal bool Arrived { get; private set; }
        internal bool HasRoute => HasDestination && !float.IsPositiveInfinity(Distance);
        internal Vector2 Destination => target.Point;
        internal float Distance { get; private set; }
        internal float TurnDistance { get; private set; }
        internal int TurnDirection { get; private set; }

        internal AuroraNavigationMap(TextAsset graph)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            byte[] data = graph.bytes;
            if (data.Length < 12) throw new InvalidDataException("Incomplete Aurora road graph header.");
            using var reader = new BinaryReader(new MemoryStream(data, false));
            if (reader.ReadInt32() != GraphVersion) throw new InvalidDataException("Unexpected Aurora road graph version.");
            int pointCount = reader.ReadInt32();
            if (pointCount < 2 || pointCount > (data.Length - 12) / 8)
                throw new InvalidDataException("Invalid Aurora road graph node count.");
            points = new Vector2[pointCount];
            neighbors = new List<int>[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                if (!IsFinite(points[i])) throw new InvalidDataException("Invalid Aurora road graph coordinates.");
                neighbors[i] = new List<int>(3);
            }

            int edgeCount = reader.ReadInt32();
            if (edgeCount < 1 || reader.BaseStream.Length - reader.BaseStream.Position != edgeCount * 8L)
                throw new InvalidDataException("Invalid Aurora road graph edge count.");
            edges = new Edge[edgeCount];
            var uniqueEdges = new HashSet<(int a, int b)>();
            for (int i = 0; i < edges.Length; i++)
            {
                int a = reader.ReadInt32();
                int b = reader.ReadInt32();
                if (a < 0 || a >= points.Length || b < 0 || b >= points.Length || a == b ||
                    !uniqueEdges.Add((Mathf.Min(a, b), Mathf.Max(a, b))))
                    throw new InvalidDataException("Invalid Aurora road graph edge endpoints.");
                float length = Vector2.Distance(points[a], points[b]);
                if (length <= 0f || float.IsInfinity(length))
                    throw new InvalidDataException("Invalid Aurora road graph edge length.");
                edges[i] = new Edge(a, b, length);
                neighbors[a].Add(i);
                neighbors[b].Add(i);
            }
            distanceToTarget = new float[points.Length];
            nextNode = new int[points.Length];
        }

        internal bool SetDestination(Vector2 point, float snapRange, Vector2 car)
        {
            if (!FindRoad(point, snapRange, out RoadPosition snapped)) return false;
            target = snapped;
            HasDestination = true;
            Arrived = false;
            FindPathsToDestination();
            UpdatePosition(car, true);
            return true;
        }

        internal void Clear()
        {
            HasDestination = Arrived = false;
            path.Clear();
            junctions.Clear();
            Distance = float.PositiveInfinity;
            TurnDistance = 0f;
            TurnDirection = 0;
        }

        internal bool TryRoadDirection(Vector2 position, float range, out Vector2 point, out Vector2 direction)
        {
            point = direction = default;
            if (!FindRoad(position, range, out RoadPosition road)) return false;
            Edge edge = edges[road.EdgeIndex];
            point = road.Point;
            direction = (points[edge.B] - points[edge.A]) / edge.Length;
            return true;
        }

        internal void UpdatePosition(Vector2 car, bool immediately = false)
        {
            if (!HasDestination || Arrived || (!immediately && Time.unscaledTime < nextUpdate)) return;
            nextUpdate = Time.unscaledTime + .25f;
            path.Clear();
            junctions.Clear();
            TurnDirection = 0;
            TurnDistance = 0f;
            Distance = float.PositiveInfinity;
            if (!FindRoad(car, 150f, out RoadPosition start)) return;

            Edge startEdge = edges[start.EdgeIndex];
            float fromA = distanceToTarget[startEdge.A] + start.Along;
            float fromB = distanceToTarget[startEdge.B] + startEdge.Length - start.Along;
            float viaNodes = Mathf.Min(fromA, fromB);
            float direct = start.EdgeIndex == target.EdgeIndex ? Mathf.Abs(start.Along - target.Along) : float.PositiveInfinity;
            float roadDistance = Mathf.Min(direct, viaNodes);
            if (float.IsPositiveInfinity(roadDistance)) return;

            float approachDistance = Vector2.Distance(car, start.Point);
            Distance = roadDistance + approachDistance;
            if (Distance < 23f)
            {
                Arrived = true;
                return;
            }

            path.Add(start.Point);
            if (viaNodes < direct)
            {
                for (int node = fromA <= fromB ? startEdge.A : startEdge.B; node >= 0; node = nextNode[node])
                {
                    if (neighbors[node].Count >= 3) junctions.Add(path.Count);
                    path.Add(points[node]);
                }
            }
            path.Add(target.Point);
            FindNextTurn(approachDistance);
        }

        private bool FindRoad(Vector2 point, float range, out RoadPosition result)
        {
            result = default;
            if (!IsFinite(point) || float.IsNaN(range) || float.IsInfinity(range) || range < 0f) return false;
            int best = -1;
            float closest = range * range;
            for (int i = 0; i < edges.Length; i++)
            {
                Edge edge = edges[i];
                Vector2 a = points[edge.A];
                Vector2 delta = points[edge.B] - a;
                float t = Mathf.Clamp01(Vector2.Dot(point - a, delta) / (edge.Length * edge.Length));
                Vector2 projected = a + delta * t;
                float squareDistance = (point - projected).sqrMagnitude;
                if (float.IsNaN(squareDistance) || squareDistance > closest ||
                    (squareDistance == closest && best >= 0)) continue;
                closest = squareDistance;
                best = i;
                result = new RoadPosition(i, projected, t * edge.Length);
            }
            return best >= 0;
        }

        private static bool IsFinite(Vector2 point) =>
            !float.IsNaN(point.x) && !float.IsInfinity(point.x) && !float.IsNaN(point.y) && !float.IsInfinity(point.y);

        private void FindPathsToDestination()
        {
            Array.Fill(distanceToTarget, float.PositiveInfinity);
            Array.Fill(nextNode, -1);
            Edge end = edges[target.EdgeIndex];
            distanceToTarget[end.A] = target.Along;
            distanceToTarget[end.B] = end.Length - target.Along;
            var queue = new SortedSet<(float distance, int node)>
            {
                (distanceToTarget[end.A], end.A), (distanceToTarget[end.B], end.B),
            };

            while (queue.Count > 0)
            {
                var item = queue.Min;
                queue.Remove(item);
                foreach (int edgeIndex in neighbors[item.node])
                {
                    Edge edge = edges[edgeIndex];
                    int node = edge.Other(item.node);
                    float distance = item.distance + edge.Length;
                    if (distance >= distanceToTarget[node]) continue;
                    queue.Remove((distanceToTarget[node], node));
                    distanceToTarget[node] = distance;
                    nextNode[node] = item.node;
                    queue.Add((distance, node));
                }
            }
        }

        private void FindNextTurn(float approachDistance)
        {
            float distance = approachDistance;
            int previous = 0;
            foreach (int junction in junctions)
            {
                for (int i = previous; i < junction; i++) distance += Vector2.Distance(path[i], path[i + 1]);
                previous = junction;
                if (distance < 8f || Distance - distance < 18f) continue;
                Vector2 corner = path[junction];
                Vector2 approach = corner - PointAlongPath(junction, -1, 25f);
                Vector2 exit = PointAlongPath(junction, 1, 25f) - corner;
                float angle = Vector2.SignedAngle(approach, exit);
                if (Mathf.Abs(angle) < 36f) continue;
                TurnDirection = angle > 0f ? -1 : 1;
                TurnDistance = distance;
                return;
            }
        }

        private Vector2 PointAlongPath(int index, int direction, float remaining)
        {
            for (int next = index + direction; next >= 0 && next < path.Count; next += direction)
            {
                float distance = Vector2.Distance(path[index], path[next]);
                if (distance >= remaining) return Vector2.Lerp(path[index], path[next], remaining / distance);
                remaining -= distance;
                index = next;
            }
            return path[index];
        }
    }
}
