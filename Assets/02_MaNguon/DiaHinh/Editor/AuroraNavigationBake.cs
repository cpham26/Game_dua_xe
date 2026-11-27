using System;
using System.Collections.Generic;
using System.IO;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraNavigationBake
    {
        internal const string Output = "Assets/09_HinhAnh/Resources/AuroraMap";
        private const int MapWidth = 1792;
        private const int MapHeight = 2688;

        public static void RunBatch()
        {
            try
            {
                Build(Routes());
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        [MenuItem("Tools/Aurora Island/Bake 2D navigation")]
        private static void BuildFromMenu() => Build(Routes());

        internal static void ConfigureAirportPhoto() => ConfigureTexture("Airport", 512, true);

        internal static void Build(List<Route> roads)
        {
            Directory.CreateDirectory(Output);
            var nodes = new List<Vector2>();
            var nodeIds = new Dictionary<Vector2Int, int>();
            var edges = new HashSet<(int a, int b)>();
            var samples = new Dictionary<Route, SortedSet<float>>();
            foreach (Route road in roads) samples.Add(road, new SortedSet<float>(road.Stations));
            foreach (Route road in roads)
            foreach (var connection in road.Connections)
            {
                samples[road].Add(connection.station);
                samples[connection.other].Add(connection.otherStation);
            }

            Rect bounds = AuroraNavigationMap.AtlasBounds;
            var pixels = new Color32[MapWidth * MapHeight];
            for (int y = 0; y < MapHeight; y++)
            for (int x = 0; x < MapWidth; x++)
                pixels[y * MapWidth + x] = LandColor(new Vector2(
                    bounds.xMin + (x + .5f) * bounds.width / MapWidth,
                    bounds.yMin + (y + .5f) * bounds.height / MapHeight));

            var segments = new List<(Vector2 a, Vector2 b, Surface kind)>();
            foreach (Route road in roads)
            {
                Vector2 first = Flat(road.Positions[0]);
                Vector2 last = Flat(road.Positions[road.Positions.Length - 1]);
                Vector2 previous = RoadEnd(road, first);
                foreach (float station in samples[road])
                {
                    Vector2 point = Flat(road.At(station, out _));
                    AddSegment(previous, point, road.Kind);
                    previous = point;
                }
                AddSegment(previous, RoadEnd(road, last), road.Kind);
                foreach (var connection in road.Connections)
                    AddSegment(Flat(road.At(connection.station, out _)),
                        Flat(connection.other.At(connection.otherStation, out _)), road.Kind);
            }

            Route airportAccess = roads.Find(road => road.Name == AirportRoadName);
            if (airportAccess != null)
            {
                Vector2 curb = new Vector2(AirportX + 396f, AirportZ);
                Vector2 parking = new Vector2(AirportX + 426f, AirportZ);
                AddSegment(Flat(airportAccess.Positions[airportAccess.Positions.Length - 1]), parking, Surface.District);
                AddSegment(parking, curb, Surface.District);
                foreach (int side in new[] { -1, 1 })
                {
                    AddSegment(parking, parking + Vector2.up * (90f * side), Surface.District);
                    AddSegment(curb, curb + Vector2.up * (92f * side), Surface.District);
                }
                PaintRoad(pixels, bounds, new Vector2(AirportX, AirportZ - 1100f),
                    new Vector2(AirportX, AirportZ + 1100f), 45f, new Color32(147, 169, 181, 255));
                PaintRoad(pixels, bounds, new Vector2(AirportX + 150f, AirportZ - 1030f),
                    new Vector2(AirportX + 150f, AirportZ + 1030f), 23f, new Color32(96, 121, 132, 255));
                foreach (float offset in new[] { -900f, -300f, 300f, 900f })
                    PaintRoad(pixels, bounds, new Vector2(AirportX, AirportZ + offset),
                        new Vector2(AirportX + 150f, AirportZ + offset), 23f, new Color32(96, 121, 132, 255));
                PaintRoad(pixels, bounds, new Vector2(AirportX + 257f, AirportZ - 155f),
                    new Vector2(AirportX + 257f, AirportZ + 155f), 148f, new Color32(71, 97, 107, 255));
            }

            foreach (var segment in segments)
                PaintRoad(pixels, bounds, segment.a, segment.b, Stroke(segment.kind) + 11f, new Color32(11, 27, 35, 255));
            foreach (var segment in segments)
                PaintRoad(pixels, bounds, segment.a, segment.b, Stroke(segment.kind), RoadColor(segment.kind));

            using (var writer = new BinaryWriter(File.Create(Output + "/Roads.bytes")))
            {
                writer.Write(AuroraNavigationMap.GraphVersion);
                writer.Write(nodes.Count);
                foreach (Vector2 node in nodes)
                {
                    writer.Write(node.x);
                    writer.Write(node.y);
                }
                writer.Write(edges.Count);
                foreach (var edge in edges)
                {
                    writer.Write(edge.a);
                    writer.Write(edge.b);
                }
            }

            var atlas = new Texture2D(MapWidth, MapHeight, TextureFormat.RGB24, false);
            atlas.SetPixels32(pixels);
            atlas.Apply(false);
            File.WriteAllBytes(Output + "/Atlas.png", atlas.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(atlas);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigureTexture("Atlas", 4096, false);
            foreach (string name in new[] { "Overview", "Town", "Pass", "Circuit", "Harbour", "Stadium", "Airport" })
                ConfigureTexture(name, 512, true);
            Debug.Log($"Aurora 2D navigation: {nodes.Count} nodes, {edges.Count} road segments.");

            int Node(Vector2 position)
            {
                var key = new Vector2Int(Mathf.RoundToInt(position.x * 20f), Mathf.RoundToInt(position.y * 20f));
                if (nodeIds.TryGetValue(key, out int existing)) return existing;
                int id = nodes.Count;
                nodes.Add(position);
                nodeIds.Add(key, id);
                return id;
            }

            void AddSegment(Vector2 a, Vector2 b, Surface kind)
            {
                if ((b - a).sqrMagnitude <= .0001f) return;
                int ai = Node(a), bi = Node(b);
                if (ai == bi || !edges.Add((Mathf.Min(ai, bi), Mathf.Max(ai, bi)))) return;
                segments.Add((a, b, kind));
            }
        }

        private static Vector2 Flat(Vector3 p) => new Vector2(p.x, p.z);

        private static Vector2 RoadEnd(Route road, Vector2 point)
        {
            // The road meshes stop at curb lines. Join their centerlines inside each paved intersection.
            if (road.Walkway)
                return Mathf.Abs(road.Positions[0].x - road.Positions[1].x) > .1f
                    ? new Vector2(Nearest(StreetsX, point.x), point.y)
                    : new Vector2(point.x, Nearest(StreetsZ, point.y));
            if (Mathf.Abs(point.y - StreetsZ[2]) < .1f &&
                (Mathf.Abs(point.x - StreetsX[0]) < HalfWidth(NorthSouth(0)) + 2f ||
                 Mathf.Abs(point.x - StreetsX[5]) < HalfWidth(NorthSouth(5)) + 2f))
                return new Vector2(Nearest(StreetsX, point.x), StreetsZ[2]);
            return point;
        }

        private static float Nearest(float[] values, float position)
        {
            float best = values[0];
            foreach (float value in values)
                if (Mathf.Abs(position - value) < Mathf.Abs(position - best)) best = value;
            return best;
        }

        private static Color32 LandColor(Vector2 p)
        {
            float shore = Coast(p);
            if (shore < 0f)
            {
                if (shore > -.003f) return new Color32(67, 114, 120, 255);
                if (shore > -.030f) return new Color32(29, 69, 82, 255);
                if (shore > -.080f) return new Color32(23, 54, 69, 255);
                return new Color32(16, 38, 53, 255);
            }
            if (shore < .008f) return new Color32(83, 121, 118, 255);
            if (AirportClearing(p) && Mathf.Abs(p.y - AirportZ) <= 1195f)
                return new Color32(54, 77, 72, 255);

            if (p.x > -3330f && p.x < -2515f && p.y > -225f && p.y < 292f)
            {
                Vector2 stadium = p - WestStadium;
                float bowl = new Vector2(stadium.x / 105f, stadium.y / 81f).sqrMagnitude;
                if (bowl < 1f)
                    return bowl < .38f ? new Color32(69, 109, 90, 255) : new Color32(136, 167, 168, 255);
                if (Mathf.Abs(p.y - 144f) < 41f &&
                    (Mathf.Abs(p.x + 3076f) < 55f || Mathf.Abs(p.x + 2722f) < 53f))
                    return new Color32(105, 136, 145, 255);
                if (Mathf.Abs(p.y - WestHomesZ) is > 20f and < 43f && p.x is > -3050f and < -2770f)
                    return Mathf.Repeat(p.x + 3039f, 39f) < 15f ? new Color32(109, 117, 119, 255) : new Color32(54, 77, 76, 255);
                return p.y > 52f ? new Color32(48, 75, 80, 255) : new Color32(44, 70, 68, 255);
            }

            if (p.x > StreetsX[0] - 130f && p.x < StreetsX[5] + 145f &&
                p.y > StreetsZ[0] - 125f && p.y < StreetsZ[4] + 130f)
            {
                float fromX = Mathf.Abs(p.x - Nearest(StreetsX, p.x));
                float fromZ = Mathf.Abs(p.y - Nearest(StreetsZ, p.y));
                if (fromX > 34f && fromZ > 34f)
                {
                    bool park = (p.x > 2015f && p.x < 2300f && p.y > -450f && p.y < -244f) ||
                        (p.x > 3120f && p.y > 150f && p.y < 370f);
                    if (park) return new Color32(44, 83, 74, 255);
                    return new Color32(66, 83, 89, 255);
                }
                return new Color32(48, 64, 74, 255);
            }

            float elevation = NaturalHeight(p);
            float level = Mathf.Floor(elevation / 65f) / 7f;
            Color32 land = Color.Lerp(new Color32(34, 63, 62, 255), new Color32(94, 122, 108, 255), level);
            if (elevation > 67f && Mathf.Repeat(elevation, 65f) < 2.8f)
                return Color.Lerp((Color)land, new Color32(125, 155, 134, 255), .22f);
            return land;
        }

        private static float Stroke(Surface kind)
        {
            if (IsBoulevard(kind)) return 29f;
            return kind switch
            {
                Surface.Pit => 10f,
                Surface.Track => 26f,
                Surface.Dirt => 22f,
                _ => 29f,
            };
        }

        private static Color32 RoadColor(Surface kind)
        {
            if (IsBoulevard(kind)) return new Color32(186, 211, 211, 255);
            return kind switch
            {
                Surface.Pit => new Color32(135, 159, 166, 255),
                Surface.Dirt => new Color32(195, 152, 117, 255),
                Surface.Track => new Color32(163, 162, 197, 255),
                _ => new Color32(186, 211, 211, 255),
            };
        }

        private static void PaintRoad(Color32[] pixels, Rect bounds, Vector2 a, Vector2 b, float width, Color32 color)
        {
            Vector2 ToPixel(Vector2 point) => new Vector2((point.x - bounds.xMin) * MapWidth / bounds.width,
                (point.y - bounds.yMin) * MapHeight / bounds.height);
            Vector2 start = ToPixel(a), end = ToPixel(b);
            Vector2 direction = end - start;
            float radius = width * .5f * MapWidth / bounds.width;
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.x, end.x) - radius - 1f));
            int maxX = Mathf.Min(MapWidth - 1, Mathf.CeilToInt(Mathf.Max(start.x, end.x) + radius));
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.y, end.y) - radius - 1f));
            int maxY = Mathf.Min(MapHeight - 1, Mathf.CeilToInt(Mathf.Max(start.y, end.y) + radius));
            float inverseLength = 1f / direction.sqrMagnitude;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                Vector2 offset = new Vector2(x + .5f, y + .5f) - start;
                float t = Mathf.Clamp01(Vector2.Dot(offset, direction) * inverseLength);
                float coverage = Mathf.Clamp01(radius + .45f - (offset - t * direction).magnitude);
                if (coverage > 0f) pixels[y * MapWidth + x] = Color32.Lerp(pixels[y * MapWidth + x], color, coverage);
            }
        }

        private static void ConfigureTexture(string name, int size, bool compress)
        {
            if (AssetImporter.GetAtPath(Output + "/" + name + ".png") is not TextureImporter importer) return;
            importer.maxTextureSize = size;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.textureCompression = compress ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
    }
}
