// Standalone steering regression: compile this file with RoadsterTireDynamics.cs.
// No Unity process, scene, generated assets, or test-package dependency is required.
using System;
using TeslaRoadster.Vehicle;

internal static class AuroraVehicleAuditRegression
{
    private static int checks;
    private static int failures;

    public static int Main()
    {
        float[] speeds = { 0f, 20f, 45f, 60f, 80f, 100f, 160f, 300f, 720f };
        foreach (float speed in speeds)
        {
            foreach (float input in new[] { .2f, .6f, 1f })
            {
                var positive = RoadsterTireDynamics.Steering(input, speed, 1f);
                var negative = RoadsterTireDynamics.Steering(-input, speed, 1f);
                var reverse = RoadsterTireDynamics.Steering(input, -speed, 1f);
                Check(Same(positive, reverse), "Speed sign preserves steering geometry at " + speed + " km/h, input=" + input);
                Check(Near(positive.FrontLeft, -negative.FrontRight) &&
                      Near(positive.FrontRight, -negative.FrontLeft) &&
                      Near(positive.RearLeft, -negative.RearRight) &&
                      Near(positive.RearRight, -negative.RearLeft),
                    "Left/right Ackermann mirror at " + speed + " km/h, input=" + input);
                Check(positive.FrontRight >= positive.FrontLeft && Finite(positive),
                    "Inside wheel has the tighter finite angle at " + speed + " km/h, input=" + input);
            }
            var straight = RoadsterTireDynamics.Steering(0f, speed, 1f);
            Check(Same(straight, default), "Neutral input is straight at " + speed + " km/h");
        }

        var lowSpeed = RoadsterTireDynamics.Steering(.6f, 20f, 1f);
        var highSpeed = RoadsterTireDynamics.Steering(.6f, 160f, 1f);
        Check(lowSpeed.RearRight < 0f && highSpeed.RearRight > 0f,
            "Rear steering transitions from counter-phase to same-phase with speed");
        Check(highSpeed.FrontRight < lowSpeed.FrontRight, "High-speed steering stays below low-speed lock");

        foreach (float invalid in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity })
        {
            Check(Finite(RoadsterTireDynamics.Steering(invalid, invalid, invalid, invalid, invalid,
                invalid, invalid, invalid, invalid, invalid, invalid, invalid)),
                "Invalid external inputs never produce nonfinite wheel angles: " + invalid);
        }

        var narrow = RoadsterTireDynamics.Steering(.8f, 30f, 1f, track: 1.6f);
        var wide = RoadsterTireDynamics.Steering(.8f, 30f, 1f, track: 2.5f);
        Check(wide.FrontRight - wide.FrontLeft > narrow.FrontRight - narrow.FrontLeft,
            "Existing per-model track width affects the Ackermann split");

        Console.WriteLine("Vehicle steering regression: " + checks + " checks, " + failures + " failures");
        return failures == 0 ? 0 : 1;
    }

    private static bool Same(RoadsterTireDynamics.SteeringAngles a, RoadsterTireDynamics.SteeringAngles b) =>
        Near(a.FrontLeft, b.FrontLeft) && Near(a.FrontRight, b.FrontRight) &&
        Near(a.RearLeft, b.RearLeft) && Near(a.RearRight, b.RearRight);

    private static bool Near(float a, float b) => Math.Abs(a - b) < .0001f;

    private static bool Finite(RoadsterTireDynamics.SteeringAngles angles) =>
        IsFinite(angles.FrontLeft) && IsFinite(angles.FrontRight) &&
        IsFinite(angles.RearLeft) && IsFinite(angles.RearRight);

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static void Check(bool success, string label)
    {
        checks++;
        if (success) return;
        failures++;
        Console.WriteLine("FAIL: " + label);
    }
}
