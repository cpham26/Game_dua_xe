// Copy only this harness into Assets/Editor in an isolated project fixture.
// Entry point: TeslaRoadster.EditorTools.AuroraVehiclePlayModeAudit.RunBatch
// MainScene is booted normally. Subsequent controlled steps use real PhysX simulation,
// real player WheelColliders, and reflected input injection; no input-device or course-handling claim.
#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TeslaRoadster.UI;
using TeslaRoadster.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.EditorTools
{
    [InitializeOnLoad]
    public static class AuroraVehiclePlayModeAudit
    {
        private const string ArmedKey = "AuroraVehiclePlayModeAudit.Armed";
        private const string ExitKey = "AuroraVehiclePlayModeAudit.Exit";
        private const string StateKey = "AuroraVehiclePlayModeAudit.State";
        private const string BrakingOnlyKey = "AuroraVehiclePlayModeAudit.BrakingOnly";
        private const string TractionOnlyKey = "AuroraVehiclePlayModeAudit.TractionOnly";
        private const float Epsilon = .025f;
        private static readonly Stack<IEnumerator> Routines = new Stack<IEnumerator>();
        private static readonly Vector3 AsphaltTop = new Vector3(14000f, 600f, 14000f);
        private static readonly Vector3 GravelTop = AsphaltTop + Vector3.right * 80f;
        private static AuditState state;
        private static bool finishing, finishScheduled, environmentSaved;
        private static int simulatedSteps;
        private static float savedTimeScale;
        private static SimulationMode savedSimulationMode;
        private static RigidbodyInterpolation savedInterpolation;
        private static bool savedGameEnabled;
        private static GameObject fixtureRoot;
        private static BoxCollider asphalt, gravel;
        private static TerrainData terrainData;
        private static RoadsterIslandDrive driver;
        private static AuroraGameModeController game;
        private static Rigidbody body;
        private static WheelCollider[] wheels;

        [Serializable]
        private sealed class AuditState
        {
            public bool failed;
            public List<string> checks = new List<string>();
            public List<string> errors = new List<string>();
        }

        static AuroraVehiclePlayModeAudit()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            if (SessionState.GetBool(ArmedKey, false)) SubscribeLog();
            if (SessionState.GetBool(ExitKey, false) && !EditorApplication.isPlayingOrWillChangePlaymode)
                ScheduleFinish();
        }

        [MenuItem("Tools/Validation/Run Aurora Vehicle Play Mode Audit")]
        public static void RunBatch()
        {
            state = new AuditState();
            finishing = finishScheduled = false;
            SessionState.SetBool(ExitKey, false);
            SessionState.SetBool(ArmedKey, true);
            SaveState();
            SubscribeLog();
            try
            {
                EditorSceneManager.OpenScene(Path.Combine(Application.dataPath, "01_Canh/MainScene.unity"), OpenSceneMode.Single);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error)
            {
                Check(false, "Could not bootstrap MainScene: " + error);
                SessionState.SetBool(ArmedKey, false);
                WriteReport();
                EditorApplication.Exit(1);
            }
        }

        public static void RunBrakingBatch()
        {
            SessionState.SetBool(BrakingOnlyKey, true);
            RunBatch();
        }

        public static void RunTractionBatch()
        {
            SessionState.SetBool(TractionOnlyKey, true);
            RunBatch();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (!SessionState.GetBool(ArmedKey, false)) return;
            if (change == PlayModeStateChange.EnteredPlayMode && !SessionState.GetBool(ExitKey, false))
            {
                state = LoadState();
                SubscribeLog();
                Routines.Clear();
                Routines.Push(RunRegression());
                EditorApplication.update -= Advance;
                EditorApplication.update += Advance;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                if (!SessionState.GetBool(ExitKey, false))
                {
                    Check(false, "Play Mode exited before the audit completed");
                    SessionState.SetBool(ExitKey, true);
                }
                ScheduleFinish();
            }
        }

        private static void SubscribeLog()
        {
            Application.logMessageReceived -= OnLogMessage;
            Application.logMessageReceived += OnLogMessage;
        }

        private static void OnLogMessage(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            // A fresh editor fixture can hit Unity's independent Search indexer startup race.
            if (stack != null && stack.Contains("UnityEditor.Search.SearchDatabase")) return;
            if (state == null) state = LoadState();
            state.failed = true;
            state.errors.Add(type + ": " + message + (string.IsNullOrEmpty(stack) ? "" : "\n" + stack));
            SaveState();
        }

        private static void Advance()
        {
            if (finishing || Routines.Count == 0) return;
            try
            {
                while (Routines.Count > 0)
                {
                    IEnumerator current = Routines.Peek();
                    if (!current.MoveNext())
                    {
                        (Routines.Pop() as IDisposable)?.Dispose();
                        continue;
                    }
                    if (current.Current is IEnumerator nested) { Routines.Push(nested); continue; }
                    return;
                }
            }
            catch (Exception error)
            {
                Check(false, "Unhandled audit exception: " + error);
                // Dispose iterator stacks so the fixture's finally block restores global physics/time settings.
                while (Routines.Count > 0)
                {
                    try { (Routines.Pop() as IDisposable)?.Dispose(); }
                    catch (Exception cleanup) { Check(false, "Iterator cleanup: " + cleanup); }
                }
            }

            finishing = true;
            SaveState();
            WriteReport();
            SessionState.SetBool(ExitKey, true);
            EditorApplication.update -= Advance;
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            else ScheduleFinish();
        }

        private static IEnumerator RunRegression()
        {
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == "AuroraIsland" &&
                UnityEngine.Object.FindAnyObjectByType<AuroraGameModeController>() != null &&
                UnityEngine.Object.FindAnyObjectByType<RoadsterIslandDrive>() != null, 150f,
                "MainScene bootstraps AuroraIsland, its game controller, and a live player vehicle");

            game = UnityEngine.Object.FindAnyObjectByType<AuroraGameModeController>();
            driver = game != null ? GetMember(game, "driver") as RoadsterIslandDrive : null;
            Require(game != null && driver != null, "The game controller is bound to the audited live vehicle");
            body = driver.GetComponent<Rigidbody>();
            wheels = GetMember(driver, "wheels") as WheelCollider[];
            Require(body != null && wheels != null && wheels.Length == 4 && AllWheelsPresent(),
                "The live player owns a Rigidbody and four real WheelColliders");

            try
            {
                PrepareEnvironment();
                Note("Coverage: real native WheelCollider contacts and Physics.Simulate steps; controller inputs are injected, not read from hardware.");
                Note("Immediate reset checks run synchronously before another native physics step or render frame. Contact-cache assertions concern controller telemetry, not invalidation of PhysX's previous GetGroundHit result.");
                Note("Vehicle model: " + driver.ModelName + "; fixed step: " + Time.fixedDeltaTime.ToString("F4") + "s");

                yield return SettleOn(asphalt, AsphaltTop, "Initial asphalt contact");
                if (!SessionState.GetBool(TractionOnlyKey, false))
                {
                    TestFourWheelAbsRelease();
                    yield return TestBrakingPerformance();
                }
                if (SessionState.GetBool(BrakingOnlyKey, false)) yield break;
                yield return TestTractionPerformance();
                if (SessionState.GetBool(TractionOnlyKey, false)) yield break;
                // Performance runs end on dirt; teleport invalidates contact caches but
                // tire friction follows the next real contact sample. Settle before the
                // independent asphalt baseline assertions below.
                yield return SettleOn(asphalt, AsphaltTop, "Post-performance asphalt contacts");
                TestSurfaceHelpers();
                yield return TestSurfaceTransitions();
                yield return TestHardResets();
                TestKeepSpeedTeleport();
                TestCountdownBeforeUpdate();
                yield return TestDisableAndReenable();
                yield return TestMissingWheelSlot();
                TestManualRecoveryBelowRoof();
                yield return TestBlockedSpawnRecovery();
                yield return TestAllVehiclesRestStability();
                yield return TestDecorativeColliders();
                Check(simulatedSteps > 20, "Audit exercised native physics (" + simulatedSteps + " controlled simulation steps)");
            }
            finally { CleanupEnvironment(); }

            // Keep the error listener alive through delayed Destroy and the final Play Mode teardown.
            yield return WaitRenderFrames(2);
        }

        private static void PrepareEnvironment()
        {
            AuroraSettingsOverlay.Close();
            (GetMember(game, "islandCamera") as AuroraIslandCamera)?.CloseNavigationMap();
            savedTimeScale = Time.timeScale;
            savedSimulationMode = Physics.simulationMode;
            savedInterpolation = body.interpolation;
            savedGameEnabled = game.enabled;
            environmentSaved = true;
            game.StartMode(AuroraPlayMode.FreeRoam);
            game.enabled = false;
            // Native simulation is controlled explicitly, avoiding a FixedUpdate/Update race in assertions.
            Time.timeScale = 0f;
            Physics.simulationMode = SimulationMode.Script;
            body.interpolation = RigidbodyInterpolation.None;
            Require(Time.fixedDeltaTime > 0f && Physics.simulationMode == SimulationMode.Script && Time.timeScale == 0f &&
                !body.isKinematic && !driver.IsShowcaseParked && driver.enabled,
                "The fixture controls a dynamic, enabled vehicle with script-driven native physics");

            fixtureRoot = new GameObject("Aurora Vehicle Play Mode Audit Fixture");
            fixtureRoot.hideFlags = HideFlags.DontSave;
            asphalt = CreatePad("Vehicle Audit Asphalt", AsphaltTop);
            gravel = CreatePad("Lề sỏi và đất", GravelTop);
            simulatedSteps = 0;
            driver.TeleportToPose(AsphaltTop, Vector3.forward);
        }

        private static BoxCollider CreatePad(string name, Vector3 top)
        {
            var pad = new GameObject(name);
            pad.transform.SetParent(fixtureRoot.transform, false);
            pad.transform.position = top - Vector3.up * .5f;
            var collider = pad.AddComponent<BoxCollider>();
            collider.size = new Vector3(65f, 1f, 65f);
            return collider;
        }

        private static IEnumerator SettleOn(Collider pad, Vector3 top, string label)
        {
            driver.TeleportToPose(top, Vector3.forward);
            int stableSteps = 0;
            double deadline = EditorApplication.timeSinceStartup + 30f;
            for (int attempt = 0; attempt < 360 && EditorApplication.timeSinceStartup < deadline; attempt++)
            {
                Step(0f, 0f, false, false);
                stableSteps = CountContacts(pad) == 4 ? stableSteps + 1 : 0;
                if (stableSteps >= 8) break;
                if (attempt % 6 == 5) yield return null;
            }
            Tick(0f, 0f, false, false);
            Require(stableSteps >= 8 && CountContacts(pad) == 4 && driver.GroundedWheelCount == 4,
                label + ": all four native wheels settle on the fixture pad and feed live controller telemetry" +
                " (contacts=" + CountContacts(pad) + ", telemetry=" + driver.GroundedWheelCount + ", position=" + body.position + ")");
        }

        private static void TestSurfaceHelpers()
        {
            var terrainObject = new GameObject("Vehicle Audit Terrain");
            terrainObject.transform.SetParent(fixtureRoot.transform, false);
            terrainObject.transform.position = AsphaltTop + Vector3.right * 200f;
            terrainData = new TerrainData { heightmapResolution = 33, size = new Vector3(8f, 2f, 8f), hideFlags = HideFlags.DontSave };
            var terrain = terrainObject.AddComponent<TerrainCollider>();
            terrain.terrainData = terrainData;
            Check(!(bool)Invoke(driver, "IsLooseSurface", asphalt) && (bool)Invoke(driver, "IsLooseSurface", gravel) &&
                  (bool)Invoke(driver, "IsLooseSurface", terrain) && !(bool)Invoke(driver, "IsLooseSurface", new object[] { null }),
                "Real asphalt/gravel/Terrain colliders and a null contact classify as paved/loose/loose/absent");
        }

        private static void TestFourWheelAbsRelease()
        {
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            bool previousAbsSetting = settings == null || settings.AbsEnabled;
            if (settings != null) settings.AbsEnabled = true;
            try
            {
                foreach (bool spaceBrake in new[] { false, true })
                {
                    body.linearVelocity = driver.transform.forward * 20f;
                    body.angularVelocity = Vector3.zero;
                    foreach (WheelCollider wheel in wheels) wheel.rotationSpeed = 0f;

                    // A stationary tire against a moving contact patch is a deterministic incipient-lock stimulus.
                    Tick(spaceBrake ? 0f : -1f, 0f, spaceBrake, false);
                    bool allWheelsReleased = driver.GroundedWheelCount == 4;
                    foreach (WheelCollider wheel in wheels)
                        allWheelsReleased &= wheel.brakeTorque < 100f;
                    Check(driver.Braking && driver.AbsActive && allWheelsReleased,
                        (spaceBrake ? "Space" : "S/reverse pedal") + " braking releases all four incipiently locked wheels through ABS" +
                        (allWheelsReleased ? "" : WheelDiagnostics()));
                }
            }
            finally
            {
                if (settings != null) settings.AbsEnabled = previousAbsSetting;
                driver.TeleportToPose(AsphaltTop, Vector3.forward);
            }
        }

        private static IEnumerator TestBrakingPerformance()
        {
            var customizer = driver.GetComponent<RoadsterColorCustomizer>();
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            AuroraEnvironmentController environment = AuroraEnvironmentController.Current;
            int originalModel = customizer.CurrentCarModelIndex;
            bool originalAbs = settings.AbsEnabled;
            bool environmentEnabled = environment != null && environment.enabled;
            float originalWetGrip = environment != null ? environment.WetGripMultiplier : 1f;
            var wetGripProperty = typeof(AuroraEnvironmentController).GetProperty("WetGripMultiplier");
            Vector3 originalPadSize = asphalt.size;
            Vector3 originalGravelSize = gravel.size;
            // A long, flat pad isolates braking from road bends, traffic, and slopes.
            asphalt.size = gravel.size = new Vector3(65f, 1f, 1400f);
            if (environment != null) environment.enabled = false;
            settings.AbsEnabled = true;
            Note("Braking measurements: real native WheelColliders, level road, no reaction time; stop threshold 0.1 m/s. Wet grip is held at 0.78 (settled storm). Inputs S and Space are measured separately.");
            try
            {
                for (int modelIndex = 0; modelIndex < RoadsterColorCustomizer.CarModelNames.Length; modelIndex++)
                {
                    bool brakeProbe = Array.IndexOf(Environment.GetCommandLineArgs(), "-aurora-brake-probe") >= 0;
                    if (brakeProbe && modelIndex > 0) break;
                    customizer.ApplyCarModel(modelIndex);
                    wheels = GetMember(driver, "wheels") as WheelCollider[];
                    string name = driver.ModelName;
                    float drySpaceDistance = 0f, drySpaceTime = 0f;
                    foreach (string surface in new[] { "dry", "wet", "dirt" })
                    {
                        if (brakeProbe && surface != "dry") continue;
                        if (environment != null) wetGripProperty.SetValue(environment, surface == "wet" ? .78f : 1f);
                        Collider pad = surface == "dirt" ? gravel : asphalt;
                        Vector3 padTop = surface == "dirt" ? GravelTop : AsphaltTop;
                        float[] speeds = surface != "dry" ? new[] { 100f } : modelIndex < 2
                            ? new[] { 50f, 100f, 160f, 200f } : new[] { 50f, 100f, 160f };
                        if (brakeProbe) speeds = new[] { 50f, 100f };
                        foreach (float initialKmh in speeds)
                        foreach (bool spaceBrake in initialKmh == 100f && surface == "dry" ? new[] { true, false } : new[] { true })
                        {
                            Vector3 startTop = padTop - Vector3.forward * 450f;
                            yield return SettleOn(pad, startTop, name + " " + surface + " brake setup");
                            for (int warm = 0; warm < 50; warm++) Step(0f, 0f, false, false);
                            float initialSpeed = initialKmh / 3.6f;
                            body.linearVelocity = Vector3.forward * initialSpeed;
                            body.angularVelocity = Vector3.zero;
                            foreach (WheelCollider wheel in wheels)
                                wheel.rotationSpeed = initialSpeed / wheel.radius * Mathf.Rad2Deg;
                            // Seed rolling contact/slip at the requested speed before the first brake command.
                            Step(0f, 0f, false, false);
                            float measuredInitial = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up).magnitude;
                            Vector3 previous = body.position;
                            float elapsed = 0f, distance = 0f, maxLateral = 0f, maxRoll = 0f;
                            bool absSeen = false;
                            int minGrounded = 4;
                            float[] slipSum = new float[4];
                            float[] torqueSum = new float[4];
                            int samples = 0;
                            var trace = new List<string> { "time,speed_ms,assist,load_fl,torque_fl,rpm_fl,native_slip_fl,ratio_fl,pressure_fl" };
                            while (elapsed < 14f && Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up).magnitude > .1f)
                            {
                                Step(spaceBrake ? 0f : -1f, 0f, spaceBrake, false);
                                elapsed += Time.fixedDeltaTime;
                                Vector3 delta = Vector3.ProjectOnPlane(body.position - previous, Vector3.up);
                                distance += delta.magnitude;
                                previous = body.position;
                                absSeen |= driver.AbsActive;
                                minGrounded = Mathf.Min(minGrounded, driver.GroundedWheelCount);
                                maxLateral = Mathf.Max(maxLateral, Mathf.Abs(body.position.x - startTop.x));
                                maxRoll = Mathf.Max(maxRoll, Vector3.Angle(driver.transform.up, Vector3.up));
                                for (int w = 0; w < wheels.Length; w++)
                                {
                                    if (wheels[w].GetGroundHit(out WheelHit hit)) slipSum[w] += Mathf.Abs(hit.forwardSlip);
                                    torqueSum[w] += wheels[w].brakeTorque;
                                }
                                samples++;
                                if (modelIndex == 0 && surface == "dry" && initialKmh == 100f && spaceBrake &&
                                    wheels[0].GetGroundHit(out WheelHit traceHit))
                                {
                                    float patch = Vector3.Dot(body.GetPointVelocity(traceHit.point), traceHit.forwardDir);
                                    float ratio = 1f - wheels[0].rpm * wheels[0].radius * (Mathf.PI / 30f) /
                                        Mathf.Max(.01f, patch);
                                    float[] pressures = GetMember(driver, "absPressure") as float[];
                                    trace.Add(string.Join(",", elapsed.ToString("F3"),
                                        Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up).magnitude.ToString("F4"),
                                        Convert.ToSingle(GetMember(driver, "brakeAssistDecel")).ToString("F4"),
                                        traceHit.force.ToString("F2"), wheels[0].brakeTorque.ToString("F2"),
                                        wheels[0].rpm.ToString("F2"), traceHit.forwardSlip.ToString("F4"),
                                        ratio.ToString("F4"), pressures[0].ToString("F4")));
                                }
                                if (samples % 25 == 0) yield return null;
                            }
                            string label = name + " " + surface + " " + initialKmh.ToString("F0") + "-0 km/h " + (spaceBrake ? "Space" : "S");
                            if (trace.Count > 1) File.WriteAllLines(Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                                "AuroraBrakeTrace.csv"), trace);
                            Note(label + ": " + elapsed.ToString("F3") + " s, " + distance.ToString("F3") +
                                " m; initial=" + (measuredInitial * 3.6f).ToString("F2") + " km/h; final=" +
                                driver.SpeedKmh.ToString("F3") + " km/h; minContacts=" + minGrounded +
                                "; maxLateral=" + maxLateral.ToString("F3") + " m; maxTilt=" + maxRoll.ToString("F2") +
                                " deg; ABS=" + absSeen);
                            var wheelStats = new List<string>();
                            for (int w = 0; w < wheels.Length; w++) wheelStats.Add(w + ":slip=" +
                                (slipSum[w] / Mathf.Max(1, samples)).ToString("F3") + ",torque=" +
                                (torqueSum[w] / Mathf.Max(1, samples)).ToString("F1"));
                            Note(label + " wheel means: " + string.Join("; ", wheelStats));
                            Check(elapsed < 14f && minGrounded >= 3 && maxLateral < .6f && maxRoll < 16f,
                                label + " stops stably on the real pad");
                            if (surface == "dry" && initialKmh != 100f)
                            {
                                float reference100 = modelIndex < 2 ? (modelIndex == 0 ? 33f : 32f) :
                                    modelIndex == 2 ? 44f : modelIndex == 3 ? 39f : 49f;
                                float expectedDistance = reference100 * Mathf.Pow(initialKmh / 100f, 2f);
                                float expectedTime = 2f * expectedDistance / initialSpeed;
                                Check(distance > expectedDistance * .78f && distance < expectedDistance * 1.20f &&
                                    elapsed > expectedTime * .75f && elapsed < expectedTime * 1.25f,
                                    label + " scales stopping distance with speed rather than imposing a fixed stop time");
                            }
                            if (surface == "dry" && initialKmh == 100f)
                            {
                                // Independent acceptance envelopes around the documented class targets.
                                float referenceDistance = modelIndex < 2 ? (modelIndex == 0 ? 33f : 32f) :
                                    modelIndex == 2 ? 44f : modelIndex == 3 ? 39f : 49f;
                                float referenceTime = 2f * referenceDistance / (100f / 3.6f);
                                Check(distance >= referenceDistance * .88f && distance <= referenceDistance * 1.12f &&
                                    elapsed >= referenceTime * .85f && elapsed <= referenceTime * 1.18f,
                                    label + " meets the researched class distance/time envelope (target " + referenceDistance + " m)");
                                if (spaceBrake) { drySpaceDistance = distance; drySpaceTime = elapsed; }
                                else Check(Mathf.Abs(distance - drySpaceDistance) < drySpaceDistance * .06f &&
                                    Mathf.Abs(elapsed - drySpaceTime) < .2f, name + " S and Space both deliver full service braking");
                            }
                            if (surface != "dry") Check(distance > drySpaceDistance * 1.08f && elapsed > drySpaceTime,
                                label + " respects the longer stop on reduced grip");
                            if (spaceBrake)
                            {
                                Vector3 stopped = body.position;
                                for (int hold = 0; hold < 40; hold++) Step(0f, 0f, true, false);
                                Check(Vector3.ProjectOnPlane(body.position - stopped, Vector3.up).magnitude < .08f &&
                                    driver.SpeedKmh < .25f, label + " remains at rest while the brake is held");
                            }
                        }
                    }
                    if (environment != null) wetGripProperty.SetValue(environment, 1f);
                    yield return TestAbsControlsAndAirborne(name);
                }
            }
            finally
            {
                asphalt.size = originalPadSize;
                gravel.size = originalGravelSize;
                settings.AbsEnabled = originalAbs;
                if (environment != null)
                {
                    wetGripProperty.SetValue(environment, originalWetGrip);
                    environment.enabled = environmentEnabled;
                }
                customizer.ApplyCarModel(originalModel);
                wheels = GetMember(driver, "wheels") as WheelCollider[];
                driver.TeleportToPose(AsphaltTop, Vector3.forward);
            }
        }

        private static IEnumerator TestAbsControlsAndAirborne(string name)
        {
            yield return SettleOn(asphalt, AsphaltTop, name + " ABS control setup");
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            body.linearVelocity = Vector3.forward * 20f;
            foreach (WheelCollider wheel in wheels) wheel.rotationSpeed = 0f;
            settings.AbsEnabled = false;
            Tick(0f, 0f, true, false);
            bool unmodulated = !driver.AbsActive;
            foreach (WheelCollider wheel in wheels) unmodulated &= wheel.brakeTorque > 100f;
            Check(unmodulated, name + " disabling the existing ABS setting applies unmodulated brake torque immediately");

            settings.AbsEnabled = true;
            Tick(0f, 0f, true, false);
            bool released = driver.AbsActive;
            foreach (WheelCollider wheel in wheels) released &= wheel.brakeTorque < 100f;
            Check(released, name + " reenabling ABS releases the same four locked wheels immediately");

            foreach (WheelCollider wheel in wheels) wheel.rotationSpeed = 20f / wheel.radius * Mathf.Rad2Deg;
            for (int i = 0; i < 5; i++) Tick(0f, 0f, true, false);
            bool recovered = true;
            foreach (WheelCollider wheel in wheels) recovered &= wheel.brakeTorque > 100f;
            Check(recovered, name + " ABS rebuilds useful brake torque within 0.1 s after rolling speed recovers");

            body.linearVelocity = Vector3.back * 8f;
            foreach (WheelCollider wheel in wheels) wheel.rotationSpeed = 0f;
            Tick(1f, 0f, false, false);
            bool reverseReleased = driver.Braking && driver.AbsActive;
            foreach (WheelCollider wheel in wheels) reverseReleased &= wheel.brakeTorque < 100f;
            Check(reverseReleased, name + " ABS also releases locked wheels when braking in reverse");

            MoveBody(AsphaltTop + Vector3.up * 30f, Quaternion.identity);
            Physics.Simulate(Time.fixedDeltaTime); // Invalidate the previous native road contacts.
            simulatedSteps++;
            body.linearVelocity = Vector3.forward * 20f;
            Step(0f, 0f, true, false);
            Check(driver.GroundedWheelCount == 0 &&
                Mathf.Abs(body.linearVelocity.z - 20f) < .05f,
                name + " wheel brakes and residual assist do not stop an airborne car");
        }

        private static IEnumerator TestTractionPerformance()
        {
            var customizer = driver.GetComponent<RoadsterColorCustomizer>();
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            AuroraEnvironmentController environment = AuroraEnvironmentController.Current;
            int originalModel = customizer.CurrentCarModelIndex;
            bool originalTc = settings.TractionControl;
            bool originalEnvironmentEnabled = environment != null && environment.enabled;
            float originalWet = environment != null ? environment.WetGripMultiplier : 1f;
            var wetGripProperty = typeof(AuroraEnvironmentController).GetProperty("WetGripMultiplier");
            Vector3 originalAsphaltSize = asphalt.size, originalGravelSize = gravel.size;
            asphalt.size = gravel.size = new Vector3(65f, 1f, 1400f);
            if (environment != null) environment.enabled = false;
            try
            {
                for (int modelIndex = 0; modelIndex < RoadsterColorCustomizer.CarModelNames.Length; modelIndex++)
                {
                    customizer.ApplyCarModel(modelIndex);
                    wheels = GetMember(driver, "wheels") as WheelCollider[];
                    string name = driver.ModelName;
                    if (environment != null) wetGripProperty.SetValue(environment, 1f);
                    yield return SettleOn(asphalt, AsphaltTop, name + " traction channel setup");
                    body.linearVelocity = Vector3.forward * 8f;
                    foreach (WheelCollider wheel in wheels) wheel.rotationSpeed = 8f / wheel.radius * Mathf.Rad2Deg;
                    settings.TractionControl = false;
                    Tick(1f, 0f, false, false);
                    float[] fullTorque = new float[4];
                    for (int w = 0; w < 4; w++) fullTorque[w] = wheels[w].motorTorque;
                    wheels[0].rotationSpeed = 60f / wheels[0].radius * Mathf.Rad2Deg;
                    settings.TractionControl = true;
                    for (int tick = 0; tick < 4; tick++) Tick(1f, 0f, false, false);
                    Check(driver.TractionIntervention && driver.TractionTorqueReduction > .1f &&
                        wheels[0].motorTorque < fullTorque[0] * .4f && wheels[1].motorTorque > wheels[0].motorTorque * 1.5f,
                        name + " cuts a spinning wheel independently while the gripping wheel keeps useful drive");
                    settings.TractionControl = false;
                    Tick(1f, 0f, false, false);
                    Check(!driver.TractionIntervention && driver.TractionTorqueReduction == 0f &&
                        Near(wheels[0].motorTorque, fullTorque[0], .02f),
                        name + " disabling traction control immediately restores requested torque");

                    settings.TractionControl = true;
                    body.linearVelocity = Vector3.back * 8f;
                    foreach (WheelCollider wheel in wheels) wheel.rotationSpeed = -8f / wheel.radius * Mathf.Rad2Deg;
                    wheels[0].rotationSpeed = -60f / wheels[0].radius * Mathf.Rad2Deg;
                    for (int tick = 0; tick < 4; tick++) Tick(-1f, 0f, false, false);
                    Check(!driver.Braking && driver.TractionIntervention && wheels[0].motorTorque < 0f &&
                        Mathf.Abs(wheels[0].motorTorque) < Mathf.Abs(wheels[1].motorTorque) * .65f,
                        name + " traction control independently meters wheelspin in reverse");

                    MoveBody(AsphaltTop + Vector3.up * 30f, Quaternion.identity);
                    Physics.Simulate(Time.fixedDeltaTime);
                    simulatedSteps++;
                    body.linearVelocity = Vector3.forward * 8f;
                    Step(1f, 0f, false, false);
                    bool unloadedLimited = driver.GroundedWheelCount == 0;
                    foreach (WheelCollider wheel in wheels) unloadedLimited &= wheel.motorTorque > 0f;
                    Check(unloadedLimited && driver.TractionTorqueReduction > .85f &&
                        Mathf.Abs(body.linearVelocity.z - 8f) < .05f,
                        name + " unloaded wheels are limited without applying artificial airborne traction force");
                    driver.TeleportToPose(AsphaltTop, Vector3.forward);
                    Check(!driver.TractionIntervention && driver.TractionTorqueReduction == 0f,
                        name + " teleport clears intervention, lamp hold and per-wheel reduction");

                    foreach (string surface in new[] { "dry", "wet", "dirt" })
                    {
                        if (environment != null) wetGripProperty.SetValue(environment, surface == "wet" ? .78f : 1f);
                        Collider pad = surface == "dirt" ? gravel : asphalt;
                        Vector3 top = (surface == "dirt" ? GravelTop : AsphaltTop) - Vector3.forward * 250f;
                        float uncontrolledSpin = 0f, uncontrolledSpeed = 0f;
                        foreach (bool enabled in new[] { false, true })
                        {
                            settings.TractionControl = enabled;
                            yield return SettleOn(pad, top, name + " " + surface + " TC=" + enabled);
                            for (int warm = 0; warm < 40; warm++) Step(0f, 0f, false, false);
                            float spinIntegral = 0f, maxDeviation = 0f;
                            int interventionSteps = 0, minContacts = 4;
                            for (int tick = 0; tick < 150; tick++)
                            {
                                Step(1f, 0f, false, false);
                                if (driver.TractionIntervention) interventionSteps++;
                                minContacts = Mathf.Min(minContacts, CountContacts(pad));
                                maxDeviation = Mathf.Max(maxDeviation, Mathf.Abs(body.position.x - top.x));
                                foreach (WheelCollider wheel in wheels)
                                {
                                    if (!wheel.GetGroundHit(out WheelHit hit)) continue;
                                    float roadSpeed = Vector3.Dot(body.GetPointVelocity(hit.point), hit.forwardDir);
                                    float tireSpeed = wheel.rpm * wheel.radius * Mathf.PI / 30f;
                                    float spin = Mathf.Max(0f, (tireSpeed - roadSpeed) / Mathf.Max(4f, Mathf.Abs(roadSpeed)) - .35f);
                                    spinIntegral += spin * Time.fixedDeltaTime * .25f;
                                }
                                if (tick % 25 == 24) yield return null;
                            }
                            float finalSpeed = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up).magnitude;
                            Note(name + " " + surface + " TC=" + enabled + " 3 s launch: speed=" +
                                (finalSpeed * 3.6f).ToString("F2") + " km/h; excessSpin=" + spinIntegral.ToString("F3") +
                                "; interventionTicks=" + interventionSteps + "; contacts=" + minContacts +
                                "; maxDeviation=" + maxDeviation.ToString("F3") + " m");
                            Check(minContacts >= 3 && finalSpeed > 3f && maxDeviation < 1.5f,
                                name + " " + surface + " TC=" + enabled + " launches with stable useful acceleration");
                            if (!enabled) { uncontrolledSpin = spinIntegral; uncontrolledSpeed = finalSpeed; }
                            else
                            {
                                Check(spinIntegral < Mathf.Max(.08f, uncontrolledSpin * .80f) && interventionSteps > 0,
                                    name + " " + surface + " traction control reduces excessive real wheelspin by at least 20%");
                                Check(finalSpeed >= uncontrolledSpeed * .80f,
                                    name + " " + surface + " traction control preserves at least 80% of uncontrolled launch speed");
                            }
                        }
                    }
                    settings.TractionControl = true;
                    driver.TeleportToPose(AsphaltTop, Vector3.forward);
                    Check(!driver.TractionIntervention && driver.TractionTorqueReduction == 0f,
                        name + " no traction intervention survives reset");
                }
            }
            finally
            {
                settings.TractionControl = originalTc;
                asphalt.size = originalAsphaltSize;
                gravel.size = originalGravelSize;
                if (environment != null)
                {
                    wetGripProperty.SetValue(environment, originalWet);
                    environment.enabled = originalEnvironmentEnabled;
                }
                customizer.ApplyCarModel(originalModel);
                wheels = GetMember(driver, "wheels") as WheelCollider[];
                driver.TeleportToPose(AsphaltTop, Vector3.forward);
            }
        }

        private static IEnumerator TestSurfaceTransitions()
        {
            Check(!driver.OnDirtSurface, "Four real asphalt contacts start with paved-surface telemetry");
            CheckForwardGrip(1f, "Asphalt contacts use wet-adjusted paved grip");
            // Move the actual body without calling a reset helper, so the subsequent native hits must change the surface state.
            MoveBody(GravelTop + Vector3.up * .14f, Quaternion.identity);
            yield return WaitForSurface(gravel, true, "Asphalt -> gravel");
            float looseGrip = Convert.ToSingle(GetMember(GetMember(driver, "VehicleModel"), "DirtGrip"));
            CheckForwardGrip(looseGrip, "Real gravel contacts apply this model's loose-surface tire grip");
            MoveBody(AsphaltTop + Vector3.up * .14f, Quaternion.identity);
            yield return WaitForSurface(asphalt, false, "Gravel -> asphalt");
            CheckForwardGrip(1f, "Returning to asphalt restores paved tire grip");
        }

        private static IEnumerator WaitForSurface(Collider expected, bool loose, string label)
        {
            double deadline = EditorApplication.timeSinceStartup + 30f;
            int stable = 0;
            for (int attempt = 0; attempt < 360 && EditorApplication.timeSinceStartup < deadline; attempt++)
            {
                Step(0f, 0f, false, false);
                Tick(0f, 0f, false, false);
                stable = CountContacts(expected) == 4 && driver.OnDirtSurface == loose ? stable + 1 : 0;
                if (stable >= 8) break;
                if (attempt % 6 == 5) yield return null;
            }
            Require(stable >= 8 && driver.GroundedWheelCount == 4,
                label + " updates live surface telemetry from four native contacts without a controller reset");
        }

        private static void CheckForwardGrip(float surfaceMultiplier, string label)
        {
            float wet = AuroraEnvironmentController.Current != null ?
                Mathf.Clamp(AuroraEnvironmentController.Current.WetGripMultiplier, .55f, 1f) : 1f;
            bool correct = true;
            foreach (WheelCollider wheel in wheels)
                correct &= Near(wheel.forwardFriction.stiffness, surfaceMultiplier * wet, .006f);
            Check(correct, label);
        }

        private static IEnumerator TestHardResets()
        {
            ArmBoostAndSpin("Hard teleport precondition");
            int step = simulatedSteps, frame = Time.frameCount;
            float charge = driver.NitroLevel;
            driver.TeleportToPose(AsphaltTop, Vector3.forward, keepSpeed: false);
            Check(simulatedSteps == step && Time.frameCount == frame,
                "Hard-teleport assertions run before any further native simulation or render frame");
            CheckHardReset("Hard teleport");
            Check(Near(charge, driver.NitroLevel, .0001f), "A hard teleport stops boost without silently refilling its resource");

            yield return SettleOn(asphalt, AsphaltTop, "Restart setup contact");
            ArmBoostAndSpin("Restart precondition");
            driver.Restart();
            CheckHardReset("Public Restart/SpawnAt");
            Check(Near(driver.NitroLevel, 1f, .0001f), "Public Restart also performs its documented full nitro refill");

            yield return SettleOn(asphalt, AsphaltTop, "Parking setup contact");
            ArmBoostAndSpin("Showcase parking precondition");
            driver.SetShowcaseParked(true);
            CheckHardReset("Showcase parking");
            Check(body.isKinematic && AllWheelEnabled(false), "Showcase parking actually disables wheel physics and parks the Rigidbody");
            driver.SetShowcaseParked(false);
            Check(!body.isKinematic && AllWheelEnabled(true) && RotationsZero() && CommandsZero(),
                "Unparking restores all four wheel colliders without stale wheel spin or commands");

            yield return SettleOn(asphalt, AsphaltTop, "Driving-switch setup contact");
            ArmBoostAndSpin("Driving-switch precondition");
            driver.SetDriving(false);
            CheckHardReset("SetDriving(false)");
            Check(!driver.enabled && body.isKinematic && AllWheelEnabled(false),
                "SetDriving(false) disables the actual controller, body simulation, and wheels");
            driver.SetDriving(true);
            Check(driver.enabled && !body.isKinematic && AllWheelEnabled(true) && RotationsZero() && CommandsZero(),
                "SetDriving(true) restores physics without residual wheel spin or actuation");

            yield return SettleOn(asphalt, AsphaltTop, "Recharge reset setup contact");
            driver.RefillNitro();
            body.linearVelocity = Vector3.forward * 12f;
            for (int i = 0; i < 8; i++) Tick(1f, 0f, false, true);
            Invoke(driver, "UpdateNitroState", 2f, false, 0f, 0f, 0f);
            Invoke(driver, "UpdateNitroState", .02f, false, 0f, 0f, 0f);
            Require(driver.NitroRecharging && !driver.NitroActive && driver.NitroLevel < 1f,
                "The production nitro state machine reaches real recharge telemetry after boost consumption/cooldown");
            driver.TeleportToPose(AsphaltTop, Vector3.forward);
            Check(!driver.NitroRecharging && !driver.NitroActive, "Hard reset clears active recharge telemetry as well as boost");
            yield return SettleOn(asphalt, AsphaltTop, "Keep-speed setup contact");
        }

        private static void ArmBoostAndSpin(string label)
        {
            Require(CountContacts(asphalt) == 4, label + ": four actual asphalt wheel contacts exist before boosting");
            driver.RefillNitro();
            body.linearVelocity = driver.transform.forward * 12f;
            SetMember(driver, "rack", .4f);
            Tick(1f, .4f, false, true);
            Invoke(driver, "UpdateRuntimeVfx", .05f);
            Require(driver.NitroActive && driver.NitroLevel < 1f && driver.GroundedWheelCount == 4 &&
                wheels[0].motorTorque > 0f && Mathf.Abs(wheels[0].steerAngle) > .1f && VfxVisible(),
                label + ": production input processing ignites nitro, drives/steers native wheels, and lights real boost VFX");
            bool seeded = true;
            for (int i = 0; i < wheels.Length; i++)
            {
                float degreesPerSecond = 1800f + i * 137f;
                wheels[i].rotationSpeed = degreesPerSecond;
                // Preserve active motor/steering commands and additionally contaminate the real brake command.
                wheels[i].brakeTorque = 120f + i * 10f;
                seeded &= Near(wheels[i].rotationSpeed, degreesPerSecond, Epsilon) && Mathf.Abs(wheels[i].rpm) > 1f;
            }
            body.angularVelocity = new Vector3(.2f, .4f, .1f);
            Require(seeded, label + ": native rotationSpeed setters establish nonzero wheel speed/RPM immediately, before a physics step" +
                (seeded ? "" : WheelDiagnostics()));
        }

        private static void CheckHardReset(string label)
        {
            bool rotationsZero = RotationsZero(), commandsZero = CommandsZero();
            Check(rotationsZero, label + " immediately zeroes native wheel rotationSpeed AND RPM before the next physics step" +
                (rotationsZero ? "" : WheelDiagnostics()));
            Check(commandsZero, label + " immediately clears native motor, brake, and steering commands" +
                (commandsZero ? "" : WheelDiagnostics()));
            Check(ContactsCleared(), label + " invalidates controller grounded-count/contact/slip caches");
            Check(!driver.NitroActive && !driver.NitroRecharging && !ReadBool(driver, "nitroRequested") && VfxOff(),
                label + " clears boost/recharge/request state and switches off existing boost VFX");
            Check(body.isKinematic || (body.linearVelocity.sqrMagnitude < .0001f && body.angularVelocity.sqrMagnitude < .0001f),
                label + " leaves no Rigidbody linear/angular momentum");
        }

        private static void TestKeepSpeedTeleport()
        {
            ArmBoostAndSpin("Keep-speed precondition");
            var rotations = new float[4];
            var rpm = new float[4];
            for (int i = 0; i < 4; i++) { rotations[i] = wheels[i].rotationSpeed; rpm[i] = wheels[i].rpm; }
            Vector3 before = body.linearVelocity = new Vector3(3f, 0f, 12f);
            int step = simulatedSteps, frame = Time.frameCount;
            driver.TeleportToPose(AsphaltTop + Vector3.forward * 3f, Vector3.right, keepSpeed: true);
            bool preserved = true;
            for (int i = 0; i < 4; i++)
                preserved &= Near(wheels[i].rotationSpeed, rotations[i], Epsilon) && Near(wheels[i].rpm, rpm[i], Epsilon);
            Check(preserved && simulatedSteps == step && Time.frameCount == frame,
                "keepSpeed teleport preserves every native wheel rotation speed/RPM in the same synchronous observation window");
            Check(Vector3.Distance(body.linearVelocity, Vector3.right * before.magnitude) < .03f &&
                body.angularVelocity.sqrMagnitude < .0001f, "keepSpeed retains travel speed along the new heading while removing body angular velocity");
            Check(CommandsZero() && ContactsCleared() && !driver.NitroActive && !driver.NitroRecharging && VfxOff(),
                "keepSpeed preserves momentum while invalidating old contact, command, and boost presentation state");
            driver.TeleportToPose(AsphaltTop, Vector3.forward);
        }

        private static void TestCountdownBeforeUpdate()
        {
            game.StartMode(AuroraPlayMode.RaceCircuit);
            Require(ReadBool(driver, "raceStartHold") && GetMember(game, "race") != null,
                "A real race session establishes the production countdown hold");
            driver.TeleportToPose(AsphaltTop, Vector3.forward);
            Require(ReadBool(driver, "raceStartHold") && !ReadBool(driver, "brake"),
                "Reset during countdown retains the hold but clears the previously sampled brake input");
            driver.RefillNitro();
            // A reset starts at rest. Avoid an unrelated ABS release caused by imposing
            // forward body speed while the freshly reset wheels correctly have zero RPM.
            body.linearVelocity = Vector3.zero;
            int step = simulatedSteps, frame = Time.frameCount;
            // Simulate stale/held input arriving before Update has had a chance to suppress it.
            Tick(1f, 1f, false, true);
            bool held = driver.Braking && !driver.NitroActive && Near(driver.NitroLevel, 1f, .0001f);
            foreach (WheelCollider wheel in wheels)
                held &= Mathf.Abs(wheel.motorTorque) < Epsilon && wheel.brakeTorque > 100f && Mathf.Abs(wheel.steerAngle) < Epsilon;
            Check(held && step == simulatedSteps && frame == Time.frameCount,
                "Countdown FixedUpdate before Update rejects held throttle/steer/boost after reset and applies real wheel brakes");
            Invoke(driver, "SetRaceStartHold", false);
            Tick(1f, 0f, false, true);
            Check(!driver.Braking && driver.NitroActive && wheels[0].motorTorque > 0f,
                "Releasing the same countdown hold restores throttle/nitro in the same fixture (positive control)");
            game.StartMode(AuroraPlayMode.FreeRoam);
            driver.TeleportToPose(AsphaltTop, Vector3.forward);
        }

        private static IEnumerator TestDisableAndReenable()
        {
            yield return SettleOn(asphalt, AsphaltTop, "Disable setup contact");
            driver.SetFirstPersonInteriorView(true);
            object cabin = GetMember(driver, "cabinDetail"), avatar = GetMember(driver, "driverAvatar");
            Require(cabin != null && avatar != null, "First-person lifecycle setup has live cabin and avatar components");
            ArmBoostAndSpin("OnDisable precondition");
            int descendants = driver.GetComponentsInChildren<Transform>(true).Length;
            SetMember(driver, "cabinDetail", null);
            SetMember(driver, "driverAvatar", null);
            try
            {
                driver.enabled = false; // Exercise Unity's real lifecycle callback, not reflected OnDisable.
                Check(CommandsZero() && ContactsCleared() && !driver.NitroActive && !driver.NitroRecharging && VfxOff(),
                    "Actual component disable clears live wheel commands, contact telemetry, boost, and boost VFX immediately");
                Check(GetMember(driver, "cabinDetail") == null && GetMember(driver, "driverAvatar") == null &&
                    driver.GetComponentsInChildren<Transform>(true).Length == descendants,
                    "OnDisable neither resolves missing cabin/avatar caches nor recreates vehicle hierarchy objects");
                driver.enabled = true;
                yield return WaitRenderFrames(2);
                Check(ReferenceEquals(GetMember(driver, "cabinDetail"), cabin) && ReferenceEquals(GetMember(driver, "driverAvatar"), avatar) &&
                    driver.GetComponentsInChildren<Transform>(true).Length == descendants,
                    "Reenabled Update/LateUpdate safely reacquire existing cabin/avatar components without duplicates");
                Tick(1f, 0f, false, false);
                Check(driver.isActiveAndEnabled && !body.isKinematic && wheels[0].motorTorque > 0f,
                    "The same reenabled controller resumes positive native wheel torque");
            }
            finally
            {
                SetMember(driver, "cabinDetail", cabin);
                SetMember(driver, "driverAvatar", avatar);
                driver.enabled = true;
                driver.SetFirstPersonInteriorView(false);
                driver.TeleportToPose(AsphaltTop, Vector3.forward);
            }
        }

        private static IEnumerator TestMissingWheelSlot()
        {
            yield return SettleOn(asphalt, AsphaltTop, "Missing-wheel setup contact");
            WheelCollider removed = wheels[0];
            bool wasEnabled = removed.enabled;
            try
            {
                removed.motorTorque = removed.brakeTorque = 0f;
                removed.enabled = false;
                wheels[0] = null;
                Invoke(driver, "RefreshVehicleModel");
                body.linearVelocity = Vector3.forward * 8f;
                Step(.6f, .3f, false, false);
                Tick(.6f, .3f, false, false);
                Invoke(driver, "LateUpdate");
                Check(driver.GroundedWheelCount >= 1 && driver.GroundedWheelCount <= 3 && wheels[1].motorTorque > 0f,
                    "A missing front wheel slot survives model refresh, real physics, controller FixedUpdate, and visual LateUpdate while surviving wheels still drive");
            }
            finally
            {
                wheels[0] = removed;
                removed.enabled = wasEnabled;
                Invoke(driver, "RefreshVehicleModel");
                driver.TeleportToPose(AsphaltTop, Vector3.forward);
            }
            yield return SettleOn(asphalt, AsphaltTop, "Restored-wheel contact");
        }

        private static void TestManualRecoveryBelowRoof()
        {
            var roofObject = new GameObject("Vehicle Audit Overhead Gantry");
            roofObject.transform.SetParent(fixtureRoot.transform, false);
            roofObject.transform.position = AsphaltTop + Vector3.up * 6f;
            var roof = roofObject.AddComponent<BoxCollider>();
            roof.size = new Vector3(12f, .5f, 12f);
            Func<bool, bool> resetHook = driver.OnResetRequested;
            string originalSurfaceName = asphalt.name;
            try
            {
                driver.OnResetRequested = null;
                Note("Manual-recovery pad before configuration: name='" + originalSurfaceName +
                    "', acceptedRoad=" + (bool)Invoke(driver, "IsRecoveryRoad", asphalt));
                // Generic contact-test pads are not recovery roads. Match the runtime road
                // classification for this fixture rather than changing production eligibility.
                asphalt.name = "Mặt nhựa và nút giao";
                Require(driver.CurrentZone == RoadsterIslandDrive.SpawnZone.Town && !driver.RecoveryBlocked &&
                    (bool)Invoke(driver, "IsRecoveryRoad", asphalt),
                    "Manual recovery runs unblocked in Town on a supported recovery-road fixture");
                MoveBody(AsphaltTop + Vector3.up * .8f, Quaternion.AngleAxis(180f, Vector3.forward));
                Physics.SyncTransforms();
                RaycastHit[] hits = Physics.RaycastAll(AsphaltTop + Vector3.up * 14f, Vector3.down, 20f,
                    ~0, QueryTriggerInteraction.Ignore);
                bool sawRoad = false, sawRoof = false;
                var hitDetails = new List<string>();
                foreach (RaycastHit hit in hits)
                {
                    sawRoad |= hit.collider == asphalt;
                    sawRoof |= hit.collider == roof;
                    hitDetails.Add(hit.collider.name + " at " + hit.point.ToString("F3"));
                }
                RaycastHit preferred = (RaycastHit)Invoke(driver, "FindGroundHitNear", body.position, true);
                Note("Manual-recovery candidates: " + string.Join("; ", hitDetails) +
                    "; preferred=" + (preferred.collider != null ? preferred.collider.name : "<none>") +
                    " at " + preferred.point.ToString("F3") + "; pre-reset pose=" + body.position.ToString("F3"));
                Require(sawRoad && sawRoof, "Recovery fixture has both real road and overhead gantry ray hits at the same coordinates");
                object[] recoveryArgs = { body.position, Vector3.forward, null };
                bool supported = (bool)Invoke(driver, "TryRecoveryGround", recoveryArgs);
                RaycastHit supportedGround = (RaycastHit)recoveryArgs[2];
                Require(preferred.collider == asphalt && supported && supportedGround.collider == asphalt,
                    "The road below the gantry wins height selection, passes cross-track support checks, and has an unoccupied vehicle-sized recovery box");
                Invoke(driver, "RequestRecovery", false);
                Note("Manual-recovery outcome: expected=" + (AsphaltTop + Vector3.up * .14f).ToString("F3") +
                    "; actual=" + body.position.ToString("F3") + "; upright=" +
                    Vector3.Dot(driver.transform.up, Vector3.up).ToString("F4") +
                    "; zone=" + driver.CurrentZone + "; blocked=" + driver.RecoveryBlocked);
                Check(Mathf.Abs(body.position.y - (AsphaltTop.y + .14f)) < .04f &&
                    Vector2.Distance(new Vector2(body.position.x, body.position.z),
                        new Vector2(AsphaltTop.x, AsphaltTop.z)) < .04f &&
                    Vector3.Dot(driver.transform.up, Vector3.up) > .99f,
                    "Manual recovery rights the car onto the nearby road instead of the higher gantry roof");
            }
            finally
            {
                asphalt.name = originalSurfaceName;
                driver.OnResetRequested = resetHook;
                roof.enabled = false;
                UnityEngine.Object.Destroy(roofObject);
            }
        }

        private static IEnumerator TestBlockedSpawnRecovery()
        {
            const float townY = 900f;
            float[] originalOffsets = { 0f, 11f, -11f, 22f, -22f, 33f, -33f };
            float[] fallbackOffsets = { 44f, -44f, 55f, -55f, 66f, -66f, 77f, -77f,
                88f, -88f, 99f, -99f, 110f, -110f };
            Vector3 origin = new Vector3(RoadsterIslandDrive.TownRoadsideSpawn.x, townY,
                RoadsterIslandDrive.TownRoadsideSpawn.y);
            Vector3 heading = Vector3.right;
            var blockers = new List<GameObject>();
            Func<bool, bool> resetHook = driver.OnResetRequested;
            try
            {
                driver.OnResetRequested = null;
                yield return SettleOn(asphalt, AsphaltTop, "Blocked-spawn setup contact");

                int originalRoadCount = 0;
                foreach (float offset in originalOffsets)
                {
                    RaycastHit hit = SpawnGroundAt(origin, heading, offset);
                    if (hit.collider != null && (bool)Invoke(driver, "IsRecoveryRoad", hit.collider)) originalRoadCount++;
                }
                int fallbackRoadCount = 0;
                foreach (float offset in fallbackOffsets)
                {
                    RaycastHit hit = SpawnGroundAt(origin, heading, offset);
                    if (hit.collider != null && (bool)Invoke(driver, "IsSupportedSpawnSurface", hit.collider,
                        RoadsterIslandDrive.SpawnZone.Town)) fallbackRoadCount++;
                }
                Require(originalRoadCount == originalOffsets.Length && fallbackRoadCount > 0,
                    "Native town-road raycasts expose all seven original spawn slots and at least one supported fallback slot " +
                    "(original=" + originalRoadCount + ", fallback=" + fallbackRoadCount + ")");

                foreach (float offset in originalOffsets)
                    blockers.Add(CreateSpawnBlocker(origin, heading, offset, "Original slot blocker"));
                Physics.SyncTransforms();
                driver.SpawnAt(RoadsterIslandDrive.SpawnZone.Town, parkForShowcase: false);
                Vector2 firstFallback = new Vector2(body.position.x - origin.x, body.position.z - origin.z);
                Check(!driver.RecoveryBlocked && firstFallback.magnitude > 33f && firstFallback.magnitude <= 112f &&
                    (bool)Invoke(driver, "IsSupportedSpawnSurface",
                        ((RaycastHit)Invoke(driver, "FindGroundHitNear", body.position, true)).collider,
                        RoadsterIslandDrive.SpawnZone.Town),
                    "Blocking the original seven native spawn boxes places the vehicle on a farther supported road slot");

                foreach (GameObject blocker in blockers) blocker.SetActive(false);
                blockers.Clear();
                foreach (float offset in originalOffsets)
                    blockers.Add(CreateSpawnBlocker(origin, heading, offset, "Exhausted original slot blocker"));
                foreach (float offset in fallbackOffsets)
                {
                    RaycastHit hit = SpawnGroundAt(origin, heading, offset);
                    if (hit.collider != null && (bool)Invoke(driver, "IsSupportedSpawnSurface", hit.collider,
                        RoadsterIslandDrive.SpawnZone.Town))
                        blockers.Add(CreateSpawnBlocker(origin, heading, offset, "Exhausted fallback slot blocker"));
                }
                Physics.SyncTransforms();

                Vector3 beforeFailure = body.position;
                driver.SpawnAt(RoadsterIslandDrive.SpawnZone.Town, parkForShowcase: false);
                Check(driver.RecoveryBlocked && Vector3.Distance(body.position, beforeFailure) < .02f,
                    "When every supported native spawn slot is blocked, spawn leaves the car in place and exposes RecoveryBlocked");

                Tick(1f, 1f, false, true);
                bool safelyHeld = driver.Braking && !driver.NitroActive;
                foreach (WheelCollider wheel in wheels)
                    safelyHeld &= Mathf.Abs(wheel.motorTorque) < Epsilon &&
                        Mathf.Abs(wheel.steerAngle) < Epsilon && wheel.brakeTorque > 100f;
                Check(safelyHeld,
                    "A blocked recovery applies brakes and suppresses throttle, steering, and nitro until a safe slot opens");

                yield return SettleOn(asphalt, AsphaltTop, "Falling blocked-recovery setup contact");
                ArmBoostAndSpin("Falling blocked-recovery precondition");
                Vector3 fallenPosition = new Vector3(AsphaltTop.x, -2f, AsphaltTop.z);
                MoveBody(fallenPosition, Quaternion.identity);
                Require(driver.CurrentZone == RoadsterIslandDrive.SpawnZone.Town &&
                    body.position.y < -.8f && !driver.RecoveryBlocked && driver.NitroActive &&
                    wheels[0].motorTorque > 0f && Mathf.Abs(wheels[0].steerAngle) > .1f && VfxVisible(),
                    "The falling fixture retains prior active native wheel actuation, nitro, and VFX below the recovery plane while town spawn candidates remain blocked");

                float nitroBeforeFailure = driver.NitroLevel;
                int stepBeforeFailure = simulatedSteps, frameBeforeFailure = Time.frameCount;
                Tick(1f, 1f, false, true);
                Check(BlockedRecoveryHeld() && Vector3.Distance(body.position, fallenPosition) < .02f &&
                    Near(driver.NitroLevel, nitroBeforeFailure, .0001f) &&
                    simulatedSteps == stepBeforeFailure && Time.frameCount == frameBeforeFailure,
                    "A failed falling recovery immediately clears prior throttle/steering/nitro/VFX and applies wheel brakes before Update or another native physics step");

                float retryAt = Convert.ToSingle(GetMember(driver, "nextRecoveryAttemptTime"));
                Tick(1f, 1f, false, true);
                Check(BlockedRecoveryHeld() && Mathf.Approximately(retryAt,
                    Convert.ToSingle(GetMember(driver, "nextRecoveryAttemptTime"))) &&
                    Near(driver.NitroLevel, nitroBeforeFailure, .0001f),
                    "A throttled falling recovery continues rejecting held throttle/steering/nitro and holding native wheel brakes without draining boost");
                Invoke(driver, "RequestRecovery", true);
                Check(driver.RecoveryBlocked && Mathf.Approximately(retryAt,
                    Convert.ToSingle(GetMember(driver, "nextRecoveryAttemptTime"))),
                    "Repeated automatic recovery within the retry window is throttled");

                yield return WaitUntil(() => Time.unscaledTime >= retryAt, 5f,
                    "The bounded recovery retry delay elapses while the fixture holds timeScale at zero");
                Invoke(driver, "RequestRecovery", true);
                float nextRetryAt = Convert.ToSingle(GetMember(driver, "nextRecoveryAttemptTime"));
                Check(driver.RecoveryBlocked && nextRetryAt > retryAt,
                    "An exhausted retry remains observable and schedules only the next bounded retry");

                foreach (GameObject blocker in blockers) if (blocker != null) blocker.SetActive(false);
                Physics.SyncTransforms();
                yield return WaitUntil(() => !driver.RecoveryBlocked &&
                    Vector3.Distance(body.position, beforeFailure) > 10f, 5f,
                    "A bounded automatic retry recovers after spawn space clears");
                RaycastHit recoveredGround = (RaycastHit)Invoke(driver, "FindGroundHitNear", body.position, true);
                Check(!driver.RecoveryBlocked && recoveredGround.collider != null &&
                    (bool)Invoke(driver, "IsSupportedSpawnSurface", recoveredGround.collider,
                        RoadsterIslandDrive.SpawnZone.Town) && Vector3.Distance(body.position, beforeFailure) > 10f,
                    "The throttled retry clears RecoveryBlocked after blockers are removed and returns to supported road");
            }
            finally
            {
                driver.OnResetRequested = resetHook;
                foreach (GameObject blocker in blockers) if (blocker != null) blocker.SetActive(false);
                Physics.SyncTransforms();
                driver.TeleportToPose(AsphaltTop, Vector3.forward);
            }
        }

        private static bool BlockedRecoveryHeld()
        {
            bool held = driver.RecoveryBlocked && driver.Braking && !driver.NitroActive &&
                !driver.NitroRecharging && !ReadBool(driver, "nitroRequested") && VfxOff();
            foreach (WheelCollider wheel in wheels)
                held &= wheel != null && Mathf.Abs(wheel.motorTorque) < Epsilon &&
                    Mathf.Abs(wheel.steerAngle) < Epsilon && wheel.brakeTorque > 100f;
            return held;
        }

        private static RaycastHit SpawnGroundAt(Vector3 origin, Vector3 heading, float station) =>
            (RaycastHit)Invoke(driver, "FindGroundHit", origin + heading * station);

        private static GameObject CreateSpawnBlocker(Vector3 origin, Vector3 heading, float station, string label)
        {
            RaycastHit ground = SpawnGroundAt(origin, heading, station);
            if (ground.collider == null) throw new InvalidOperationException("No native road under spawn fixture at station " + station);
            var blocker = new GameObject(label + " " + station.ToString("F0"));
            blocker.transform.SetParent(fixtureRoot.transform, false);
            blocker.transform.SetPositionAndRotation(ground.point + Vector3.up * 1.15f,
                Quaternion.LookRotation(heading, Vector3.up));
            var collider = blocker.AddComponent<BoxCollider>();
            collider.size = new Vector3(3.4f, 2.3f, 7.8f);
            var blockerBody = blocker.AddComponent<Rigidbody>();
            blockerBody.isKinematic = true;
            blockerBody.useGravity = false;
            return blocker;
        }

        private static IEnumerator TestAllVehiclesRestStability()
        {
            var customizer = driver.GetComponent<RoadsterColorCustomizer>();
            Require(customizer != null, "Rest stability audit requires RoadsterColorCustomizer to cycle all 5 vehicles");
            int originalModel = customizer.CurrentCarModelIndex;
            try
            {
                for (int i = 0; i < RoadsterColorCustomizer.CarModelNames.Length; i++)
                {
                    string name = RoadsterColorCustomizer.CarModelNames[i];
                    customizer.ApplyCarModel(i);
                    wheels = GetMember(driver, "wheels") as WheelCollider[];
                    Require(wheels != null && wheels.Length == 4 && AllWheelsPresent(),
                        "Rest stability (" + name + "): four WheelColliders present after model switch");
                    yield return SettleOn(asphalt, AsphaltTop, "Rest stability settle (" + name + ")");

                    // Allow initial drop damping to finish before measuring 100 rest ticks (2.0 s at 50 Hz).
                    for (int warm = 0; warm < 25; warm++)
                    {
                        Step(0f, 0f, false, false);
                        if (warm % 10 == 9) yield return null;
                    }

                    float yMin = body.position.y, yMax = body.position.y;
                    float maxAbsVy = 0f, maxRollDeg = 0f;
                    int minContacts = 4;
                    for (int tick = 0; tick < 100; tick++)
                    {
                        Step(0f, 0f, false, false);
                        float y = body.position.y;
                        if (y < yMin) yMin = y;
                        if (y > yMax) yMax = y;
                        float absVy = Mathf.Abs(body.linearVelocity.y);
                        if (absVy > maxAbsVy) maxAbsVy = absVy;
                        float rollDeg = Mathf.Abs(Mathf.Asin(Mathf.Clamp(Vector3.Dot(driver.transform.right, Vector3.up), -1f, 1f)) * Mathf.Rad2Deg);
                        if (rollDeg > maxRollDeg) maxRollDeg = rollDeg;
                        int contacts = CountContacts(asphalt);
                        if (contacts < minContacts) minContacts = contacts;
                        if (tick % 10 == 9) yield return null;
                    }

                    float ySpan = yMax - yMin;
                    Note("Rest stability (" + name + "): minContacts=" + minContacts + ", max|vy|=" + maxAbsVy.ToString("F4") +
                        " m/s, ySpan=" + (ySpan * 1000f).ToString("F2") + " mm, maxRoll=" + maxRollDeg.ToString("F3") + " deg");
                    Check(minContacts == 4 && maxAbsVy < .08f && ySpan < .015f && maxRollDeg < 1.2f,
                        "Rest stability (" + name + "): parked vehicle stays planted over 100 physics ticks with zero bounce/tilt" +
                        " (contacts=" + minContacts + ", max|vy|=" + maxAbsVy.ToString("F4") + ", ySpan=" + ySpan.ToString("F4") +
                        ", maxRoll=" + maxRollDeg.ToString("F3") + ")");
                }
            }
            finally
            {
                customizer.ApplyCarModel(originalModel);
                wheels = GetMember(driver, "wheels") as WheelCollider[];
                driver.TeleportToPose(AsphaltTop, Vector3.forward);
            }
            yield return SettleOn(asphalt, AsphaltTop, "Post rest-stability restore");
        }

        private static IEnumerator TestDecorativeColliders()
        {
            var visuals = driver.GetComponent<RoadsterWheelVisuals>();
            Require(visuals != null, "The live vehicle contains its production wheel-visual builder");
            var probe = new GameObject("Vehicle Audit Decorative Suspension Probe");
            probe.transform.SetParent(fixtureRoot.transform, false);
            probe.transform.position = AsphaltTop + Vector3.up * 10f;
            Invoke(visuals, "EnsureCoiloverSuspensionStruts", probe.transform, 0);
            Collider[] decorative = probe.GetComponentsInChildren<Collider>(true);
            bool disabled = decorative.Length > 0;
            foreach (Collider collider in decorative) disabled &= !collider.enabled;
            Check(disabled, "The production suspension builder disables every native primitive collider immediately, before deferred Destroy");
            yield return WaitUntil(() => probe == null || probe.GetComponentsInChildren<Collider>(true).Length == 0, 10f,
                "Decorative suspension colliders are subsequently destroyed by the real Play Mode lifecycle");
            UnityEngine.Object.Destroy(probe);
        }

        private static void Tick(float throttle, float steering, bool brake, bool nitro)
        {
            SetMember(driver, "pedal", throttle);
            SetMember(driver, "steering", steering);
            SetMember(driver, "brake", brake);
            SetMember(driver, "nitroRequested", nitro);
            Invoke(driver, "FixedUpdate");
        }

        private static void Step(float throttle, float steering, bool brake, bool nitro)
        {
            if (Physics.simulationMode != SimulationMode.Script || Time.timeScale != 0f)
                throw new InvalidOperationException("Controlled native stepping lost its script-simulation/time-scale isolation");
            Tick(throttle, steering, brake, nitro);
            Physics.SyncTransforms();
            Physics.Simulate(Time.fixedDeltaTime);
            simulatedSteps++;
        }

        private static void MoveBody(Vector3 position, Quaternion rotation)
        {
            driver.transform.SetPositionAndRotation(position, rotation);
            body.position = position;
            body.rotation = rotation;
            body.linearVelocity = body.angularVelocity = Vector3.zero;
            body.WakeUp();
            Physics.SyncTransforms();
        }

        private static int CountContacts(Collider expected)
        {
            int count = 0;
            foreach (WheelCollider wheel in wheels)
                if (wheel != null && wheel.enabled && wheel.GetGroundHit(out WheelHit hit) && hit.collider == expected) count++;
            return count;
        }

        private static bool AllWheelsPresent()
        {
            foreach (WheelCollider wheel in wheels) if (wheel == null) return false;
            return true;
        }

        private static bool AllWheelEnabled(bool expected)
        {
            foreach (WheelCollider wheel in wheels) if (wheel == null || wheel.enabled != expected) return false;
            return true;
        }

        private static bool RotationsZero()
        {
            foreach (WheelCollider wheel in wheels)
                if (wheel == null || !Near(wheel.rotationSpeed, 0f, Epsilon) || !Near(wheel.rpm, 0f, Epsilon)) return false;
            return true;
        }

        private static bool CommandsZero()
        {
            foreach (WheelCollider wheel in wheels)
                if (wheel == null || !Near(wheel.motorTorque, 0f, Epsilon) || !Near(wheel.brakeTorque, 0f, Epsilon) ||
                    !Near(wheel.steerAngle, 0f, Epsilon)) return false;
            return true;
        }

        private static string WheelDiagnostics()
        {
            var values = new List<string>();
            for (int i = 0; i < wheels.Length; i++)
            {
                WheelCollider wheel = wheels[i];
                values.Add(wheel == null ? i + ":missing" : i + ":deg/s=" + wheel.rotationSpeed.ToString("F3") +
                    ",rpm=" + wheel.rpm.ToString("F3") + ",motor=" + wheel.motorTorque.ToString("F2") +
                    ",brake=" + wheel.brakeTorque.ToString("F2") + ",steer=" + wheel.steerAngle.ToString("F2"));
            }
            return " [" + string.Join("; ", values) + "]";
        }

        private static bool ContactsCleared()
        {
            var grounded = GetMember(driver, "wheelGrounded") as bool[];
            var hits = GetMember(driver, "wheelHits") as WheelHit[];
            if (grounded == null || hits == null || grounded.Length != 4 || hits.Length != 4 ||
                driver.GroundedWheelCount != 0 || driver.PeakForwardSlip != 0f || driver.PeakSideSlip != 0f) return false;
            for (int i = 0; i < 4; i++) if (grounded[i] || hits[i].collider != null) return false;
            return true;
        }

        private static bool VfxVisible()
        {
            var cones = GetMember(driver, "nitroOuterCones") as Transform[];
            var light = GetMember(driver, "nitroRearLight") as Light;
            if (cones == null || cones.Length != 2 || light == null || !light.enabled || light.intensity <= 0f) return false;
            foreach (Transform cone in cones) if (cone == null || !cone.gameObject.activeSelf) return false;
            return true;
        }

        private static bool VfxOff()
        {
            foreach (string name in new[] { "nitroOuterCones", "nitroInnerCones" })
            {
                var cones = GetMember(driver, name) as Transform[];
                if (cones == null || cones.Length != 2) return false;
                foreach (Transform cone in cones) if (cone == null || cone.gameObject.activeSelf) return false;
            }
            var light = GetMember(driver, "nitroRearLight") as Light;
            if (light == null || light.enabled || light.intensity > Epsilon ||
                Convert.ToSingle(GetMember(driver, "nitroVfxIntensity")) > Epsilon) return false;
            object trail = GetMember(driver, "nitroTrailEmitter");
            return trail == null || !ReadBool(trail, "isEmitting");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float seconds, string label)
        {
            double deadline = EditorApplication.timeSinceStartup + seconds;
            while (!condition() && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(condition(), label);
        }

        private static IEnumerator WaitRenderFrames(int count)
        {
            int target = Time.frameCount + count;
            double deadline = EditorApplication.timeSinceStartup + 15f;
            while (Time.frameCount < target && EditorApplication.timeSinceStartup < deadline) yield return null;
            Require(Time.frameCount >= target, "Play Mode advances render frames with unscaled timeout while physics is controlled");
        }

        private static void CleanupEnvironment()
        {
            if (fixtureRoot != null)
            {
                fixtureRoot.SetActive(false);
                UnityEngine.Object.Destroy(fixtureRoot);
                fixtureRoot = null;
            }
            if (terrainData != null) UnityEngine.Object.Destroy(terrainData);
            if (!environmentSaved) return;
            try
            {
                if (driver != null) { driver.enabled = true; driver.SetFirstPersonInteriorView(false); }
                if (game != null) game.OpenLobby();
            }
            finally
            {
                if (body != null) body.interpolation = savedInterpolation;
                if (game != null) game.enabled = savedGameEnabled;
                Physics.simulationMode = savedSimulationMode;
                Time.timeScale = savedTimeScale;
                environmentSaved = false;
            }
        }

        private static void Check(bool success, string label)
        {
            if (state == null) state = LoadState();
            state.checks.Add((success ? "PASS: " : "FAIL: ") + label);
            if (!success) state.failed = true;
            SaveState();
        }

        private static void Require(bool success, string label)
        {
            Check(success, label);
            if (!success) throw new InvalidOperationException("Audit precondition failed: " + label);
        }

        private static void Note(string text)
        {
            state.checks.Add("NOTE: " + text);
            SaveState();
        }

        private static void SaveState() => SessionState.SetString(StateKey, JsonUtility.ToJson(state));

        private static AuditState LoadState()
        {
            string json = SessionState.GetString(StateKey, "");
            return string.IsNullOrEmpty(json) ? new AuditState() : JsonUtility.FromJson<AuditState>(json) ?? new AuditState();
        }

        private static void ScheduleFinish()
        {
            if (finishScheduled) return;
            finishScheduled = true;
            EditorApplication.delayCall += FinishAfterCleanup;
        }

        private static void FinishAfterCleanup()
        {
            state = LoadState();
            WriteReport();
            Application.logMessageReceived -= OnLogMessage;
            SessionState.SetBool(ExitKey, false);
            SessionState.SetBool(ArmedKey, false);
            SessionState.SetBool(BrakingOnlyKey, false);
            SessionState.SetBool(TractionOnlyKey, false);
            EditorApplication.Exit(state.failed ? 1 : 0);
        }

        private static void WriteReport()
        {
            if (state == null) state = LoadState();
            string report = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "AuroraVehiclePlayModeAudit.txt");
            var lines = new List<string> { "Outcome: " + (state.failed ? "FAIL" : "PASS") };
            lines.AddRange(state.checks);
            foreach (string error in state.errors) lines.Add("FAIL: Unity log: " + error);
            File.WriteAllLines(report, lines.ToArray());
            Debug.Log("Aurora vehicle Play Mode audit report: " + report);
        }

        private static object Invoke(object target, string name, params object[] args)
        {
            Type type = target.GetType();
            for (Type current = type; current != null; current = current.BaseType)
            {
                foreach (MethodInfo method in current.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                    BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (method.Name != name || method.GetParameters().Length != args.Length) continue;
                    try { return method.Invoke(method.IsStatic ? null : target, args); }
                    catch (TargetInvocationException error) { throw new InvalidOperationException(type.Name + "." + name + " failed", error.InnerException ?? error); }
                }
            }
            throw new MissingMethodException(type.FullName, name + "(" + args.Length + " arguments)");
        }

        private static object GetMember(object target, string name)
        {
            if (target == null) throw new ArgumentNullException(nameof(target), name);
            for (Type current = target.GetType(); current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(target);
                PropertyInfo property = current.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (property != null) return property.GetValue(target);
            }
            throw new MissingMemberException(target.GetType().FullName, name);
        }

        private static void SetMember(object target, string name, object value)
        {
            for (Type current = target.GetType(); current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) { field.SetValue(target, value); return; }
            }
            throw new MissingFieldException(target.GetType().FullName, name);
        }

        private static bool ReadBool(object target, string name) => Convert.ToBoolean(GetMember(target, name));
        private static bool Near(float a, float b, float tolerance) => !float.IsNaN(a) && !float.IsNaN(b) && Mathf.Abs(a - b) <= tolerance;
    }
}
#endif
