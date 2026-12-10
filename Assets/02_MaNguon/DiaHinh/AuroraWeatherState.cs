using UnityEngine;
using WeatherMode = TeslaRoadster.UI.AuroraGameSettings.WeatherMode;

namespace TeslaRoadster.UI
{
    internal sealed class AuroraWeatherState
    {
        internal readonly struct Profile
        {
            internal readonly float CloudCover, Sun, Fog, Rain, Storm, Wet, Lamps;
            internal readonly Color Tint;

            internal Profile(float cover, float sun, float fog, float rain, float storm, float wet, float lamps, Color tint)
            {
                CloudCover = cover;
                Sun = sun;
                Fog = fog;
                Rain = rain;
                Storm = storm;
                Wet = wet;
                Lamps = lamps;
                Tint = tint;
            }

            internal static Profile Lerp(Profile a, Profile b, float t) => new Profile(
                Mathf.LerpUnclamped(a.CloudCover, b.CloudCover, t), Mathf.LerpUnclamped(a.Sun, b.Sun, t),
                Mathf.LerpUnclamped(a.Fog, b.Fog, t), Mathf.LerpUnclamped(a.Rain, b.Rain, t),
                Mathf.LerpUnclamped(a.Storm, b.Storm, t), Mathf.LerpUnclamped(a.Wet, b.Wet, t),
                Mathf.LerpUnclamped(a.Lamps, b.Lamps, t), Color.LerpUnclamped(a.Tint, b.Tint, t));
        }

        private const float TransitionSeconds = 4.6f;
        private static readonly Profile[] Presets =
        {
            new Profile(.22f, 1f, 0f, 0f, 0f, 0f, 0f, Color.white),
            new Profile(.69f, .55f, .00022f, 0f, 0f, 0f, 0f, new Color(.87f, .90f, .94f)),
            new Profile(.63f, .40f, .0034f, 0f, 0f, .10f, .65f, new Color(.87f, .91f, .94f)),
            new Profile(.86f, .40f, .0015f, .64f, 0f, .72f, .75f, new Color(.71f, .78f, .85f)),
            new Profile(.96f, .25f, .0026f, 1f, 1f, 1f, .90f, new Color(.56f, .65f, .76f))
        };

        private Profile from, target;
        private float age;
        private bool initialized;
        private WeatherMode selected;

        internal Profile Current { get; private set; }
        internal float RoadWetness { get; private set; }
        internal float Grip => 1f - RoadWetness * .20f - Current.Rain * .02f;
        internal bool IsChanging => age < TransitionSeconds || !Mathf.Approximately(RoadWetness, Current.Wet);

        internal void Select(WeatherMode weather)
        {
            if (initialized && selected == weather) return;
            target = Presets[Mathf.Clamp((int)weather, 0, Presets.Length - 1)];
            selected = weather;
            if (!initialized)
            {
                initialized = true;
                Current = target;
                RoadWetness = target.Wet;
                age = TransitionSeconds;
                return;
            }
            from = Current;
            age = 0f;
        }

        internal void Step(float transitionDelta, float simulationDelta)
        {
            if (age < TransitionSeconds && transitionDelta > 0f)
            {
                age = Mathf.Min(age + transitionDelta, TransitionSeconds);
                Current = Profile.Lerp(from, target, Mathf.SmoothStep(0f, 1f, age / TransitionSeconds));
            }
            float rate = RoadWetness < Current.Wet ? Mathf.Lerp(.011f, .068f, Current.Rain) : .0125f;
            RoadWetness = Mathf.MoveTowards(RoadWetness, Current.Wet, rate * Mathf.Max(0f, simulationDelta));
        }

        internal static Vector3 SunDirection(float hours)
        {
            float angle = (hours - 6f) * (Mathf.PI / 12f);
            float arc = Mathf.Sin(angle);
            return new Vector3(Mathf.Cos(angle), .83f * arc, -.558f * arc).normalized;
        }

        internal static float ThunderDelay(float distance) => Mathf.Max(0f, distance) / 343f;
    }
}
