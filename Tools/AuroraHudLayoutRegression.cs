// Copy into Assets/Editor of an isolated fixture; call AuroraHudLayoutRegression.Run().
// Pure geometry/string checks: no scene, Play Mode, startup hook or generated assets.
#if UNITY_EDITOR
using System;
using System.Globalization;
using TeslaRoadster.UI;
using UnityEngine;

namespace TeslaRoadster.EditorTools
{
    public static class AuroraHudLayoutRegression
    {
        public static void Run()
        {
            int cases = 0;
            foreach (Vector2 size in new[] { new Vector2(640f, 360f), new Vector2(1280f, 720f), new Vector2(1920f, 1080f) })
            foreach (AuroraPlayMode mode in Enum.GetValues(typeof(AuroraPlayMode)))
            for (int flags = 0; flags < 32; flags++)
            for (int corner = 0; corner < 4; corner++)
            {
                bool compass = (flags & 1) != 0, fps = (flags & 2) != 0, detailed = (flags & 4) != 0;
                bool toast = (flags & 8) != 0, warning = (flags & 16) != 0;
                var layout = AuroraIslandCamera.ComputeDriveTopHudLayout(size.x, size.y, mode,
                    compass, fps, detailed, corner, toast, warning);
                string context = $"{size} {mode} compass={compass} fps={fps}/{detailed}/{corner} notices={toast}/{warning}";
                bool race = mode == AuroraPlayMode.RaceCircuit || mode == AuroraPlayMode.RaceDirtPass || mode == AuroraPlayMode.RaceStreet;
                bool driving = race || mode == AuroraPlayMode.FreeRoam;
                Require(layout.IsRace == race, "Race classification: " + context);
                Require((layout.Panel.height > 0f) == (driving && (race || compass)), "Panel visibility: " + context);
                Require((layout.Context.height > 0f) == (driving && compass), "Compass visibility: " + context);
                Require((layout.CameraToast.height > 0f) == (driving && toast), "Camera notice visibility: " + context);
                Require((layout.RecoveryWarning.height > 0f) == (driving && warning), "Recovery notice visibility: " + context);
                if (!driving) continue;

                var lower = AuroraIslandCamera.ComputeDriveLowerHudLayout(size.x, size.y, layout, corner);
                var mirrorsOff = AuroraIslandCamera.ComputeDriveLowerHudLayout(size.x, size.y, layout, corner, false);
                Require(mirrorsOff.LeftMirror == Rect.zero && mirrorsOff.RightMirror == Rect.zero &&
                    mirrorsOff.Scale >= lower.Scale && mirrorsOff.Minimap.size == mirrorsOff.Speedometer.size,
                    "Switching off mirrors frees their space and preserves instrument symmetry: " + context);
                Rect speedometer = Scale(lower.Speedometer, lower.Scale);
                Rect minimap = Scale(lower.Minimap, lower.Scale);
                Rect leftMirror = Scale(lower.LeftMirror, lower.Scale);
                Rect rightMirror = Scale(lower.RightMirror, lower.Scale);
                Require(minimap.size == speedometer.size && Mathf.Approximately(minimap.y, speedometer.y) &&
                    Mathf.Abs(minimap.xMin - (size.x - speedometer.xMax)) < .01f,
                    "Minimap and speedometer have equal dimensions and symmetric margins: " + context);
                Require(leftMirror.width > 0f && leftMirror.size == rightMirror.size &&
                    Mathf.Approximately(leftMirror.y, rightMirror.y), "Mirror pair remains visible and aligned: " + context);
                Require(Mathf.Approximately(leftMirror.center.x, minimap.center.x) && Mathf.Approximately(rightMirror.center.x, speedometer.center.x) &&
                    leftMirror.yMax < minimap.yMin && rightMirror.yMax < speedometer.yMin,
                    "Mirrors are above their corresponding instruments: " + context);
                Require(Contains(new Rect(0f, 0f, size.x, size.y), leftMirror) &&
                    Contains(new Rect(0f, 0f, size.x, size.y), rightMirror), "Mirrors stay inside the viewport: " + context);
                RequireNoOverlap(leftMirror, "Left mirror", rightMirror, "Right mirror", context);
                RequireNoOverlap(speedometer, "Speedometer", minimap, "Minimap", context);
                Rect[] topRects = { layout.Panel, layout.CameraToast, layout.RecoveryWarning, layout.Fps };
                string[] topNames = { "Panel", "CameraToast", "RecoveryWarning", "Fps" };
                for (int i = 0; i < topRects.Length; i++)
                {
                    Rect rect = topRects[i];
                    if (rect.height <= 0f) continue;
                    Require(rect.width > 0f && rect.x >= 0f && rect.y >= 0f && rect.xMax <= size.x && rect.yMax <= size.y,
                        "Visible rectangle stays in viewport: " + context + "; " + Describe(topNames[i], rect));
                    Require(layout.BlocksPointer(rect.center), "Visible HUD blocks camera orbit: " + context);
                    RequireNoOverlap(rect, topNames[i], leftMirror, "Left mirror", context);
                    RequireNoOverlap(rect, topNames[i], rightMirror, "Right mirror", context);
                    for (int j = i + 1; j < topRects.Length; j++)
                        RequireNoOverlap(rect, topNames[i], topRects[j], topNames[j], "Top HUD rectangles overlap: " + context);
                    RequireNoOverlap(rect, topNames[i], speedometer, "Speedometer", "Top HUD overlaps lower instruments: " + context);
                    RequireNoOverlap(rect, topNames[i], minimap, "Minimap", "Top HUD overlaps lower instruments: " + context);
                }
                Require(!layout.BlocksPointer(new Vector2(size.x * .5f, size.y * .5f)), "Scene center remains available for orbit: " + context);
                if (race)
                {
                    Require(layout.Mode.width >= 129f && layout.Status.width >= 200f && layout.Rank.width >= 95f,
                        "Race mode/countdown/rank retain readable space even with compass disabled: " + context);
                    Rect[] children = { layout.Mode, layout.Status, layout.Rank, layout.Progress, layout.Context };
                    string[] childNames = { "Mode", "Status", "Rank", "Progress", "Context" };
                    for (int i = 0; i < children.Length; i++)
                    {
                        if (children[i].height <= 0f) continue;
                        Require(Contains(layout.Panel, children[i]), "Race content stays in its single panel: " + context + "; " +
                            Describe("Panel", layout.Panel) + "; " + Describe(childNames[i], children[i]));
                        for (int j = i + 1; j < children.Length; j++)
                            RequireNoOverlap(children[i], childNames[i], children[j], childNames[j], "Race contents overlap: " + context);
                    }
                    Require(layout.Status.xMin - layout.Mode.xMax >= 6f && layout.Rank.xMin - layout.Status.xMax >= 6f,
                        "Race columns retain real six-pixel gutters: " + context + "; " + Describe("Mode", layout.Mode) +
                        "; " + Describe("Status", layout.Status) + "; " + Describe("Rank", layout.Rank));
                }
                cases++;
            }
            Require(AuroraGameModeController.FormatRaceHudStatus(2.1f, false, 0f) == "Xuất phát sau 3", "Countdown rounds up.");
            Require(AuroraGameModeController.FormatRaceHudStatus(.0001f, false, 0f) == "Xuất phát sau 1", "Countdown never displays zero.");
            Require(AuroraGameModeController.FormatRaceHudStatus(0f, false, 0f) == "XUẤT PHÁT!", "Start callout survives.");
            Require(AuroraGameModeController.FormatRaceHudStatus(0f, false, 65.25f) == "01:05.25", "Active timer survives compass-off.");
            Require(AuroraGameModeController.FormatRaceHudStatus(0f, true, 65.25f) == "Về đích · 01:05.25", "Finish status survives.");
            Debug.Log("Aurora HUD layout: PASS (" + cases + " driving cases plus menu visibility and status checks).");
        }

