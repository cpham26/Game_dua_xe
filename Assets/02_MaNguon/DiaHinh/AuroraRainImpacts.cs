using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraRainImpacts
    {
        private const int Capacity = 42;
        private const int VerticesPerImpact = 8;

        private struct Impact
        {
            internal Vector3 Position, Normal;
            internal float Age, Lifetime, Size;
        }

        private readonly Impact[] impacts = new Impact[Capacity];
        private readonly Vector3[] vertices = new Vector3[Capacity * VerticesPerImpact];
        private readonly Color32[] colors = new Color32[Capacity * VerticesPerImpact];
        private readonly System.Random random = new System.Random(1442);
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly MeshRenderer renderer;
        private readonly Transform root;
        private float spawnBudget;
        private int nextIndex;

        private AuroraRainImpacts(Transform parent, Shader shader)
        {
            var host = new GameObject("Aurora Ground Rain Impacts") { hideFlags = HideFlags.DontSave };
            root = host.transform;
            root.SetParent(parent, false);
            var uv = new Vector2[vertices.Length];
            var indices = new int[Capacity * 12];
            for (int quad = 0; quad < Capacity * 2; quad++)
            {
                int v = quad * 4, i = quad * 6;
                uv[v] = Vector2.zero;
                uv[v + 1] = Vector2.right;
                uv[v + 2] = Vector2.one;
                uv[v + 3] = Vector2.up;
                indices[i] = v;
                indices[i + 1] = v + 1;
                indices[i + 2] = v + 2;
                indices[i + 3] = v;
                indices[i + 4] = v + 2;
                indices[i + 5] = v + 3;
            }
            mesh = new Mesh { name = "Aurora Rain Ripples", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = indices;
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(82f, 30f, 82f));
            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(shader) { hideFlags = HideFlags.DontSave };
            renderer = host.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
        }

        internal static AuroraRainImpacts Create(Transform parent)
        {
            Shader shader = Resources.Load<Shader>("Shaders/AuroraRainImpact");
            return shader != null && shader.isSupported ? new AuroraRainImpacts(parent, shader) : null;
        }

        internal int VisibleImpacts { get; private set; }

        internal void Step(Camera camera, float rain, float dt, int qualityPreset)
        {
            if (dt <= 0f || (rain <= .025f && VisibleImpacts == 0)) return;
            Vector3 anchor = camera.transform.position;
            root.position = anchor;
            Vector3 view = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up);
            Vector3 forward = view.sqrMagnitude > .01f ? view.normalized : Vector3.forward;
            Vector3 across = Vector3.Cross(Vector3.up, forward);
            float spawnRate = qualityPreset <= 0 ? 28f : (qualityPreset == 1 ? 48f : 72f);
            spawnBudget = Mathf.Min(4f, spawnBudget + spawnRate * rain * dt);
            while (spawnBudget >= 1f)
            {
                spawnBudget -= 1f;
                Vector3 sample = anchor + forward * Range(1.8f, 27f) + across * Range(-12f, 12f) + Vector3.up * 45f;
                if (!Physics.Raycast(sample, Vector3.down, out RaycastHit hit, 62f, ~0, QueryTriggerInteraction.Ignore) ||
                    hit.normal.y < .55f || hit.collider.attachedRigidbody != null || hit.collider is CharacterController ||
                    hit.point.y > anchor.y + 3.2f) continue;
                impacts[nextIndex] = new Impact
                {
                    Position = hit.point + hit.normal * .014f,
                    Normal = hit.normal,
                    Lifetime = Range(.24f, .49f),
                    Size = Range(.07f, .17f)
                };
                nextIndex = (nextIndex + 1) % impacts.Length;
            }

            int visible = 0;
            for (int i = 0; i < impacts.Length; i++)
            {
                ref Impact impact = ref impacts[i];
                int offset = i * VerticesPerImpact;
                impact.Age += dt;
                if (impact.Age >= impact.Lifetime)
                {
                    for (int j = 0; j < VerticesPerImpact; j++) colors[offset + j] = default;
                    continue;
                }
                visible++;
                float progress = impact.Age / impact.Lifetime;
                Vector3 tangent = Vector3.Cross(impact.Normal, Vector3.forward).normalized;
                Vector3 bitangent = Vector3.Cross(impact.Normal, tangent);
                float size = Mathf.Lerp(.025f, impact.Size, progress);
                Vector3 point = impact.Position - anchor;
                Quad(offset, point, tangent * size, bitangent * size,
                    new Color32(162, 181, 198, (byte)Mathf.RoundToInt((1f - progress) * 112f)));
                float splash = Mathf.Clamp01(1f - progress * 2.3f);
                float lift = Mathf.Sin(Mathf.Clamp01(progress * 2.3f) * Mathf.PI) * .08f;
                Quad(offset + 4, point + impact.Normal * (.033f + lift), across * .046f, Vector3.up * .073f,
                    new Color32(232, 243, 250, (byte)Mathf.RoundToInt(splash * 168f)));
            }

            VisibleImpacts = visible;
            renderer.enabled = visible > 0;
            if (!renderer.enabled) return;
            mesh.SetVertices(vertices, 0, vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            mesh.SetColors(colors);
        }

        private void Quad(int index, Vector3 center, Vector3 right, Vector3 up, Color32 tint)
        {
            vertices[index] = center - right - up;
            vertices[index + 1] = center + right - up;
            vertices[index + 2] = center + right + up;
            vertices[index + 3] = center - right + up;
            for (int i = 0; i < 4; i++) colors[index + i] = tint;
        }

        private float Range(float min, float max) => Mathf.LerpUnclamped(min, max, (float)random.NextDouble());

        internal void Dispose()
        {
            TeslaRoadster.Vehicle.RoadsterQuickSetup.SafeDestroy(root.gameObject);
            TeslaRoadster.Vehicle.RoadsterQuickSetup.SafeDestroy(mesh);
            TeslaRoadster.Vehicle.RoadsterQuickSetup.SafeDestroy(material);
        }
    }
}
