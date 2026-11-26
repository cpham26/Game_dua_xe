using UnityEngine;

namespace TeslaRoadster.Vehicle
{
    internal static class AuroraDriverRoster
    {
        private const string PreferenceKey = "Aurora.DriverProfile";

        internal readonly struct Driver
        {
            public readonly string Model, Name, Specialty, Description;
            public readonly Color Accent;
            public readonly float SeatedScale;

            public Driver(string model, string name, string specialty, string description, Color accent, float seatedScale)
            {
                Model = model;
                Name = name;
                Specialty = specialty;
                Description = description;
                Accent = accent;
                SeatedScale = seatedScale;
            }
        }

        public static readonly Driver[] Drivers =
        {
            new Driver("Driver_Minh", "Minh", "Phố ven vịnh",
                "Quen từng giao lộ của Aurora.", new Color(.39f, .77f, .95f), .84f),
            new Driver("Driver_Linh", "Linh", "Đèo Rừng Thông",
                "Thích những khúc cua trên đường sỏi.", new Color(1f, .63f, .42f), .88f),
            new Driver("Driver_Khai", "Khải", "Trường đua GP",
                "Tỉ mỉ với từng điểm phanh.", new Color(.53f, .88f, .59f), .79f)
        };

        public static int Selected => Mathf.Clamp(PlayerPrefs.GetInt(PreferenceKey), 0, Drivers.Length - 1);

        public static GameObject LoadModel(int index) =>
            Resources.Load<GameObject>("AuroraDrivers/" + Drivers[index].Model);

        public static void Remember(int index)
        {
            PlayerPrefs.SetInt(PreferenceKey, index);
            PlayerPrefs.Save();
        }
    }
}
