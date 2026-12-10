using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;
using static TeslaRoadster.EditorTools.AuroraIslandRoadMesh;
using Object = UnityEngine.Object;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraFacilityParking
    {
        private const string ScenePath = "Assets/01_Canh/AuroraIsland.unity";
        private const string Baked = "Assets/05_DiaHinh/Baked/";
        private const string Materials = "Assets/07_VatLieu/AuroraIsland/";
        private const string UpgradeGroup = "Bãi đỗ và hàng rào công trình";
        private static readonly Vector2 East = Vector2.right;
        private static readonly Vector2 North = Vector2.up;

        private sealed class Layout
        {
            internal readonly Geometry Asphalt = new Geometry(), Paint = new Geometry(), Blue = new Geometry();
            internal readonly Geometry Stone = new Geometry(), Rail = new Geometry(), Security = new Geometry();
            internal readonly List<(Vector3 position, Vector3 heading)> Spaces = new();

            internal void Save(Transform parent, string id, string surfaceId = null, string paintId = null)
            {
                Write(Asphalt, parent, "Mặt bãi đỗ và đường dẫn", surfaceId ?? id + "Surface", Existing("Asphalt"), true);
                Write(Paint, parent, "Vạch ô đỗ, lối đi bộ và mũi tên", paintId ?? id + "Paint", Existing("WhitePaint"), false);
                Write(Blue, parent, "Ô đỗ ưu tiên", id + "Accessible", Finish("ParkingAccessibleBlue", new Color(.11f, .29f, .52f)), false);
                Write(Stone, parent, "Chân tường và trụ xây", id + "Piers", Existing("TownPaving"), true);
                Write(Rail, parent, "Hàng rào sắt sơn và lan song", id + "Railings", Finish("CampusRailings", new Color(.12f, .23f, .23f)), true);
                Write(Security, parent, "Rào thép khu nghiệp vụ", id + "Security", Existing("CircuitFence"), true);
            }
        }

        [MenuItem("Aurora/Island/Update facility parking and fences")]
        public static void ApplyFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Apply();
        }

        public static void RunBatch()
        {
            try { Apply(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        private static void Apply()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject[] roots = scene.GetRootGameObjects();
            Transform city = roots.Single(root => root.name == "Phố và bến ven vịnh").transform;
            Transform west = roots.Single(root => root.name.StartsWith("Tây Vịnh", StringComparison.Ordinal)).transform;
            Transform airport = roots.Single(root => root.name == "Sân bay Aurora").transform;
            Transform motorsport = roots.SingleOrDefault(root => root.name == "Trường đua Aurora")?.transform;
            RemoveOldTownStalls(city);
            foreach (string name in new[] { "Bãi đỗ xe Tây Vịnh", "Vạch bãi đỗ Tây Vịnh" })
            {
                Transform old = west.Find(name);
                if (old != null) Object.DestroyImmediate(old.gameObject);
            }
            Build(city, west, airport, motorsport);
            Transform camera = roots.Single(root => root.name == "Camera lái xe").transform;
            camera.position = new Vector3(RoadsterIslandDrive.TownRoadsideSpawn.x - 6.3f, Town + 3.27f,
                RoadsterIslandDrive.TownRoadsideSpawn.y);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save Aurora Island parking layout.");
            AssetDatabase.SaveAssets();
        }

        internal static void Build(Transform city, Transform west, Transform airport, Transform motorsport = null)
        {
            BuildTown(NewGroup(city));
            BuildWest(NewGroup(west));
            BuildAirport(NewGroup(airport), airport);
            if (motorsport != null) BuildCircuit(NewGroup(motorsport));
        }

        private static Transform NewGroup(Transform parent)
        {
            Transform previous = parent.Find(UpgradeGroup);
            if (previous != null) Object.DestroyImmediate(previous.gameObject);
            // The baked meshes share island coordinates, including under the rotated airport prefab.
            var group = new GameObject(UpgradeGroup).transform;
            group.SetParent(parent, true);
            return group;
        }

        private static void BuildTown(Transform target)
        {
            const float level = Town + .067f;
            var town = new Layout();
            var school = CivicLots[0];
            ClearSchoolDriveway(target.parent, school);
            Rows(town, new Vector2(2841.8f, -433.5f), North, 36f, 24f, level, accessible: true);
            Driveway(town.Asphalt, 2841.8f, school.CurbZ, -451.5f, 6.8f, 1, Town, level);

            int hospitalStart = town.Spaces.Count;
            var hospital = CivicLots[1];
            Rows(town, new Vector2(2447.3f, -157.5f), North, 47f, 25f, level, accessible: true);
            Driveway(town.Asphalt, 2447.3f, hospital.CurbZ, -181.0f, 7.0f, 1, Town, level);

            int fireStart = town.Spaces.Count;
            var fire = CivicLots[2];
            Rows(town, new Vector2(2846.7f, -257.5f), North, 29f, 14f, level, single: true);
            Driveway(town.Asphalt, 2844.25f, fire.CurbZ, -243.0f, 6.75f, -1, Town, level);

            int libraryStart = town.Spaces.Count;
            var library = CivicLots[3];
            Rows(town, new Vector2(2880.4f, -158.5f), East, 46f, 21f, level, accessAtStart: true, accessible: true);
            Driveway(town.Asphalt, 2860.4f, library.CurbZ, -169.0f, 6.6f, 1, Town, level);

            // The school already has a modelled front fence with pedestrian gates. Complete the sides and back.
            Fence(town, new Vector2(2825.9f, -465.15f), new Vector2(2825.9f, -406.45f), Town + .04f, 1.58f);
            Fence(town, new Vector2(2825.9f, -406.45f), new Vector2(2934.1f, -406.45f), Town + .04f, 1.58f);
            Fence(town, new Vector2(2934.1f, -406.45f), new Vector2(2934.1f, -466.5f), Town + .04f, 1.58f);
            Fence(town, new Vector2(2925.1f, -466.5f), new Vector2(2934.1f, -466.5f), Town + .075f, 1.58f);
            Fence(town, new Vector2(2825.9f, -465.15f), new Vector2(2837.6f, -465.15f), Town + .075f, 1.58f);
            Fence(town, new Vector2(2846f, -465.15f), new Vector2(2855.8f, -466.5f), Town + .075f, 1.58f);

            // Low rails screen the hospital garden while leaving the visitor and ambulance frontage open.
            FenceThreeSides(town, 2430f, 2536f, -186f, -127.45f, Town + .04f, 1.30f);
            FenceThreeSides(town, 2838.15f, 2911.85f, -235.5f, -277.4f, Town + .04f, 1.90f, security: true);
            Fence(town, new Vector2(2838.15f, -235.5f), new Vector2(2840.15f, -235.5f), Town + .04f, 1.90f, security: true);
            Fence(town, new Vector2(2848.4f, -235.5f), new Vector2(2862.8f, -235.5f), Town + .04f, 1.90f, security: true);
            Fence(town, new Vector2(2897.6f, -235.5f), new Vector2(2911.85f, -235.5f), Town + .04f, 1.90f, security: true);

            ParkVehicles(target, town.Spaces, new[] { 2, 12, hospitalStart + 4, hospitalStart + 12,
                fireStart + 2, libraryStart + 3, libraryStart + 10 });
            for (int block = 0; block < StreetsX.Length - 1; block++)
            foreach (int side in new[] { -1, 1 })
            {
                if (!IsPublicCourt(block, side)) continue;
                Vector2 center = CourtCenter(block, side);
                Rows(town, center, East, 35.6f, 21.5f, level, accessible: true, throughEntrance: true);
            }
            town.Save(target, "TownFacilityParking");
            Debug.Log($"Town facilities and courts: {town.Spaces.Count} marked parking bays.");
        }

        private static void ClearSchoolDriveway(Transform city, CivicLot school)
        {
            Transform bench = city.Find("Dãy phố và công trình/" + school.Label + "/Bench");
            if (bench != null)
                bench.position = new Vector3(2832.6f, bench.position.y, bench.position.z);
            Transform furniture = city.Find("Đèn, trạm xe buýt và cây");
            foreach (Transform item in furniture)
            {
                Vector3 position = item.position;
                if (item.name == "Street_Lamp" && Mathf.Abs(position.x - 2841.8f) < 3.85f && Mathf.Abs(position.z - school.CurbZ) < 4.4f)
                    item.position = new Vector3(2836.2f, position.y, position.z);
            }
        }

        private static void BuildWest(Transform target)
        {
            const float roadLevel = WestLevel + .20f;
            const float level = WestLevel + .189f;
            var west = new Layout();
            west.Asphalt.Box(-2664f, -2556f, WestLevel - .75f, level, 88f, 218.8f);
            for (int row = 0; row < 4; row++)
            {
                float z = 101f + row * 33.8f;
                Rows(west, new Vector2(-2638.5f, z), East, 43f, 23.4f, level, accessible: row == 3, surface: false);
                Rows(west, new Vector2(-2581.5f, z), East, 43f, 23.4f, level, accessible: row == 3, surface: false);
            }
            Driveway(west.Asphalt, -2609f, WestFrontageZ - HalfWidth(Surface.District), 218.6f,
                10.5f, -1, roadLevel, level, loweredSidewalkOpening: true);
            Arrow(west.Paint, new Vector2(-2606f, 211f), -North, level + .022f);
            Arrow(west.Paint, new Vector2(-2612f, 211f), North, level + .022f);

            int mallStart = west.Spaces.Count;
            west.Asphalt.Box(-2835f, -2755f, WestLevel - .75f, level, 278f, 326f);
            for (int row = 0; row < 2; row++)
            {
                float z = 290f + row * 24f;
                Rows(west, new Vector2(-2818f, z), East, 32f, 21f, level, accessible: row == 0, surface: false);
                Rows(west, new Vector2(-2772f, z), -East, 32f, 21f, level, surface: false);
            }
            Driveway(west.Asphalt, -2795f, WestFrontageZ + HalfWidth(Surface.District), 278.2f,
                10.5f, +1, roadLevel, level, loweredSidewalkOpening: true);
            Arrow(west.Paint, new Vector2(-2792f, 284f), North, level + .022f);
            Arrow(west.Paint, new Vector2(-2798f, 284f), -North, level + .022f);

            Venue(west, WestStadium.x, 107f, 54f, 219.55f, 22f, 1.9f);
            Venue(west, -3076f, 54.2f, 108.4f, 182.8f, 13f, 1.65f);
            Venue(west, -2722f, 51.9f, 106f, 179.4f, 13f, 1.8f);
            var occupied = new List<int> { 5, 21, 34, 57, 61, 82, 109, 115, 148, 163, 171 };
            foreach (int offset in new[] { 3, 11, 20, 29, 37, 46 })
                if (mallStart + offset < west.Spaces.Count) occupied.Add(mallStart + offset);
            ParkVehicles(target, west.Spaces, occupied.ToArray());
            west.Save(target, "WestParking", "WestParking", "WestParkingPaint");
            Debug.Log($"West sports district: {west.Spaces.Count} marked parking bays.");
        }

        private static void BuildCircuit(Transform target)
        {
            Route resortBlvd = Routes().Find(route => route.Name == "Đại lộ Khu đô thị Trường đua");
            float roadLevel = resortBlvd != null
                ? resortBlvd.At(resortBlvd.FindExactStation(Point(-135f, -3940f)), out _).y
                : Paddock + .20f;
            float level = roadLevel - .011f;
            var circuit = new Layout();
            circuit.Asphalt.Box(-175f, -95f, roadLevel - .95f, level, -4018f, -3968f);
            for (int row = 0; row < 2; row++)
            {
                float z = -3980.5f - row * 25f;
                Rows(circuit, new Vector2(-158f, z), East, 32f, 21f, level, accessible: row == 0, surface: false);
                Rows(circuit, new Vector2(-112f, z), -East, 32f, 21f, level, surface: false);
            }
            Driveway(circuit.Asphalt, -135f, -3940f - HalfWidth(Surface.District), -3968.2f,
                10.5f, -1, roadLevel, level, loweredSidewalkOpening: true);
            Arrow(circuit.Paint, new Vector2(-132f, -3974f), -North, level + .022f);
            Arrow(circuit.Paint, new Vector2(-138f, -3974f), North, level + .022f);

            var occupied = new List<int>();
            foreach (int index in new[] { 3, 12, 22, 31, 41, 49 })
                if (index < circuit.Spaces.Count) occupied.Add(index);
            ParkVehicles(target, circuit.Spaces, occupied.ToArray());
            circuit.Save(target, "CircuitResortParking");
            Debug.Log($"Circuit resort district: {circuit.Spaces.Count} marked parking bays.");
        }

        private static void BuildAirport(Transform target, Transform airport)
        {
            const float level = AirportLevel + .057f;
            var layout = new Layout();
            RemoveOldAirportStalls(airport);
            foreach (int side in new[] { -1, 1 })
            {
                // Keep the shuttle walkway, access lanes and secure airfield physically separate.
                layout.Asphalt.Box(AirportX + 434f, AirportX + 578f, AirportLevel - .50f, level,
                    AirportZ + Mathf.Min(side * 14f, side * 123f), AirportZ + Mathf.Max(side * 14f, side * 123f));
                for (int row = 0; row < 3; row++)
                {
                    float z = AirportZ + side * (31f + row * 35.5f);
                    Rows(layout, new Vector2(AirportX + 477f, z), East, 53.6f, 24f, level, accessible: row == 0, surface: false);
                    Rows(layout, new Vector2(AirportX + 541f, z), East, 54.4f, 24f, level, surface: false);
                }
            }
            AlignAirportCars(airport, layout.Spaces);
            layout.Save(target, "AirportPublicParking");
            Debug.Log($"Airport public lots: {layout.Spaces.Count} marked parking bays.");
        }

        private static void RemoveOldAirportStalls(Transform airport)
        {
            const string path = Baked + "AirportFrontagePaintRaised.asset";
            MeshFilter filter = airport.GetComponentsInChildren<MeshFilter>().Single(item => item.name == "Airport_Parking_and_Service_Markings");
            Mesh original = filter.sharedMesh;
            if (AssetDatabase.GetAssetPath(original) == path) return;
            Mesh copy = Object.Instantiate(original);
            copy.name = original.name;
            Vector3[] world = copy.vertices.Select(filter.transform.TransformPoint).ToArray();
            bool InOldStalls(int index)
            {
                Vector3 point = world[index];
                float lateral = Mathf.Abs(point.z - AirportZ);
                return point.x >= AirportX + 452f && point.x <= AirportX + 562f && lateral >= 17f && lateral <= 103f;
            }
            for (int part = 0; part < copy.subMeshCount; part++)
            {
                int[] triangles = copy.GetTriangles(part);
                var remaining = new List<int>(triangles.Length);
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    if (InOldStalls(triangles[i]) && InOldStalls(triangles[i + 1]) && InOldStalls(triangles[i + 2])) continue;
                    remaining.Add(triangles[i]); remaining.Add(triangles[i + 1]); remaining.Add(triangles[i + 2]);
                }
                copy.SetTriangles(remaining, part, false);
            }
            // The detailed apron pavement sits about 3.2 cm above the legacy airport
            // markings. Lift only the decal mesh enough to clear that surface collider.
            copy.vertices = world.Select(point =>
                filter.transform.InverseTransformPoint(point + Vector3.up * .045f)).ToArray();
            copy.RecalculateBounds();
            filter.sharedMesh = SaveMesh(copy, path);
            PrefabUtility.RecordPrefabInstancePropertyModifications(filter);
        }

        private static void AlignAirportCars(Transform airport, List<(Vector3 position, Vector3 heading)> spaces)
        {
            Transform parked = airport.Find("Xe đỗ khu nhà ga");
            if (parked == null) return;
            for (int i = 0; i < parked.childCount; i++)
            {
                Transform car = parked.GetChild(i);
                int slot = (13 + i * 17) % spaces.Count;
                var space = spaces[slot];
                car.SetPositionAndRotation(space.position, Quaternion.LookRotation(space.heading, Vector3.up));
                float bottom = car.GetComponentsInChildren<Renderer>().Min(renderer => renderer.bounds.min.y);
                car.position += Vector3.up * (space.position.y - bottom);
            }
        }

        private static void ParkVehicles(Transform parent, List<(Vector3 position, Vector3 heading)> spaces, int[] occupied)
        {
            var parked = new GameObject("Xe đỗ trong ô").transform;
            parked.SetParent(parent, false);
            string[] models = { "Sedan", "Suv", "Taxi" };
            for (int i = 0; i < occupied.Length; i++)
            {
                GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/03_Xe/Resources/AuroraTraffic/" + models[i % models.Length] + ".fbx");
                var space = spaces[occupied[i]];
                PlaceParkedVehicle(model, parked, space.position, space.heading, i + 1);
            }
        }

        internal static void PlaceParkedVehicle(GameObject model, Transform parent, Vector3 position, Vector3 heading, int index)
        {
            if (model == null) throw new InvalidOperationException("Missing model for parked vehicle " + index);
            // Measure the footprint along the model axes before turning into a bay.
            var car = new GameObject("Xe đỗ " + index);
            car.transform.SetParent(parent, false);
            car.transform.SetPositionAndRotation(position, Quaternion.identity);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, car.transform);
            var renderers = car.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) throw new InvalidOperationException("Missing parked vehicle renderers: " + model.name);
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
            if (bounds.size.y > bounds.size.z * .8f || bounds.size.z < 2.5f)
                throw new InvalidOperationException("A parked vehicle did not import upright: " + model.name);
            Vector3 lift = Vector3.up * (position.y - bounds.min.y);
            car.transform.position += lift;
            var box = instance.AddComponent<BoxCollider>();
            box.center = instance.transform.InverseTransformPoint(bounds.center + lift);
            Vector3 localSize = instance.transform.InverseTransformVector(bounds.size * .92f);
            box.size = new Vector3(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y), Mathf.Abs(localSize.z));
            car.transform.rotation = Quaternion.LookRotation(heading, Vector3.up);
            car.isStatic = true;
            instance.isStatic = true;
        }

        private static bool IsPublicCourt(int block, int side) => (block != 1 || side > 0) &&
            !Array.Exists(CivicLots, lot => lot.Row == 2 && lot.Block == block && lot.Side == side);

        private static Vector2 CourtCenter(int block, int side)
        {
            float x = (StreetsX[block] + HalfWidth(NorthSouth(block)) + StreetsX[block + 1] - HalfWidth(NorthSouth(block + 1))) * .5f;
            float z = StreetsZ[2] + side * (HalfWidth(EastWest(2)) + SidewalkWidth + 22.8f);
            return new Vector2(x, z);
        }

        private static void Rows(Layout layout, Vector2 center, Vector2 along, float length, float width, float level,
            bool single = false, bool accessAtStart = false, bool accessible = false, bool throughEntrance = false, bool surface = true)
        {
            Vector2 across = new Vector2(along.y, -along.x);
            float aisle = single ? -2.45f : 0f;
            const float stallDepth = 5.45f, aisleHalf = 4.0f, normalWidth = 2.95f;
            float paint = level + .023f;
            Vector2 At(float u, float v) => center + along * u + across * v;
            void Rect(Geometry geometry, float u, float v, float w, float d, float y)
            {
                Vector2 p = At(u, v);
                geometry.Rect(p.x, p.y, along.x == 0f ? d : w, along.x == 0f ? w : d, y);
            }

            if (surface) Rect(layout.Asphalt, 0f, 0f, length, width, level);
            float first = -length * .5f + (accessAtStart ? 7.5f : 3.4f);
            float last = length * .5f - 4.2f;
            foreach (int side in new[] { 1, -1 })
            {
                if (single && side < 0) continue;
                float front = aisle + side * aisleHalf, back = front + side * stallDepth;
                bool priority = accessible && side == 1;
                for (float u = first; u + normalWidth < last;)
                {
                    float stallWidth = priority ? 4.25f : normalWidth;
                    if (u + stallWidth > last) break;
                    if (throughEntrance && u < 4f && u + stallWidth > -4f) { u = 4f; continue; }
                    float mid = u + stallWidth * .5f;
                    float depthCenter = (front + back) * .5f;
                    Rect(layout.Paint, u, depthCenter, .11f, stallDepth, paint);
                    Rect(layout.Paint, u + stallWidth, depthCenter, .11f, stallDepth, paint);
                    Rect(layout.Paint, mid, back, stallWidth, .11f, paint);
                    if (priority)
                    {
                        Rect(layout.Blue, mid, depthCenter, stallWidth - .22f, stallDepth - .22f, level + .013f);
                        for (int line = 0; line < 7; line++)
                            Stripe(layout.Paint, At(u + .10f, front + side * (.25f + line * .69f)),
                                At(u + 1.10f, front + side * (.85f + line * .69f)), .085f, paint);
                        AccessibleSymbol(layout.Paint, At(mid + .45f, depthCenter), across * -side, paint);
                        priority = false;
                    }
                    else layout.Spaces.Add((Point3(At(mid, depthCenter), level + .012f), Point3(across * side, 0f)));
                    u += stallWidth;
                }
            }

            if (!single)
            {
                for (float v = -3.6f; v <= 3.7f; v += .76f)
                    Rect(layout.Paint, length * .5f - 2.25f, aisle + v, 1.55f, .36f, paint);
            }
            if (!throughEntrance)
            {
                Arrow(layout.Paint, At(-length * .16f, aisle + 1.7f), along, paint);
                Arrow(layout.Paint, At(length * .16f, aisle - 1.7f), -along, paint);
            }
        }

        private static void Driveway(Geometry surface, float x, float curb, float end, float width, int side,
            float roadLevel, float parkingLevel, float sidewalkHeight = .18f, bool loweredSidewalkOpening = false)
        {
            if (loweredSidewalkOpening)
            {
                float startZ = curb + side * .08f;
                float outerZ = curb + side * SidewalkWidth;
                float t = Mathf.Clamp01((outerZ - startZ) / (end - startZ));
                float midY = Mathf.Lerp(roadLevel + .016f, parkingLevel, t);
                Ramp(startZ, outerZ, roadLevel + .016f, midY);
                Ramp(outerZ, end, midY, parkingLevel);
            }
            else
            {
                float sidewalk = roadLevel + sidewalkHeight;
                // Start beyond the road's edge stripe and rise into the existing sidewalk.
                Ramp(curb - side * .10f, curb + side * .46f, roadLevel + .019f, sidewalk);
                Ramp(curb + side * .46f, curb + side * SidewalkWidth, sidewalk, sidewalk);
                Ramp(curb + side * SidewalkWidth, curb + side * (SidewalkWidth + 2.15f), sidewalk, parkingLevel);
                Ramp(curb + side * (SidewalkWidth + 2.15f), end, parkingLevel, parkingLevel);
            }

            void Ramp(float z0, float z1, float y0, float y1)
            {
                if (side < 0) { (z0, z1) = (z1, z0); (y0, y1) = (y1, y0); }
                float left = x - width * .5f, right = x + width * .5f;
                surface.Quad(new Vector3(left, y0, z0), new Vector3(left, y1, z1),
                    new Vector3(right, y1, z1), new Vector3(right, y0, z0));
            }
        }

        private static void Arrow(Geometry paint, Vector2 center, Vector2 forward, float height)
        {
            Vector2 right = new Vector2(forward.y, -forward.x);
            Stripe(paint, center - forward * .85f, center + forward * .37f, .19f, height);
            paint.Triangle(Point3(center + forward * 1.02f, height),
                Point3(center + forward * .35f + right * .52f, height),
                Point3(center + forward * .35f - right * .52f, height));
        }

        private static void AccessibleSymbol(Geometry paint, Vector2 center, Vector2 up, float y)
        {
            Vector2 right = new Vector2(up.y, -up.x);
            Vector2 At(float x, float z) => center + right * x + up * z;
            for (int i = 0; i < 12; i++)
            {
                float a = -i * Mathf.PI / 6f, b = -(i + 1) * Mathf.PI / 6f;
                paint.Triangle(Point3(At(0f, .65f), y), Point3(At(.14f * Mathf.Cos(a), .65f + .14f * Mathf.Sin(a)), y),
                    Point3(At(.14f * Mathf.Cos(b), .65f + .14f * Mathf.Sin(b)), y));
                if (i >= 8 && i < 11) continue;
                Stripe(paint, At(-.19f + .43f * Mathf.Cos(a), -.17f + .43f * Mathf.Sin(a)),
                    At(-.19f + .43f * Mathf.Cos(b), -.17f + .43f * Mathf.Sin(b)), .10f, y);
            }
            Stripe(paint, At(0f, .47f), At(.06f, -.02f), .13f, y);
            Stripe(paint, At(.06f, -.02f), At(.45f, -.02f), .13f, y);
            Stripe(paint, At(.43f, .02f), At(.58f, -.36f), .12f, y);
        }

        private static void Stripe(Geometry paint, Vector2 a, Vector2 b, float width, float y)
        {
            Vector2 d = (b - a).normalized;
            Vector2 r = new Vector2(d.y, -d.x) * (width * .5f);
            paint.Quad(Point3(a - r, y), Point3(b - r, y), Point3(b + r, y), Point3(a + r, y));
        }

        private static Vector3 Point3(Vector2 point, float height) => new Vector3(point.x, height, point.y);

        private static void Venue(Layout layout, float center, float half, float back, float front, float entranceHalf, float height)
        {
            float a = center - half, b = center + half;
            float ground = WestLevel - .46f;
            FenceThreeSides(layout, a, b, front, back, ground, height);
            Fence(layout, new Vector2(a, front), new Vector2(center - entranceHalf, front), ground, height);
            Fence(layout, new Vector2(center + entranceHalf, front), new Vector2(b, front), ground, height);
        }

        private static void FenceThreeSides(Layout layout, float left, float right, float front, float back,
            float ground, float height, bool security = false)
        {
            Fence(layout, new Vector2(left, front), new Vector2(left, back), ground, height, security);
            Fence(layout, new Vector2(left, back), new Vector2(right, back), ground, height, security);
            Fence(layout, new Vector2(right, back), new Vector2(right, front), ground, height, security);
        }

        private static void Fence(Layout layout, Vector2 a, Vector2 b, float ground, float height, bool security = false)
        {
            Geometry iron = security ? layout.Security : layout.Rail;
            float length = Vector2.Distance(a, b);
            int bays = Mathf.Max(1, Mathf.CeilToInt(length / 3.25f));
            float socle = security ? .10f : .28f;
            layout.Stone.RailSegment(Point3(a, ground + socle * .5f), Point3(b, ground + socle * .5f), .13f, socle * .5f);
            foreach (float rail in new[] { socle + .14f, height - .12f })
                iron.RailSegment(Point3(a, ground + rail), Point3(b, ground + rail), .037f, .032f);
            for (int i = 0; i <= bays; i++)
            {
                Vector2 post = Vector2.Lerp(a, b, (float)i / bays);
                float half = security ? .08f : .17f;
                (security ? iron : layout.Stone).Box(post.x - half, post.x + half, ground - .10f, ground + height + .12f,
                    post.y - half, post.y + half);
            }
            float spacing = security ? .16f : .27f;
            int bars = Mathf.CeilToInt(length / spacing);
            for (int i = 1; i < bars; i++)
            {
                Vector2 bar = Vector2.Lerp(a, b, (float)i / bars);
                float half = security ? .016f : .022f;
                iron.Box(bar.x - half, bar.x + half, ground + socle, ground + height - .08f, bar.y - half, bar.y + half);
            }
        }

        private static void RemoveOldTownStalls(Transform town)
        {
            var strips = new List<Rect>();
            foreach (CivicLot lot in CivicLots)
            {
                float near = lot.CurbZ + lot.Side * SidewalkWidth;
                if (lot.Model == "Bay_Library")
                    strips.Add(Footprint(lot.Origin.x, near + lot.Side * (lot.Depth - 10f), 20f, 6f));
                else if (lot.Model == "Island_School")
                    strips.Add(Footprint(lot.Origin.x - lot.Width * .5f + 15f, near + lot.Side * 14f, 16f, 6f));
                else
                {
                    bool fire = lot.Model == "Fire_Station";
                    strips.Add(Footprint(lot.Origin.x - lot.Width * .5f + (fire ? 11.5f : 14f), near + lot.Side * (fire ? 10.2f : 12.5f), 16f, 4.8f));
                }
            }
            for (int block = 0; block < StreetsX.Length - 1; block++)
            foreach (int side in new[] { -1, 1 })
            {
                if (!IsPublicCourt(block, side)) continue;
                Vector2 center = CourtCenter(block, side);
                strips.Add(Footprint(center.x, center.y, 31.6f, 19.5f));
            }
            Strip(town.Find("Vạch ô đỗ"), strips);
            Strip(town.Find("Lối xe ra vào công trình"), strips);
        }

        private static Rect Footprint(float x, float z, float width, float depth) =>
            Rect.MinMaxRect(x - width * .5f - .005f, z - depth * .5f - .005f, x + width * .5f + .005f, z + depth * .5f + .005f);

        private static void Strip(Transform item, List<Rect> strips)
        {
            if (item == null) return;
            Mesh mesh = item.GetComponent<MeshFilter>().sharedMesh;
            var vertices = mesh.vertices;
            var old = mesh.triangles;
            var keep = new List<int>(old.Length);
            Vector2 Flat(int index) => new Vector2(vertices[index].x, vertices[index].z);
            for (int i = 0; i < old.Length; i += 3)
            {
                Vector2 a = Flat(old[i]), b = Flat(old[i + 1]), c = Flat(old[i + 2]);
                if (strips.Exists(r => r.Contains(a) && r.Contains(b) && r.Contains(c))) continue;
                keep.Add(old[i]); keep.Add(old[i + 1]); keep.Add(old[i + 2]);
            }
            if (old.Length == keep.Count) return;
            mesh.SetTriangles(keep, 0, true);
            EditorUtility.SetDirty(mesh);
        }

        private static Material Existing(string name) => AssetDatabase.LoadAssetAtPath<Material>(Materials + name + ".mat")
            ?? throw new InvalidOperationException("Missing scene material " + name);

        private static Material Finish(string name, Color color)
        {
            string path = Materials + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Standard")) { name = name, color = color };
            material.SetFloat("_Glossiness", .20f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static void Write(Geometry geometry, Transform parent, string name, string id, Material material, bool solid)
        {
            if (geometry.IsEmpty) return;
            Mesh mesh = SaveMesh(geometry.CreateMesh(name, true), Baked + id + ".asset");
            var item = new GameObject(name);
            item.transform.SetParent(parent, false);
            item.isStatic = true;
            item.AddComponent<MeshFilter>().sharedMesh = mesh;
            item.AddComponent<MeshRenderer>().sharedMaterial = material;
            if (solid) item.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        private static Mesh SaveMesh(Mesh updated, string path)
        {
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                AssetDatabase.CreateAsset(updated, path);
                return updated;
            }
            EditorUtility.CopySerialized(updated, mesh);
            Object.DestroyImmediate(updated);
            EditorUtility.SetDirty(mesh);
            return mesh;
        }
    }
}
