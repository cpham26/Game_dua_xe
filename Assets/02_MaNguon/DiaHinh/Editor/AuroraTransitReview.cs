using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TeslaRoadster.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Lane = TeslaRoadster.UI.AuroraStreetTraffic.Lane;

namespace TeslaRoadster.EditorTools
{
    internal static class AuroraTransitReview
    {
        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const string State = "Aurora.TransitReview";
        private static object Read(object o, string name) => o.GetType().GetField(name, Flags).GetValue(o);
        private static void Write(object o, string name, object value) => o.GetType().GetField(name, Flags).SetValue(o, value);
        private static object Call(object o, string name, params object[] args) => o.GetType().GetMethod(name, Flags).Invoke(o, args);
        private static void Require(bool pass, string text) { if (!pass) throw new InvalidDataException(text); }

        public static void RunBatch()
        {
            EditorSceneManager.OpenScene("Assets/01_Canh/AuroraIsland.unity");
            SessionState.SetBool(State, true);
            Listen();
            EditorApplication.EnterPlaymode();
        }
        [InitializeOnLoadMethod]
        private static void Listen()
        {
            if (!SessionState.GetBool(State, false)) return;
            EditorApplication.update -= Check;
            EditorApplication.update += Check;
        }
        private static void Check()
        {
            if (!EditorApplication.isPlaying || Time.frameCount < 8) return;
            if (AuroraGameModeController.Current is { } mode && mode.Mode == AuroraPlayMode.Lobby)
            {
                mode.StartMode(AuroraPlayMode.FreeRoam);
                return;
            }
            SessionState.EraseBool(State); EditorApplication.update -= Check;
            try
            {
                VerifyReportedDriveway();
                VerifyGroundedCitizens();
                var traffic = Object.FindAnyObjectByType<AuroraStreetTraffic>();
                var actors = (IList)Read(traffic, "actors");
                var coaches = actors.Cast<object>().Where(a => (bool)Read(a, "isBus")).ToArray();
                Require(coaches.Length == 3, "Expected three scheduled buses, got " + coaches.Length);
                foreach (var a in actors)
                {
                    var path = (Lane)Read(a, "lane");
                    if (!path.walking) Require((bool)Call(traffic, "Permitted", (string)Read(a, "modelName"), path), "Off-class traffic: " + path.label);
                }
                var allStops = Object.FindObjectsByType<AuroraBusStop>();
                var covered = new HashSet<AuroraBusStop>();
                foreach (var a in coaches)
                {
                    var l = (Lane)Read(a, "lane"); Require(l.serviceLine > 0, "Bus without a timetable");
                    Require(l.gates.Count(g => g.stop && g.stop.depot) == 1, "No unique night berth");
                    foreach (var g in l.gates.Where(g => g.stop))
                    {
                        var p = l.At(l.stations[g.entryPoint], out var f);
                        var d = g.stop.transform.position - p;
                        float side = Vector3.Dot(d, Vector3.Cross(Vector3.up, f));
                        Require(side > 2.2f && side < 5.5f && Mathf.Abs(d.y) < .65f, "Platform mismatch " + g.stop.name + " " + d);
                        covered.Add(g.stop);
                    }
                }
                Require(covered.Count == allStops.Length, "Waiting shelter without a service.");
                var settings = AuroraGameSettings.Instance;
                float old = settings.TimeOfDayHours; bool cycle = settings.DynamicTimeCycle;
                try
                {
                    settings.DynamicTimeCycle = false; settings.TimeOfDayHours = 12;
                    var a = coaches.First(c => ((Lane)Read(c, "lane")).serviceLine == 1);
                    ExerciseService(traffic, a, settings);
                    ExerciseMerge();
                    foreach (var coach in coaches) RunCircuit((Lane)Read(coach, "lane"), settings);
                }
                finally { settings.TimeOfDayHours = old; settings.DynamicTimeCycle = cycle; }
                Debug.Log($"TRANSIT PLAY PASS: {coaches.Length} buses, {covered.Count} served platforms; fleet classes, doors, boarding, alighting, overnight and signalling checked");
                EditorApplication.Exit(0);
            }
            catch (Exception e) { Debug.LogException(e.InnerException ?? e); EditorApplication.Exit(1); }
        }

