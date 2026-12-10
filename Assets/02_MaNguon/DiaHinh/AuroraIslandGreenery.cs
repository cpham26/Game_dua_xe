using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Scatters and GPU-instances extra tropical trees, flowering bushes, coastal ferns, and wildflowers
    /// across Aurora Island clear of roads, buildings, and water. Controlled by ExtraGreeneryDensity
    /// and reacts seamlessly to weather-driven _AuroraWindVector foliage sway.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraIslandGreenery : MonoBehaviour
    {
        private struct SpeciesTemplate
        {
            internal Mesh mesh;
            internal Material[] materials;
            internal float drawDistSq;
            internal bool isTree;
            internal ShadowCastingMode shadowMode;
        }

        private sealed class BatchChunk
        {
            internal Vector3 center;
            internal readonly List<Matrix4x4>[] tier1 = new List<Matrix4x4>[6];
            internal readonly List<Matrix4x4>[] tier2 = new List<Matrix4x4>[6];
        }

        private static readonly string[] ModelNames =
        {
            "Tree_Flamboyant",
            "Tree_TrumpetGold",
            "Tree_BanyanShade",
            "Bush_Flowering",
            "Bush_CoastalFern",
            "Grass_Tuft"
        };

        private const float CellSize = 160f;
        private const int MaxBatchMatrices = 1023;

        public static AuroraIslandGreenery Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null;
        }

        private readonly SpeciesTemplate[] templates = new SpeciesTemplate[6];
        private readonly Dictionary<Vector2Int, BatchChunk> chunks = new Dictionary<Vector2Int, BatchChunk>();
        private readonly List<BatchChunk> chunkList = new List<BatchChunk>();
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly List<Bounds> buildingFootprints = new List<Bounds>(256);
        private readonly Matrix4x4[] batchBuffer = new Matrix4x4[MaxBatchMatrices];
        private AuroraNavigationMap navMap;
        private Terrain[] terrains;
        private bool built;
        private bool assetsMissing;

        public static AuroraIslandGreenery Ensure(GameObject host)
        {
            if (Current != null) return Current;
            AuroraIslandGreenery existing = host != null ? host.GetComponent<AuroraIslandGreenery>() : null;
            if (existing == null) existing = FindAnyObjectByType<AuroraIslandGreenery>();
            if (existing == null)
            {
                GameObject go = host != null ? host : new GameObject("Aurora Island Greenery");
                existing = go.AddComponent<AuroraIslandGreenery>();
            }
            Current = existing;
            return existing;
        }

        private void Awake()
        {
            if (Current != null && Current != this)
            {
                Destroy(this);
                return;
            }
            Current = this;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            for (int i = 0; i < ownedMaterials.Count; i++)
            {
                if (ownedMaterials[i] != null)
                    RoadsterQuickSetup.SafeDestroy(ownedMaterials[i]);
            }
            ownedMaterials.Clear();
            chunks.Clear();
            chunkList.Clear();
            buildingFootprints.Clear();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || assetsMissing) return;
            AuroraGameSettings settings = AuroraGameSettings.HasInstance ? AuroraGameSettings.Instance : null;
            int density = settings != null ? settings.ExtraGreeneryDensity : 1;
            if (density <= 0) return;

            if (!built)
            {
                BuildGreenery();
                if (!built) return;
            }

            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 camPos = cam.transform.position;
            float drawScale = settings != null ? Mathf.Clamp(settings.DrawDistanceScale, .5f, 1.5f) : 1f;
            float scaleSq = drawScale * drawScale;

            for (int c = 0; c < chunkList.Count; c++)
            {
                BatchChunk chunk = chunkList[c];
                Vector3 d = chunk.center - camPos;
                float chunkDistSq = d.x * d.x + d.z * d.z;
                if (chunkDistSq > 520f * 520f * scaleSq) continue;

                for (int s = 0; s < templates.Length; s++)
                {
                    SpeciesTemplate tmpl = templates[s];
                    if (tmpl.mesh == null || tmpl.materials == null || tmpl.materials.Length == 0) continue;
                    if (chunkDistSq > tmpl.drawDistSq * scaleSq) continue;

                    DrawMatrixList(tmpl, chunk.tier1[s]);
                    if (density >= 2)
                        DrawMatrixList(tmpl, chunk.tier2[s]);
                }
            }
        }

        private void DrawMatrixList(SpeciesTemplate tmpl, List<Matrix4x4> list)
        {
            if (list == null || list.Count == 0) return;
            int total = list.Count;
            int offset = 0;
            int subCount = Mathf.Min(tmpl.mesh.subMeshCount, tmpl.materials.Length);
            while (offset < total)
            {
                int batchCount = Mathf.Min(MaxBatchMatrices, total - offset);
                for (int i = 0; i < batchCount; i++)
                    batchBuffer[i] = list[offset + i];

                for (int sub = 0; sub < subCount; sub++)
                {
                    Material mat = tmpl.materials[sub];
                    if (mat == null) continue;
                    Graphics.DrawMeshInstanced(tmpl.mesh, sub, mat, batchBuffer, batchCount,
                        null, tmpl.shadowMode, true);
                }
                offset += batchCount;
            }
        }

        private void BuildGreenery()
        {
            GameObject[] loaded = Resources.LoadAll<GameObject>("AuroraVegetation");
            if (loaded == null || loaded.Length == 0)
            {
                assetsMissing = true;
                return;
            }

            Shader foliageShader = Shader.Find("Aurora/Environment/Foliage");
            var byName = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (GameObject go in loaded)
                if (go != null) byName[go.name] = go;

            int validTemplates = 0;
            for (int s = 0; s < ModelNames.Length; s++)
            {
                if (!byName.TryGetValue(ModelNames[s], out GameObject prefab) || prefab == null) continue;
                MeshFilter mf = prefab.GetComponentInChildren<MeshFilter>(true);
                MeshRenderer mr = prefab.GetComponentInChildren<MeshRenderer>(true);
                if (mf == null || mf.sharedMesh == null || mr == null) continue;

                Material[] srcMats = mr.sharedMaterials;
                Material[] instMats = new Material[srcMats.Length];
                for (int m = 0; m < srcMats.Length; m++)
                {
                    Material src = srcMats[m];
                    if (src == null) continue;
                    bool isBark = src.name.IndexOf("trunk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  src.name.IndexOf("bark", StringComparison.OrdinalIgnoreCase) >= 0;
                    Material clone;
                    if (!isBark && foliageShader != null)
                    {
                        clone = new Material(foliageShader)
                        {
                            name = src.name + " (Instanced Foliage)",
                            hideFlags = HideFlags.DontSave
                        };
                        if (src.HasProperty("_BaseColor")) clone.SetColor("_Color", src.GetColor("_BaseColor"));
                        else if (src.HasProperty("_Color")) clone.SetColor("_Color", src.GetColor("_Color"));
                        if (src.HasProperty("_MainTex")) clone.SetTexture("_MainTex", src.GetTexture("_MainTex"));
                        clone.SetFloat("_Glossiness", src.HasProperty("_Smoothness") ? src.GetFloat("_Smoothness") : .28f);
                        clone.SetFloat("_Cutoff", .25f);
                    }
                    else
                    {
                        clone = new Material(src)
                        {
                            name = src.name + " (Instanced)",
                            hideFlags = HideFlags.DontSave
                        };
                    }
                    clone.enableInstancing = true;
                    ownedMaterials.Add(clone);
                    instMats[m] = clone;
                }

                bool isTree = s < 3;
                float drawDist = isTree ? 420f : (s < 5 ? 240f : 155f);
                templates[s] = new SpeciesTemplate
                {
                    mesh = mf.sharedMesh,
                    materials = instMats,
                    drawDistSq = drawDist * drawDist,
                    isTree = isTree,
                    shadowMode = isTree ? ShadowCastingMode.On : ShadowCastingMode.Off
                };
                validTemplates++;
            }

            if (validTemplates == 0)
            {
                assetsMissing = true;
                return;
            }
            built = true;

            terrains = Terrain.activeTerrains;
            TextAsset roadGraph = Resources.Load<TextAsset>("AuroraMap/Roads");
            if (roadGraph != null) navMap = new AuroraNavigationMap(roadGraph);
            BuildBuildingExclusions();

            // 1. Place flowering bushes & tropical trees around curated park & coastal points
            Transform[] sceneObjs = FindObjectsByType<Transform>();
            int seed = 509;
            for (int i = 0; i < sceneObjs.Length; i++)
            {
                Transform t = sceneObjs[i];
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                string n = t.name;
                bool isPark = n.StartsWith("Park_Fountain", StringComparison.OrdinalIgnoreCase) ||
                              n.StartsWith("Park_Gazebo", StringComparison.OrdinalIgnoreCase) ||
                              n.StartsWith("Park_Playground", StringComparison.OrdinalIgnoreCase) ||
                              n.StartsWith("Park_Sculpture", StringComparison.OrdinalIgnoreCase);
                bool isCafe = n.StartsWith("Bay_Cafe", StringComparison.OrdinalIgnoreCase) ||
                              n.StartsWith("Harbour_Terminal", StringComparison.OrdinalIgnoreCase);
                if (!isPark && !isCafe) continue;

                int count = isPark ? 9 : 5;
                for (int k = 0; k < count; k++)
                {
                    float ang = (k * (Mathf.PI * 2f / count)) + (seed % 7) * .25f;
                    float r = 7.5f + (k % 3) * 4.5f;
                    Vector3 cand = t.position + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                    int speciesIdx = (k % 3 == 0 && isPark) ? (k % 2 == 0 ? 0 : 1) : (k % 2 == 0 ? 3 : 4);
                    float minRoad = templates[speciesIdx].isTree ? 16f : 11f;
                    if (TryValidateGreenerySpot(cand, minRoad, out Vector3 grounded))
                    {
                        float sc = templates[speciesIdx].isTree
                            ? (.88f + (seed % 5) * .08f)
                            : (.85f + (seed % 4) * .12f);
                        AddInstance(speciesIdx, grounded, Mathf.Repeat(seed * 37.1f, 360f), sc, tier2Only: k >= 5);
                    }
                    seed += 11;
                }
            }

            // 2. Scatter rich tropical trees, ferns & wildflowers across the whole island's open terrain
            float minX = 200f, maxX = 4400f, minZ = -1200f, maxZ = 2200f;
            if (terrains != null && terrains.Length > 0 && terrains[0] != null)
            {
                Vector3 tp = terrains[0].transform.position;
                Vector3 sz = terrains[0].terrainData.size;
                minX = tp.x + 120f;
                maxX = tp.x + sz.x - 120f;
                minZ = tp.z + 120f;
                maxZ = tp.z + sz.z - 120f;
            }

            float spanX = maxX - minX;
            float spanZ = maxZ - minZ;
            int totalSamples = 2100;
            for (int p = 0; p < totalSamples; p++)
            {
                float u = Halton(p + 1, 2);
                float v = Halton(p + 1, 3);
                float x = minX + u * spanX;
                float z = minZ + v * spanZ;
                float patch = Mathf.PerlinNoise(x * .0045f + 1.7f, z * .0045f + 4.3f);
                if (patch < .34f) continue;

                int roll = (p * 17 + 13) % 100;
                int speciesIdx;
                if (roll < 15) speciesIdx = 0;      // Flamboyant (Phượng vĩ)
                else if (roll < 30) speciesIdx = 1; // Golden Trumpet (Chuông vàng)
                else if (roll < 42) speciesIdx = 2; // Banyan Shade (Bàng / Đa)
                else if (roll < 62) speciesIdx = 3; // Flowering Bush
                else if (roll < 80) speciesIdx = 4; // Coastal Fern
                else speciesIdx = 5;                // Wildflower & Grass Tuft

                float minRoad = templates[speciesIdx].isTree ? 18f : 12.5f;
                if (!TryValidateGreenerySpot(new Vector3(x, 10f, z), minRoad, out Vector3 g)) continue;

                float scale = templates[speciesIdx].isTree
                    ? (.86f + ((p * 7) % 9) * .055f)
                    : (.82f + ((p * 11) % 7) * .095f);
                bool tier2Only = (p % 2) == 1;
                AddInstance(speciesIdx, g, Mathf.Repeat(p * 63.7f, 360f), scale, tier2Only);
            }
        }

        private void AddInstance(int speciesIdx, Vector3 pos, float yaw, float scale, bool tier2Only)
        {
            Vector2Int cell = new Vector2Int(Mathf.FloorToInt(pos.x / CellSize), Mathf.FloorToInt(pos.z / CellSize));
            if (!chunks.TryGetValue(cell, out BatchChunk chunk))
            {
                chunk = new BatchChunk
                {
                    center = new Vector3((cell.x + .5f) * CellSize, pos.y, (cell.y + .5f) * CellSize)
                };
                for (int i = 0; i < 6; i++)
                {
                    chunk.tier1[i] = new List<Matrix4x4>(16);
                    chunk.tier2[i] = new List<Matrix4x4>(16);
                }
                chunks.Add(cell, chunk);
                chunkList.Add(chunk);
            }

            Matrix4x4 mat = Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale);
            if (tier2Only) chunk.tier2[speciesIdx].Add(mat);
            else chunk.tier1[speciesIdx].Add(mat);
        }

        private void BuildBuildingExclusions()
        {
            buildingFootprints.Clear();
            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null || !mr.gameObject.activeInHierarchy) continue;
                Bounds b = mr.bounds;
                if (b.size.y < 3.4f || b.size.x < 4.0f || b.size.z < 4.0f) continue;
                if (b.size.x > 160f || b.size.z > 160f) continue;

                string n = mr.gameObject.name;
                if (n.IndexOf("Terrain", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Road", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Asphalt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Pine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Tree", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Park_", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                b.Expand(new Vector3(8.0f, 16f, 8.0f));
                buildingFootprints.Add(b);
            }
        }

        private float SampleTerrainY(float x, float z)
        {
            if (terrains != null)
            {
                for (int i = 0; i < terrains.Length; i++)
                {
                    Terrain t = terrains[i];
                    if (t == null || t.terrainData == null) continue;
                    Vector3 tp = t.transform.position;
                    Vector3 size = t.terrainData.size;
                    if (x >= tp.x && x <= tp.x + size.x && z >= tp.z && z <= tp.z + size.z)
                        return t.SampleHeight(new Vector3(x, 0f, z)) + tp.y;
                }
            }
            return 0f;
        }

        private bool TryValidateGreenerySpot(Vector3 candidate, float minRoadDist, out Vector3 grounded)
        {
            grounded = candidate;
            for (int i = 0; i < buildingFootprints.Count; i++)
            {
                Bounds b = buildingFootprints[i];
                if (candidate.x >= b.min.x && candidate.x <= b.max.x &&
                    candidate.z >= b.min.z && candidate.z <= b.max.z)
                    return false;
            }

            if (navMap != null)
            {
                var p2 = new Vector2(candidate.x, candidate.z);
                if (navMap.TryRoadDirection(p2, minRoadDist, out Vector2 nearRoad, out _))
                {
                    if ((nearRoad - p2).sqrMagnitude < minRoadDist * minRoadDist)
                        return false;
                }
            }

            float terrainY = SampleTerrainY(candidate.x, candidate.z);
            if (terrainY < 2.4f) return false;

            Vector3 skyOrigin = new Vector3(candidate.x, terrainY + 120f, candidate.z);
            if (!Physics.Raycast(skyOrigin, Vector3.down, out RaycastHit hit, 140f, ~0, QueryTriggerInteraction.Ignore))
                return false;

            if (hit.normal.y < .78f) return false;
            if (Mathf.Abs(hit.point.y - terrainY) > 1.25f) return false;

            string hitName = hit.collider != null ? hit.collider.name : string.Empty;
            bool validGround = (hit.collider is TerrainCollider) ||
                hitName.IndexOf("Terrain", StringComparison.OrdinalIgnoreCase) >= 0 ||
                hitName.IndexOf("Park", StringComparison.OrdinalIgnoreCase) >= 0 ||
                hitName.IndexOf("Grass", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!validGround) return false;

            grounded = new Vector3(candidate.x, hit.point.y, candidate.z);
            return true;
        }

        private static float Halton(int index, int radix)
        {
            float result = 0f;
            float f = 1f / radix;
            int i = index;
            while (i > 0)
            {
                result += f * (i % radix);
                i /= radix;
                f /= radix;
            }
            return result;
        }
    }
}
