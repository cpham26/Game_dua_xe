using System;
using UnityEngine;
using static TeslaRoadster.EditorTools.AuroraIslandPlan;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraPassJunctionRegression
    {
        public static string Run()
        {
            var routes = Routes();
            var legacy = Routes(levelPassJunctions: false);
            Route trunk = routes[0], dirt = routes[3];
            int joins = 0;
            foreach (var connection in trunk.Connections)
            {
                if (!ReferenceEquals(connection.other, dirt)) continue;
                float level = trunk.At(connection.station, out _).y;
                float passLevel = dirt.At(connection.otherStation, out _).y;
                if (Mathf.Abs(passLevel - level - .026f) > .001f)
                    throw new InvalidOperationException("Pass endpoint no longer matches final trunk height.");
                foreach (float offset in new[] { -6f, 0f, 6f })
                {
                    if (Mathf.Abs(trunk.At(connection.station + offset, out _).y - level) > .001f ||
                        Mathf.Abs(dirt.At(connection.otherStation + offset, out _).y - passLevel) > .001f)
                        throw new InvalidOperationException("Pass junction crossing footprint is not level.");
                }
                joins++;
            }
            if (joins != 2) throw new InvalidOperationException("Expected both trunk/pass junctions.");
            foreach (Route route in routes)
            {
                float limit = route.Kind == Surface.Dirt ? .1051f : .0831f;
                for (int i = 1; i < route.Positions.Length; i++)
                    if (Mathf.Abs(route.Positions[i].y - route.Positions[i - 1].y) >
                        limit * (route.Stations[i] - route.Stations[i - 1]))
                        throw new InvalidOperationException("Repair exceeded road grade: " + route.Name);
            }
            foreach (var connection in trunk.Connections)
            {
                if (ReferenceEquals(connection.other, dirt)) continue;
                if (Mathf.Abs(trunk.At(connection.station, out _).y - legacy[0].At(connection.station, out _).y) > .001f)
                    throw new InvalidOperationException("An unrelated trunk junction moved.");
            }
            if (Mathf.Abs(trunk.Positions[0].y - legacy[0].Positions[0].y) > .001f ||
                Mathf.Abs(trunk.Positions[trunk.Positions.Length - 1].y - legacy[0].Positions[legacy[0].Positions.Length - 1].y) > .001f)
                throw new InvalidOperationException("A coastal trunk endpoint moved.");
            return "PASS: both pass/trunk junctions match final grades, have level crossing footprints, retain road grade limits and preserve unrelated trunk junctions/coastal endpoints.";
        }
    }
}
