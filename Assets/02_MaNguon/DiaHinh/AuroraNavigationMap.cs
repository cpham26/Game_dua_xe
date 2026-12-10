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

        private const float GridCellSize = 250f;
        private readonly Vector2[] points;
        private readonly Edge[] edges;
        private readonly List<int>[] neighbors;
        private readonly float[] distanceToTarget;
        private readonly int[] nextNode;
        private readonly float[] heapDist;
        private readonly int[] heapNode;
        private readonly int[] heapPos;
        private readonly Dictionary<(int x, int y), List<int>> edgeGrid;
        private readonly int[] edgeVisitStamp;
        private readonly float gridMinX, gridMaxX, gridMinY, gridMaxY;
        private int visitStamp;
        private readonly List<Vector2> path = new List<Vector2>();
        private readonly List<int> junctions = new List<int>();
        private RoadPosition target;
        private float nextUpdate;
        private float arrivedAtTime = -1f;

        internal IReadOnlyList<Vector2> Path => path;
        internal bool HasDestination { get; private set; }
        internal bool Arrived { get; private set; }
        internal bool HasRoute => HasDestination && !float.IsPositiveInfinity(Distance);
        internal Vector2 Destination => target.Point;
        internal float Distance { get; private set; }
        internal float TurnDistance { get; private set; }
        internal int TurnDirection { get; private set; }
        internal bool WrongWay { get; private set; }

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
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 p = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                if (!IsFinite(p)) throw new InvalidDataException("Invalid Aurora road graph coordinates.");
                points[i] = p;
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y;
                if (p.y > maxY) maxY = p.y;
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
            heapDist = new float[points.Length];
            heapNode = new int[points.Length];
            heapPos = new int[points.Length];
            gridMinX = minX;
            gridMaxX = maxX;
            gridMinY = minY;
            gridMaxY = maxY;

            // Spatial grid accelerates FindRoad from O(14,028) to ~O(25) for island-sized graphs.
            if (edges.Length >= 64 && maxX - minX < 1e7f && maxY - minY < 1e7f)
            {
                edgeGrid = new Dictionary<(int x, int y), List<int>>(edges.Length / 4);
                edgeVisitStamp = new int[edges.Length];
                for (int i = 0; i < edges.Length; i++)
                {
                    Vector2 a = points[edges[i].A];
                    Vector2 b = points[edges[i].B];
                    int gx0 = (int)MathF.Floor(Mathf.Min(a.x, b.x) / GridCellSize);
                    int gx1 = (int)MathF.Floor(Mathf.Max(a.x, b.x) / GridCellSize);
                    int gy0 = (int)MathF.Floor(Mathf.Min(a.y, b.y) / GridCellSize);
                    int gy1 = (int)MathF.Floor(Mathf.Max(a.y, b.y) / GridCellSize);
                    for (int gx = gx0; gx <= gx1; gx++)
                    for (int gy = gy0; gy <= gy1; gy++)
                    {
                        var key = (gx, gy);
                        if (!edgeGrid.TryGetValue(key, out List<int> bucket))
                            edgeGrid[key] = bucket = new List<int>(8);
                        bucket.Add(i);
                    }
                }
            }
        }

        internal bool SetDestination(Vector2 point, float snapRange, Vector2 car)
        {
            if (!FindRoad(point, snapRange, out RoadPosition snapped)) return false;
            target = snapped;
            HasDestination = true;
            Arrived = false;
            WrongWay = false;
            arrivedAtTime = -1f;
            FindPathsToDestination();
            UpdatePosition(car, true);
            return true;
        }

        internal void Clear()
        {
            HasDestination = Arrived = WrongWay = false;
            arrivedAtTime = -1f;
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

        internal void UpdatePosition(Vector2 car, bool immediately = false) =>
            UpdatePosition(car, default, hasForward: false, immediately: immediately);

        internal void UpdatePosition(Vector2 car, Vector2 forward, bool hasForward = true, bool immediately = false)
        {
            if (!HasDestination) return;
            if (Arrived)
            {
                if (!IsFinite(car)) return;
                bool movedAway = (car - target.Point).sqrMagnitude > 65f * 65f;
                bool expired = arrivedAtTime >= 0f && Time.unscaledTime - arrivedAtTime > 8f;
                if (movedAway || expired) Clear();
                return;
            }
            if (!immediately && Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + .25f;
            path.Clear();
            junctions.Clear();
            TurnDirection = 0;
            TurnDistance = 0f;
            WrongWay = false;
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
                arrivedAtTime = Time.unscaledTime;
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

            if (hasForward && forward.sqrMagnitude > 1e-4f && path.Count >= 2 && approachDistance < 35f)
            {
                Vector2 routeDir = PointAlongPath(0, 1, 25f) - path[0];
                if (routeDir.sqrMagnitude > 1e-4f && Mathf.Abs(Vector2.SignedAngle(forward, routeDir)) >= 125f)
                    WrongWay = true;
            }
            FindNextTurn(approachDistance);
        }

        private bool FindRoad(Vector2 point, float range, out RoadPosition result)
        {
            result = default;
            if (!IsFinite(point) || float.IsNaN(range) || float.IsInfinity(range) || range < 0f) return false;
            int best = -1;
            float closest = range * range;

            if (edgeGrid != null && range <= 1000f &&
                point.x >= gridMinX - range && point.x <= gridMaxX + range &&
                point.y >= gridMinY - range && point.y <= gridMaxY + range)
            {
                int stamp = ++visitStamp;
                if (stamp == 0)
                {
                    Array.Clear(edgeVisitStamp, 0, edgeVisitStamp.Length);
                    stamp = ++visitStamp;
                }
                int gx0 = (int)MathF.Floor((point.x - range) / GridCellSize);
                int gx1 = (int)MathF.Floor((point.x + range) / GridCellSize);
                int gy0 = (int)MathF.Floor((point.y - range) / GridCellSize);
                int gy1 = (int)MathF.Floor((point.y + range) / GridCellSize);
                for (int gx = gx0; gx <= gx1; gx++)
                for (int gy = gy0; gy <= gy1; gy++)
                {
                    if (!edgeGrid.TryGetValue((gx, gy), out List<int> bucket)) continue;
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        int i = bucket[k];
                        if (edgeVisitStamp[i] == stamp) continue;
                        edgeVisitStamp[i] = stamp;
                        TestEdge(i, point, ref closest, ref best, ref result);
                    }
                }
                return best >= 0;
            }

            for (int i = 0; i < edges.Length; i++)
                TestEdge(i, point, ref closest, ref best, ref result);
            return best >= 0;
        }

        private void TestEdge(int i, Vector2 point, ref float closest, ref int best, ref RoadPosition result)
        {
            Edge edge = edges[i];
            Vector2 a = points[edge.A];
            Vector2 delta = points[edge.B] - a;
            float t = Mathf.Clamp01(Vector2.Dot(point - a, delta) / (edge.Length * edge.Length));
            Vector2 projected = a + delta * t;
            float squareDistance = (point - projected).sqrMagnitude;
            if (float.IsNaN(squareDistance) || squareDistance > closest ||
                (squareDistance == closest && best >= 0 && i > best)) return;
            closest = squareDistance;
            best = i;
            result = new RoadPosition(i, projected, t * edge.Length);
        }

        private static bool IsFinite(Vector2 point) =>
            !float.IsNaN(point.x) && !float.IsInfinity(point.x) && !float.IsNaN(point.y) && !float.IsInfinity(point.y);

        private void FindPathsToDestination()
        {
            Array.Fill(distanceToTarget, float.PositiveInfinity);
            Array.Fill(nextNode, -1);
            Array.Fill(heapPos, -1);

            Edge end = edges[target.EdgeIndex];
            int heapCount = 0;
            PushOrDecrease(end.A, target.Along, ref heapCount);
            PushOrDecrease(end.B, end.Length - target.Along, ref heapCount);

            while (heapCount > 0)
            {
                int currentNode = heapNode[0];
                float currentDist = heapDist[0];
                PopMin(ref heapCount);

                List<int> adj = neighbors[currentNode];
                for (int i = 0; i < adj.Count; i++)
                {
                    Edge edge = edges[adj[i]];
                    int node = edge.Other(currentNode);
                    float distance = currentDist + edge.Length;
                    if (distance >= distanceToTarget[node]) continue;
                    nextNode[node] = currentNode;
                    PushOrDecrease(node, distance, ref heapCount);
                }
            }
        }

        private void PushOrDecrease(int node, float dist, ref int heapCount)
        {
            distanceToTarget[node] = dist;
            int idx = heapPos[node];
            if (idx < 0)
            {
                idx = heapCount++;
                heapNode[idx] = node;
                heapDist[idx] = dist;
                heapPos[node] = idx;
            }
            else
            {
                heapDist[idx] = dist;
            }
            SiftUp(idx);
        }

        private void PopMin(ref int heapCount)
        {
            int popped = heapNode[0];
            heapPos[popped] = -1;
            heapCount--;
            if (heapCount <= 0) return;
            int lastNode = heapNode[heapCount];
            float lastDist = heapDist[heapCount];
            heapNode[0] = lastNode;
            heapDist[0] = lastDist;
            heapPos[lastNode] = 0;
            SiftDown(0, heapCount);
        }

        private void SiftUp(int idx)
        {
            int node = heapNode[idx];
            float dist = heapDist[idx];
            while (idx > 0)
            {
                int parent = (idx - 1) >> 1;
                if (heapDist[parent] <= dist) break;
                heapNode[idx] = heapNode[parent];
                heapDist[idx] = heapDist[parent];
                heapPos[heapNode[idx]] = idx;
                idx = parent;
            }
            heapNode[idx] = node;
            heapDist[idx] = dist;
            heapPos[node] = idx;
        }

        private void SiftDown(int idx, int count)
        {
            int node = heapNode[idx];
            float dist = heapDist[idx];
            while (true)
            {
                int left = (idx << 1) + 1;
                if (left >= count) break;
                int smallest = left;
                int right = left + 1;
                if (right < count && heapDist[right] < heapDist[left]) smallest = right;
                if (heapDist[smallest] >= dist) break;
                heapNode[idx] = heapNode[smallest];
                heapDist[idx] = heapDist[smallest];
                heapPos[heapNode[idx]] = idx;
                idx = smallest;
            }
            heapNode[idx] = node;
            heapDist[idx] = dist;
            heapPos[node] = idx;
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
