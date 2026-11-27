// Compile beside AuroraIslandPlan.cs in an editor test fixture. Run() only reads
// procedural values; it never opens Unity scenes or writes/bakes project assets.
using System;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraRoadbedCoverageRegression
    {
        public static string Run()
        {
            int checks = 0;
            foreach (bool vertical in new[] { false, true })
            foreach (int side in new[] { -1, 1 })
            {
                Vector2 a = vertical ? Point(side * 70f, 0f) : Point(0f, side * 70f);
                Vector2 b = vertical ? Point(side * 70f, 500f) : Point(500f, side * 70f);
                var route = new Route("Roadbed lookup coverage regression", Surface.Street,
                    new[] { a, b }, walkway: true, level: 100f);
                var bed = new Roadbed(new[] { route });
                foreach (float boundaryOffset in new[] { -.01f, .01f })
                {
                    float across = side * 112f + boundaryOffset;
                    Vector2 point = vertical ? Point(across, 250f) : Point(250f, across);
                    float distance = Mathf.Abs(across - side * 70f);
                    float weight = 1f - Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(route.Half + 23f, route.Half + 60f, distance));
                    float expected = Mathf.Lerp(NaturalHeight(point), 100f - .44f, weight);
                    float actual = bed.HeightAt(point);
                    if (Mathf.Abs(actual - expected) > .001f)
                        throw new InvalidOperationException($"Roadbed lookup lost its blend at {point}: {actual} != {expected}.");
                    checks++;
                }
            }

            // This border is 43m north of the existing town road at Z=405.
            // Its sidewalk used to stop registering candidates before cell Z=4.
            var townBed = new Roadbed(Routes());
            float before = townBed.HeightAt(Point(2500f, 447.99f));
            float after = townBed.HeightAt(Point(2500f, 448.01f));
            if (Mathf.Abs(after - before) > .01f)
                throw new InvalidOperationException($"Town terrain jumps at the roadbed cell border: {before} -> {after}.");
            checks++;
            return $"PASS: {checks} roadbed lookup checks across positive/negative X/Z cell borders and the existing town verge.";
        }
    }
}