        private static void VerifyReportedDriveway()
        {
            AuroraTownTrafficAuthoring.VerifyTransitAccess(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            var stop = Object.FindObjectsByType<AuroraBusStop>().Single(s => s.stopName == "Phố thương mại · Tây");
            // Under the old shelter, the driveway ran from x=2523.7 to 2530.3 across the lowered curb.
            var access = new Vector3(2527f, 20.45f, -185f);
            bool blocked = Physics.OverlapBox(access, new Vector3(3.25f, .8f, 9.4f), Quaternion.identity, ~0,
                    QueryTriggerInteraction.Ignore)
                .Any(c => c.GetComponentsInParent<Transform>().Any(t => t.name == "Bus_Shelter" ||
                    t.GetComponent<AuroraBusStop>()));
            Require(!blocked, "Bus furniture still blocks the reported driveway");
            Capture("Loi-ra-Pho-thuong-mai", new Vector3(2521f, 25f, -171f), new Vector3(2532f, 20.5f, -208f));
            Debug.Log("TRANSIT ACCESS PASS: clear reported driveway; all platforms checked against baked roads and drives; relocated stop " +
                stop.transform.position);
        }

        private static void VerifyGroundedCitizens()
        {
            var life = AuroraCityLife.Current;
            Require(life != null, "City life component did not start");
            var container = (Transform)Read(life, "container");
            var citizens = (IList)Read(life, "citizens");
            Require(container && citizens.Count > 0, "Outdoor citizens did not spawn");
            var first = container.GetChild(0);
            Vector3 anchor = first.position;
            Vector3 controllerPosition = life.transform.position;
            try
            {
                life.transform.position += new Vector3(3f, 2f, 1f);
                Require(Vector3.Distance(first.position, anchor) < .001f, "Street citizens follow the driving camera");
            }
            finally { life.transform.position = controllerPosition; }
            const float streetLevel = 19.5f;
            foreach (Transform person in container)
            {
                var p = person.position;
                object[] support = {p, 0f, Vector3.zero, 0f};
                Require((bool)Call(life, "TryGroundOutdoor", support) && Mathf.Abs((float)support[3] - p.y) < .08f,
                    "Unsupported outdoor citizen at " + p);
                if (Mathf.Abs(p.x - 2531f) < 150f && Mathf.Abs(p.z + 210f) < 110f)
                    Require(Mathf.Abs(p.y - streetLevel) < .8f, "Rooftop citizen near the reported stop: " + p);
            }
            Debug.Log("CITY GROUND PASS: checked " + citizens.Count + " outdoor citizens against walkable support");
        }
        private static void ExerciseService(AuroraStreetTraffic traffic, object a, AuroraGameSettings settings)
        {
            var l = (Lane)Read(a, "lane"); var bus = (Transform)Read(a, "root"); var body = (Rigidbody)Read(a, "body");
            var service = Read(a, "busService");
            // This accelerated review advances many physics ticks within one editor frame.
            body.interpolation=RigidbodyInterpolation.None;
            var riders = (IList)Read(service, "riders");
            int quay = Array.FindIndex(l.gates, g => g.stop && g.stop.stopName == "Bến phà Aurora");
            int depot = Array.FindIndex(l.gates, g => g.stop && g.stop.depot);
            int next = Array.FindIndex(l.gates, quay + 1, g => g.stop);
            var parked = l.gates[depot].stop;
            void Approach(int gate, float back)
            {
                var cells = (IDictionary)Read(traffic, "cells");
                foreach (IList list in cells.Values) list.Remove(a);
                Call(traffic, "ReleaseActorReservations", a);
                double s = l.stations[l.gates[gate].entryPoint] - back;
                Vector3 p = l.At(s, out var f);
                Write(a, "distance", s); Write(a, "position", p); Write(a, "forward", f); Write(a, "speed", 5f);
                Write(a, "obstacleStation", double.PositiveInfinity); Write(a, "nextObstacleCheck", -1f);
                bus.SetPositionAndRotation(p, Quaternion.LookRotation(f)); body.position = p; body.rotation = bus.rotation;
                Call(traffic, "SyncActorGate", a, l, s); Call(traffic, "AddToCell", Call(traffic, "CellAt", p), a);
                Physics.SyncTransforms();
            }
            void Tick(bool far = false)
            {
                if (far) Call(traffic, "AdvanceFarLod", a, .08f);
                else Call(traffic, "AdvanceActor", a, .08f, false, true);
                body.position = (Vector3)Read(a, "position"); body.rotation = Quaternion.LookRotation((Vector3)Read(a, "forward"));
                bus.SetPositionAndRotation(body.position,body.rotation);
                Physics.SyncTransforms();
            }
            void Until(Func<bool> done, string phase, bool far = false)
            {
                for (int i = 0; i < 1800; i++) { Tick(far); if (done()) return; }
                throw new InvalidDataException(phase + " gate=" + Read(a, "gateIndex") + " speed=" + Read(a, "speed") +
                    " remaining=" + ((double)Read(a, "gateDistance") - (double)Read(a, "distance")) + " riders=" + riders.Count);
            }
            Approach(quay, 22);
            Until(() => Read(service, "moving") is AuroraBusPassenger && (int)Read(service, "leg") == 2, "Passengers did not reach the doorstep");
            var guest = (AuroraBusPassenger)Read(service, "moving");
            var threshold=(Transform)Read(service,"sill");
            Vector3 offset=l.gates[quay].stop.transform.position-threshold.position;
            Require(Mathf.Abs(Vector3.Dot(offset,bus.forward))<1.4f && Vector3.Dot(offset,bus.right)<3.7f,
                "Opened doors away from the boarding point: "+offset);
            Require((float)Read(service, "aperture") > .99f && (float)Read(a, "speed") < .01f, "Moving during boarding");
            Capture("Boarding", bus.position + bus.right * 9 + bus.forward * 4.8f + Vector3.up * 2.9f, bus.position + Vector3.up * 1.2f);
            Capture("Stop", bus.position + bus.right * 9 - bus.forward * 13 + Vector3.up * 3.8f,
                bus.position + bus.right * 2 + Vector3.up * 1.25f);
            Until(() => (int)Read(a, "gateIndex") != quay, "Bus did not leave after loading");
            Require(riders.Contains(guest) && guest.transform.IsChildOf(bus) && (float)Read(service, "aperture") < .01f, "Boarded person not riding");
            Approach(next, 16);
            Until(() => (int)Read(a, "gateIndex") != next, "Bus did not leave second stop", true);
            Require(guest && !guest.transform.IsChildOf(bus) && guest.transform.IsChildOf(l.gates[next].stop.transform), "Passenger failed to alight");
            settings.TimeOfDayHours = 23;
            Approach(depot, 96);
            Until(() => (bool)Read(service, "parked") && (float)Read(service, "aperture") < .01f, "Overnight layover", true);
            var p = (Vector3)Read(a, "position"); for (int i = 0; i < 120; i++) Tick(true);
            Require(riders.Count == 0 && Vector3.Distance(p, (Vector3)Read(a, "position")) < .01f, "Bus left at night");
            Capture("Depot", parked.transform.position + new Vector3(-75, 48, 79), parked.transform.position + new Vector3(0, 1, -16));
            settings.TimeOfDayHours = 5.1f;
            Until(() => (int)Read(a, "gateIndex") != depot, "Morning dispatch", true);
            Debug.Log("TRANSIT RIDER PASS: same passenger walked aboard, travelled seated and alighted; overnight berth held and reopened at 05:00");
        }

        private static void ExerciseMerge()
        {
            var fixture = new GameObject("Merge check");
            try
            {
                var t = fixture.AddComponent<AuroraStreetTraffic>(); t.enabled = false;
                Lane Track(float x, int n) => new Lane
                {
                    laneFromMedian = n,
                    highway = true,
                    label = "Lane " + n,
                    speed = 12,
                    points = new[] { new Vector3(x, 30000, 0), new Vector3(x, 30000, 400), new Vector3(x + 100, 30000, 400), new Vector3(x + 100, 30000, 0) },
                    gates = Array.Empty<AuroraStreetTraffic.Gate>()
                };
                Lane right = Track(3.35f, 3), left = Track(0, 2); right.Measure(); left.Measure();
                t.Configure(new[] { right, left }, null, null);
                Call(t, "BuildGateConflictGraph"); Call(t, "BuildLaneAdjacency");
                var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/03_Xe/Resources/AuroraTraffic/Sedan.fbx");
                Call(t, "Spawn", right, model, 65d, 0);
                var a = ((IList)Read(t, "actors"))[0]; Write(a, "speed", 12f);
                bool Try() => (bool)Call(t, "TryEvaluateLaneChange", a, 8f, false, false, false, 0f, 0f);
                Call(t, "Spawn", left, model, 57d, 1);
                var follower = ((IList)Read(t, "actors"))[1]; Write(follower, "speed", 18f);
                Require(!Try() && Read(a, "indicatedLane") == null, "Unsafe merge ahead of a faster following car");
                Call(t, "RemoveAndDestroyActor", 1);
                Require(!Try() && (int)Read(a, "indicatedSide") == -1, "Missing advance indicator");
                for (int i = 1; i <= 6; i++) { Write(t, "trafficClock", i * .20f); Require(!Try(), "Moved before indicating"); }
                Write(t, "trafficClock", 1.42f);
                Require(Try() && Read(a, "lane") == left, "Failed to merge safely");
                float maxYaw = 0; Vector3 prev = (Vector3)Read(a, "position");
                for (int i = 0; i < 260; i++)
                {
                    Call(t, "AdvanceFarLod", a, .02f);
                    var p = (Vector3)Read(a, "position");
                    Require(Vector3.Distance(p, prev) < .42f, "Lane-change position jumped"); prev = p;
                    maxYaw = Mathf.Max(maxYaw, Vector3.Angle(Vector3.forward, (Vector3)Read(a, "forward")));
                }
                Require(maxYaw > 2 && maxYaw < 15 && Mathf.Abs(prev.x) < .12f, "Yaw/displacement failed " + maxYaw);
                Debug.Log("TRANSIT MERGE PASS: 1.3s pre-signal, peak yaw " + maxYaw.ToString("F1") + " degrees");
            }
            finally { Object.DestroyImmediate(fixture); }
        }
        private static void RunCircuit(Lane baked, AuroraGameSettings settings)
        {
            var fixture = new GameObject("Closed service circuit review");
            try
            {
                var t = fixture.AddComponent<AuroraStreetTraffic>();
                t.enabled = false;
                var lane = new Lane
                {
                    label = baked.label,
                    points = baked.points,
                    gates = baked.gates,
                    speed = baked.speed,
                    serviceLine = baked.serviceLine,
                    highway = true,
                    laneFromMedian = 4
                };
                lane.Measure();
                t.Configure(new[] { lane }, null, null);
                Call(t, "BuildGateConflictGraph");
                var view = new GameObject("Distant traffic observer").transform;
                view.SetParent(fixture.transform, false); view.position = Vector3.up * 30000;
                Write(t, "viewCamera", view);
                int berth = Array.FindIndex(lane.gates, g => g.stop && g.stop.depot);
                double start = lane.stations[lane.gates[berth].entryPoint] + 18;
                var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/03_Xe/Resources/AuroraTraffic/Bus.fbx");
                Call(t, "Spawn", lane, model, start, 0);
                var bus = ((IList)Read(t, "actors"))[0];
                var service = Read(bus, "busService");
                var visited = new HashSet<AuroraBusStop>();
                var tick = (Action<float, float>)Delegate.CreateDelegate(typeof(Action<float, float>), t,
                    typeof(AuroraStreetTraffic).GetMethod("SimulateTraffic", Flags));
                // One continuous daytime lap and a second return-to-depot run without repositioning.
                settings.TimeOfDayHours = 12;
                int frame = 0;
                int previous = (int)Read(bus, "gateIndex");
                while ((double)Read(bus, "distance") < start + lane.Length && frame < 100000)
                {
                    tick(.08f, frame++ * .08f);
                    int next = (int)Read(bus, "gateIndex");
                    if (next != previous && lane.gates[previous].stop) visited.Add(lane.gates[previous].stop);
                    previous = next;
                }
                Require(visited.Count == lane.gates.Count(g => g.stop), lane.label + " incomplete circuit: " + visited.Count + " served");
                settings.TimeOfDayHours = 23;
                while (!(bool)Read(service, "parked") && frame < 200000) tick(.08f, frame++ * .08f);
                Require((bool)Read(service, "parked") && (AuroraBusStop)Read(service, "current") == lane.gates[berth].stop,
                    lane.label + " failed to return under its own power");
                Debug.Log($"TRANSIT CIRCUIT PASS {lane.label}: {lane.Length / 1000:F1} km, {visited.Count} calls, depot return");
            }
            finally { Object.DestroyImmediate(fixture); }
        }

        private static void Capture(string name, Vector3 pos, Vector3 target)
        {
            var cam = new GameObject("Transit review camera").AddComponent<Camera>();
            var old = RenderTexture.active; var rt = RenderTexture.GetTemporary(1100, 680, 24);
            try
            {
                cam.transform.position = pos; cam.transform.LookAt(target); cam.fieldOfView = 52; cam.farClipPlane = 2000;
                cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                var image = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); image.Apply();
                const string folder = "Art/AuroraIsland/Transit-Preview"; Directory.CreateDirectory(folder);
                File.WriteAllBytes(folder + "/" + name + ".jpg", image.EncodeToJPG(88)); Object.DestroyImmediate(image);
            }
            finally { cam.targetTexture = null; RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(cam.gameObject); }
        }
    }
}