        private static Rect Scale(Rect rect, float scale) => new Rect(rect.position * scale, rect.size * scale);

        private static bool Contains(Rect outer, Rect inner) => inner.x >= outer.x && inner.y >= outer.y &&
            inner.xMax <= outer.xMax && inner.yMax <= outer.yMax;

        private static void RequireNoOverlap(Rect first, string firstName, Rect second, string secondName, string context)
        {
            if (second.height <= 0f || !first.Overlaps(second)) return;
            float overlapX = Mathf.Min(first.xMax, second.xMax) - Mathf.Max(first.xMin, second.xMin);
            float overlapY = Mathf.Min(first.yMax, second.yMax) - Mathf.Max(first.yMin, second.yMin);
            double overlapX64 = Math.Min((double)first.x + first.width, (double)second.x + second.width) -
                Math.Max((double)first.x, (double)second.x);
            throw new InvalidOperationException(context + "; " + Describe(firstName, first) + "; " + Describe(secondName, second) +
                "; overlapX=" + Number(overlapX) + "; overlapY=" + Number(overlapY) + "; overlapX64=" + Number(overlapX64));
        }

        private static string Describe(string name, Rect rect) => name + "[x=" + Number(rect.x) + ", y=" + Number(rect.y) +
            ", w=" + Number(rect.width) + ", h=" + Number(rect.height) + ", xMax=" + Number(rect.xMax) +
            ", xMax64=" + Number((double)rect.x + rect.width) + ", yMax=" + Number(rect.yMax) + "]";

        private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
