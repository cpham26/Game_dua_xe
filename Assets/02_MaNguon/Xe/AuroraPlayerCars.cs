using UnityEngine;

namespace TeslaRoadster.Vehicle
{
    internal enum AuroraAccessPoint { Driver, FrontPassenger, RearLeft, RearRight, Cargo }
    internal enum AuroraCargoKind { None, FrontTrunk, RearTrunk, PickupTailgate }

    internal sealed class AuroraPlayerCar
    {
        internal readonly string Asset, Name, ShortName, Specialty, Description;
        internal readonly int DefaultColor;
        internal readonly float Mass, TopSpeed, Torque, Drag, DirtGrip, Suspension, RideLift, WheelWidth;
        internal readonly float Track, FrontAxle, RearAxle, FrontRadius, RearRadius;
        internal readonly Vector3 Size, ChassisSize, ChassisCenter, BumperCamera;
        internal readonly Vector3 CabinPosition, EyeAdjustment;
        internal readonly float CockpitPitch;
        internal bool OffRoad => RideLift > 0f;
        internal int SeatCount => Asset == "Jeep" ? 4 : 2;
        internal AuroraCargoKind Cargo => Asset switch
        {
            "Apex" or "Thrust" => AuroraCargoKind.FrontTrunk,
            "Jeep" => AuroraCargoKind.RearTrunk,
            "Monster" => AuroraCargoKind.PickupTailgate,
            _ => AuroraCargoKind.None
        };

        internal Vector3 SeatOffset(AuroraAccessPoint seat)
        {
            bool right = seat == AuroraAccessPoint.FrontPassenger || seat == AuroraAccessPoint.RearRight;
            bool rear = seat == AuroraAccessPoint.RearLeft || seat == AuroraAccessPoint.RearRight;
            return new Vector3(right ? .72f : 0f, rear ? .035f : 0f, rear ? -1.02f : 0f);
        }

        internal Vector3 PassengerEyeOffset(AuroraAccessPoint seat) => SeatOffset(seat) +
            (seat == AuroraAccessPoint.FrontPassenger ? new Vector3(0f, .025f, .18f) : Vector3.zero);

        internal float DoorStation(AuroraAccessPoint seat) => (int)seat >= (int)AuroraAccessPoint.RearLeft ? -1.08f :
            Asset == "Buggy" ? -.19f : OffRoad ? -.04f : .12f;

        internal string AccessName(AuroraAccessPoint access) => access switch
        {
            AuroraAccessPoint.Driver => "ghế lái",
            AuroraAccessPoint.FrontPassenger => "ghế phụ",
            AuroraAccessPoint.RearLeft => "ghế sau trái",
            AuroraAccessPoint.RearRight => "ghế sau phải",
            _ => Cargo == AuroraCargoKind.FrontTrunk ? "cốp trước" :
                Cargo == AuroraCargoKind.PickupTailgate ? "bửng thùng" : "cốp sau"
        };

        internal AuroraPlayerCar(string asset, string name, string shortName, string specialty, string description,
            int defaultColor, float mass, float topSpeed, float torque, float drag, float dirtGrip,
            float suspension, float rideLift, float wheelWidth, float track, float frontAxle, float rearAxle,
            float frontRadius, float rearRadius, Vector3 size, Vector3 chassisSize, float chassisHeight, Vector3 bumperCamera,
            Vector3 cabinPosition = default, Vector3 eyeAdjustment = default, float cockpitPitch = -5f)
        {
            Asset = asset; Name = name; ShortName = shortName; Specialty = specialty; Description = description;
            DefaultColor = defaultColor; Mass = mass; TopSpeed = topSpeed; Torque = torque; Drag = drag;
            DirtGrip = dirtGrip; Suspension = suspension; RideLift = rideLift; WheelWidth = wheelWidth;
            Track = track; FrontAxle = frontAxle; RearAxle = rearAxle; FrontRadius = frontRadius; RearRadius = rearRadius;
            Size = size; ChassisSize = chassisSize; ChassisCenter = new Vector3(0f, chassisHeight, 0f);
            BumperCamera = bumperCamera;
            CabinPosition = cabinPosition;
            EyeAdjustment = eyeAdjustment;
            CockpitPitch = cockpitPitch;
        }

