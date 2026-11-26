using UnityEngine;

namespace TeslaRoadster.UI
{
    public sealed class AuroraTrafficSignal : MonoBehaviour
    {
        [SerializeField] private Renderer housing;
        [SerializeField] private int[] slots;
        [SerializeField] private Material[] lit;
        [SerializeField] private Material dark;
        [SerializeField] private bool avenue;
        [SerializeField] private float offset;
        private Material[] materials;
        private int previous = -1;

        public void Configure(Renderer target, int[] lensSlots, Material[] colours, Material unlit,
            bool onAvenue, float junctionOffset)
        {
            housing = target;
            slots = lensSlots;
            lit = colours;
            dark = unlit;
            avenue = onAvenue;
            offset = junctionOffset;
            Apply(0f);
        }

        private void Update() => Apply(Time.timeSinceLevelLoad);

        // Both axes use the same clock, with a two-second all-red clearance after each amber.
        public static int ColourAt(bool onAvenue, float junctionOffset, float seconds)
        {
            float phase = Mathf.Repeat(seconds + junctionOffset, 40f);
            return onAvenue ? (phase < 20f ? 2 : phase < 23f ? 1 : 0)
                            : (phase < 25f ? 0 : phase < 35f ? 2 : phase < 38f ? 1 : 0);
        }

        public void Apply(float seconds)
        {
            int colour = ColourAt(avenue, offset, seconds);
            if (previous == colour) return;
            materials ??= housing.sharedMaterials;
            for (int i = 0; i < slots.Length; i++)
                materials[slots[i]] = i == colour ? lit[i] : dark;
            housing.sharedMaterials = materials;
            previous = colour;
        }
    }
}
