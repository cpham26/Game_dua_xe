using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraRoadSurfaceBake
    {
        private const float MinimumClearance = .07f;

        internal static void UnifyMaterials(Transform roads, Transform airport)
        {
            var asphalt = roads.Find("Mặt nhựa và nút giao").GetComponent<MeshRenderer>().sharedMaterial;
            Match(roads, "CircuitRunoff");
            Match(airport, "AA_Asphalt");

            void Match(Transform root, string materialName)
            {
                foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Material[] materials = renderer.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        if (!materials[i] || materials[i].name != materialName) continue;
                        materials[i] = asphalt;
                        changed = true;
                    }
                    if (!changed) continue;
                    renderer.sharedMaterials = materials;
                    if (PrefabUtility.IsPartOfPrefabInstance(renderer))
                        PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                }
            }
        }

        internal static void RaiseVerges(Terrain terrain, Transform roads, Transform airport, List<Route> routes)
        {
            var bed = new Roadbed(routes);
            TerrainData data = terrain.terrainData;
            int size = data.heightmapResolution;
            var heights = data.GetHeights(0, 0, size, size);
            var raise = new float[size, size];
            Vector3 origin = terrain.transform.position, spacing = data.heightmapScale;
            float heightScale = data.size.y;
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                var point = Point(origin.x + x * spacing.x, origin.z + z * spacing.z);
                float current = origin.y + heights[z, x] * heightScale;
                float lift = bed.RaisedVergeAt(point, current) - current;
                // A near-flush verge isn't a fill operation for a retaining wall or an overpass.
                if (lift > .008f && lift < 1f) raise[z, x] = lift;
            }

            var roadsToProtect = new HashSet<Collider>();
            foreach (string name in new[] { "Mặt nhựa và nút giao", AirportRoadName, "Mặt đèo đất nện",
                "Vùng thoát hiểm nhựa trường đua", "Lề sỏi và đất" })
            {
                Transform surface = roads.Find(name);
                if (surface) roadsToProtect.UnionWith(surface.GetComponentsInChildren<MeshCollider>());
            }
            Transform frontage = airport.Find("PublicAccess continuous pavement collision");
            if (frontage) roadsToProtect.UnionWith(frontage.GetComponents<MeshCollider>());
            var hits = new RaycastHit[32];
            var terrainCollider = terrain.GetComponent<TerrainCollider>();
            float[] widthSamples = { -.995f, -.75f, -.45f, 0f, .45f, .75f, .995f };
            Physics.SyncTransforms();
            foreach (Route route in routes)
            {
                int samples = Mathf.CeilToInt(route.Distance / 1.5f);
                for (int i = 0; i <= samples; i++)
                {
                    Vector3 center = route.At((float)i / samples * route.Distance, out Vector3 right);
                    foreach (float across in widthSamples) LimitRaise(center + right * (route.Half * across));
                }
            }
            for (float x = 402f; x <= 612f; x += 2f)
                foreach (float across in widthSamples)
                    LimitRaise(new Vector3(AirportX + x, AirportLevel, AirportZ + across * 6.98f));

            bool changed = false;
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                if (raise[z, x] <= .008f) continue;
                heights[z, x] += raise[z, x] / heightScale;
                changed = true;
            }
            if (!changed) return;
            data.SetHeights(0, 0, heights);
            terrain.Flush();
            Physics.SyncTransforms();
            EditorUtility.SetDirty(data);

            void LimitRaise(Vector3 point)
            {
                float gridX = (point.x - origin.x) / spacing.x, gridZ = (point.z - origin.z) / spacing.z;
                int x = Mathf.FloorToInt(gridX), z = Mathf.FloorToInt(gridZ);
                if (x < 0 || z < 0 || x >= size - 1 || z >= size - 1) return;
                float u = gridX - x, v = gridZ - z;
                float delta = Mathf.Lerp(Mathf.Lerp(raise[z, x], raise[z, x + 1], u),
                    Mathf.Lerp(raise[z + 1, x], raise[z + 1, x + 1], u), v);
                if (delta <= .008f) return;

                float ground = terrain.SampleHeight(point) + origin.y;
                float limit = point.y;
                int count = Physics.RaycastNonAlloc(point + Vector3.up * .6f, Vector3.down, hits, 1.2f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = hits[i];
                    if (hit.collider == terrainCollider) ground = Mathf.Max(ground, hit.point.y);
                    if (roadsToProtect.Contains(hit.collider)) limit = Mathf.Min(limit, hit.point.y);
                }
                float room = Mathf.Max(0f, limit - MinimumClearance - ground);
                if (delta <= room) return;
                float keep = room / delta;
                raise[z, x] *= keep;
                raise[z, x + 1] *= keep;
                raise[z + 1, x] *= keep;
                raise[z + 1, x + 1] *= keep;
            }
        }
    }
}