        internal Vector3 WheelPosition(int index)
        {
            bool front = index < 2;
            float halfTrack = OffRoad ? Track : Track + (front ? 0f : .01f);
            return new Vector3(index % 2 == 0 ? -halfTrack : halfTrack,
                (front ? FrontRadius : RearRadius) + .001f, front ? FrontAxle : RearAxle);
        }

        // Per-vehicle-class realism tuning (tires, aerodynamics, 4WS, cockpit glass & VFX alignment)
        internal float TireForwardPeak => Asset switch
        {
            "Jeep" => 1.24f,
            "Buggy" => 1.30f,
            "Monster" => 1.18f,
            _ => 1.42f
        };

        internal float TireForwardAsymptote => OffRoad ? 0.86f : 0.78f;

        // Slip tolerance under power; rally/large off-road tires retain some useful
        // wheelspin on loose surfaces instead of being clamped like a road hypercar.
        internal float TractionSlipTarget => Asset switch
        {
            "Jeep" => .24f,
            "Buggy" => .30f,
            "Monster" => .26f,
            _ => .18f
        };

        internal float TireSidewaysPeak => Asset switch
        {
            "Jeep" => 1.06f,
            "Buggy" => 1.12f,
            "Monster" => 1.00f,
            _ => 1.20f
        };

        internal float TireSidewaysAsymptote => OffRoad ? 0.88f : 0.84f;

        internal float RearSteerScale => Asset switch
        {
            "Jeep" => 0.25f,
            "Buggy" => 0.35f,
            "Monster" => 0.40f,
            _ => 1.0f
        };

        internal float LateralLimitG => Asset switch
        {
            "Jeep" => 0.88f,
            "Buggy" => 0.96f,
            "Monster" => 0.78f,
            _ => 1.35f
        };

        internal float BaseDownforceCl => Asset switch
        {
            "Thrust" => 1.55f,
            "Apex" => 1.32f,
            _ => 0.35f
        };

        // Physical anti-roll bar spring rate (N/m of left-right hub travel difference; ~16-21% of wheel spring rate)
        internal float AntiRollStiffness => Asset switch
        {
            "Monster" => 13500f,
            "Jeep" => 10500f,
            "Buggy" => 4500f,
            _ => 11500f
        };

        // Level, dry-road service-brake targets. See Tools/Braking-Calibration.md for
        // instrumented reference stops and the distance -> deceleration conversion.
        internal float DryBrakeDistance100Kmh => Asset switch
        {
            "Thrust" => 32f,
            "Monster" => 49f,
            "Jeep" => 44f,
            "Buggy" => 39f,
            _ => 33f
        };

        internal float DryBrakeMaxG => (100f / 3.6f) * (100f / 3.6f) /
            (2f * DryBrakeDistance100Kmh * RoadsterTireDynamics.Gravity);

        internal float DirtBrakeMaxG => Asset switch
        {
            "Monster" => 0.68f,
            "Jeep" => 0.72f,
            "Buggy" => 0.78f,
            _ => 0.62f
        };

        internal float SpeedoMaxKmh => Asset switch
        {
            "Thrust" => 420f,
            "Apex" => 360f,
            "Buggy" => 260f,
            "Jeep" => 240f,
            "Monster" => 220f,
            _ => 360f
        };

        internal Vector4 CabinBoxCenter => Asset switch
        {
            "Jeep" => new Vector4(0f, 1.32f, -0.35f, 0f),
            "Buggy" => new Vector4(0f, 1.08f, -0.24f, 0f),
            "Monster" => new Vector4(0f, 1.98f, -0.18f, 0f),
            _ => new Vector4(0f, 0.74f, -0.22f, 0f)
        };

        internal Vector4 CabinBoxHalf => Asset switch
        {
            "Jeep" => new Vector4(0.86f, 0.56f, 1.50f, 0f),
            "Buggy" => new Vector4(0.76f, 0.48f, 1.25f, 0f),
            "Monster" => new Vector4(0.98f, 0.60f, 1.55f, 0f),
            _ => new Vector4(0.82f, 0.42f, 1.34f, 0f)
        };

