using System;

namespace TeslaRoadster.Vehicle
{
    public static class RoadsterTireDynamics
    {
        public const float Wheelbase = 2.731f;
        public const float Track = 1.620f;
        public const float Gravity = 9.81f;
        private const float Deg = (float)(180.0 / Math.PI);

        public struct SteeringAngles
        {
            public float FrontLeft;
            public float FrontRight;
            public float RearLeft;
            public float RearRight;
        }

        private static float Clamp(float value, float low, float high)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) value = 0f;
            return Math.Max(low, Math.Min(high, value));
        }

        public static SteeringAngles Steering(float input, float speedKmh, float sensitivity, float friction = 1.38f,
            float maxAngle = 36f, float lateralLimitG = 1.35f, float frontStiffness = 13.0f, float rearStiffness = 15.8f,
            float downforceCl = 1.45f, float wheelbase = Wheelbase, float track = Track, float massKg = 1680f,
            float rearSteerScale = 1f)
        {
            input = Clamp(input, -1f, 1f);
            float speed = Clamp(Math.Abs(speedKmh) / 3.6f, 0f, 200f);
            float sens = Clamp(sensitivity, .30f, 1.80f);
            float wheelBaseM = Clamp(wheelbase, 1.2f, 6f);
            float trackM = Clamp(track, .8f, 4f);
            float mass = Clamp(massKg, 100f, 12000f);
            float rearScale = Clamp(rearSteerScale, 0f, 1.2f);
            float normalized = Math.Sign(input) * (.68f * Math.Abs(input) + .32f * input * input);
            float ratio = .12f * (sens - 1f) + 1f;
            float cl = Clamp(downforceCl, 0.2f, 2.5f);
            float aero = Math.Min(28000f, .5f * 1.225f * cl * 2.15f * speed * speed);
            float loadRatio = 1f + aero / (mass * Gravity);
            float budget = Math.Min(Clamp(lateralLimitG, .3f, 1.6f), Clamp(friction, .1f, 3f) * .97f) * Gravity * loadRatio;
            float understeer = Math.Max(0f, 1f / Clamp(frontStiffness, 3f, 25f) - 1f / Clamp(rearStiffness, 3f, 25f));
            // Active 4WS: counter-phase (-10%) below 45 km/h for city agility, zero by 80 km/h,
            // then smooth same-phase (+14%) above 80 km/h to suppress high-speed sideslip and fishtailing.
            // Scaled by rearSteerScale so off-road vehicles retain modest maneuverability without hypercar 4WS feel.
            float absoluteSpeedKmh = speed * 3.6f;
            float rearRatio = (absoluteSpeedKmh <= 80f
                ? -.10f * (1f - Clamp((absoluteSpeedKmh - 45f) / 35f, 0f, 1f))
                : .14f * Clamp((absoluteSpeedKmh - 80f) / 160f, 0f, 1f)) * rearScale;
            float kinematicDeg = (float)Math.Atan(wheelBaseM * budget / Math.Max(speed * speed, 1f)) * Deg;
            // Optimal slip-angle allowance above Ackermann so high-speed turns bite crisply right near peak tire grip without over-saturating.
            float tireSlipAllowanceDeg = 6.2f / (1f + speed * 0.017f);
            float gripAngle = (kinematicDeg + tireSlipAllowanceDeg
                + budget / (Gravity * loadRatio) * understeer * Deg) / (1f - rearRatio);
            float rackLimit = Math.Min(Clamp(maxAngle, 15f, 45f), gripAngle);
            float front = Clamp(normalized * ratio, -1f, 1f) * rackLimit;
            float rear = front * rearRatio;
            float frontTan = (float)Math.Tan(front / Deg), rearTan = (float)Math.Tan(rear / Deg);
            float curvature = (frontTan - rearTan) / wheelBaseM;
            float left = Math.Max(.3f, 1f + curvature * trackM * .5f);
            float right = Math.Max(.3f, 1f - curvature * trackM * .5f);
            return new SteeringAngles
            {
                FrontLeft = (float)Math.Atan(frontTan / left) * Deg,
                FrontRight = (float)Math.Atan(frontTan / right) * Deg,
                RearLeft = (float)Math.Atan(rearTan / left) * Deg,
                RearRight = (float)Math.Atan(rearTan / right) * Deg,
            };
        }
    }
}
