using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraIslandRoadMesh
    {
        private const float RunoffOuter = 14.20f;
        private const float RunoffEmbed = 14.48f;
        private const float WallThickness = 0.48f;
        private const float WallFoot = -0.55f;
        private const float WallTop = 1.18f;
        private const float FenceTop = 3.10f;
        private const float AccentOffset = 0.018f;

        private const float AccessCenterX = 480f;
        private const float AccessOpeningHalf = 16.2f;
        private const float AccessFlareLength = 24f;
        private const float PitOpeningWestX = 510f;
        private const float PitOpeningEastX = 940f;
        private const float PaddockNorthZ = -4304f;
        private const float PitWallWestX = 565f;
        private const float PitWallEastX = 885f;
        private const float PitWallSouthZ = -4358.80f;
        private const float GrandstandFenceWestX = 565f;
        private const float GrandstandFenceEastX = 825f;

        private const float DirtShoulderInnerWidth = 1.65f;
        private const float DirtShoulderOuterWidth = 3.65f;
        private const float DirtShoulderTuck = 0.08f;
        private const float DirtShoulderInnerLift = -0.006f;
        private const float DirtShoulderMidLift = -0.065f;
        private const float DirtShoulderOuterLift = -0.18f;
        private const float DirtShoulderSkirtWidth = 1.60f;
        private const float DirtShoulderSkirtBottom = -0.40f;

        internal sealed class Geometry
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<int> triangles = new List<int>();
            internal bool IsEmpty => triangles.Count == 0;

            internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int start = vertices.Count;
                foreach (Vector3 v in new[] { a, b, c, d })
                {
                    vertices.Add(v);
                    uv.Add(new Vector2(v.x, v.z) / 4f);
                }
                triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
            }

            internal void Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                int start = vertices.Count;
                vertices.Add(a); uv.Add(new Vector2(a.x, a.z) / 4f);
                vertices.Add(b); uv.Add(new Vector2(b.x, b.z) / 4f);
                vertices.Add(c); uv.Add(new Vector2(c.x, c.z) / 4f);
                triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            }

            internal void WallQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u0 = 0f, float u1 = 1f)
            {
                int start = vertices.Count;
                vertices.Add(a); uv.Add(new Vector2(u0, a.y / 4f));
                vertices.Add(b); uv.Add(new Vector2(u1, b.y / 4f));
                vertices.Add(c); uv.Add(new Vector2(u1, c.y / 4f));
                vertices.Add(d); uv.Add(new Vector2(u0, d.y / 4f));
                triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
            }

            internal void Rect(float x, float z, float width, float depth, float y)
            {
                float a = width * .5f, b = depth * .5f;
                Quad(new Vector3(x - a, y, z - b), new Vector3(x - a, y, z + b),
                    new Vector3(x + a, y, z + b), new Vector3(x + a, y, z - b));
            }

            internal void Box(float xMin, float xMax, float yMin, float yMax, float zMin, float zMax,
                bool south = true, bool north = true, bool west = true, bool east = true, bool top = true)
            {
                float uX = (xMax - xMin) / 4f;
                float uZ = (zMax - zMin) / 4f;
                if (top)
                    Quad(new Vector3(xMin, yMax, zMin), new Vector3(xMin, yMax, zMax),
                        new Vector3(xMax, yMax, zMax), new Vector3(xMax, yMax, zMin));
                if (south)
                    WallQuad(new Vector3(xMax, yMin, zMin), new Vector3(xMin, yMin, zMin),
                        new Vector3(xMin, yMax, zMin), new Vector3(xMax, yMax, zMin), 0f, uX);
                if (north)
                    WallQuad(new Vector3(xMin, yMin, zMax), new Vector3(xMax, yMin, zMax),
                        new Vector3(xMax, yMax, zMax), new Vector3(xMin, yMax, zMax), 0f, uX);
                if (west)
                    WallQuad(new Vector3(xMin, yMin, zMin), new Vector3(xMin, yMin, zMax),
                        new Vector3(xMin, yMax, zMax), new Vector3(xMin, yMax, zMin), 0f, uZ);
                if (east)
                    WallQuad(new Vector3(xMax, yMin, zMax), new Vector3(xMax, yMin, zMin),
                        new Vector3(xMax, yMax, zMin), new Vector3(xMax, yMax, zMax), 0f, uZ);
            }

            internal void WallRibbon(IList<Vector3> leftEdge, IList<Vector3> rightEdge,
                float foot, float top, bool closed, bool capStart, bool capEnd)
            {
                int n = leftEdge.Count;
                if (n < 2 || rightEdge.Count != n) return;
                Vector3 low = Vector3.up * foot, high = Vector3.up * top;
                int segments = closed ? n : n - 1;
                float u = 0f;
                for (int i = 0; i < segments; i++)
                {
                    int next = (i + 1) % n;
                    Vector3 aL = leftEdge[i], bL = leftEdge[next];
                    Vector3 aR = rightEdge[i], bR = rightEdge[next];
                    float segLen = Vector3.Distance(aL, bL);
                    if (segLen < 1e-4f) continue;
                    float uNext = u + segLen / 4f;
                    // Top cap (+Y)
                    Quad(aL + high, bL + high, bR + high, aR + high);
                    // Left vertical face (-R)
                    WallQuad(aL + low, bL + low, bL + high, aL + high, u, uNext);
                    // Right vertical face (+R)
                    WallQuad(bR + low, aR + low, aR + high, bR + high, uNext, u);
                    u = uNext;
                }
                if (!closed && capStart)
                {
                    float w = Vector3.Distance(leftEdge[0], rightEdge[0]) / 4f;
                    WallQuad(rightEdge[0] + low, leftEdge[0] + low, leftEdge[0] + high, rightEdge[0] + high, 0f, w);
                }
                if (!closed && capEnd)
                {
                    int last = n - 1;
                    float w = Vector3.Distance(leftEdge[last], rightEdge[last]) / 4f;
                    WallQuad(leftEdge[last] + low, rightEdge[last] + low, rightEdge[last] + high, leftEdge[last] + high, 0f, w);
                }
            }

            internal void VerticalPanel(Vector3 a, Vector3 b, float yLow, float yHigh, bool faceRight)
            {
                float u = Vector3.Distance(a, b) / 4f;
                Vector3 lo = Vector3.up * yLow, hi = Vector3.up * yHigh;
                if (faceRight) WallQuad(b + lo, a + lo, a + hi, b + hi, u, 0f);
                else WallQuad(a + lo, b + lo, b + hi, a + hi, 0f, u);
            }

            internal void RailSegment(Vector3 a, Vector3 b, float halfWidth, float halfHeight)
            {
                Vector3 delta = b - a;
                delta.y = 0f;
                float len = delta.magnitude;
                if (len < 1e-4f) return;
                Vector3 forward = delta / len;
                Vector3 right = new Vector3(forward.z, 0f, -forward.x) * halfWidth;
                Vector3 up = Vector3.up * halfHeight;
                Vector3 aL0 = a - right - up, aL1 = a - right + up;
                Vector3 aR0 = a + right - up, aR1 = a + right + up;
                Vector3 bL0 = b - right - up, bL1 = b - right + up;
                Vector3 bR0 = b + right - up, bR1 = b + right + up;
                float u = len / 4f;
                Quad(aL1, bL1, bR1, aR1);
                Quad(aR0, bR0, bL0, aL0);
                WallQuad(aL0, bL0, bL1, aL1, 0f, u);
                WallQuad(bR0, aR0, aR1, bR1, u, 0f);
            }

            internal void RailCap(Vector3 center, Vector3 right, float halfWidth,
                float halfHeight, bool faceForward)
            {
                Vector3 r = right * halfWidth;
                Vector3 up = Vector3.up * halfHeight;
                float u = halfWidth * 0.5f;
                if (faceForward)
                    WallQuad(center - r - up, center + r - up, center + r + up, center - r + up, 0f, u);
                else
                    WallQuad(center + r - up, center - r - up, center - r + up, center + r + up, 0f, u);
            }

            internal void RailRibbon(IList<Vector3> spine, float halfWidth, float halfHeight,
                bool capStart, bool capEnd, Vector3? startTangent = null, Vector3? endTangent = null)
            {
                int n = spine.Count;
                if (n < 2) return;
                var rights = new Vector3[n];
                Vector3 lastFwd = Vector3.forward;
                for (int i = 0; i < n; i++)
                {
                    Vector3 fwd;
                    if (i == 0 && startTangent.HasValue)
                    {
                        fwd = startTangent.Value;
                    }
                    else if (i == n - 1 && endTangent.HasValue)
                    {
                        fwd = endTangent.Value;
                    }
                    else if (i == 0)
                    {
                        fwd = spine[1] - spine[0];
                    }
                    else if (i == n - 1)
                    {
                        fwd = spine[n - 1] - spine[n - 2];
                    }
                    else
                    {
                        Vector3 d0 = spine[i] - spine[i - 1]; d0.y = 0f;
                        Vector3 d1 = spine[i + 1] - spine[i]; d1.y = 0f;
                        fwd = (d0.sqrMagnitude > 1e-6f ? d0.normalized : Vector3.zero)
                            + (d1.sqrMagnitude > 1e-6f ? d1.normalized : Vector3.zero);
                    }
                    fwd.y = 0f;
                    if (fwd.sqrMagnitude > 1e-6f) lastFwd = fwd.normalized;
                    rights[i] = new Vector3(lastFwd.z, 0f, -lastFwd.x);
                }

                Vector3 up = Vector3.up * halfHeight;
                float u = 0f;
                for (int i = 0; i < n - 1; i++)
                {
                    Vector3 a = spine[i], b = spine[i + 1];
                    float len = Vector3.Distance(a, b);
                    if (len < 1e-4f) continue;
                    float uNext = u + len / 4f;
                    Vector3 rA = rights[i] * halfWidth;
                    Vector3 rB = rights[i + 1] * halfWidth;
                    Vector3 aL0 = a - rA - up, aL1 = a - rA + up;
                    Vector3 aR0 = a + rA - up, aR1 = a + rA + up;
                    Vector3 bL0 = b - rB - up, bL1 = b - rB + up;
                    Vector3 bR0 = b + rB - up, bR1 = b + rB + up;
                    Quad(aL1, bL1, bR1, aR1);
                    Quad(aR0, bR0, bL0, aL0);
                    WallQuad(aL0, bL0, bL1, aL1, u, uNext);
                    WallQuad(bR0, aR0, aR1, bR1, uNext, u);
                    u = uNext;
                }
                if (capStart)
                {
                    RailCap(spine[0], rights[0], halfWidth, halfHeight, faceForward: false);
                }
                if (capEnd)
                {
                    RailCap(spine[n - 1], rights[n - 1], halfWidth, halfHeight, faceForward: true);
                }
            }

            internal void OrientedBox(Vector3 baseCenter, Vector3 forward, Vector3 right,
                float halfFwd, float halfRight, float yMin, float yMax)
            {
                Vector3 f = forward * halfFwd;
                Vector3 r = right * halfRight;
                Vector3 lo = Vector3.up * yMin;
                Vector3 hi = Vector3.up * yMax;
                Vector3 fl = baseCenter - r + f;
                Vector3 fr = baseCenter + r + f;
                Vector3 bl = baseCenter - r - f;
                Vector3 br = baseCenter + r - f;
                float uF = halfFwd * 0.5f;
                float uR = halfRight * 0.5f;
                Quad(bl + hi, fl + hi, fr + hi, br + hi);
                WallQuad(bl + lo, fl + lo, fl + hi, bl + hi, 0f, uF);
                WallQuad(fr + lo, br + lo, br + hi, fr + hi, 0f, uF);
                WallQuad(fl + lo, fr + lo, fr + hi, fl + hi, 0f, uR);
                WallQuad(br + lo, bl + lo, bl + hi, br + hi, 0f, uR);
            }

            // Continuous welded road-space UV strip (u across width, v along station distance) for
            // seamless curves, smooth interpolated normals/tangents, and tangent-space normal maps.
            internal void RoadStrip(Route route, float start, float end, float left, float right,
                float leftLift, float rightLift, float step, float uLeft, float uRight, float vMetersPerTile,
                bool varyVergeWidth = false)
            {
                if (end - start < .02f) return;
                int count = Mathf.Max(1, Mathf.CeilToInt((end - start) / step));
                float invTile = 1f / Mathf.Max(0.1f, vMetersPerTile);
                int baseIndex = vertices.Count;
                float side = Mathf.Sign(left);
                for (int i = 0; i <= count; i++)
                {
                    float station = Mathf.Lerp(start, end, (float)i / count);
                    Vector3 p = route.At(station, out Vector3 r);
                    float v = station * invTile;
                    float leftEdge = left;
                    float rightEdge = right;
                    float half = route.Kind == Surface.Dirt ? DirtHalfAt(route, station) : route.Half;
                    if (varyVergeWidth)
                    {
                        float width = Mathf.Lerp(.76f, 1.22f, Mathf.PerlinNoise(station / 28f, 37f + side * 2f));
                        leftEdge = side * half + (left - side * route.Half) * width;
                        rightEdge = side * half + (right - side * route.Half) * width;
                    }
                    else if (route.Kind == Surface.Dirt)
                    {
                        leftEdge += Mathf.Sign(left) * (half - route.Half);
                        rightEdge += Mathf.Sign(right) * (half - route.Half);
                    }
                    vertices.Add(p + r * leftEdge + Vector3.up * leftLift);
                    uv.Add(new Vector2(uLeft, v));
                    vertices.Add(p + r * rightEdge + Vector3.up * rightLift);
                    uv.Add(new Vector2(uRight, v));
                }
                for (int i = 0; i < count; i++)
                {
                    int i0 = baseIndex + i * 2;
                    int i1 = i0 + 1;
                    int i2 = i0 + 2;
                    int i3 = i0 + 3;
                    triangles.Add(i0); triangles.Add(i2); triangles.Add(i3);
                    triangles.Add(i0); triangles.Add(i3); triangles.Add(i1);
                }
            }

            internal void Stamp(Vector3 center, Vector3 forward, float width, float length, float lateral = 0f)
            {
                Vector3 right = Vector3.Cross(Vector3.up, forward);
                center += right * lateral;
                Vector3 a = right * (width * .5f), b = forward * (length * .5f);
                Quad(center - a - b, center - a + b, center + a + b, center + a - b);
            }

            internal void Strip(Route route, float start, float end, float left, float right, float lift, float step,
                bool trimAtRing = false)
            {
                if (end - start < .02f) return;
                Vector3 p = route.At(start, out Vector3 r);
                Vector3 a = p + r * left + Vector3.up * lift;
                Vector3 d = p + r * right + Vector3.up * lift;
                int count = Mathf.Max(1, Mathf.CeilToInt((end - start) / step));
                for (int i = 1; i <= count; i++)
                {
                    float station = Mathf.Lerp(start, end, (float)i / count);
                    p = route.At(station, out r);
                    Vector3 b = p + r * left + Vector3.up * lift;
                    Vector3 c = p + r * right + Vector3.up * lift;
                    bool cut = false;
                    if (trimAtRing)
                        foreach (RingCrossing junction in route.RingCrossings)
                            if (Mathf.Abs(station - junction.Station) < 40f)
                            {
                                ClipRingMouth(junction, a, b, c, d);
                                cut = true;
                                break;
                            }
                    if (!cut) Quad(a, b, c, d);
                    a = b;
                    d = c;
                }
            }

            // The ring owns the junction pavement. Recess approaching branches below the ring
            // surface and clip close to the ring centerline so wide curved junctions never gap.
            private void ClipRingMouth(RingCrossing junction, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                float recessEdge = HalfWidth(Surface.CoastalRing) - .16f;
                const float clipEdge = 2.0f;
                var corners = new[] { a, b, c, d };
                var polygon = new Vector3[6];
                for (int side = -1; side <= 1; side += 2)
                {
                    int count = 0;
                    Vector3 previous = d;
                    float previousGap = side * Vector3.Dot(previous - junction.Center, junction.Normal) - clipEdge;
                    foreach (Vector3 next in corners)
                    {
                        float gap = side * Vector3.Dot(next - junction.Center, junction.Normal) - clipEdge;
                        if ((gap >= 0f) != (previousGap >= 0f))
                        {
                            Vector3 edgePt = Vector3.Lerp(previous, next, previousGap / (previousGap - gap));
                            polygon[count++] = edgePt - Vector3.up * .012f;
                        }
                        if (gap >= 0f)
                        {
                            float distFromCenter = gap + clipEdge;
                            float tuck = .012f * Mathf.Clamp01(recessEdge - distFromCenter);
                            polygon[count++] = next - Vector3.up * tuck;
                        }
                        previous = next;
                        previousGap = gap;
                    }
                    if (count < 3) continue;
                    int first = vertices.Count;
                    for (int i = 0; i < count; i++)
                    {
                        vertices.Add(polygon[i]);
                        uv.Add(new Vector2(polygon[i].x, polygon[i].z) / 4f);
                    }
                    for (int i = 2; i < count; i++)
                    {
                        triangles.Add(first);
                        triangles.Add(first + i - 1);
                        triangles.Add(first + i);
                    }
                }
            }

            internal void Curb(Route route, float lateral, float start, float end, float foot, float top)
            {
                Vector3 a = route.At(start, out Vector3 rightA) + rightA * lateral;
                Vector3 b = route.At(end, out Vector3 rightB) + rightB * lateral;
                Vector3 low = Vector3.up * foot, high = Vector3.up * top;
                if (lateral > 0f) Quad(a + low, b + low, b + high, a + high);
                else Quad(b + low, a + low, a + high, b + high);
            }

            internal void OuterCurb(Route route, float lateral, float start, float end, float foot, float top)
            {
                Vector3 a = route.At(start, out Vector3 rightA) + rightA * lateral;
                Vector3 b = route.At(end, out Vector3 rightB) + rightB * lateral;
                Vector3 low = Vector3.up * foot, high = Vector3.up * top;
                if (lateral > 0f) Quad(b + low, a + low, a + high, b + high);
                else Quad(a + low, b + low, b + high, a + high);
            }

            internal void Ramp(Route route, float start, float end, float left, float right, float from, float to)
            {
                Vector3 a = route.At(start, out Vector3 first) + Vector3.up * from;
                Vector3 b = route.At(end, out Vector3 last) + Vector3.up * to;
                Quad(a + first * left, b + last * left, b + last * right, a + first * right);
            }

            internal GameObject Save(string name, string assetPath, Transform parent, Material material, bool collider)
            {
                if (triangles.Count == 0) return null;
                var mesh = CreateMesh(name, material != null);
                AssetDatabase.CreateAsset(mesh, assetPath);
                var item = new GameObject(name);
                item.transform.SetParent(parent, false);
                item.isStatic = true;
                item.AddComponent<MeshFilter>().sharedMesh = mesh;
                if (material != null) item.AddComponent<MeshRenderer>().sharedMaterial = material;
                if (collider) item.AddComponent<MeshCollider>().sharedMesh = mesh;
                return item;
            }

            internal Mesh CreateMesh(string name, bool shaded)
            {
                var mesh = new Mesh { name = name, indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(vertices);
                mesh.SetTriangles(triangles, 0);
                if (shaded)
                {
                    mesh.SetUVs(0, uv);
                    mesh.RecalculateNormals();
                    mesh.RecalculateTangents();
                }
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        internal static void TileRoadDetails(GameObject road, string id)
        {
            // Keep the driving surfaces continuous for WheelCollider contacts.
            if (road == null || id == "Asphalt" || id == "Dirt" || id == "Sidewalk" || id == "CircuitRunoff") return;
            var filter = road.GetComponent<MeshFilter>();
            var source = filter.sharedMesh;
            var vertices = source.vertices;
            var renderer = road.GetComponent<MeshRenderer>();
            bool rendered = renderer != null;
            var normals = rendered ? source.normals : null;
            var uv = rendered ? source.uv : null;
            var indices = source.triangles;
            var cells = new Dictionary<Vector2Int, List<int>>();
            const float cellSize = 384f;
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 center = (vertices[indices[i]] + vertices[indices[i + 1]] + vertices[indices[i + 2]]) / 3f;
                var cell = new Vector2Int(Mathf.FloorToInt(center.x / cellSize), Mathf.FloorToInt(center.z / cellSize));
                if (!cells.TryGetValue(cell, out var faces)) cells.Add(cell, faces = new List<int>());
                faces.Add(i);
            }

            var material = rendered ? renderer.sharedMaterial : null;
            var collider = road.GetComponent<MeshCollider>();
            bool solid = collider != null;
            if (solid) collider.sharedMesh = null;
            string path = AssetDatabase.GetAssetPath(source);
            // Reuse the original mesh asset and object for the first section to retain their references.
            bool first = true;
            foreach (var cell in cells)
            {
                var tile = first ? road : new GameObject($"{road.name} [{cell.Key.x}, {cell.Key.y}]");
                var mesh = first ? source : new Mesh { name = tile.name };
                if (!first)
                {
                    tile.transform.SetParent(road.transform, false);
                    tile.isStatic = true;
                    tile.AddComponent<MeshFilter>().sharedMesh = mesh;
                    if (rendered) tile.AddComponent<MeshRenderer>().sharedMaterial = material;
                    if (solid) collider = tile.AddComponent<MeshCollider>();
                    AssetDatabase.AddObjectToAsset(mesh, path);
                }
                tile.layer = id == "Shoulders" ? 0 : UI.AuroraIslandCamera.SceneryLayer;
                var remap = new Dictionary<int, int>();
                var positions = new List<Vector3>();
                var tileNormals = new List<Vector3>();
                var tileUV = new List<Vector2>();
                var triangles = new List<int>(cell.Value.Count * 3);
                foreach (int face in cell.Value)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int oldIndex = indices[face + k];
                        if (!remap.TryGetValue(oldIndex, out int newIndex))
                        {
                            newIndex = positions.Count;
                            remap.Add(oldIndex, newIndex);
                            positions.Add(vertices[oldIndex]);
                            if (rendered)
                            {
                                tileNormals.Add(normals[oldIndex]);
                                tileUV.Add(uv[oldIndex]);
                            }
                        }
                        triangles.Add(newIndex);
                    }
                }
                mesh.Clear();
                mesh.indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.SetVertices(positions);
                mesh.SetTriangles(triangles, 0);
                if (rendered)
                {
                    mesh.SetNormals(tileNormals);
                    mesh.SetUVs(0, tileUV);
                    mesh.RecalculateTangents();
                }
                mesh.RecalculateBounds();
                if (solid) collider.sharedMesh = mesh;
                EditorUtility.SetDirty(mesh);
                first = false;
            }
        }

        internal sealed class Strands
        {
            internal readonly Geometry Asphalt = new Geometry();
            internal readonly Geometry AirportAccess = new Geometry();
            internal readonly Geometry Dirt = new Geometry();
            internal readonly Geometry Concrete = new Geometry();
            internal readonly Geometry PublicSidewalk = new Geometry();
            internal readonly Geometry MedianLawn = new Geometry();
            internal readonly Geometry MedianCurbs = new Geometry();
            internal readonly Geometry White = new Geometry();
            internal readonly Geometry Yellow = new Geometry();
            internal readonly Geometry Red = new Geometry();
            internal readonly Geometry Dark = new Geometry();
            internal readonly Geometry Gravel = new Geometry();
            internal readonly Geometry DirtVerge = new Geometry();
            internal readonly Geometry DirtBoundary = new Geometry();
            internal readonly Geometry CircuitRunoff = new Geometry();
            internal readonly Geometry CircuitWall = new Geometry();
            internal readonly Geometry CircuitWallAccent = new Geometry();
            internal readonly Geometry CircuitFence = new Geometry();
            internal readonly Geometry HighwayGuardrail = new Geometry();
            internal readonly Geometry HighwayGuardrailCollision = new Geometry();
            internal readonly Geometry AirportGuardrail = new Geometry();
            internal readonly Geometry AirportGuardrailCollision = new Geometry();

            private Route circuitAccess;
            private readonly List<Route> allRoutes = new List<Route>();
            private bool highwayJunctionsBuilt;

            private const float HighwayEdgeOffset = 1.15f;
            private const float HighwayGravelExtra = 1.30f;
            private const float HighwayGravelTuck = .16f;
            private const float HighwayRailHeight = 0.64f;
            private const float HighwaySpineHalfW = 0.045f;
            private const float HighwaySpineHalfH = 0.165f;
            private const float HighwayPostHalf = 0.060f;
            private const float HighwayPostFoot = -0.55f;
            private const float HighwayPostTop = 0.86f;
            private const float HighwayRailColliderHalfWidth = .07f;
            private const float HighwayRailColliderFoot = -.24f;
            // End before the public apron widens and the terminal circulation begins.
            private const float AirportRailEndClearance = 24f;
            private const float AirportRailFoot = -1.1f;
            private const float MarkingLift = 0.036f;

            internal int Crosswalks { get; private set; }
            internal int StopLines { get; private set; }

            internal void SurfaceGeometry(Route route)
            {
                allRoutes.Add(route);
                BuildMedian(route);
                if (route.Kind == Surface.Highway && route.Positions.Length > 1)
                {
                    Vector3 end = route.Positions[route.Positions.Length - 1];
                    if (Mathf.Abs(end.x - AccessCenterX) < 5f && Mathf.Abs(end.z - (-4370f)) < 5f)
                        circuitAccess = route;
                }

                if (route.Kind == Surface.Dirt)
                {
                    // Match the existing junction mouths, then grow the width into the race section.
                    // Keeps "Mặt đèo đất nện" collider 100% continuous and smooth for WheelCollider dirt detection.
                    // Start/end outside trunk's 15.35m carriageway so dirt never paints over or protrudes above trunk asphalt.
                    float dirtStart = Mathf.Min(15.5f, route.Distance * .25f);
                    float dirtEnd = Mathf.Max(dirtStart + 1f, route.Distance - 15.5f);
                    Dirt.RoadStrip(route, dirtStart, dirtEnd, -route.Half, route.Half, 0f, 0f, 3.5f, 0f, 1f, 14f);
                }
                else
                {
                    float step = route.Kind == Surface.Pit ? 3f : 5f;
                    bool trimAtRing = route.RingCrossings.Count != 0;
                    Geometry surface = route.Name == AirportRoadName ? AirportAccess : Asphalt;
                    surface.Strip(route, 0f, route.Distance, -route.Half, route.Half, 0f, step, trimAtRing);
                }

                if (route.Walkway)
                {
                    float trim = SidewalkWidth;
                    bool driveway = route.Kind == Surface.Avenue &&
                        Mathf.Abs(route.Positions[0].z - route.Positions[route.Positions.Length - 1].z) < .001f;
                    float midpoint = route.Distance * .5f;
                    CivicLot school = SchoolOn(route);
                    foreach (float sign in new[] { -1f, 1f })
                    {
                        float curb = route.Half * sign;
                        float outer = (route.Half + SidewalkWidth) * sign;
                        float left = Mathf.Min(curb, outer), right = Mathf.Max(curb, outer);
                        CivicLot civic = CivicFrontage(route, sign);
                        float endOfOpening = trim;
                        if (driveway || civic != null) Opening(midpoint, civic?.GateHalf ?? 3.4f);
                        if (civic?.Model == "Island_Hospital") Opening(civic.HospitalExitX - route.Positions[0].x, 3.3f);
                        if (school != null) Opening(school.CrossingX - route.Positions[0].x, 2.1f);
                        Walk(endOfOpening, route.Distance - trim);
                        for (float station = trim + 2f; station < route.Distance - trim - 2f; station += 4f)
                        {
                            if ((driveway || civic != null) && Mathf.Abs(midpoint - station) < (civic?.GateHalf ?? 3.4f) + 1f) continue;
                            if (civic?.Model == "Island_Hospital" && Mathf.Abs(route.Positions[0].x + station - civic.HospitalExitX) < 4.3f) continue;
                            if (school != null && Mathf.Abs(route.Positions[0].x + station - school.CrossingX) < 3.1f) continue;
                            Dark.Strip(route, station, station + .021f, left + .05f, right - .05f, .154f, 1f);
                        }

                        void Opening(float at, float half)
                        {
                            float enter = at - half, leave = at + half;
                            Walk(endOfOpening, enter - .85f);
                            Concrete.Ramp(route, enter - .85f, enter, left, right, .15f, .016f);
                            Concrete.Strip(route, enter, leave, left, right, .016f, 8f);
                            Concrete.Ramp(route, leave, leave + .85f, left, right, .016f, .15f);
                            endOfOpening = leave + .85f;
                        }

                        void Walk(float start, float end)
                        {
                            if (end - start < .02f) return;
                            Concrete.Strip(route, start, end, left, right, .15f, 18f);
                            Concrete.Curb(route, curb, start, end, -.46f, .15f);
                            Concrete.OuterCurb(route, outer, start, end, -.47f, .15f);
                        }
                    }
                }
                else if (route.Kind == Surface.Track)
                {
                    BuildCircuitInfrastructure(route);
                }
                else if (route.Kind == Surface.Dirt)
                {
                    BuildMountainPassInfrastructure(route);
                }
                // CoastalRing and Highway shoulders, directional guardrails, corner returns, and markings
                // are built once all routes are registered (in BuildHighwayJunctionsAndGuardrails).
            }

            private void BuildMedian(Route route)
            {
                const float top = .22f;
                const float bottom = -.04f;
                foreach (var span in MedianSpans(route))
                {
                    // A closed route's wrap point is a join, so only round the visible ends.
                    bool roundStart = !route.Closed || span.Start > .01f;
                    bool roundEnd = !route.Closed || span.End < route.Distance - .01f;
                    float radius = Mathf.Min(MedianHalf, (span.End - span.Start) * .45f);
                    float start = span.Start + (roundStart ? radius : 0f);
                    float end = span.End - (roundEnd ? radius : 0f);
                    int sections = Mathf.Max(1, Mathf.CeilToInt((end - start) / 4f));
                    for (int i = 0; i < sections; i++)
                    {
                        float from = Mathf.Lerp(start, end, (float)i / sections);
                        float to = Mathf.Lerp(start, end, (float)(i + 1) / sections);
                        MedianLawn.Strip(route, from, to, -MedianHalf, MedianHalf, top, 4.01f);
                        MedianCurbs.OuterCurb(route, -MedianHalf, from, to, bottom, top);
                        MedianCurbs.OuterCurb(route, MedianHalf, from, to, bottom, top);
                    }
                    if (roundStart) RoundEnd(start, -radius);
                    if (roundEnd) RoundEnd(end, radius);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        float edge = side * (MedianHalf + .18f);
                        Yellow.Strip(route, span.Start, span.End, edge - .075f, edge + .075f, MarkingLift, 4f);
                    }
                }

                void RoundEnd(float shoulder, float length)
                {
                    const int steps = 16;
                    Vector3 center = route.At(shoulder, out Vector3 right);
                    Vector3 topOffset = Vector3.up * top;
                    Vector3 bottomOffset = Vector3.up * bottom;
                    Vector3 previous = center + right * MedianHalf;
                    for (int i = 1; i <= steps; i++)
                    {
                        float angle = Mathf.PI * i / steps;
                        Vector3 point = route.At(shoulder + Mathf.Sin(angle) * length, out Vector3 across);
                        Vector3 next = i == steps ? center - right * MedianHalf : point + across * (Mathf.Cos(angle) * MedianHalf);
                        EmitUpwardTriangle(MedianLawn, center + topOffset, previous + topOffset, next + topOffset);
                        Vector3 outward = (previous + next) * .5f - center;
                        bool reverse = Vector3.Dot(Vector3.Cross(next - previous, Vector3.up), outward) < 0f;
                        Vector3 a = reverse ? next : previous;
                        Vector3 b = reverse ? previous : next;
                        MedianCurbs.WallQuad(a + bottomOffset, b + bottomOffset, b + topOffset, a + topOffset);
                        previous = next;
                    }
                }
            }

            private void EmitSidewalkSpans(Route route, int side, List<ActiveSpan> spans)
            {
                if (route.Walkway || route.Kind == Surface.Dirt || route.Kind == Surface.Pit || route.Kind == Surface.Track) return;
                float inner = route.Half;
                float outer = inner + SidewalkWidth;
                float left = side < 0 ? -outer : inner;
                float right = side < 0 ? -inner : outer;
                const float walkY = .13f;
                const float flushY = .006f;
                const float rampLen = 1.15f;

                var openings = new List<(float station, float halfWidth)>();
                foreach (var opening in route.DrivewayOpenings)
                    if (opening.side == side) openings.Add((opening.station, opening.halfWidth));
                openings.Sort((a, b) => a.station.CompareTo(b.station));

                foreach (ActiveSpan sp in spans)
                {
                    if (sp.End - sp.Start < 1f) continue;
                    bool rampIn = !sp.StartConnected && (!route.Closed || sp.Start > .01f);
                    bool rampOut = !sp.EndConnected && (!route.Closed || sp.End < route.Distance - .01f);
                    float flatStart = sp.Start + (rampIn ? 2f : 0f);
                    float flatEnd = sp.End - (rampOut ? 2f : 0f);
                    if (flatEnd - flatStart < .05f) continue;

                    if (rampIn) PublicSidewalk.Ramp(route, sp.Start, flatStart, left, right, .012f, walkY);

                    float cursor = flatStart;
                    foreach (var opening in openings)
                    {
                        float at = opening.station;
                        float half = opening.halfWidth;
                        if (at + half + rampLen <= cursor + .02f || at - half - rampLen >= flatEnd - .02f) continue;

                        float rInStart = Mathf.Max(cursor, at - half - rampLen);
                        float openStart = Mathf.Max(rInStart, at - half);
                        float openEnd = Mathf.Min(flatEnd, at + half);
                        float rOutEnd = Mathf.Min(flatEnd, at + half + rampLen);

                        EmitFlatSidewalk(cursor, rInStart);
                        if (openStart - rInStart > .02f)
                            PublicSidewalk.Ramp(route, rInStart, openStart, left, right, walkY, flushY);
                        if (openEnd - openStart > .02f)
                            PublicSidewalk.Strip(route, openStart, openEnd, left, right, flushY, 5f);
                        if (rOutEnd - openEnd > .02f)
                            PublicSidewalk.Ramp(route, openEnd, rOutEnd, left, right, flushY, walkY);
                        cursor = Mathf.Max(cursor, rOutEnd);
                    }
                    EmitFlatSidewalk(cursor, flatEnd);

                    if (rampOut) PublicSidewalk.Ramp(route, flatEnd, sp.End, left, right, walkY, .012f);
                }

                void EmitFlatSidewalk(float s0, float s1)
                {
                    if (s1 - s0 < .02f) return;
                    PublicSidewalk.Strip(route, s0, s1, left, right, walkY, 5f);
                    for (float s = s0; s < s1; s += 5f)
                    {
                        float end = Mathf.Min(s + 5f, s1);
                        PublicSidewalk.Curb(route, side * inner, s, end, -.5f, walkY);
                        PublicSidewalk.OuterCurb(route, side * outer, s, end, -.5f, walkY);
                    }
                }
            }

            private static bool IsTownWestApproach(Route route)
            {
                if (route.Kind != Surface.Highway || route.Positions.Length < 2) return false;
                Vector3 end = route.Positions[route.Positions.Length - 1];
                return Mathf.Abs(end.x - (StreetsX[0] - HalfWidth(NorthSouth(0)))) < 5f &&
                       Mathf.Abs(end.z - StreetsZ[2]) < 5f;
            }

            private static bool IsHarbourApproach(Route route)
            {
                if (route.Kind != Surface.Highway || route.Positions.Length < 2) return false;
                Vector3 start = route.Positions[0];
                return Mathf.Abs(start.x - (StreetsX[StreetsX.Length - 1] + HalfWidth(NorthSouth(StreetsX.Length - 1)))) < 5f &&
                       Mathf.Abs(start.z - StreetsZ[2]) < 5f;
            }

            private sealed class JunctionArm
            {
                internal Route Route;
                internal float Station;
                internal int StationDir; // +1 increasing station, -1 decreasing station
                internal Vector3 OutDir; // horizontal unit vector away from junction center
                internal float Angle;
                internal bool LeftHasCorner;
                internal bool RightHasCorner;
                internal float LeftAsphCornerT;
                internal float RightAsphCornerT;
                internal bool CanStraight;
                internal bool CanLeft;
                internal bool CanRight;
                internal float MouthClear;
                internal bool HasCrosswalk;
                internal float StopDist;
            }

            private sealed class JunctionCorner
            {
                internal JunctionArm Arm1; // LEFT side (-Arm1.StationDir) faces this corner
                internal JunctionArm Arm2; // RIGHT side (+Arm2.StationDir) faces this corner
                internal float Theta;
                internal float RadiusAsph;
                internal float T1Corner;
                internal float T2Corner;
                internal float T1;
                internal float T2;
            }

            private sealed class JunctionNode
            {
                internal readonly List<JunctionArm> Arms = new List<JunctionArm>();
                internal readonly List<JunctionCorner> Corners = new List<JunctionCorner>();
            }

            private readonly struct StationCut
            {
                internal readonly float Start;
                internal readonly float End;
                internal readonly bool ConnectAtStart;
                internal readonly bool ConnectAtEnd;

                internal StationCut(float start, float end, bool connectAtStart, bool connectAtEnd)
                {
                    Start = start;
                    End = end;
                    ConnectAtStart = connectAtStart;
                    ConnectAtEnd = connectAtEnd;
                }
            }

            private readonly struct ActiveSpan
            {
                internal readonly float Start;
                internal readonly float End;
                internal readonly bool StartConnected;
                internal readonly bool EndConnected;
                internal readonly bool ClosedFullLoop;

                internal ActiveSpan(float start, float end, bool startConnected, bool endConnected, bool closedFullLoop = false)
                {
                    Start = start;
                    End = end;
                    StartConnected = startConnected;
                    EndConnected = endConnected;
                    ClosedFullLoop = closedFullLoop;
                }
            }

            private readonly struct RouteSideKey
            {
                internal readonly Route Route;
                internal readonly int Side;

                internal RouteSideKey(Route route, int side)
                {
                    Route = route;
                    Side = side;
                }

                public override bool Equals(object obj) => obj is RouteSideKey o && ReferenceEquals(Route, o.Route) && Side == o.Side;
                public override int GetHashCode() => (Route != null ? Route.GetHashCode() : 0) * 397 ^ Side;
            }

            private void BuildHighwayJunctionsAndGuardrails()
            {
                if (highwayJunctionsBuilt) return;
                highwayJunctionsBuilt = true;

                List<JunctionNode> nodes = DiscoverNonTownJunctions();
                var sideCuts = new Dictionary<RouteSideKey, List<StationCut>>();
                var centerCuts = new Dictionary<Route, List<(float start, float end)>>();

                void AddSideCut(Route route, int side, float a, float b, bool connectLow, bool connectHigh)
                {
                    if (route.Kind != Surface.Highway && route.Kind != Surface.CoastalRing && route.Kind != Surface.District) return;
                    float lo = Mathf.Min(a, b);
                    float hi = Mathf.Max(a, b);
                    if (hi - lo < 0.01f) return;
                    var key = new RouteSideKey(route, side);
                    if (!sideCuts.TryGetValue(key, out List<StationCut> list))
                        sideCuts[key] = list = new List<StationCut>();
                    if (route.Closed)
                    {
                        float d = route.Distance;
                        if (lo < 0f)
                        {
                            list.Add(new StationCut(0f, hi, false, connectHigh));
                            list.Add(new StationCut(lo + d, d, connectLow, false));
                        }
                        else if (hi > d)
                        {
                            list.Add(new StationCut(lo, d, connectLow, false));
                            list.Add(new StationCut(0f, hi - d, false, connectHigh));
                        }
                        else
                        {
                            list.Add(new StationCut(lo, hi, connectLow, connectHigh));
                        }
                    }
                    else
                    {
                        list.Add(new StationCut(Mathf.Clamp(lo, 0f, route.Distance), Mathf.Clamp(hi, 0f, route.Distance),
                            connectLow, connectHigh));
                    }
                }

                void AddCenterCut(Route route, float a, float b)
                {
                    if (route.Kind != Surface.Highway && route.Kind != Surface.CoastalRing && route.Kind != Surface.District) return;
                    float lo = Mathf.Min(a, b);
                    float hi = Mathf.Max(a, b);
                    if (hi - lo < 0.01f) return;
                    if (!centerCuts.TryGetValue(route, out List<(float, float)> list))
                        centerCuts[route] = list = new List<(float, float)>();
                    if (route.Closed)
                    {
                        float d = route.Distance;
                        if (lo < 0f) { list.Add((0f, hi)); list.Add((lo + d, d)); }
                        else if (hi > d) { list.Add((lo, d)); list.Add((0f, hi - d)); }
                        else list.Add((lo, hi));
                    }
                    else
                    {
                        list.Add((Mathf.Clamp(lo, 0f, route.Distance), Mathf.Clamp(hi, 0f, route.Distance)));
                    }
                }

                // Register per-side exact corner cuts (non-branching T-junction sides get ZERO cut!)
                foreach (JunctionNode node in nodes)
                {
                    foreach (JunctionCorner corner in node.Corners)
                    {
                        int side1 = -corner.Arm1.StationDir;
                        float s1a = corner.Arm1.Station;
                        float s1b = corner.Arm1.Station + corner.Arm1.StationDir * corner.T1;
                        AddSideCut(corner.Arm1.Route, side1, s1a, s1b,
                            corner.Arm1.StationDir < 0, corner.Arm1.StationDir > 0);

                        int side2 = corner.Arm2.StationDir;
                        float s2a = corner.Arm2.Station;
                        float s2b = corner.Arm2.Station + corner.Arm2.StationDir * corner.T2;
                        AddSideCut(corner.Arm2.Route, side2, s2a, s2b,
                            corner.Arm2.StationDir < 0, corner.Arm2.StationDir > 0);
                    }

                    foreach (JunctionArm arm in node.Arms)
                    {
                        if (arm.Route.Kind != Surface.Highway && arm.Route.Kind != Surface.CoastalRing && arm.Route.Kind != Surface.District) continue;
                        float cutEnd = arm.Station + arm.StationDir * (arm.StopDist + 0.45f);
                        AddCenterCut(arm.Route, arm.Station, cutEnd);
                    }
                }

                // 1. Emit per-side sidewalks, gravel shoulders (outside PublicSidewalk), white edge lines, and 8-lane white lane dividers (ZERO steel guardrails)
                foreach (Route route in allRoutes)
                {
                    if (route.Kind != Surface.Highway && route.Kind != Surface.CoastalRing && route.Kind != Surface.District) continue;
                    GetHighwayEndpointClearances(route,
                        out float _, out float _,
                        out float gravelStartClear, out float gravelEndClear,
                        out float edgeStartClear, out float edgeEndClear,
                        out float markStartClear, out float markEndClear,
                        out float walkStartClear, out float walkEndClear);

                    foreach (int side in new[] { -1, 1 })
                    {
                        sideCuts.TryGetValue(new RouteSideKey(route, side), out List<StationCut> cuts);

                        // Continuous straight PublicSidewalk spans (flush into corner arcs, split at driveway openings)
                        List<ActiveSpan> walkSpans = ComputeActiveSpans(route, walkStartClear, route.Distance - walkEndClear, cuts, mergeClosedSeam: false);
                        EmitSidewalkSpans(route, side, walkSpans);

                        // Gravel shoulders tucked cleanly outside PublicSidewalk outer edge
                        List<ActiveSpan> gravelSpans = ComputeActiveSpans(route, gravelStartClear, route.Distance - gravelEndClear, cuts, mergeClosedSeam: false);
                        float gravelInnerEdge = route.Half + SidewalkWidth;
                        float gLeft = side < 0 ? -gravelInnerEdge - HighwayGravelExtra : gravelInnerEdge - HighwayGravelTuck;
                        float gRight = side < 0 ? -gravelInnerEdge + HighwayGravelTuck : gravelInnerEdge + HighwayGravelExtra;
                        foreach (ActiveSpan sp in gravelSpans)
                            Gravel.Strip(route, sp.Start, sp.End, gLeft, gRight, -.065f, 5f, trimAtRing: false);

                        // White edge lines (continuous on non-branching outer sides, flush to exact fillet tangent on branching sides!)
                        List<ActiveSpan> edgeSpans = ComputeActiveSpans(route, edgeStartClear, route.Distance - edgeEndClear, cuts, mergeClosedSeam: false);
                        float edgeCenter = side * (route.Half - .26f);
                        foreach (ActiveSpan sp in edgeSpans)
                            White.Strip(route, sp.Start, sp.End, edgeCenter - .073f, edgeCenter + .073f, MarkingLift, 2.5f);
                    }

                    // 8-lane dashed white lane dividers on both carriageways
                    centerCuts.TryGetValue(route, out List<(float start, float end)> cCuts);
                    var markSpans = ComputeActiveSpans(route, markStartClear, route.Distance - markEndClear,
                        cCuts?.ConvertAll(c => new StationCut(c.start, c.end, false, false)), mergeClosedSeam: false);
                    foreach (ActiveSpan span in markSpans) MarkBoulevardLanes(route, span.Start, span.End, 9f, 3f);
                }

                // 2. Emit curved asphalt/gravel/white corner fillets around every corner
                foreach (JunctionNode node in nodes)
                {
                    foreach (JunctionCorner corner in node.Corners)
                        EmitJunctionCorner(corner);
                }

                // 3. Emit crosswalks, white stop lines, directional lane arrows, and dashed intersection guide lines
                foreach (JunctionNode node in nodes)
                    EmitJunctionMarkings(node);
            }

            private void GetHighwayEndpointClearances(Route route,
                out float railStart, out float railEnd,
                out float gravelStart, out float gravelEnd,
                out float edgeStart, out float edgeEnd,
                out float markStart, out float markEnd,
                out float walkStart, out float walkEnd)
            {
                if (route.Closed)
                {
                    railStart = railEnd = gravelStart = gravelEnd = edgeStart = edgeEnd = markStart = markEnd = walkStart = walkEnd = 0f;
                    return;
                }
                railStart = railEnd = gravelStart = gravelEnd = edgeStart = edgeEnd = markStart = markEnd = walkStart = walkEnd = 0f;
                if (route == circuitAccess)
                {
                    railEnd = 56f;
                    gravelEnd = 42f;
                    edgeEnd = 39f;
                    markEnd = 68f;
                    walkEnd = 42f;
                }
                else if (IsTownWestApproach(route))
                {
                    railEnd = 18f;
                    gravelEnd = 12f;
                    edgeEnd = 5.4f;
                    markEnd = 6.0f;
                    walkEnd = 5.4f;
                }
                else if (IsHarbourApproach(route))
                {
                    railStart = 18f;
                    gravelStart = 12f;
                    edgeStart = 5.5f;
                    markStart = 6.0f;
                    walkStart = 5.5f;
                    railEnd = 22f;
                    gravelEnd = 12f;
                    edgeEnd = 2.0f;
                    markEnd = 3.0f;
                    walkEnd = 12f;
                }
                else if (route.Name == AirportRoadName)
                {
                    gravelEnd = AirportRailEndClearance;
                    edgeEnd = 1.5f;
                    markEnd = 25f;
                    walkEnd = 24f;
                }
                else if (route.Kind == Surface.District)
                {
                    gravelStart = 12f;
                    gravelEnd = 12f;
                    edgeStart = 1.5f;
                    edgeEnd = 1.5f;
                    markStart = 1.5f;
                    markEnd = 1.5f;
                }
            }

            private List<JunctionNode> DiscoverNonTownJunctions()
            {
                var clusters = new List<(Vector3 center, List<(Route route, float station)> entries)>();
                foreach (Route route in allRoutes)
                {
                    if (route.Kind != Surface.Highway && route.Kind != Surface.CoastalRing &&
                        route.Kind != Surface.Dirt && route.Kind != Surface.District)
                        continue;
                    foreach (float rawS in route.Junctions)
                    {
                        float s = route.Closed ? route.WrapStation(rawS) : Mathf.Clamp(rawS, 0f, route.Distance);
                        Vector3 pos = route.AtWrapped(s, out _);
                        int match = -1;
                        for (int i = 0; i < clusters.Count; i++)
                        {
                            Vector3 c = clusters[i].center;
                            float dx = pos.x - c.x, dz = pos.z - c.z;
                            if (dx * dx + dz * dz < 1.5f * 1.5f) { match = i; break; }
                        }
                        if (match < 0)
                        {
                            clusters.Add((pos, new List<(Route, float)> { (route, s) }));
                        }
                        else
                        {
                            bool duplicate = false;
                            foreach (var e in clusters[match].entries)
                            {
                                if (ReferenceEquals(e.route, route) && StationDistance(route, e.station, s) < 2f)
                                {
                                    duplicate = true;
                                    break;
                                }
                            }
                            if (!duplicate) clusters[match].entries.Add((route, s));
                        }
                    }
                }

                var result = new List<JunctionNode>();
                foreach (var cluster in clusters)
                {
                    if (cluster.entries.Count < 2) continue;
                    bool hasPaved = false;
                    foreach (var e in cluster.entries)
                        if (e.route.Kind == Surface.Highway || e.route.Kind == Surface.CoastalRing ||
                            e.route.Kind == Surface.District) { hasPaved = true; break; }
                    if (!hasPaved) continue;

                    var node = new JunctionNode();
                    foreach (var entry in cluster.entries)
                    {
                        Route r = entry.route;
                        float s = entry.station;
                        r.AtWrapped(s, out Vector3 right);
                        Vector3 fwd = Vector3.Cross(right, Vector3.up).normalized;

                        if (r.Closed || s < r.Distance - 1.0f)
                        {
                            Vector3 outDir = fwd;
                            node.Arms.Add(new JunctionArm
                            {
                                Route = r,
                                Station = s,
                                StationDir = +1,
                                OutDir = outDir,
                                Angle = Mathf.Atan2(outDir.z, outDir.x),
                            });
                        }
                        if (r.Closed || s > 1.0f)
                        {
                            Vector3 outDir = -fwd;
                            node.Arms.Add(new JunctionArm
                            {
                                Route = r,
                                Station = s,
                                StationDir = -1,
                                OutDir = outDir,
                                Angle = Mathf.Atan2(outDir.z, outDir.x),
                            });
                        }
                    }

                    node.Arms.Sort((a, b) => a.Angle.CompareTo(b.Angle));

                    bool hasDirt = node.Arms.Exists(a => a.Route.Kind == Surface.Dirt);
                    int armCount = node.Arms.Count;
                    for (int i = 0; i < armCount; i++)
                    {
                        JunctionArm a1 = node.Arms[i];
                        JunctionArm a2 = node.Arms[(i + 1) % armCount];
                        float theta = a2.Angle - a1.Angle;
                        if (theta <= 0f) theta += Mathf.PI * 2f;
                        if (theta > 165f * Mathf.Deg2Rad) continue; // Continuous outer side of a T-junction!

                        float sinT = Mathf.Max(0.20f, Mathf.Sin(theta));
                        float cosT = Mathf.Cos(theta);
                        float tanHalf = Mathf.Max(0.15f, Mathf.Tan(theta * 0.5f));
                        float rAsph = hasDirt
                            ? Mathf.Clamp(6.2f * tanHalf, 3.6f, 8.0f)
                            : Mathf.Clamp(7.2f * tanHalf, 6.0f, 9.5f);
                        float w1 = a1.Route.Half;
                        float w2 = a2.Route.Half;
                        float t1Corner = (w2 + w1 * cosT) / sinT;
                        float t2Corner = (w1 + w2 * cosT) / sinT;
                        float cotHalf = 1f / tanHalf;
                        float t1 = Mathf.Max(t1Corner + rAsph * cotHalf, 3.5f);
                        float t2 = Mathf.Max(t2Corner + rAsph * cotHalf, 3.5f);

                        a1.LeftHasCorner = true;
                        a1.LeftAsphCornerT = Mathf.Max(0f, t1Corner);

                        a2.RightHasCorner = true;
                        a2.RightAsphCornerT = Mathf.Max(0f, t2Corner);

                        node.Corners.Add(new JunctionCorner
                        {
                            Arm1 = a1,
                            Arm2 = a2,
                            Theta = theta,
                            RadiusAsph = rAsph,
                            T1Corner = t1Corner,
                            T2Corner = t2Corner,
                            T1 = t1,
                            T2 = t2,
                        });
                    }

                    // Determine allowed driver movements, exact mouth clearance, crosswalk & stop-bar station per arm
                    for (int i = 0; i < armCount; i++)
                    {
                        JunctionArm arm = node.Arms[i];
                        Vector3 inward = -arm.OutDir;
                        Vector3 driverRight = Vector3.Cross(Vector3.up, inward).normalized;
                        float clear = Mathf.Max(arm.LeftHasCorner ? arm.LeftAsphCornerT : 0f,
                            arm.RightHasCorner ? arm.RightAsphCornerT : 0f);

                        for (int j = 0; j < armCount; j++)
                        {
                            if (i == j) continue;
                            JunctionArm other = node.Arms[j];
                            float dotFwd = Vector3.Dot(other.OutDir, inward);
                            float dotRight = Vector3.Dot(other.OutDir, driverRight);
                            bool sameRouteStraight = ReferenceEquals(other.Route, arm.Route) && dotFwd > 0.50f;
                            if (sameRouteStraight || dotFwd > 0.86f) arm.CanStraight = true;
                            else if (dotRight > 0.20f) arm.CanRight = true;
                            else if (dotRight < -0.20f) arm.CanLeft = true;

                            if (!sameRouteStraight && Mathf.Abs(dotFwd) < 0.92f)
                            {
                                float sinA = Mathf.Sqrt(Mathf.Max(0.06f, 1f - dotFwd * dotFwd));
                                clear = Mathf.Max(clear, other.Route.Half / sinA);
                            }
                        }

                        arm.MouthClear = Mathf.Max(clear, 4.5f);
                        bool isPavedArm = arm.Route.Kind == Surface.Highway || arm.Route.Kind == Surface.CoastalRing ||
                            arm.Route.Kind == Surface.District;
                        arm.HasCrosswalk = isPavedArm && !hasDirt;
                        arm.StopDist = arm.HasCrosswalk ? (arm.MouthClear + 4.9f) : (arm.MouthClear + 3.2f);
                    }

                    result.Add(node);
                }

                return result;
            }

            private static List<ActiveSpan> ComputeActiveSpans(Route route, float baseStart, float baseEnd,
                List<StationCut> rawCuts, bool mergeClosedSeam)
            {
                var spans = new List<ActiveSpan>();
                if (baseEnd - baseStart < 0.1f) return spans;
                if (rawCuts == null || rawCuts.Count == 0)
                {
                    spans.Add(new ActiveSpan(baseStart, baseEnd, false, false,
                        closedFullLoop: mergeClosedSeam && route.Closed && baseStart <= 0.01f && baseEnd >= route.Distance - 0.01f));
                    return spans;
                }

                var sorted = new List<StationCut>(rawCuts.Count);
                for (int i = 0; i < rawCuts.Count; i++)
                {
                    StationCut c = rawCuts[i];
                    float s = Mathf.Max(baseStart, c.Start);
                    float e = Mathf.Min(baseEnd, c.End);
                    if (e <= s + 0.01f) continue;
                    sorted.Add(new StationCut(s, e, c.ConnectAtStart && c.Start >= baseStart - 0.05f,
                        c.ConnectAtEnd && c.End <= baseEnd + 0.05f));
                }
                if (sorted.Count == 0)
                {
                    spans.Add(new ActiveSpan(baseStart, baseEnd, false, false,
                        closedFullLoop: mergeClosedSeam && route.Closed && baseStart <= 0.01f && baseEnd >= route.Distance - 0.01f));
                    return spans;
                }
                sorted.Sort((a, b) => a.Start.CompareTo(b.Start));

                var merged = new List<StationCut>(sorted.Count);
                StationCut cur = sorted[0];
                for (int i = 1; i < sorted.Count; i++)
                {
                    StationCut next = sorted[i];
                    if (next.Start <= cur.End + 0.08f)
                    {
                        bool connEnd = next.End >= cur.End ? next.ConnectAtEnd : cur.ConnectAtEnd;
                        cur = new StationCut(cur.Start, Mathf.Max(cur.End, next.End), cur.ConnectAtStart, connEnd);
                    }
                    else
                    {
                        merged.Add(cur);
                        cur = next;
                    }
                }
                merged.Add(cur);

                float cursor = baseStart;
                bool cursorConnected = false;
                for (int i = 0; i < merged.Count; i++)
                {
                    StationCut c = merged[i];
                    if (c.Start > cursor + 0.25f)
                        spans.Add(new ActiveSpan(cursor, c.Start, cursorConnected, c.ConnectAtStart));
                    cursor = c.End;
                    cursorConnected = c.ConnectAtEnd;
                }
                if (baseEnd > cursor + 0.25f)
                    spans.Add(new ActiveSpan(cursor, baseEnd, cursorConnected, false));

                // Seamlessly wrap the 0/Distance seam on closed routes when active at both ends
                if (mergeClosedSeam && route.Closed && spans.Count >= 2 &&
                    spans[0].Start <= 0.05f && spans[spans.Count - 1].End >= route.Distance - 0.05f)
                {
                    ActiveSpan first = spans[0];
                    ActiveSpan last = spans[spans.Count - 1];
                    spans[0] = new ActiveSpan(last.Start, route.Distance + first.End, last.StartConnected, first.EndConnected);
                    spans.RemoveAt(spans.Count - 1);
                }

                return spans;
            }

            private void EmitHighwayGuardrailSpans(Route route, int side, List<ActiveSpan> spans)
            {
                const float bay = 6.0f;
                bool airport = route.Name == AirportRoadName;
                float railOffset = side * (route.Half + HighwayEdgeOffset);
                float postOffset = railOffset + side * (HighwaySpineHalfW + HighwayPostHalf - 0.015f);
                float reflectorOffset = railOffset - side * (HighwaySpineHalfW + 0.012f);

                foreach (ActiveSpan sp in spans)
                {
                    float len = sp.End - sp.Start;
                    if (len < 1.2f) continue;

                    int bays = sp.ClosedFullLoop
                        ? Mathf.Max(4, ((Mathf.RoundToInt(len / bay) + 2) / 4) * 4)
                        : Mathf.Max(1, Mathf.RoundToInt(len / bay));
                    float step = len / bays;

                    var spine = new List<Vector3>(bays + 1);
                    Vector3 firstFwd = Vector3.forward, lastFwd = Vector3.forward;
                    for (int i = 0; i <= bays; i++)
                    {
                        float s = (i == bays) ? sp.End : (sp.Start + i * step);
                        Vector3 p = route.AtWrapped(s, out Vector3 r);
                        Vector3 f = Vector3.Cross(r, Vector3.up).normalized;
                        if (i == 0) firstFwd = f;
                        if (i == bays) lastFwd = f;
                        spine.Add(p + r * railOffset + Vector3.up * HighwayRailHeight);

                        bool isStart = i == 0;
                        bool isEnd = i == bays;
                        bool skipPost = (isStart && sp.StartConnected)
                            || (isEnd && (sp.EndConnected || sp.ClosedFullLoop));
                        if (!skipPost && airport)
                            AirportGuardrail.OrientedBox(p + r * postOffset, f, r, HighwayPostHalf, HighwayPostHalf,
                                AirportRailFoot, HighwayPostTop);
                        else if (!skipPost)
                            EmitHighwayGuardrailPost(p, f, r, side, postOffset, reflectorOffset,
                                HighwayPostHalf, HighwayPostFoot, HighwayPostTop, i);
                    }

                    bool capStart = !sp.ClosedFullLoop && !sp.StartConnected;
                    bool capEnd = !sp.ClosedFullLoop && !sp.EndConnected;
                    EmitHighwayRail(spine, capStart, capEnd, firstFwd, lastFwd, airport);
                }
            }

            private void EmitHighwayRail(IList<Vector3> spine, bool capStart, bool capEnd, Vector3 firstFwd, Vector3 lastFwd,
                bool airport = false)
            {
                Geometry rail = airport ? AirportGuardrail : HighwayGuardrail;
                Geometry collision = airport ? AirportGuardrailCollision : HighwayGuardrailCollision;
                rail.RailRibbon(spine, HighwaySpineHalfW, HighwaySpineHalfH,
                    capStart, capEnd, firstFwd, lastFwd);

                // Close the space below the visible beam so low chassis and wheels cannot pass between posts.
                float top = HighwayRailHeight + HighwaySpineHalfH;
                float foot = airport ? AirportRailFoot : HighwayRailColliderFoot;
                float halfHeight = (top - foot) * .5f;
                float centerOffset = (top + foot) * .5f - HighwayRailHeight;
                var collisionSpine = new Vector3[spine.Count];
                for (int i = 0; i < spine.Count; i++)
                    collisionSpine[i] = spine[i] + Vector3.up * centerOffset;
                collision.RailRibbon(collisionSpine, HighwayRailColliderHalfWidth, halfHeight,
                    capStart, capEnd, firstFwd, lastFwd);
            }

            private void EmitHighwayGuardrailPost(Vector3 roadPoint, Vector3 forward, Vector3 right,
                float side, float postOffset, float reflectorOffset, float postHalf, float postFoot, float postTop, int postIndex)
            {
                Vector3 postCenter = roadPoint + right * postOffset;
                HighwayGuardrail.OrientedBox(postCenter, forward, right, postHalf, postHalf, postFoot, postTop);

                // Alternating Red/White road-facing reflector strips every 12.0m (every 2nd 6.0m post)
                if (postIndex % 2 == 0)
                {
                    Vector3 refCenter = roadPoint + right * reflectorOffset;
                    Geometry paint = ((postIndex / 2) % 2 == 0) ? Red : White;
                    paint.VerticalPanel(refCenter - forward * 0.20f, refCenter + forward * 0.20f,
                        0.585f, 0.695f, faceRight: side < 0f);
                }
            }

            private void EmitHighwayCenterline(Route route, float baseStart, float baseEnd,
                List<(float start, float end)> rawCuts)
            {
                var cuts = new List<StationCut>();
                if (rawCuts != null)
                    foreach (var c in rawCuts) cuts.Add(new StationCut(c.start, c.end, true, true));
                List<ActiveSpan> spans = ComputeActiveSpans(route, baseStart, baseEnd, cuts, mergeClosedSeam: false);

                const float step = 9f;
                const float dash = 3f;
                const float approachSolidLen = 15f;

                foreach (ActiveSpan sp in spans)
                {
                    float solidStartEnd = sp.StartConnected ? Mathf.Min(sp.End, sp.Start + approachSolidLen) : sp.Start;
                    float solidEndStart = sp.EndConnected ? Mathf.Max(solidStartEnd, sp.End - approachSolidLen) : sp.End;

                    if (solidStartEnd > sp.Start + 0.2f)
                        Yellow.Strip(route, sp.Start, solidStartEnd, -.077f, .077f, MarkingLift, 3f);

                    for (float at = solidStartEnd; at < solidEndStart - 0.5f; at += step)
                    {
                        route.AtWrapped(at - 25f, out Vector3 prior);
                        route.AtWrapped(at + 35f, out Vector3 next);
                        float length = Vector3.Angle(prior, next) > 7.5f ? step : dash;
                        float segEnd = Mathf.Min(at + length, solidEndStart);
                        if (segEnd - at > 0.35f)
                            Yellow.Strip(route, at, segEnd, -.077f, .077f, MarkingLift, 3f);
                    }

                    if (sp.End > solidEndStart + 0.2f)
                        Yellow.Strip(route, solidEndStart, sp.End, -.077f, .077f, MarkingLift, 3f);
                }
            }

            private static Vector3[] SampleArcBezier(Vector3 p0, Vector3 t0, Vector3 p1, Vector3 t1, float sweepAngle, int segs)
            {
                Vector2 a2 = new Vector2(p0.x, p0.z);
                Vector2 b2 = new Vector2(p1.x, p1.z);
                float chord = Vector2.Distance(a2, b2);
                float halfSin = Mathf.Max(0.08f, Mathf.Sin(sweepAngle * 0.5f));
                float rEff = chord / (2f * halfSin);
                float handle = (4f / 3f) * rEff * Mathf.Tan(sweepAngle * 0.25f);
                handle = Mathf.Clamp(handle, 0.35f, chord * 0.85f);

                Vector3 c0 = p0 + t0.normalized * handle;
                Vector3 c1 = p1 - t1.normalized * handle;
                var pts = new Vector3[segs + 1];
                for (int i = 0; i <= segs; i++)
                {
                    float u = (float)i / segs;
                    float omt = 1f - u;
                    Vector3 pt = omt * omt * omt * p0
                        + 3f * omt * omt * u * c0
                        + 3f * omt * u * u * c1
                        + u * u * u * p1;
                    pt.y = Mathf.Lerp(p0.y, p1.y, Mathf.SmoothStep(0f, 1f, u));
                    pts[i] = pt;
                }
                return pts;
            }

            private static void EmitUpwardTriangle(Geometry g, Vector3 a, Vector3 b, Vector3 c)
            {
                float crossY = (b.z - a.z) * (c.x - a.x) - (b.x - a.x) * (c.z - a.z);
                if (crossY >= 0f) g.Triangle(a, b, c);
                else g.Triangle(a, c, b);
            }

            private static void EmitUpwardQuad(Geometry g, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                float crossY = (b.z - a.z) * (c.x - a.x) - (b.x - a.x) * (c.z - a.z);
                if (crossY >= 0f) g.Quad(a, b, c, d);
                else g.Quad(a, d, c, b);
            }

            private void EmitJunctionCorner(JunctionCorner corner)
            {
                JunctionArm arm1 = corner.Arm1;
                JunctionArm arm2 = corner.Arm2;
                int side1 = -arm1.StationDir;
                int side2 = +arm2.StationDir;

                float s1 = arm1.Route.Closed
                    ? arm1.Route.WrapStation(arm1.Station + arm1.StationDir * corner.T1)
                    : Mathf.Clamp(arm1.Station + arm1.StationDir * corner.T1, 0f, arm1.Route.Distance);
                float s2 = arm2.Route.Closed
                    ? arm2.Route.WrapStation(arm2.Station + arm2.StationDir * corner.T2)
                    : Mathf.Clamp(arm2.Station + arm2.StationDir * corner.T2, 0f, arm2.Route.Distance);

                Vector3 c1 = arm1.Route.AtWrapped(s1, out Vector3 r1);
                Vector3 f1 = Vector3.Cross(r1, Vector3.up).normalized;
                Vector3 c2 = arm2.Route.AtWrapped(s2, out Vector3 r2);
                Vector3 f2 = Vector3.Cross(r2, Vector3.up).normalized;

                Vector3 dirStart = -f1 * arm1.StationDir; // walking inward along arm1 toward corner
                Vector3 dirEnd = f2 * arm2.StationDir;    // walking outward along arm2 away from corner
                float phi = Mathf.PI - corner.Theta;

                float w1 = arm1.Route.Half;
                float w2 = arm2.Route.Half;
                bool isDirtCorner = arm1.Route.Kind == Surface.Dirt || arm2.Route.Kind == Surface.Dirt;

                float approxArc = Mathf.Max(2f, corner.RadiusAsph * phi);
                int segs = Mathf.Clamp(Mathf.CeilToInt(approxArc / 1.15f), 6, 18);

                if (!isDirtCorner)
                {
                    // 1. Paved Asphalt Corner Fillet Fan (flush with both straight road surfaces)
                    Vector3 asph0 = c1 + r1 * (side1 * w1);
                    Vector3 asph1 = c2 + r2 * (side2 * w2);
                    Vector3[] asphArc = SampleArcBezier(asph0, dirStart, asph1, dirEnd, phi, segs);

                    // Sharp inner corner slightly recessed inside straight asphalt ribbons (zero crack, zero Z-fight)
                    Vector3 c1Inner = arm1.Route.AtWrapped(arm1.Station + arm1.StationDir * Mathf.Max(0f, corner.T1Corner), out Vector3 r1In);
                    Vector3 c2Inner = arm2.Route.AtWrapped(arm2.Station + arm2.StationDir * Mathf.Max(0f, corner.T2Corner), out Vector3 r2In);
                    Vector3 pInner = 0.5f * ((c1Inner + r1In * (side1 * (w1 - 0.25f))) + (c2Inner + r2In * (side2 * (w2 - 0.25f))));
                    pInner.y = Mathf.Min(c1.y, c2.y) - 0.005f;
                    for (int i = 0; i < segs; i++)
                        EmitUpwardTriangle(Asphalt, pInner, asphArc[i + 1], asphArc[i]);

                    // 2. Curved Gravel Shoulder Fillet hugging outside of the curved PublicSidewalk arc
                    Vector3 gravInner0 = c1 + r1 * (side1 * (w1 + SidewalkWidth - HighwayGravelTuck));
                    Vector3 gravInner1 = c2 + r2 * (side2 * (w2 + SidewalkWidth - HighwayGravelTuck));
                    Vector3[] gravInnerArc = SampleArcBezier(gravInner0, dirStart, gravInner1, dirEnd, phi, segs);
                    Vector3 grav0 = c1 + r1 * (side1 * (w1 + SidewalkWidth + HighwayGravelExtra));
                    Vector3 grav1 = c2 + r2 * (side2 * (w2 + SidewalkWidth + HighwayGravelExtra));
                    Vector3[] gravArc = SampleArcBezier(grav0, dirStart, grav1, dirEnd, phi, segs);
                    Vector3 gLift = Vector3.up * (-.065f);
                    for (int i = 0; i < segs; i++)
                        EmitUpwardQuad(Gravel, gravInnerArc[i] + gLift, gravInnerArc[i + 1] + gLift,
                            gravArc[i + 1] + gLift, gravArc[i] + gLift);

                    // 3. Curved White Edge-Line Corner Fillet connecting both straight white edge lines flush!
                    Vector3 wIn0 = c1 + r1 * (side1 * (w1 - 0.26f - 0.073f));
                    Vector3 wIn1 = c2 + r2 * (side2 * (w2 - 0.26f - 0.073f));
                    Vector3 wOut0 = c1 + r1 * (side1 * (w1 - 0.26f + 0.073f));
                    Vector3 wOut1 = c2 + r2 * (side2 * (w2 - 0.26f + 0.073f));
                    Vector3[] whiteIn = SampleArcBezier(wIn0, dirStart, wIn1, dirEnd, phi, segs);
                    Vector3[] whiteOut = SampleArcBezier(wOut0, dirStart, wOut1, dirEnd, phi, segs);
                    Vector3 wLift = Vector3.up * MarkingLift;
                    for (int i = 0; i < segs; i++)
                        EmitUpwardQuad(White, whiteIn[i] + wLift, whiteIn[i + 1] + wLift,
                            whiteOut[i + 1] + wLift, whiteOut[i] + wLift);

                    // 4. Curved PublicSidewalk Corner Arc + Inner/Outer Curbs (strictly outside whiteOut)
                    Vector3 swIn0 = c1 + r1 * (side1 * w1);
                    Vector3 swIn1 = c2 + r2 * (side2 * w2);
                    Vector3 swOut0 = c1 + r1 * (side1 * (w1 + SidewalkWidth));
                    Vector3 swOut1 = c2 + r2 * (side2 * (w2 + SidewalkWidth));
                    Vector3[] swInArc = SampleArcBezier(swIn0, dirStart, swIn1, dirEnd, phi, segs);
                    Vector3[] swOutArc = SampleArcBezier(swOut0, dirStart, swOut1, dirEnd, phi, segs);
                    Vector3 swFoot = Vector3.up * (-.50f);
                    Vector3 swTop = Vector3.up * .13f;
                    for (int i = 0; i < segs; i++)
                    {
                        EmitUpwardQuad(PublicSidewalk, swInArc[i] + swTop, swInArc[i + 1] + swTop,
                            swOutArc[i + 1] + swTop, swOutArc[i] + swTop);
                        float inLen = Vector3.Distance(swInArc[i], swInArc[i + 1]);
                        PublicSidewalk.WallQuad(swInArc[i] + swFoot, swInArc[i + 1] + swFoot,
                            swInArc[i + 1] + swTop, swInArc[i] + swTop, 0f, inLen / 4f);
                        float outLen = Vector3.Distance(swOutArc[i], swOutArc[i + 1]);
                        PublicSidewalk.WallQuad(swOutArc[i + 1] + swFoot, swOutArc[i] + swFoot,
                            swOutArc[i] + swTop, swOutArc[i + 1] + swTop, 0f, outLen / 4f);
                    }
                }
            }

            private void EmitJunctionMarkings(JunctionNode node)
            {
                bool isFourWay = node.Arms.Count >= 4;

                foreach (JunctionArm arm in node.Arms)
                {
                    if (arm.Route.Kind != Surface.Highway && arm.Route.Kind != Surface.CoastalRing &&
                        arm.Route.Kind != Surface.District) continue;
                    Route route = arm.Route;

                    // 1. Optional Zebra Crosswalk (all 4 approaches of 4-way intersections + T-stem approaches)
                    if (arm.HasCrosswalk)
                    {
                        float cwDist = arm.MouthClear + 2.7f;
                        if (IsStationValidOnArm(arm, cwDist, 1.8f))
                        {
                            EmitSlopedCrosswalk(route, arm.Station + arm.StationDir * cwDist, -arm.StationDir,
                                route.Half - 0.45f, 2.40f, 0.041f);
                            Crosswalks++;
                        }
                    }

                    // 2. White Stop Bar on approaching 4-lane carriageway
                    if (IsStationValidOnArm(arm, arm.StopDist, 1.5f))
                    {
                        float sStop = arm.Station + arm.StationDir * arm.StopDist;
                        float innerStop = MedianHalf + 0.30f;
                        EmitSlopedStamp(White, route, sStop, -arm.StationDir,
                            route.Half - innerStop - 0.40f, 0.44f, (route.Half + innerStop) * 0.5f, 0.041f);
                        StopLines++;
                    }

                    // 3. Directional Lane Arrows across all 4 approaching lanes
                    float arrowDist = arm.StopDist + 6.5f;
                    if (IsStationValidOnArm(arm, arrowDist, 3.0f) && (arm.CanStraight || arm.CanLeft || arm.CanRight))
                    {
                        float sArrow = arm.Station + arm.StationDir * arrowDist;
                        EmitDirectionalLaneArrow(route, sArrow, -arm.StationDir,
                            arm.CanStraight, arm.CanLeft, arm.CanRight, 0.039f);
                    }
                }

                // 4. White Dashed Edge-Continuation / Intersection Guide Lines
                if (!isFourWay)
                {
                    // Find the continuous main road of the T-junction and dash its branching edge cleanly across the T-mouth
                    for (int i = 0; i < node.Arms.Count; i++)
                    for (int j = i + 1; j < node.Arms.Count; j++)
                    {
                        JunctionArm a = node.Arms[i], b = node.Arms[j];
                        if (!ReferenceEquals(a.Route, b.Route)) continue;
                        if (a.Route.Kind != Surface.Highway && a.Route.Kind != Surface.CoastalRing &&
                            a.Route.Kind != Surface.District) continue;

                        JunctionArm posArm = a.StationDir > 0 ? a : b;
                        JunctionArm negArm = a.StationDir < 0 ? a : b;
                        int branchSide = posArm.LeftHasCorner ? -1 : (posArm.RightHasCorner ? 1 : 0);
                        if (branchSide == 0) continue;

                        float tNeg = branchSide < 0 ? negArm.RightAsphCornerT : negArm.LeftAsphCornerT;
                        float tPos = branchSide < 0 ? posArm.LeftAsphCornerT : posArm.RightAsphCornerT;
                        float sStart = posArm.Station - Mathf.Max(4f, tNeg);
                        float sEnd = posArm.Station + Mathf.Max(4f, tPos);
                        bool hasDirt = false;
                        foreach (JunctionArm other in node.Arms)
                            if (other.Route.Kind == Surface.Dirt) { hasDirt = true; break; }
                        if (hasDirt) continue;
                        float edgeOffset = branchSide * (posArm.Route.Half - 0.26f);

                        for (float s = sStart + 0.6f; s < sEnd - 0.6f; s += 2.4f)
                        {
                            float s1 = Mathf.Min(s + 1.2f, sEnd - 0.4f);
                            if (s1 - s < 0.4f) continue;
                            EmitWrappedRoadStrip(White, posArm.Route, s, s1, edgeOffset - 0.073f, edgeOffset + 0.073f, MarkingLift);
                        }
                    }
                }
                else
                {
                    // 4-way intersection: crisp subtle white dashed lane-continuity guides through the box along primary coastal ring
                    for (int i = 0; i < node.Arms.Count; i++)
                    for (int j = i + 1; j < node.Arms.Count; j++)
                    {
                        JunctionArm a = node.Arms[i], b = node.Arms[j];
                        if (!ReferenceEquals(a.Route, b.Route) || a.Route.Kind != Surface.CoastalRing) continue;
                        JunctionArm posArm = a.StationDir > 0 ? a : b;
                        float span = Mathf.Max(posArm.MouthClear, 5.2f);
                        foreach (float sign in new[] { -1f, 1f })
                        {
                            float edge = sign * (posArm.Route.Half - 0.26f);
                            for (float ds = -span + 0.5f; ds < span - 0.5f; ds += 2.4f)
                            {
                                float ds1 = Mathf.Min(ds + 1.1f, span - 0.4f);
                                if (ds1 - ds < 0.4f) continue;
                                EmitWrappedRoadStrip(White, posArm.Route, posArm.Station + ds, posArm.Station + ds1,
                                    edge - 0.065f, edge + 0.065f, MarkingLift);
                            }
                        }
                    }
                }
            }

            private static bool IsStationValidOnArm(JunctionArm arm, float distFromCenter, float margin)
            {
                if (arm.Route.Closed) return true;
                float s = arm.Station + arm.StationDir * distFromCenter;
                return s >= margin && s <= arm.Route.Distance - margin;
            }

            private static void EmitWrappedRoadStrip(Geometry g, Route route, float s0, float s1,
                float left, float right, float lift)
            {
                int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(s1 - s0) / 1.5f));
                Vector3 p = route.AtWrapped(s0, out Vector3 r);
                Vector3 a = p + r * left + Vector3.up * lift;
                Vector3 d = p + r * right + Vector3.up * lift;
                for (int i = 1; i <= steps; i++)
                {
                    float s = Mathf.Lerp(s0, s1, (float)i / steps);
                    p = route.AtWrapped(s, out r);
                    Vector3 b = p + r * left + Vector3.up * lift;
                    Vector3 c = p + r * right + Vector3.up * lift;
                    EmitUpwardQuad(g, a, b, c, d);
                    a = b;
                    d = c;
                }
            }

            private static void GetSlopedFrame(Route route, float station, int travelDir,
                out Vector3 center, out Vector3 slopeFwd, out Vector3 driverRight)
            {
                center = route.AtWrapped(station, out Vector3 r);
                float d = 1.5f;
                float sBack = route.Closed ? route.WrapStation(station - travelDir * d) : Mathf.Clamp(station - travelDir * d, 0f, route.Distance);
                float sFwd = route.Closed ? route.WrapStation(station + travelDir * d) : Mathf.Clamp(station + travelDir * d, 0f, route.Distance);
                Vector3 delta = route.AtWrapped(sFwd, out _) - route.AtWrapped(sBack, out _);
                if (delta.sqrMagnitude > 1e-5f) slopeFwd = delta.normalized;
                else slopeFwd = Vector3.Cross(r, Vector3.up).normalized * travelDir;
                Vector3 flatFwd = new Vector3(slopeFwd.x, 0f, slopeFwd.z);
                if (flatFwd.sqrMagnitude > 1e-5f) flatFwd.Normalize();
                else flatFwd = Vector3.Cross(r, Vector3.up).normalized * travelDir;
                driverRight = Vector3.Cross(Vector3.up, flatFwd).normalized;
            }

            private void EmitSlopedStamp(Geometry g, Route route, float station, int travelDir,
                float width, float length, float lateral, float lift)
            {
                GetSlopedFrame(route, station, travelDir, out Vector3 center, out Vector3 slopeFwd, out Vector3 driverRight);
                Vector3 origin = center + Vector3.up * lift + driverRight * lateral;
                Vector3 hw = driverRight * (width * 0.5f);
                Vector3 hl = slopeFwd * (length * 0.5f);
                EmitUpwardQuad(g, origin - hw - hl, origin - hw + hl, origin + hw + hl, origin + hw - hl);
            }

            private void EmitSlopedCrosswalk(Route route, float station, int travelDir,
                float halfSpan, float length, float lift)
            {
                int stripes = Mathf.Max(4, Mathf.FloorToInt(2f * halfSpan));
                for (int i = 0; i < stripes; i++)
                {
                    float lat = i - (stripes - 1) * 0.5f;
                    EmitSlopedStamp(White, route, station, travelDir, 0.52f, length, lat, lift);
                }
            }

            private void EmitDirectionalLaneArrow(Route route, float station, int travelDir,
                bool canStraight, bool canLeft, bool canRight, float lift)
            {
                GetSlopedFrame(route, station, travelDir, out Vector3 center, out Vector3 slopeFwd, out Vector3 driverRight);

                float bias = 0f;
                if (canStraight && canRight && !canLeft) bias = -0.18f;
                else if (canStraight && canLeft && !canRight) bias = +0.18f;

                for (int lane = 0; lane < BoulevardLanesPerDirection; lane++)
                {
                    Vector3 origin = center + Vector3.up * lift + driverRight * (BoulevardLaneCenter(lane) + bias);

                    Vector3 Pt(float u, float v) => origin + driverRight * u + slopeFwd * v;
                    void AQuad(float u0, float v0, float u1, float v1, float u2, float v2, float u3, float v3) =>
                        EmitUpwardQuad(White, Pt(u0, v0), Pt(u1, v1), Pt(u2, v2), Pt(u3, v3));

                    // Main vertical shaft
                    float shaftTop = canStraight ? 0.96f : 0.25f;
                    AQuad(-0.15f, -2.05f, -0.15f, shaftTop, 0.15f, shaftTop, 0.15f, -2.05f);

                    // Straight arrowhead
                    if (canStraight)
                    {
                        AQuad(0f, 2.25f, 0.58f, 0.72f, 0f, 0.96f, -0.58f, 0.72f);
                    }

                    // Left and/or Right turn branches + arrowheads
                    void EmitTurnBranch(float s)
                    {
                        AQuad(s * 0.08f, -0.42f, s * 0.08f, 0.02f, s * 0.56f, 0.58f, s * 0.68f, 0.28f);
                        AQuad(s * 0.52f, 0.28f, s * 0.52f, 0.58f, s * 0.96f, 0.58f, s * 0.96f, 0.28f);
                        AQuad(s * 1.48f, 0.43f, s * 0.80f, 0.90f, s * 0.94f, 0.43f, s * 0.80f, -0.04f);
                    }

                    if (canLeft) EmitTurnBranch(-1f);
                    if (canRight) EmitTurnBranch(+1f);
                }
            }

            private static float StationDistance(Route route, float a, float b)
            {
                if (route.Closed)
                {
                    a = route.WrapStation(a);
                    b = route.WrapStation(b);
                    float d = Mathf.Abs(a - b);
                    return Mathf.Min(d, route.Distance - d);
                }
                return Mathf.Abs(a - b);
            }

            private void BuildMountainPassInfrastructure(Route dirt)
            {
                // 1. Continuous 3-stage contoured earth & gravel shoulders with directional road-space UVs
                //    + deep embankment tuck skirt so slopes blend organically into the mountain terrain with zero floating edges.
                //    (Old flat Gravel wheel-track stripes removed; wheel ruts & loose-gravel verges live in DirtAlbedo + DirtNormal.)
                float shoulderStart = Mathf.Min(24f, dirt.Distance * .25f);
                float shoulderEnd = Mathf.Max(shoulderStart + 1f, dirt.Distance - 24f);
                float inner = dirt.Half - DirtShoulderTuck;
                float mid = dirt.Half + DirtShoulderInnerWidth;
                float outer = dirt.Half + DirtShoulderOuterWidth;
                float skirt = outer + DirtShoulderSkirtWidth;

                DirtVerge.RoadStrip(dirt, shoulderStart, shoulderEnd, -skirt, -outer,
                    DirtShoulderSkirtBottom, DirtShoulderOuterLift, 3.5f, 0.00f, 0.45f, 8.5f, varyVergeWidth: true);
                DirtVerge.RoadStrip(dirt, shoulderStart, shoulderEnd, -outer, -mid,
                    DirtShoulderOuterLift, DirtShoulderMidLift, 3.5f, 0.45f, 0.90f, 8.5f, varyVergeWidth: true);
                DirtVerge.RoadStrip(dirt, shoulderStart, shoulderEnd, -mid, -inner,
                    DirtShoulderMidLift, DirtShoulderInnerLift, 3.5f, 0.90f, 1.35f, 8.5f, varyVergeWidth: true);

                DirtVerge.RoadStrip(dirt, shoulderStart, shoulderEnd, inner, mid,
                    DirtShoulderInnerLift, DirtShoulderMidLift, 3.5f, 0.00f, 0.45f, 8.5f, varyVergeWidth: true);
                DirtVerge.RoadStrip(dirt, shoulderStart, shoulderEnd, mid, outer,
                    DirtShoulderMidLift, DirtShoulderOuterLift, 3.5f, 0.45f, 0.90f, 8.5f, varyVergeWidth: true);
                DirtVerge.RoadStrip(dirt, shoulderStart, shoulderEnd, outer, skirt,
                    DirtShoulderOuterLift, DirtShoulderSkirtBottom, 3.5f, 0.90f, 1.35f, 8.5f, varyVergeWidth: true);

                float turnout = dirt.FindExactStation(Point(552f, 4862f));
                Fence(-1f, 100f, dirt.Distance - 92f);
                Fence(1f, 100f, turnout - 43f);
                Fence(1f, turnout + 47f, dirt.Distance - 92f);

                void Fence(float side, float from, float to)
                {
                    const float baySize = 4.2f;
                    int count = Mathf.CeilToInt((to - from) / baySize);
                    Vector3 previous = Vector3.zero;
                    for (int i = 0; i <= count; i++)
                    {
                        float station = Mathf.Lerp(from, to, (float)i / count);
                        Vector3 p = dirt.At(station, out Vector3 right);
                        p += right * (side * (DirtHalfAt(dirt, station) + 3.25f));
                        DirtBoundary.Box(p.x - .115f, p.x + .115f, p.y - .53f, p.y + 1.22f, p.z - .115f, p.z + .115f);
                        if (i > 0)
                        {
                            DirtBoundary.RailSegment(previous + Vector3.up * .40f, p + Vector3.up * .40f, .09f, .22f);
                            DirtBoundary.RailSegment(previous + Vector3.up * .93f, p + Vector3.up * .93f, .09f, .19f);
                        }
                        previous = p;
                    }
                }
            }

            private void BuildCircuitInfrastructure(Route track)
            {
                // 1. Continuous 3.20m paved tarmac runoff aprons (+-11.0m to +-14.20m, tucked slightly under track & wall)
                CircuitRunoff.Strip(track, 0f, track.Distance, track.Half - .05f, RunoffEmbed, -.012f, 5f);
                CircuitRunoff.Strip(track, 0f, track.Distance, -RunoffEmbed, -(track.Half - .05f), -.012f, 5f);
                // Continuous paved tarmac across Pit Island & Pit Entry/Exit throat (edge-to-edge from runoff North edge -4355.52f to Pit Lane center -4348.50f)
                float runoffNorthZ = -4370f + RunoffEmbed; // -4355.52f
                CircuitRunoff.Rect((PitOpeningWestX + PitOpeningEastX) * .5f, (runoffNorthZ + -4348.50f) * .5f,
                    PitOpeningEastX - PitOpeningWestX, -4348.50f - runoffNorthZ, Paddock - .012f);

                // Exact stations on dead-straight Main Straight (z = -4370)
                float sAccessWest = track.FindExactStation(Point(AccessCenterX - AccessOpeningHalf, -4370f));
                float sAccessEast = track.FindExactStation(Point(AccessCenterX + AccessOpeningHalf, -4370f));
                float sPitWest = track.FindExactStation(Point(PitOpeningWestX, -4370f));
                float sPitEast = track.FindExactStation(Point(PitOpeningEastX, -4370f));

                // 2. Inner (+14.20m .. +14.68m) continuous closed concrete barrier wall (z = -4384.2f along Main Straight)
                BuildTrackWallArc(track, 0f, track.Distance, RunoffOuter, RunoffOuter + WallThickness,
                    closed: true, capStart: false, capEnd: false);

                // 3. Outer (-14.68m .. -14.20m) continuous concrete barrier wall with clean openings for Access & Pit/Paddock
                // Segment A: from sPitEast (940) wrapped continuously through Distance -> 0 -> sAccessWest (468.5)
                BuildTrackWallArcWrapped(track, sPitEast, sAccessWest, -(RunoffOuter + WallThickness), -RunoffOuter);
                // Segment B: between Access East (491.5) and Pit West (510.0)
                BuildTrackWallArc(track, sAccessEast, sPitWest, -(RunoffOuter + WallThickness), -RunoffOuter,
                    closed: false, capStart: true, capEnd: true);

                // 4. North Paddock Perimeter Walls (edge-to-edge from wall back face -4355.32f to z = -4304f, zero overlap!)
                float wallNorthBackZ = -4370f + RunoffOuter + WallThickness; // -4355.32f
                CircuitWall.Box(PitOpeningWestX - WallThickness, PitOpeningWestX,
                    Paddock + WallFoot, Paddock + WallTop, wallNorthBackZ, PaddockNorthZ);
                CircuitWall.Box(PitOpeningWestX - WallThickness, PitOpeningEastX + WallThickness,
                    Paddock + WallFoot, Paddock + WallTop, PaddockNorthZ, PaddockNorthZ + WallThickness);
                CircuitWall.Box(PitOpeningEastX, PitOpeningEastX + WallThickness,
                    Paddock + WallFoot, Paddock + WallTop, wallNorthBackZ, PaddockNorthZ);

                // 5. Dedicated Pit Wall between Main Straight and Pit Lane (x = 565 .. 885, South face z = -4358.80f)
                CircuitWall.Box(PitWallWestX, PitWallEastX,
                    Paddock + WallFoot, Paddock + WallTop, PitWallSouthZ, PitWallSouthZ + WallThickness);

                // 6. Flared entrance walls extending 24m northward along both edges of 02 · Đường vào trường đua
                BuildAccessFlaredWalls(wallNorthBackZ, runoffNorthZ);

                // 7. Crisp motorsport livery bands & Pit Wall nose chevrons (0.018m proud of concrete faces)
                BuildCircuitLivery(track, sAccessWest, sAccessEast, sPitWest, sPitEast);

                // 8. Steel debris catch-fence posts every 6m + 5 horizontal rails (+1.18m .. +3.10m)
                BuildCircuitCatchFences(track, sAccessWest, sAccessEast, sPitWest, sPitEast);
            }

            private void BuildTrackWallArc(Route track, float start, float end,
                float leftOffset, float rightOffset, bool closed, bool capStart, bool capEnd)
            {
                if (end - start < .05f) return;
                int count = Mathf.Max(2, Mathf.CeilToInt((end - start) / 4f));
                int vertexCount = closed ? count : count + 1;
                var leftEdge = new List<Vector3>(vertexCount);
                var rightEdge = new List<Vector3>(vertexCount);
                for (int i = 0; i < vertexCount; i++)
                {
                    float s = closed ? Mathf.Lerp(start, end, (float)i / count) : Mathf.Lerp(start, end, (float)i / count);
                    Vector3 p = track.AtWrapped(s, out Vector3 r);
                    leftEdge.Add(p + r * leftOffset);
                    rightEdge.Add(p + r * rightOffset);
                }
                CircuitWall.WallRibbon(leftEdge, rightEdge, WallFoot, WallTop, closed, capStart, capEnd);
            }

            private void BuildTrackWallArcWrapped(Route track, float start, float endAfterWrap,
                float leftOffset, float rightOffset)
            {
                float span = (track.Distance - start) + endAfterWrap;
                int count = Mathf.Max(4, Mathf.CeilToInt(span / 4f));
                var leftEdge = new List<Vector3>(count + 1);
                var rightEdge = new List<Vector3>(count + 1);
                for (int i = 0; i <= count; i++)
                {
                    float s = start + span * ((float)i / count);
                    Vector3 p = track.AtWrapped(s, out Vector3 r);
                    leftEdge.Add(p + r * leftOffset);
                    rightEdge.Add(p + r * rightOffset);
                }
                CircuitWall.WallRibbon(leftEdge, rightEdge, WallFoot, WallTop, closed: false, capStart: true, capEnd: true);
            }

            private void BuildAccessFlaredWalls(float wallNorthBackZ, float runoffNorthZ)
            {
                const int steps = 8;
                var westOuter = new List<Vector3>(steps + 1);
                var westInner = new List<Vector3>(steps + 1);
                var eastInner = new List<Vector3>(steps + 1);
                var eastOuter = new List<Vector3>(steps + 1);

                for (int i = 0; i <= steps; i++)
                {
                    float t = (float)i / steps;
                    float northDist = t * AccessFlareLength;
                    float z = wallNorthBackZ + northDist;
                    float centerX = AccessCenterX;
                    float y = Paddock;
                    if (circuitAccess != null)
                    {
                        float s = Mathf.Clamp(circuitAccess.Distance - (RunoffOuter + WallThickness + northDist),
                            0f, circuitAccess.Distance);
                        Vector3 ap = circuitAccess.At(s, out _);
                        // Blend smoothly from exact (480, wallNorthBackZ) at track wall back face onto access centerline
                        float blend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t * 2.5f));
                        centerX = Mathf.Lerp(AccessCenterX, ap.x, blend);
                        z = Mathf.Lerp(wallNorthBackZ + northDist, ap.z, blend);
                        y = Mathf.Lerp(Paddock, ap.y, blend);
                    }
                    float targetHalf = circuitAccess != null ? circuitAccess.Half + 1.15f : 16.5f;
                    float halfSpan = Mathf.Lerp(AccessOpeningHalf, targetHalf, Mathf.SmoothStep(0f, 1f, t));
                    westInner.Add(new Vector3(centerX - halfSpan, y, z));
                    westOuter.Add(new Vector3(centerX - halfSpan - WallThickness, y, z));
                    eastInner.Add(new Vector3(centerX + halfSpan, y, z));
                    eastOuter.Add(new Vector3(centerX + halfSpan + WallThickness, y, z));
                }

                // Walking South -> North (+Z): leftEdge = West (-X), rightEdge = East (+X), Cross(+Z, +X) = +Y!
                CircuitWall.WallRibbon(westOuter, westInner, WallFoot, WallTop, closed: false, capStart: false, capEnd: true);
                CircuitWall.WallRibbon(eastInner, eastOuter, WallFoot, WallTop, closed: false, capStart: false, capEnd: true);

                // Pave the flared throat apron edge-to-edge from runoffNorthZ northward (below access asphalt, zero grass wedge)
                const float apronLift = -.028f;
                CircuitRunoff.Quad(
                    new Vector3(AccessCenterX - AccessOpeningHalf, Paddock + apronLift, runoffNorthZ),
                    westInner[0] + Vector3.up * apronLift,
                    eastInner[0] + Vector3.up * apronLift,
                    new Vector3(AccessCenterX + AccessOpeningHalf, Paddock + apronLift, runoffNorthZ));
                for (int i = 0; i < steps; i++)
                {
                    Vector3 aW = westInner[i] + Vector3.up * apronLift;
                    Vector3 bW = westInner[i + 1] + Vector3.up * apronLift;
                    Vector3 bE = eastInner[i + 1] + Vector3.up * apronLift;
                    Vector3 aE = eastInner[i] + Vector3.up * apronLift;
                    CircuitRunoff.Quad(aW, bW, bE, aE);
                }
            }

            private void BuildCircuitLivery(Route track, float sAccessWest, float sAccessEast,
                float sPitWest, float sPitEast)
            {
                const float bandLow = 0.44f;
                const float bandHigh = 0.96f;
                const float panelLen = 6f;

                // 1. Curve outer-wall livery bands (alternating teal/accent, white, red every 6m)
                int count = Mathf.FloorToInt(track.Distance / panelLen);
                for (int i = 0; i < count; i++)
                {
                    float s0 = i * panelLen;
                    float s1 = Mathf.Min(track.Distance, s0 + panelLen);
                    float sMid = (s0 + s1) * .5f;
                    float turn = SignedTurn(track, sMid, 14f);
                    if (Mathf.Abs(turn) < 2.2f) continue;

                    float wallSide = -Mathf.Sign(turn); // outer wall of corner
                    if (wallSide < 0f && IsInNorthOpening(sMid, sAccessWest - 3f, sAccessEast + 3f, sPitWest - 3f, sPitEast + 3f))
                        continue;

                    float offset = wallSide * (RunoffOuter - AccentOffset);
                    Vector3 p0 = track.AtWrapped(s0, out Vector3 r0) + r0 * offset;
                    Vector3 p1 = track.AtWrapped(s1, out Vector3 r1) + r1 * offset;
                    Geometry paint = LiveryBrush(i);
                    // On wallSide > 0 (+right), track is toward -right (faceRight = false).
                    // On wallSide < 0 (-right), track is toward +right (faceRight = true).
                    paint.VerticalPanel(p0, p1, bandLow, bandHigh, faceRight: wallSide < 0f);
                }

                // 2. South Grandstand wall livery bands (x = 565 .. 885 facing North toward track & pit)
                float southBandZ = -4370f - RunoffOuter + AccentOffset; // -4384.182f
                int southPanels = Mathf.FloorToInt((PitWallEastX - PitWallWestX) / 8f);
                for (int i = 0; i < southPanels; i++)
                {
                    float x0 = PitWallWestX + i * 8f;
                    float x1 = Mathf.Min(PitWallEastX, x0 + 8f);
                    // Walking +X: left (-right) is +Z (North, toward track) -> faceRight = false
                    LiveryBrush(i).VerticalPanel(new Vector3(x0, Paddock, southBandZ),
                        new Vector3(x1, Paddock, southBandZ), bandLow, bandHigh, faceRight: false);
                }

                // 3. Dedicated Pit Wall livery bands (both South track face & North pit face) + high-contrast noses
                float pitSouthZ = PitWallSouthZ - AccentOffset;
                float pitNorthZ = PitWallSouthZ + WallThickness + AccentOffset;
                int pitPanels = Mathf.FloorToInt((PitWallEastX - PitWallWestX) / 8f);
                for (int i = 0; i < pitPanels; i++)
                {
                    float x0 = PitWallWestX + i * 8f;
                    float x1 = Mathf.Min(PitWallEastX, x0 + 8f);
                    Geometry brush = (i == 0 || i == pitPanels - 1) ? Red : LiveryBrush(i);
                    // South face looks -Z (+right when walking +X -> faceRight = true)
                    brush.VerticalPanel(new Vector3(x0, Paddock, pitSouthZ),
                        new Vector3(x1, Paddock, pitSouthZ), bandLow, bandHigh, faceRight: true);
                    // North face looks +Z (-right when walking +X -> faceRight = false)
                    brush.VerticalPanel(new Vector3(x0, Paddock, pitNorthZ),
                        new Vector3(x1, Paddock, pitNorthZ), bandLow, bandHigh, faceRight: false);
                }

                // Pit Wall West nose (facing -X oncoming pit entry) & East nose (facing +X pit exit)
                float noseXWest = PitWallWestX - AccentOffset;
                float noseXEast = PitWallEastX + AccentOffset;
                // Walking South -> North (+Z): -X is left (-right -> faceRight = false), +X is right (+right -> faceRight = true)
                Red.VerticalPanel(new Vector3(noseXWest, Paddock, PitWallSouthZ + .02f),
                    new Vector3(noseXWest, Paddock, PitWallSouthZ + WallThickness - .02f), .20f, .64f, faceRight: false);
                White.VerticalPanel(new Vector3(noseXWest, Paddock, PitWallSouthZ + .02f),
                    new Vector3(noseXWest, Paddock, PitWallSouthZ + WallThickness - .02f), .64f, 1.06f, faceRight: false);
                Red.VerticalPanel(new Vector3(noseXEast, Paddock, PitWallSouthZ + .02f),
                    new Vector3(noseXEast, Paddock, PitWallSouthZ + WallThickness - .02f), .20f, .64f, faceRight: true);
                White.VerticalPanel(new Vector3(noseXEast, Paddock, PitWallSouthZ + .02f),
                    new Vector3(noseXEast, Paddock, PitWallSouthZ + WallThickness - .02f), .64f, 1.06f, faceRight: true);
            }

            private Geometry LiveryBrush(int index)
            {
                int mod = ((index % 3) + 3) % 3;
                if (mod == 0) return CircuitWallAccent;
                return mod == 1 ? White : Red;
            }

            private void BuildCircuitCatchFences(Route track, float sAccessWest, float sAccessEast,
                float sPitWest, float sPitEast)
            {
                const float bay = 6f;
                const float postHalf = 0.052f;
                float[] railHeights = { 1.54f, 1.92f, 2.30f, 2.68f, 3.06f };

                float sGrandWest = track.FindExactStation(Point(GrandstandFenceWestX, -4370f));
                float sGrandEast = track.FindExactStation(Point(GrandstandFenceEastX, -4370f));
                int bays = Mathf.Max(4, Mathf.RoundToInt(track.Distance / bay));
                float step = track.Distance / bays;

                foreach (float wallSide in new[] { -1f, 1f })
                {
                    float wallCenterOffset = wallSide * (RunoffOuter + WallThickness * .5f);
                    var active = new bool[bays];
                    for (int i = 0; i < bays; i++)
                    {
                        float sMid = (i + .5f) * step;
                        if (wallSide < 0f)
                        {
                            active[i] = !IsInNorthOpening(sMid, sAccessWest - 1f, sAccessEast + 1f, sPitWest - 1f, sPitEast + 1f);
                            continue;
                        }
                        Vector3 pMid = track.AtWrapped(sMid, out _);
                        bool southMainStraight = pMid.z > -4430f && pMid.x >= 155f && pMid.x <= 1230f;
                        bool spectator = southMainStraight || (sMid >= sGrandWest && sMid <= sGrandEast);
                        bool outerCurve = false;
                        if (!spectator)
                        {
                            // Look ahead and behind 24m so debris fence covers entry & runout cleanly
                            foreach (float delta in new[] { -24f, -12f, 0f, 12f, 24f })
                            {
                                float turn = SignedTurn(track, sMid + delta, 14f);
                                // Right turn (+): outer wall is -1. Left turn (-): outer wall is +1.
                                if (Mathf.Abs(turn) >= 2.2f && -Mathf.Sign(turn) == wallSide)
                                {
                                    outerCurve = true;
                                    break;
                                }
                            }
                        }
                        active[i] = spectator || outerCurve;
                    }

                    for (int i = 0; i < bays; i++)
                    {
                        if (!active[i]) continue;
                        float s0 = i * step;
                        float s1 = (i + 1) * step;
                        Vector3 p0 = track.AtWrapped(s0, out Vector3 r0) + r0 * wallCenterOffset;
                        Vector3 p1 = track.AtWrapped(s1, out Vector3 r1) + r1 * wallCenterOffset;

                        // Post at start of bay
                        CircuitFence.Box(p0.x - postHalf, p0.x + postHalf,
                            p0.y + WallTop - .02f, p0.y + FenceTop, p0.z - postHalf, p0.z + postHalf);

                        // 5 horizontal steel rails between posts
                        for (int h = 0; h < railHeights.Length; h++)
                        {
                            Vector3 lift = Vector3.up * railHeights[h];
                            CircuitFence.RailSegment(p0 + lift, p1 + lift, .024f, .028f);
                        }

                        // Terminal post if next bay is inactive
                        int nextBay = (i + 1) % bays;
                        if (!active[nextBay])
                        {
                            CircuitFence.Box(p1.x - postHalf, p1.x + postHalf,
                                p1.y + WallTop - .02f, p1.y + FenceTop, p1.z - postHalf, p1.z + postHalf);
                        }
                    }
                }
            }

            private static float SignedTurn(Route route, float station, float halfChord)
            {
                route.AtWrapped(station - halfChord, out Vector3 a);
                route.AtWrapped(station + halfChord, out Vector3 b);
                return Vector3.SignedAngle(a, b, Vector3.up);
            }

            private static bool IsInNorthOpening(float s, float accessWest, float accessEast, float pitWest, float pitEast)
            {
                return (s >= accessWest && s <= accessEast) || (s >= pitWest && s <= pitEast);
            }

            internal void Mark(Route route)
            {
                if (route.Kind == Surface.Dirt) return;
                if (route.Kind == Surface.CoastalRing || route.Kind == Surface.Highway || route.Kind == Surface.District) return;
                if (route.Kind == Surface.Pit)
                {
                    PitMarkings(route);
                    return;
                }
                CivicLot school = route.Walkway ? SchoolOn(route) : null;
                float crossing = school == null ? float.NegativeInfinity : school.CrossingX - route.Positions[0].x;
                if (school != null)
                {
                    Vector3 point = route.At(crossing, out _) + Vector3.up * .043f;
                    int stripes = Mathf.FloorToInt(2f * (route.Half - .45f));
                    for (int i = 0; i < stripes; i++)
                        White.Stamp(point, Vector3.right, .52f, 3.6f, i - (stripes - 1) * .5f);
                    Crosswalks++;
                }
                const float lift = .036f;
                if (route.Kind == Surface.Track)
                {
                    TrackEdgeLines(route, lift);
                    TrackMarkings(route);
                    return;
                }
                float edgeStart, edgeEnd, markStart, markEnd;
                if (route.Walkway)
                {
                    edgeStart = 5.4f;
                    edgeEnd = route.Distance - 5.4f;
                    markStart = IsBoulevard(route.Kind) ? 12.6f : 6.0f;
                    markEnd = route.Distance - markStart;
                }
                else if (route.Closed)
                {
                    edgeStart = 0f;
                    edgeEnd = route.Distance;
                    markStart = 0f;
                    markEnd = route.Distance;
                }
                else
                {
                    edgeStart = 1.5f;
                    edgeEnd = IsTownWestApproach(route) ? route.Distance - 5.4f : route.Distance - 1.5f;
                    markStart = 1.5f;
                    markEnd = IsTownWestApproach(route) ? route.Distance - 6.0f : route.Distance - 1.5f;
                }
                foreach (float sign in new[] { -1f, 1f })
                {
                    float edge = sign * (route.Half - .26f);
                    for (float at = edgeStart; at < edgeEnd; at += 5f)
                    {
                        float endSeg = Mathf.Min(at + 5f, edgeEnd);
                        float mid = (at + endSeg) * .5f;
                        if (AtJunction(route, mid, 11f) || Mathf.Abs(mid - crossing) < 4.4f) continue;
                        White.Strip(route, at, endSeg, edge - .073f, edge + .073f, lift, 2.5f);
                    }
                }

                if (IsBoulevard(route.Kind))
                {
                    MarkBoulevardLanes(route, markStart, markEnd, 6f, 2f, crossing, 3.6f);
                    return;
                }
                float step = route.Walkway ? 6f : 9f;
                float dash = route.Walkway ? 2f : 3f;
                for (float at = markStart; at < markEnd; at += step)
                {
                    float mid = at + dash * .5f;
                    if (AtJunction(route, mid, 14f) || Mathf.Abs(mid - crossing) < 3.1f) continue;
                    route.AtWrapped(at - 25f, out Vector3 prior);
                    route.AtWrapped(at + 35f, out Vector3 next);
                    float length = Vector3.Angle(prior, next) > 7.5f ? step : dash;
                    Yellow.Strip(route, at, Mathf.Min(at + length, markEnd), -.077f, .077f, lift, 3f);
                }
            }

            private void MarkBoulevardLanes(Route route, float start, float end, float interval, float dash,
                float skipCenter = float.NegativeInfinity, float skipHalf = 0f)
            {
                for (float s = start; s < end; s += interval)
                {
                    if (skipHalf > 0f && Mathf.Abs(s + dash * .5f - skipCenter) < skipHalf) continue;
                    for (int lane = 1; lane < BoulevardLanesPerDirection; lane++)
                    {
                        float divider = MedianHalf + lane * BoulevardLaneWidth;
                        foreach (float center in new[] { -divider, divider })
                            White.Strip(route, s, Mathf.Min(s + dash, end), center - .074f, center + .074f, MarkingLift, 2.5f);
                    }
                }
            }

            private void TrackEdgeLines(Route road, float lift)
            {
                float sAccessWest = road.FindExactStation(Point(AccessCenterX - AccessOpeningHalf - 1.5f, -4370f));
                float sAccessEast = road.FindExactStation(Point(AccessCenterX + AccessOpeningHalf + 1.5f, -4370f));
                float sPitEntryStart = road.FindExactStation(Point(PitOpeningWestX - 2f, -4370f));
                float sPitEntryEnd = road.FindExactStation(Point(PitWallWestX + 1f, -4370f));
                float sPitExitStart = road.FindExactStation(Point(PitWallEastX - 1f, -4370f));
                float sPitExitEnd = road.FindExactStation(Point(PitOpeningEastX + 2f, -4370f));

                foreach (float sign in new[] { -1f, 1f })
                {
                    float edge = sign * (road.Half - .32f);
                    for (float at = 0f; at < road.Distance; at += 5f)
                    {
                        float mid = at + 2.5f;
                        if (sign < 0f && (
                            (mid >= sAccessWest && mid <= sAccessEast) ||
                            (mid >= sPitEntryStart && mid <= sPitEntryEnd) ||
                            (mid >= sPitExitStart && mid <= sPitExitEnd)))
                            continue;
                        White.Strip(road, at, Mathf.Min(at + 5f, road.Distance), edge - .090f, edge + .090f, lift, 2.5f);
                    }
                }
            }

            private void PitMarkings(Route pit)
            {
                const float lift = .031f;
                // White pit-lane edge lines (skip overlapping entry/exit mouths where pit blends onto Main Straight)
                for (float at = 0f; at < pit.Distance; at += 4f)
                {
                    Vector3 p = pit.At(at + 2f, out _);
                    float next = Mathf.Min(at + 4f, pit.Distance);
                    if (p.x >= 530f && p.x <= 920f)
                        White.Strip(pit, at, next, -(pit.Half - .26f) - .07f, -(pit.Half - .26f) + .07f, lift, 2f);
                    if (p.x >= 554f && p.x <= 896f)
                        White.Strip(pit, at, next, (pit.Half - .26f) - .07f, (pit.Half - .26f) + .07f, lift, 2f);
                }
                // Dashed fast-lane / pit-working-lane divider along the straight pit section (x = 568 .. 882)
                float sStart = pit.FindExactStation(Point(568f, -4348.5f));
                float sEnd = pit.FindExactStation(Point(882f, -4348.5f));
                for (float at = sStart; at < sEnd; at += 6f)
                    White.Strip(pit, at, Mathf.Min(at + 3f, sEnd), -1.15f - .065f, -1.15f + .065f, lift, 3f);

                // Pit speed-limit entry & exit transverse white lines
                Vector3 entry = pit.At(sStart, out Vector3 er) + Vector3.up * .036f;
                White.Stamp(entry, Vector3.Cross(er, Vector3.up), pit.Half * 2f - .6f, .32f);
                Vector3 exit = pit.At(sEnd, out Vector3 xr) + Vector3.up * .036f;
                White.Stamp(exit, Vector3.Cross(xr, Vector3.up), pit.Half * 2f - .6f, .32f);
            }

            private static CivicLot SchoolOn(Route road)
            {
                CivicLot lot = CivicFrontage(road, -1f);
                return lot?.Model == "Island_School" ? lot : null;
            }

            private void TrackMarkings(Route road)
            {
                float sNorthClearWest = road.FindExactStation(Point(450f, -4370f));
                float sNorthClearEast = road.FindExactStation(Point(960f, -4370f));

                // 1. Wide 1.35m alternating Red/White FIA rumble kerbs (lift = 0.038f) on inner apexes & outer corner exits
                const float kerbPitch = 2.40f;
                const float kerbInnerEdge = 10.85f;
                const float kerbOuterEdge = 12.20f; // 1.35m wide!
                int kerbCount = Mathf.FloorToInt(road.Distance / kerbPitch);
                for (int i = 0; i < kerbCount; i++)
                {
                    float at = i * kerbPitch;
                    float end = Mathf.Min(road.Distance, at + kerbPitch);
                    float mid = (at + end) * .5f;
                    float turnNow = SignedTurn(road, mid, 12f);
                    float turnPrev = SignedTurn(road, mid - 32f, 12f);

                    bool innerPos = false, innerNeg = false;
                    if (Mathf.Abs(turnNow) >= 3.0f)
                    {
                        if (turnNow > 0f) innerPos = true;
                        else innerNeg = true;
                    }
                    // Outer corner exit kerb as car unwinds out of an apex
                    if (Mathf.Abs(turnPrev) >= 4.2f &&
                        (Mathf.Sign(turnNow) != Mathf.Sign(turnPrev) || Mathf.Abs(turnNow) <= Mathf.Abs(turnPrev) * .85f))
                    {
                        if (turnPrev > 0f) innerNeg = true;
                        else innerPos = true;
                    }

                    // Keep North Main Straight access & pit openings free of kerbs
                    if (mid >= sNorthClearWest && mid <= sNorthClearEast) innerNeg = false;

                    Geometry paint = i % 2 == 0 ? Red : White;
                    if (innerPos) paint.Strip(road, at, end, kerbInnerEdge, kerbOuterEdge, .038f, kerbPitch);
                    if (innerNeg) paint.Strip(road, at, end, -kerbOuterEdge, -kerbInnerEdge, .038f, kerbPitch);
                }

                // 2. Full 22m-wide checkered Start/Finish line at exact x = 684f, z = -4370f
                float line = road.FindExactStation(Point(684f, -4370f));
                Vector3 center = road.At(line, out Vector3 right);
                Vector3 direction = Vector3.Cross(right, Vector3.up);
                const int checkerCols = 22;
                const float squareW = 1.00f;
                const float squareL = 0.72f;
                for (int i = 0; i < checkerCols; i++)
                for (int j = -1; j <= 1; j++)
                {
                    Geometry paint = (i + j + 1) % 2 == 0 ? White : Dark;
                    paint.Stamp(center + Vector3.up * .041f + direction * (squareL * j), direction,
                        squareW, squareL, -(checkerCols * .5f - .5f) * squareW + i * squareW);
                }

                // 3. 12 staggered starting grid boxes (x = 654f backwards, P1 centered on (651f, -4372f))
                float sGrid0 = road.FindExactStation(Point(654f, -4370f));
                for (int i = 0; i < 12; i++)
                {
                    Vector3 grid = road.At(sGrid0 - 8.0f * i, out Vector3 gridRight) + Vector3.up * .042f;
                    Vector3 gridDir = Vector3.Cross(gridRight, Vector3.up);
                    // +2.0f -> z = -4372.0f (P1 Pole Position!); -2.0f -> z = -4368.0f (P2)
                    float side = i % 2 == 0 ? 2.0f : -2.0f;
                    White.Stamp(grid, gridDir, 2.80f, .20f, side);
                    White.Stamp(grid - gridDir * 1.30f, gridDir, .16f, 2.60f, side - 1.32f);
                    White.Stamp(grid - gridDir * 1.30f, gridDir, .16f, 2.60f, side + 1.32f);
                    Yellow.Stamp(grid - gridDir * 1.60f, gridDir, 2.20f, .14f, side);
                }

                // 4. 150m / 100m / 50m braking marker strips before major corners
                BuildBrakingMarkers(road, sNorthClearWest, sNorthClearEast);
            }

            private void BuildBrakingMarkers(Route road, float sNorthClearWest, float sNorthClearEast)
            {
                float lastEntry = -400f;
                for (float s = 900f; s < road.Distance - 150f; s += 10f)
                {
                    if (s - lastEntry < 380f) continue;
                    float turnNow = SignedTurn(road, s, 12f);
                    if (Mathf.Abs(turnNow) < 3.0f) continue;

                    // Require a peak turn >= 4.2 deg inside the corner ahead
                    float peakTurn = turnNow;
                    for (float ahead = 20f; ahead <= 260f; ahead += 20f)
                    {
                        float tAhead = SignedTurn(road, s + ahead, 12f);
                        if (Mathf.Abs(tAhead) > Mathf.Abs(peakTurn)) peakTurn = tAhead;
                    }
                    if (Mathf.Abs(peakTurn) < 4.2f) continue;

                    // Require a clean straighter approach over the preceding 150m
                    bool clearApproach = true;
                    for (float back = 25f; back <= 155f; back += 20f)
                    {
                        if (Mathf.Abs(SignedTurn(road, s - back, 12f)) > 2.8f)
                        {
                            clearApproach = false;
                            break;
                        }
                    }
                    if (!clearApproach) continue;

                    lastEntry = s;
                    float outerSide = -Mathf.Sign(peakTurn);
                    int[] distances = { 150, 100, 50 };
                    for (int d = 0; d < distances.Length; d++)
                    {
                        float ms = road.WrapStation(s - distances[d]);
                        if (outerSide < 0f && ms >= sNorthClearWest && ms <= sNorthClearEast) continue;
                        int bars = 3 - d; // 3 bars = 150m, 2 bars = 100m, 1 bold bar = 50m
                        Vector3 pos = road.At(ms, out Vector3 r) + Vector3.up * .036f;
                        Vector3 dir = Vector3.Cross(r, Vector3.up);
                        for (int b = 0; b < bars; b++)
                        {
                            float shift = (b - (bars - 1) * .5f) * 1.15f;
                            Vector3 barPos = pos + dir * shift;
                            // Runoff braking marker stripe (outerSide * 12.6m, 2.5m wide)
                            White.Stamp(barPos, dir, 2.50f, .46f, outerSide * 12.60f);
                            // Track-edge tick stripe (outerSide * 9.85m, 1.10m wide)
                            White.Stamp(barPos, dir, 1.10f, .34f, outerSide * 9.85f);
                        }
                        if (bars == 1)
                        {
                            // Highlight 50m final braking point with bold red accent bar alongside the white bar
                            Red.Stamp(pos + dir * .62f, dir, 2.50f, .46f, outerSide * 12.60f);
                        }
                    }
                }
            }

            private static bool AtJunction(Route route, float distance, float tolerance)
            {
                if (route.Closed) distance = route.WrapStation(distance);
                foreach (float junction in route.Junctions)
                {
                    float j = route.Closed ? route.WrapStation(junction) : junction;
                    float d = Mathf.Abs(j - distance);
                    if (route.Closed) d = Mathf.Min(d, route.Distance - d);
                    if (d < tolerance) return true;
                }
                return false;
            }

            internal void TownIntersections()
            {
                BuildHighwayJunctionsAndGuardrails();
                for (int x = 0; x < StreetsX.Length; x++)
                for (int z = 0; z < StreetsZ.Length; z++)
                {
                    float width = HalfWidth(NorthSouth(x));
                    float depth = HalfWidth(EastWest(z));
                    Vector3 center = new Vector3(StreetsX[x], Town, StreetsZ[z]);
                    Asphalt.Rect(center.x, center.z, 2f * width, 2f * depth, Town);
                    foreach (float dx in new[] { -1f, 1f })
                    foreach (float dz in new[] { -1f, 1f })
                    {
                        if ((z != 2 && ((dx < 0f && x == 0) || (dx > 0f && x == StreetsX.Length - 1))) ||
                            (dz < 0f && z == 0) || (dz > 0f && z == StreetsZ.Length - 1)) continue;
                        float x0 = dx > 0f ? center.x + width : center.x - width - SidewalkWidth;
                        float x1 = x0 + SidewalkWidth;
                        float z0 = dz > 0f ? center.z + depth : center.z - depth - SidewalkWidth;
                        float z1 = z0 + SidewalkWidth;
                        Concrete.Box(x0, x1, Town - .46f, Town + .15f, z0, z1);
                    }
                    if (x != 0 || z == 2) Approach(center, Vector3.left, width, x == 0 ? HalfWidth(Surface.Highway) : depth);
                    if (x != StreetsX.Length - 1 || z == 2)
                        Approach(center, Vector3.right, width, x == StreetsX.Length - 1 ? HalfWidth(Surface.Highway) : depth);
                    if (z != 0) Approach(center, Vector3.back, depth, width);
                    if (z != StreetsZ.Length - 1) Approach(center, Vector3.forward, depth, width);
                }
            }

            private void Approach(Vector3 center, Vector3 outward, float junctionHalf, float laneHalf)
            {
                Vector3 zebra = center + outward * (junctionHalf + 3f) + Vector3.up * .043f;
                int stripes = Mathf.FloorToInt(2f * (laneHalf - .29f));
                for (int i = 0; i < stripes; i++)
                    White.Stamp(zebra, outward, .60f, 3.10f, i - (stripes - 1) * .5f);
                Crosswalks++;
                var stop = center + outward * (junctionHalf + 5.21f) + Vector3.up * .043f;
                float inner = laneHalf >= HalfWidth(Surface.Avenue) - .01f ? MedianHalf : 0f;
                float innerStop = inner > 0f ? MedianHalf + 0.30f : 0f;
                White.Stamp(stop, outward, laneHalf - innerStop - .38f, .30f, -(laneHalf + innerStop) * .5f);
                StopLines++;
                if (inner == 0f) return;
                for (int i = 0; i < BoulevardLanesPerDirection; i++)
                {
                    float lane = -BoulevardLaneCenter(i);
                    Vector3 arrow = center + outward * (junctionHalf + 10.3f) + Vector3.up * .037f;
                    White.Stamp(arrow, outward, .17f, 2.28f, lane);
                    Vector3 sideways = Vector3.Cross(Vector3.up, outward) * lane;
                    Vector3 tip = arrow + sideways - outward * 1.7f;
                    Vector3 wing = Vector3.Cross(Vector3.up, outward) * .49f;
                    White.Quad(tip, tip + outward * 1.10f - wing, tip + outward * 1.10f,
                        tip + outward * 1.10f + wing);
                }
            }
        }
    }
}