        internal Vector3 NitroNozzleLocal => Asset switch
        {
            "Jeep" => new Vector3(0.42f, 0.54f, -2.26f),
            "Buggy" => new Vector3(0.32f, 0.56f, -2.06f),
            "Monster" => new Vector3(0.58f, 1.02f, -2.68f),
            "Thrust" => new Vector3(0.38f, 0.29f, -2.28f),
            _ => new Vector3(0.36f, 0.27f, -2.18f)
        };

        internal float ProbeLocalY => OffRoad ? Size.y * 0.62f + 0.35f : 1.35f;
        internal float ProbeNearClip => OffRoad ? Mathf.Max(2.65f, Size.z * 0.54f) : 2.65f;
    }

    internal static class AuroraPlayerCars
    {
        internal const string ResourcePath = "AuroraPlayerCars/";
        internal static readonly string[] PartNames = { "Body", "Glass", "Carbon", "Headlight", "Taillight" };

        internal static readonly AuroraPlayerCar[] All =
        {
            new AuroraPlayerCar("Apex", "Roadster Apex", "Apex", "Thể thao đường phố", "Thân thấp, phản hồi lái nhanh.",
                4, 1680f, 80f, 2180f, .26f, .72f, .20f, 0f, 1f, .805f, 1.253f, -1.478f, .334f, .349f,
                new Vector3(2.14f, 1.21f, 4.60f), new Vector3(1.95f, .45f, 4.5f), .55f, new Vector3(0f, .86f, 2.02f)),
            new AuroraPlayerCar("Thrust", "Roadster Thrust", "Thrust", "Tốc độ cao", "Cánh gió chủ động, tốc độ tối đa cao nhất.",
                0, 1680f, 85f, 2400f, .24f, .72f, .20f, 0f, 1f, .805f, 1.253f, -1.478f, .334f, .349f,
                new Vector3(2.16f, 1.28f, 4.75f), new Vector3(1.95f, .45f, 4.5f), .55f, new Vector3(0f, .86f, 2.02f)),
            new AuroraPlayerCar("Jeep", "Jeep Ridge", "Jeep", "Địa hình", "Gầm cao và bám tốt trên đường đất.",
                6, 1930f, 56f, 2640f, .48f, .94f, .29f, .27f, 1.23f, .90f, 1.27f, -1.33f, .488f, .488f,
                new Vector3(2.23f, 1.96f, 4.64f), new Vector3(1.80f, 1.16f, 4.23f), 1.10f, new Vector3(0f, 1.34f, 2.30f),
                new Vector3(0f, .52f, -.05f), new Vector3(0f, .07f, .10f), -11f),
            new AuroraPlayerCar("Buggy", "Buggy Dune", "Buggy", "Rally", "Khung nhẹ, treo dài và linh hoạt trên sỏi.",
                8, 940f, 62f, 1560f, .37f, 1.03f, .32f, .18f, 1.16f, 1.00f, 1.34f, -1.34f, .475f, .475f,
                new Vector3(2.37f, 1.74f, 4.14f), new Vector3(1.40f, .68f, 3.94f), .80f, new Vector3(0f, 1.07f, 2.10f),
                new Vector3(0f, .29f, -.045f), new Vector3(0f, .065f, .11f), -10f),
            new AuroraPlayerCar("Monster", "Monster Truck", "Monster", "Địa hình nặng", "Lốp cỡ lớn, lực kéo mạnh và nhiều khoảng sáng gầm.",
                7, 3350f, 49f, 7200f, .78f, .97f, .43f, .87f, 2.56f, 1.26f, 1.57f, -1.62f, .79f, .79f,
                new Vector3(3.25f, 2.75f, 5.52f), new Vector3(2.15f, 1.37f, 5.17f), 1.62f, new Vector3(0f, 1.94f, 2.94f),
                new Vector3(0f, 1.12f, -.05f), new Vector3(0f, .085f, .12f), -12f),
        };

        internal static AuroraPlayerCar Get(int index) => All[Mathf.Clamp(index, 0, All.Length - 1)];

        internal static Mesh LoadPart(string name)
        {
            GameObject asset = Resources.Load<GameObject>(ResourcePath + name);
            return asset != null ? asset.GetComponentInChildren<MeshFilter>()?.sharedMesh : null;
        }
    }
}
