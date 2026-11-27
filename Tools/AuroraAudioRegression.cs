// Copied into an isolated Unity fixture by Run-AuroraAudioRegression.ps1.
// This file deliberately lives outside Assets in the source project.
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
    /// <summary>
    /// Isolated Play Mode regression harness for the Aurora Island entry flow and runtime audio.
    /// Reflection is intentionally confined to this test fixture so private runtime state can be
    /// observed without adding test hooks or changing production components.
    /// </summary>
    [InitializeOnLoad]
    public static class AuroraAudioRegression
    {
        private const string ReportName = "AuroraAudioRegression.txt";
        private static readonly List<string> Results = new List<string>();
        private static readonly List<string> RuntimeErrors = new List<string>();
        private static readonly Stack<IEnumerator> RoutineStack = new Stack<IEnumerator>();
        private static bool finished;
        private static bool failed;
        private static bool playExitRequested;
        private static GameObject userListenerHost;
        private static AudioListener userOwnedListener;
        private static int checks;

        static AuroraAudioRegression()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Tools/Validation/Run Aurora Audio PlayMode Regression")]
        public static void RunBatch()
        {
            Results.Clear();
            RuntimeErrors.Clear();
            checks = 0;
            failed = false;
            finished = false;
            playExitRequested = false;
            userListenerHost = null;
            userOwnedListener = null;

            try
            {
                SessionState.SetBool("RoadsterShowroomValidation.Active", false);
                string scene = Path.Combine(Application.dataPath, "01_Canh/MainScene.unity");
                EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception ex)
            {
                Record("FAIL: Could not start isolated Play Mode: " + ex);
                WriteReport("STARTUP FAILED");
                EditorApplication.Exit(1);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                Application.logMessageReceived += OnLogMessage;
                RoutineStack.Clear();
                RoutineStack.Push(RunRegression());
                EditorApplication.update -= Advance;
                EditorApplication.update += Advance;
            }
            else if (state == PlayModeStateChange.EnteredEditMode && playExitRequested)
            {
                Application.logMessageReceived -= OnLogMessage;
                EditorApplication.update -= Advance;
                EditorApplication.delayCall += FinishAfterCleanup;
            }
        }

        private static void OnLogMessage(string message, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            // Unity's editor Search indexer can throw while a fresh fixture starts;
            // it is outside the game assemblies and not a gameplay regression.
            if (stackTrace != null && stackTrace.Contains("UnityEditor.Search.SearchDatabase")) return;
            RuntimeErrors.Add(type + ": " + message + (string.IsNullOrEmpty(stackTrace) ? "" : "\n" + stackTrace));
        }

        private static void Advance()
        {
            if (RoutineStack.Count == 0 || finished) return;
            try
            {
                while (RoutineStack.Count > 0)
                {
                    IEnumerator current = RoutineStack.Peek();
                    if (!current.MoveNext())
                    {
                        RoutineStack.Pop();
                        continue;
                    }
                    if (current.Current is IEnumerator nested)
                    {
                        RoutineStack.Push(nested);
                        continue;
                    }
                    return;
                }
            }
            catch (Exception ex)
            {
                Record("FAIL: Unhandled regression harness exception: " + ex);
                failed = true;
            }

            if (RuntimeErrors.Count != 0)
            {
                failed = true;
                for (int i = 0; i < RuntimeErrors.Count; i++)
                    Record("RUNTIME " + RuntimeErrors[i]);
            }

            finished = true;
            playExitRequested = true;
            EditorApplication.isPlaying = false;
        }

        private static IEnumerator RunRegression()
        {
            Record("PlayerPrefs identity: " + Application.companyName + "/" + Application.productName);
            Record("Boot: opened MainScene and waiting for its normal transfer into AuroraIsland.");
            yield return WaitUntil(() => SceneManager.GetActiveScene().name == "AuroraIsland" &&
                UnityEngine.Object.FindAnyObjectByType<AuroraIslandCamera>() != null &&
                UnityEngine.Object.FindAnyObjectByType<AuroraGameModeController>() != null &&
                UnityEngine.Object.FindAnyObjectByType<RoadsterIslandDrive>() != null &&
                UnityEngine.Object.FindAnyObjectByType<RoadsterHUD>() != null &&
                AuroraAudioSystem.HasRuntimeClips, 100f,
                "MainScene -> AuroraIsland boot and player attachment");

            AuroraIslandCamera island = UnityEngine.Object.FindAnyObjectByType<AuroraIslandCamera>();
            AuroraGameModeController game = UnityEngine.Object.FindAnyObjectByType<AuroraGameModeController>();
            AuroraAudioSystem audio = AuroraAudioSystem.Instance;
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            RoadsterIslandDrive driver = FindDriver(game);
            RoadsterHUD hud = FindHud(game);

            Check(SceneManager.GetActiveScene().name == "AuroraIsland", "Entry scene finishes in AuroraIsland");
            Check(island != null, "Island camera/runtime bootstrap exists");
            Check(game != null, "Game-mode controller exists");
            Check(driver != null, "Player vehicle attaches to island camera");
            Check(hud != null, "Player HUD attaches to island vehicle");
            Check(audio != null && AuroraAudioSystem.HasRuntimeClips, "Audio system initialized generated clips");
            Check(AuroraAudioSystem.ActiveListenerCount == 1, "Exactly one active AudioListener");

            if (island == null || game == null || driver == null || hud == null || audio == null || settings == null)
                yield break;

            TestGeneratedClips(audio);
            TestSoundEntrypoints(audio);
            TestPooledVoiceSpatialIndependence(audio);
            TestPooledVoiceReuse(audio);
            TestVehicleAudio(driver);
            TestAudioSliderBoundaries();
            yield return TestAudioSettings(settings, audio);
            yield return TestImpactAndLandingRoutes(settings, audio);
            TestSettingsScrollLayout();
            TestControlHintLayoutMatrix(settings);

            // Cycle through every shipped player model via the same HUD API used by the game.
            RoadsterColorCustomizer customizer = hud.GetComponent<RoadsterColorCustomizer>();
            for (int model = 0; model < 5; model++)
            {
                hud.SwitchModel(model);
                yield return null;
                Check(customizer != null && customizer.CurrentCarModelIndex == model,
                    "Vehicle model switch " + model + " applies to the live island car");
                CheckMotorClip(driver, model);
            }

            TestTeleport(driver);
            TestCameraCycle(island, settings);
            yield return TestContactCueStateTransitions(game, driver, audio);
            yield return TestAirborneContactAudio(game, driver, settings);
            yield return TestWeatherTransitions(settings, audio);
            yield return TestPauseAndMap(island, game, audio);
            yield return TestAudioHostLifecycle(audio);

            // All four advertised runtime modes.  The three race modes exercise the real session,
            // countdown, continuous GPS progression, finish, restart, and lobby teardown.
            yield return TestFreeRoam(game, island, audio);
            yield return TestRaceMode(game, AuroraPlayMode.RaceCircuit, false);
            yield return TestRaceMode(game, AuroraPlayMode.RaceDirtPass, false);
            yield return TestRaceMode(game, AuroraPlayMode.RaceStreet, true);

            game.OpenLobby();
            yield return WaitFrames(2);
            Check(game.Mode == AuroraPlayMode.Lobby, "Final return-to-lobby leaves mode in Lobby");
            Check(GetRace(game) == null, "Returning to lobby disposes the active race session");
            CheckTrafficOpen();
            Check(CountRaceRoots() == 0, "Race root and rival objects are torn down in lobby");

            // Prove modal pause blocks world simulation/audio but leaves the dedicated UI voice
            // route available.  This is signal/state validation, not a claim of audible listening.
            AuroraSettingsOverlay.Open(0);
            yield return WaitFrames(3);
            Check(AuroraSettingsOverlay.IsOpen && Mathf.Approximately(Time.timeScale, 0f),
                "Settings overlay opens and pauses game time");
            CheckWorldPaused(audio, "Settings overlay");
            TestUiVoiceWhilePaused(audio);
            AuroraSettingsOverlay.Close();
            yield return WaitFrames(3);
            Check(!AuroraSettingsOverlay.IsOpen && Time.timeScale > 0f, "Settings overlay closes and restores time");

            Check(AuroraAudioSystem.ActiveListenerCount == 1, "Listener uniqueness remains after all mode changes");

            // Exercise the ordinary scene transition a second time from the live island, then
            // confirm persistent runtime services survive while scene-owned objects are replaced.
            yield return ReloadIslandViaEntryScene("AuroraIsland -> MainScene -> AuroraIsland scene round trip");
            AuroraAudioSystem reloadedAudio = AuroraAudioSystem.Instance;
            Check(reloadedAudio != null && ReferenceEquals(audio, reloadedAudio),
                "Audio singleton survives island/main-scene round trip without duplication");
            Check(AuroraAudioSystem.ActiveListenerCount == 1,
                "Scene round trip restores exactly one active AudioListener");
            AuroraAudioSystem[] runtimeAudioObjects = Resources.FindObjectsOfTypeAll<AuroraAudioSystem>();
            int runtimeAudioCount = 0;
            for (int i = 0; i < runtimeAudioObjects.Length; i++)
                if (runtimeAudioObjects[i] != null && !EditorUtility.IsPersistent(runtimeAudioObjects[i])) runtimeAudioCount++;
            Check(runtimeAudioCount == 1,
                "Scene round trip leaves exactly one audio-system component");

            userListenerHost = new GameObject("Regression User-owned AudioListener");
            UnityEngine.Object.DontDestroyOnLoad(userListenerHost);
            userOwnedListener = userListenerHost.AddComponent<AudioListener>();
            SetMember(audio, "nextListenerScanTime", 0f);
            Invoke(FindMethod(typeof(AuroraAudioSystem), "RefreshAudioListener", 0), audio, Array.Empty<object>());
            Check(userOwnedListener != null && !userOwnedListener.enabled && AuroraAudioSystem.ActiveListenerCount == 1,
                "Audio bootstrap disables a second user-owned listener while preserving the active-camera listener");

            yield return ReloadIslandViaEntryScene("Scene transition retains and suppresses the user-owned secondary listener");
            Check(userOwnedListener != null && !userOwnedListener.enabled && AuroraAudioSystem.ActiveListenerCount == 1,
                "Only the active scene camera listens after a scene round trip");

            audio.SendMessage("Cleanup", SendMessageOptions.DontRequireReceiver);
            Check(userOwnedListener != null && userOwnedListener.enabled && AuroraAudioSystem.ActiveListenerCount == 1,
                "Audio cleanup synchronously restores the secondary listener and disables its owned listener");
            UnityEngine.Object.Destroy(audio.gameObject);
            yield return WaitFrames(2);
            Check(AuroraAudioSystem.Current == null,
                "Active vehicle updates do not recreate a deliberately destroyed audio service");
            Check(userOwnedListener != null && userOwnedListener.enabled && AuroraAudioSystem.ActiveListenerCount == 1,
                "Audio teardown restores user-owned listener state and leaves one active listener");
            if (userListenerHost != null) UnityEngine.Object.Destroy(userListenerHost);
            userListenerHost = null;
            userOwnedListener = null;

            if (RuntimeErrors.Count != 0)
            {
                failed = true;
                for (int i = 0; i < RuntimeErrors.Count; i++) Record("RUNTIME " + RuntimeErrors[i]);
            }

            Record("Coverage: MainScene entry; clip signals/music seam/transient edges; independent world/UI voice positions; one listener; audio callouts/gains/prefs/slider endpoints/mute; impact/landing routing and contact guards; real wheel-contact/fall/wall fixtures with controlled stimuli; production hint layout matrix/settings height estimates; five live models; camera setting validity/teleport; weather; pause/map/audio-host lifecycle/UI state; four modes; GPS race progress/finish/restart/lobby; traffic; teardown.");
            Record("Signal checks only. No audio hardware or human listening judgment is claimed.");
            WriteReport(failed ? "FAILED" : "PLAY MODE PASS (cleanup pending)");
        }

        private static void TestGeneratedClips(AuroraAudioSystem audio)
        {
            AudioClip[] clips = GetField(audio, "clips") as AudioClip[];
            Check(clips != null && clips.Length == AuroraAudioSystem.RuntimeClipCount && clips.Length == 23,
                "Runtime audio has 23 sound clips for the new sound set");
            if (clips == null) return;
            string[] removed = { "Road", "Gravel", "Skid", "GearChange", "Birds", "Traffic" };
            foreach (string name in removed)
                Check(FindGeneratedClip(clips, name) == null, "Removed clip is absent: " + name);

            int valid = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                AudioClip clip = clips[i];
                if (clip == null)
                {
                    Check(false, "Generated clip slot " + i + " is non-null");
                    continue;
                }

                float[] samples = new float[clip.samples * clip.channels];
                bool read = clip.GetData(samples, 0);
                float peak = 0f, sumSq = 0f;
                int nonzero = 0;
                for (int s = 0; s < samples.Length; s++)
                {
                    float sample = samples[s];
                    if (float.IsNaN(sample) || float.IsInfinity(sample))
                    {
                        peak = float.PositiveInfinity;
                        break;
                    }
                    peak = Mathf.Max(peak, Mathf.Abs(sample));
                    sumSq += sample * sample;
                    if (Mathf.Abs(sample) > 0.0001f) nonzero++;
                }
                float rms = samples.Length == 0 ? 0f : Mathf.Sqrt(sumSq / samples.Length);
                bool ok = read && samples.Length >= 64 && peak > 0.0005f && peak <= 1.001f && rms > 0.0001f && nonzero > 16;
                Check(ok, "Waveform " + clip.name + " is readable, non-empty, finite and bounded (peak=" + peak.ToString("0.000") + ")");
                if (ok) valid++;
            }
            TestMusicLoopSeam(clips);
            TestVehicleLoopSeams(clips);
            TestTransientClipEdges(clips);
            Record("Generated audio signals inspected: " + valid + "/" + clips.Length + " clips.");
        }

        private static void TestTransientClipEdges(AudioClip[] clips)
        {
            string[] transientNames =
            {
                "Thunder", "Horn", "Indicator", "LightSwitch", "UiClick", "NitroIgnite", "NitroRelease",
                "Countdown", "Go", "Checkpoint", "Finish", "Impact", "HardLanding"
            };
            foreach (string name in transientNames)
            {
                AudioClip clip = FindGeneratedClip(clips, name);
                if (clip == null)
                {
                    Check(false, "Transient waveform " + name + " exists for endpoint-decay validation");
                    continue;
                }

                var samples = new float[clip.samples * clip.channels];
                bool readable = clip.GetData(samples, 0);
                if (!readable || samples.Length < 64)
                {
                    Check(false, "Transient waveform " + name + " has readable endpoint windows");
                    continue;
                }

                float peak = 0f;
                for (int i = 0; i < samples.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(samples[i]));
                int headSamples = Mathf.Clamp(Mathf.RoundToInt(clip.frequency * .0005f) * clip.channels, clip.channels, samples.Length / 4);
                int tailSamples = Mathf.Clamp(Mathf.RoundToInt(clip.frequency * .002f) * clip.channels, clip.channels, samples.Length / 4);
                float headRms = WindowRms(samples, 0, headSamples);
                float tailRms = WindowRms(samples, samples.Length - tailSamples, tailSamples);
                float first = 0f, last = 0f;
                for (int channel = 0; channel < clip.channels; channel++)
                {
                    first = Mathf.Max(first, Mathf.Abs(samples[channel]));
                    last = Mathf.Max(last, Mathf.Abs(samples[samples.Length - clip.channels + channel]));
                }
                // Thunder intentionally starts with a noise crack; tonal/vehicle transients have a quiet attack.
                float firstSampleRatio = name == "Thunder" ? .35f : .025f;
                bool decays = peak > .0005f && first <= Mathf.Max(.002f, peak * firstSampleRatio) &&
                    last <= Mathf.Max(.002f, peak * .025f) &&
                    headRms <= Mathf.Max(.003f, peak * .35f) && tailRms <= Mathf.Max(.003f, peak * .20f);
                Check(decays, "Transient " + name + " has a bounded attack and near-silent tail/edge-window energy" +
                    " (first=" + first.ToString("0.0000") + ", last=" + last.ToString("0.0000") +
                    ", headRms=" + headRms.ToString("0.0000") + ", tailRms=" + tailRms.ToString("0.0000") +
                    ", peak=" + peak.ToString("0.0000") + ")");
            }
        }

        private static AudioClip FindGeneratedClip(AudioClip[] clips, string name)
        {
            if (clips == null) return null;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null && clips[i].name == "Aurora Synth " + name) return clips[i];
            return null;
        }

        private static float WindowRms(float[] samples, int start, int count)
        {
            double sum = 0d;
            for (int i = start; i < start + count; i++) sum += samples[i] * samples[i];
            return count > 0 ? (float)Math.Sqrt(sum / count) : float.NaN;
        }

        private static void TestMusicLoopSeam(AudioClip[] clips)
        {
            AudioClip music = null;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null && clips[i].name.IndexOf("Music", StringComparison.OrdinalIgnoreCase) >= 0)
                { music = clips[i]; break; }

            if (music == null)
            {
                Check(false, "Generated looping music clip exists for seam validation");
                return;
            }

            var samples = new float[music.samples];
            bool readable = music.GetData(samples, 0);
            if (!readable || samples.Length < 4)
            {
                Check(false, "Generated looping music samples can be inspected in Play Mode");
                return;
            }

            float seamStep = samples[0] - samples[samples.Length - 1];
            float firstStep = samples[1] - samples[0];
            Check(Mathf.Abs(music.length - 16f) < .001f && Mathf.Abs(seamStep) < .012f && Mathf.Abs(firstStep - seamStep) < .025f,
                "Eight-bar score keeps its exact 16-second tempo and a quiet loop seam");
        }

        private static void TestVehicleLoopSeams(AudioClip[] clips)
        {
            string[] loopNames = { "EngineA", "EngineB", "EngineJeep", "EngineBuggy", "EngineMonster", "Nitro" };
            foreach (string name in loopNames)
            {
                AudioClip clip = FindGeneratedClip(clips, name);
                if (clip == null || clip.samples < 3)
                {
                    Check(false, name + " waveform exists for loop seam validation");
                    continue;
                }

                var samples = new float[clip.samples];
                bool readable = clip.GetData(samples, 0);
                float seamStep = samples[0] - samples[samples.Length - 1];
                float firstStep = samples[1] - samples[0];
                Check(readable && Mathf.Abs(seamStep) < .055f && Mathf.Abs(firstStep - seamStep) < .009f,
                    name + " loop wraps without a discontinuity");
            }
        }

        private static void TestSoundEntrypoints(AuroraAudioSystem audio)
        {
            TestCallout(audio, "PlayRaceCountdown", "Countdown", new object[] { 3 });
            TestCallout(audio, "PlayRaceGo", "Go", Array.Empty<object>());
            TestCallout(audio, "PlayCheckpoint", "Checkpoint", Array.Empty<object>());
            TestCallout(audio, "PlayFinish", "Finish", Array.Empty<object>());
            TestCallout(audio, "PlayThunder", "Thunder", new object[] { new Vector3(2f, 3f, 4f) });
            TestCallout(audio, "PlayIndicator", "Indicator", new object[] { Vector3.zero });
            TestCallout(audio, "PlayLightSwitch", "LightSwitch", new object[] { Vector3.zero });
            TestCallout(audio, "PlayNitroIgnite", "NitroIgnite", new object[] { Vector3.zero });
            TestCallout(audio, "PlayNitroRelease", "NitroRelease", new object[] { Vector3.zero });
            TestCallout(audio, "PlayImpact", "Impact", new object[] { Vector3.zero, .8f });
            TestCallout(audio, "PlayHardLanding", "HardLanding", new object[] { Vector3.zero, .8f });

            TestCallout(audio, "PlayUiClickIfAvailable", "UiClick", Array.Empty<object>());
        }

        private static void TestCallout(AuroraAudioSystem audio, string methodName, string clipName, object[] args)
        {
            MethodInfo method = FindMethod(typeof(AuroraAudioSystem), methodName, args.Length);
            bool uiVoice = methodName.IndexOf("UiClick", StringComparison.OrdinalIgnoreCase) >= 0;
            string poolName = uiVoice ? "uiVoices" : "effectsVoices";
            string cursorName = uiVoice ? "uiCursor" : "effectsCursor";
            AudioSource[] pool = GetField(audio, poolName) as AudioSource[];
            int cursorBefore = ReadIntMember(audio, cursorName);
            bool invoked = Invoke(method, audio, args);
            int cursorAfter = ReadIntMember(audio, cursorName);
            AudioSource voice = null;
            if (invoked && pool != null && cursorAfter > cursorBefore && pool.Length > 0)
                voice = pool[(cursorAfter - 1) % pool.Length];
            bool started = voice != null && voice.clip != null &&
                voice.clip.name.IndexOf(clipName, StringComparison.OrdinalIgnoreCase) >= 0 &&
                (voice.isPlaying || voice.timeSamples > 0);
            Check(started, methodName + " starts the " + clipName + " waveform on its pooled voice");
        }

        private static void TestPooledVoiceSpatialIndependence(AuroraAudioSystem audio)
        {
            AudioSource[] worldVoices = GetField(audio, "effectsVoices") as AudioSource[];
            AudioSource[] uiVoices = GetField(audio, "uiVoices") as AudioSource[];
            var transforms = new HashSet<Transform>();
            bool independent = worldVoices != null && worldVoices.Length > 0 && uiVoices != null && uiVoices.Length > 0;
            foreach (AudioSource[] pool in new[] { worldVoices, uiVoices })
            {
                if (pool == null) continue;
                for (int i = 0; i < pool.Length; i++)
                {
                    AudioSource voice = pool[i];
                    independent &= voice != null && voice.transform != audio.transform &&
                        voice.transform.IsChildOf(audio.transform) && transforms.Add(voice.transform);
                }
            }
            Check(independent, "Every world/UI pooled voice owns an independent child transform");

            Vector3 positionA = new Vector3(12f, 7f, -18f);
            Vector3 positionB = new Vector3(-9f, 4f, 23f);
            AudioSource thunder = InvokePooledCue(audio, "PlayThunder", new object[] { positionA }, false);
            AudioSource horn = InvokePooledCue(audio, "PlayHorn", new object[] { positionB }, false);
            AudioSource indicator = InvokePooledCue(audio, "PlayIndicator", new object[] { positionB }, false);
            AudioSource click = InvokePooledCue(audio, "PlayUiClickIfAvailable", Array.Empty<object>(), true);
            Check(IsStartedVoice(thunder, "Thunder") && IsStartedVoice(horn, "Horn") &&
                IsStartedVoice(indicator, "Indicator") && IsStartedVoice(click, "UiClick"),
                "Overlapping thunder, horn, indicator and UI click start on their expected voices");
            Check(thunder != null && Vector3.Distance(thunder.transform.position, positionA) < .001f,
                "Starting horn/indicator elsewhere and UI click preserves the existing thunder position");
            Check(horn != null && Vector3.Distance(horn.transform.position, positionB) < .001f &&
                indicator != null && Vector3.Distance(indicator.transform.position, positionB) < .001f,
                "Starting UI click preserves the existing horn and indicator positions");
            Check(thunder != null && horn != null && indicator != null && click != null &&
                new HashSet<Transform> { thunder.transform, horn.transform, indicator.transform, click.transform }.Count == 4 &&
                click.ignoreListenerPause && Mathf.Approximately(click.spatialBlend, 0f),
                "Overlapping spatial cues and nonspatial UI click use four separate transforms");
            foreach (AudioSource voice in new[] { thunder, horn, indicator, click })
                if (voice != null) voice.Stop();
        }

        private static AudioSource InvokePooledCue(AuroraAudioSystem audio, string methodName, object[] args, bool ui)
        {
            string cursorName = ui ? "uiCursor" : "effectsCursor";
            AudioSource[] pool = GetField(audio, ui ? "uiVoices" : "effectsVoices") as AudioSource[];
            int before = ReadIntMember(audio, cursorName);
            bool invoked = Invoke(FindMethod(typeof(AuroraAudioSystem), methodName, args.Length), audio, args);
            int after = ReadIntMember(audio, cursorName);
            return invoked && pool != null && pool.Length > 0 && after == before + 1
                ? pool[(after - 1) % pool.Length] : null;
        }

        private static void TestPooledVoiceReuse(AuroraAudioSystem audio)
        {
            foreach (bool ui in new[] { false, true })
            {
                string cursorName = ui ? "uiCursor" : "effectsCursor";
                AudioSource[] pool = GetField(audio, ui ? "uiVoices" : "effectsVoices") as AudioSource[];
                bool reused = pool != null && pool.Length > 0;
                int before = ReadIntMember(audio, cursorName);
                for (int i = 0; reused && i < pool.Length * 2 + 1; i++)
                {
                    AudioSource voice = InvokePooledCue(audio, ui ? "PlayUiClick" : "PlayHorn",
                        ui ? Array.Empty<object>() : new object[] { Vector3.one }, ui);
                    reused &= voice != null && voice == pool[(before + i) % pool.Length] && voice.clip != null &&
                        voice.clip.name == "Aurora Synth " + (ui ? "UiClick" : "Horn") && voice.ignoreListenerPause == ui;
                    if (voice != null) voice.Stop();
                }
                Check(reused && ReadIntMember(audio, cursorName) == before + pool.Length * 2 + 1,
                    (ui ? "UI" : "World") + " voices remain routable through two complete pool reuses with cumulative cue accounting");
            }
        }

        private static bool IsStartedVoice(AudioSource voice, string clipName) =>
            voice != null && voice.clip != null && voice.clip.name == "Aurora Synth " + clipName &&
            (voice.isPlaying || voice.timeSamples > 0);

        private static void TestVehicleAudio(RoadsterIslandDrive driver)
        {
            AuroraVehicleAudio vehicleAudio = driver != null ? driver.GetComponent<AuroraVehicleAudio>() : null;
            Check(vehicleAudio != null, "Live vehicle owns a runtime audio controller");
            if (vehicleAudio == null) return;
            AudioSource[] sources = vehicleAudio.GetComponentsInChildren<AudioSource>(true);
            int managed = 0;
            for (int i = 0; i < sources.Length; i++)
                if (AuroraAudioSystem.IsManagedSource(sources[i]) && sources[i].clip != null) managed++;
            Check(managed == 2, "Vehicle registers two managed audio loops for the motor and Nitro");
            foreach (AudioSource source in sources)
                Check(source.name != "Roadster Road Noise" && source.name != "Roadster Tyre Scrub",
                    "Vehicle has no tire playback source: " + source.name);
        }

        private static void CheckMotorClip(RoadsterIslandDrive driver, int model)
        {
            AuroraVehicleAudio vehicleAudio = driver != null ? driver.GetComponent<AuroraVehicleAudio>() : null;
            AudioSource[] sources = vehicleAudio != null ? vehicleAudio.GetComponentsInChildren<AudioSource>(true) : Array.Empty<AudioSource>();
            AudioSource motor = null;
            for (int i = 0; i < sources.Length; i++)
                if (sources[i] != null && sources[i].name == "Vehicle Engine") { motor = sources[i]; break; }
            string[] engineNames = { "EngineA", "EngineB", "EngineJeep", "EngineBuggy", "EngineMonster" };
            Check(motor != null && motor.loop && motor.clip != null && motor.clip.name == "Aurora Synth " + engineNames[model],
                "Vehicle model " + model + " selects its own looping engine waveform");
        }

        private static void CheckLiveVehicleBusVolumesZero()
        {
            // Discovery order is irrelevant: inspect every controller and match each bus by name.
            AuroraVehicleAudio[] vehicleAudio = UnityEngine.Object.FindObjectsByType<AuroraVehicleAudio>(
                FindObjectsInactive.Include);
            Check(vehicleAudio.Length > 0, "At least one live vehicle audio controller is available for master-mute validation");

            string[] busNames =
            {
                "Vehicle Engine", "Vehicle Nitro"
            };
            int inspected = 0;
            bool allZero = vehicleAudio.Length > 0;
            for (int i = 0; i < vehicleAudio.Length; i++)
            {
                AudioSource[] sources = vehicleAudio[i].GetComponentsInChildren<AudioSource>(true);
                for (int b = 0; b < busNames.Length; b++)
                {
                    AudioSource bus = null;
                    for (int s = 0; s < sources.Length; s++)
                    {
                        if (sources[s] != null && sources[s].name == busNames[b])
                        {
                            bus = sources[s];
                            break;
                        }
                    }

                    if (bus == null)
                    {
                        allZero = false;
                        Record("FAIL: Missing live vehicle audio bus " + busNames[b]);
                        continue;
                    }

                    inspected++;
                    if (bus.volume > .001f || float.IsNaN(bus.volume) || float.IsInfinity(bus.volume))
                    {
                        allZero = false;
                        Record("FAIL: Live vehicle audio bus " + busNames[b] + " remains audible at volume " + bus.volume.ToString("0.000"));
                    }
                }
            }

            Check(allZero && inspected == vehicleAudio.Length * busNames.Length,
                "All live motor and Nitro source volumes are zero at MasterVolume=0");
        }

        private static IEnumerator TestAudioSettings(AuroraGameSettings settings, AuroraAudioSystem audio)
        {
            string[] volumeNames = { "MasterVolume", "EffectsVolume", "AmbienceVolume", "MusicVolume", "EngineVolume" };
            var saved = new Dictionary<string, object>();
            bool allPresent = true;
            foreach (string name in volumeNames)
            {
                if (!TryGetMember(settings, name, out object value) || !(value is float))
                {
                    Check(false, "Audio setting " + name + " is exposed for validation");
                    allPresent = false;
                }
                else saved[name] = value;
            }
            if (!allPresent) yield break;

            var configured = new Dictionary<string, float>
            {
                ["MasterVolume"] = .50f, ["EffectsVolume"] = .40f, ["AmbienceVolume"] = .30f,
                ["MusicVolume"] = .20f, ["EngineVolume"] = .60f
            };
            foreach (KeyValuePair<string, float> pair in configured) SetMember(settings, pair.Key, pair.Value);
            try
            {
                ApplyAndSave(settings);
                Check(Mathf.Abs(ReadFloatMember(audio, "EffectsGain") - .20f) < .015f,
                    "Effects gain equals master × effects volume (.50 × .40 = .20)");
                Check(Mathf.Abs(ReadFloatMember(audio, "EngineGain") - .30f) < .015f,
                    "Engine gain equals master × engine volume (.50 × .60 = .30)");

                foreach (string name in volumeNames) SetMember(settings, name, .01f);
                MethodInfo reload = FindMethod(settings.GetType(), "LoadFromPrefs", 0);
                bool reloaded = Invoke(reload, settings, Array.Empty<object>());
                Check(reloaded, "Audio volume settings reload from the isolated PlayerPrefs store");
                foreach (KeyValuePair<string, float> pair in configured)
                    Check(Mathf.Abs(ReadFloatMember(settings, pair.Key) - pair.Value) < .015f,
                        pair.Key + " persists through PlayerPrefs reload");

                SetMember(settings, "MasterVolume", .004f);
                ApplyAndSave(settings);
                bool endpointChanged = TryAudioSliderChange(.004f, 0f, out float endpointVolume);
                Check(endpointChanged && Mathf.Approximately(endpointVolume, 0f),
                    "Production audio-slider change helper accepts the .004-to-zero master-volume endpoint");
                if (endpointChanged) SetMember(settings, "MasterVolume", endpointVolume);
                ApplyAndSave(settings);
                audio.SendMessage("ApplyVolumes", SendMessageOptions.DontRequireReceiver);
                yield return WaitFrames(2);
                TestCallout(audio, "PlayRaceGo", "Go", Array.Empty<object>());
                AudioSource music = GetField(audio, "musicSource") as AudioSource;
                AudioSource[] ambience =
                {
                    GetField(audio, "oceanSource") as AudioSource,
                    GetField(audio, "windSource") as AudioSource,
                    GetField(audio, "rainSource") as AudioSource
                };
                bool loopsMuted = music != null && music.volume <= .001f;
                for (int i = 0; i < ambience.Length; i++) loopsMuted &= ambience[i] != null && ambience[i].volume <= .001f;
                Check(ReadFloatMember(audio, "EffectsGain") <= .001f && loopsMuted && MaxVoiceVolume(audio, "Go") <= .001f,
                    "Master volume zero mutes effects, ambience, music and engine gains");
                CheckLiveVehicleBusVolumesZero();
            }
            finally
            {
                foreach (KeyValuePair<string, object> pair in saved) SetMember(settings, pair.Key, pair.Value);
                ApplyAndSave(settings);
            }
        }

        private static IEnumerator TestImpactAndLandingRoutes(AuroraGameSettings settings, AuroraAudioSystem audio)
        {
            string[] methods = { "PlayImpact", "PlayHardLanding" };
            string[] clips = { "Impact", "HardLanding" };
            float savedMaster = settings.MasterVolume, savedEffects = settings.EffectsVolume;
            try
            {
                settings.MasterVolume = .5f;
                settings.EffectsVolume = .4f;
                ApplyAndSave(settings);
                for (int i = 0; i < methods.Length; i++)
                {
                    int before = ReadIntMember(audio, "effectsCursor");
                    Invoke(FindMethod(typeof(AuroraAudioSystem), methods[i], 2), audio, new object[] { Vector3.one, 0f });
                    Check(ReadIntMember(audio, "effectsCursor") == before, methods[i] + " severity zero does not allocate a voice");
                    AudioSource voice = InvokePooledCue(audio, methods[i], new object[] { new Vector3(3f, 4f, 5f), .8f }, false);
                    IDictionary buses = GetField(audio, "sourceBuses") as IDictionary;
                    IDictionary baseGains = GetField(audio, "sourceBaseGains") as IDictionary;
                    bool worldRegistered = false;
                    if (GetField(audio, "worldSources") is IEnumerable world)
                        foreach (object item in world) worldRegistered |= ReferenceEquals(item, voice);
                    bool effectsBus = voice != null && buses != null && buses.Contains(voice) && buses[voice].ToString() == "Effects";
                    float baseGain = voice != null && baseGains != null && baseGains.Contains(voice)
                        ? Convert.ToSingle(baseGains[voice]) : float.NaN;
                    Check(IsStartedVoice(voice, clips[i]) && worldRegistered && effectsBus && !voice.ignoreListenerPause &&
                        Mathf.Approximately(voice.spatialBlend, 1f) && Vector3.Distance(voice.transform.position, new Vector3(3f, 4f, 5f)) < .001f,
                        methods[i] + " uses the spatial world-effects pool and requested position");
                    Check(voice != null && voice.volume > .001f && Mathf.Abs(voice.volume - baseGain * .20f) < .0001f,
                        methods[i] + " source gain follows Master x Effects levels");
                }

                foreach (bool masterMute in new[] { true, false })
                {
                    settings.MasterVolume = masterMute ? .004f : 1f;
                    settings.EffectsVolume = masterMute ? .4f : 0f;
                    if (masterMute && TryAudioSliderChange(.004f, 0f, out float muted)) settings.MasterVolume = muted;
                    ApplyAndSave(settings);
                    for (int i = 0; i < methods.Length; i++)
                    {
                        AudioSource voice = InvokePooledCue(audio, methods[i], new object[] { Vector3.zero, 1f }, false);
                        Check(IsStartedVoice(voice, clips[i]) && voice.volume <= .000001f,
                            methods[i] + " source is muted by " + (masterMute ? "the slider's exact-zero Master endpoint" : "Effects=0"));
                    }
                }

                settings.MasterVolume = settings.EffectsVolume = 1f;
                ApplyAndSave(settings);
                AuroraSettingsOverlay.Open(5);
                yield return WaitFrames(3);
                for (int i = 0; i < methods.Length; i++)
                {
                    int before = ReadIntMember(audio, "effectsCursor");
                    Invoke(FindMethod(typeof(AuroraAudioSystem), methods[i], 2), audio, new object[] { Vector3.one, 1f });
                    Check(audio.WorldAudioPaused && ReadIntMember(audio, "effectsCursor") == before,
                        methods[i] + " is suppressed while the Audio settings modal pauses world audio");
                }
                TestUiVoiceWhilePaused(audio);
            }
            finally
            {
                if (AuroraSettingsOverlay.IsOpen) AuroraSettingsOverlay.Close();
                settings.MasterVolume = savedMaster;
                settings.EffectsVolume = savedEffects;
                ApplyAndSave(settings);
            }
            yield return WaitFrames(2);
        }

        private static void TestSettingsScrollLayout()
        {
            MethodInfo estimate = FindMethod(typeof(AuroraSettingsOverlay), "EstimateTabContentHeight", 1);
            if (estimate == null)
            {
                Check(false, "Settings content-height estimator is available");
                return;
            }

            // Last-control bounds derived independently from each tab's Draw*Tab row increments.
            // The viewport is capped by the modal's 570 px height (384 px after header/footer).
            float[] lastControlBottom = { 459f, 347f, 324f, 330f, 537f, 322f };
            float modalHeight = 570f;
            float viewportHeight = modalHeight - 120f - 58f - 8f;
            for (int tab = 0; tab < lastControlBottom.Length; tab++)
            {
                float estimated = Convert.ToSingle(estimate.Invoke(null, new object[] { tab }));
                float scrollContentHeight = Mathf.Max(viewportHeight, estimated);
                bool fits = scrollContentHeight >= lastControlBottom[tab] - 1f;
                Check(fits, "Settings tab " + tab + " content-height estimate covers hard-coded last-control bound (estimated=" + estimated + ", required=" + lastControlBottom[tab] + ")");
            }
        }

        private static void TestAudioSliderBoundaries()
        {
            MethodInfo change = FindMethod(typeof(AuroraSettingsOverlay), "TryGetAudioSliderChange", 3);
            Check(change != null, "Production audio-slider endpoint helper is available");
            if (change == null) return;
            float[,] cases =
            {
                { .004f, 0f, 0f, 1f }, { 0f, .004f, .004f, 1f },
                { .996f, 1f, 1f, 1f }, { 1f, .996f, .996f, 1f },
                { .5f, .5f, .5f, 0f }, { .004f, .004f, .004f, 0f },
                { .5f, -.1f, 0f, 1f }, { .5f, 1.1f, 1f, 1f }
            };
            for (int i = 0; i < cases.GetLength(0); i++)
            {
                bool changed = TryAudioSliderChange(cases[i, 0], cases[i, 1], out float next);
                Check(changed == (cases[i, 3] > 0f) && Mathf.Abs(next - cases[i, 2]) < .000001f,
                    "Production audio-slider helper handles " + cases[i, 0].ToString("0.000") +
                    " -> " + cases[i, 1].ToString("0.000") + " with exact endpoint/no-change semantics");
            }
            MethodInfo label = FindMethod(typeof(AuroraSettingsOverlay), "GetAudioVolumeLabel", 1);
            Check(label != null && (string)label.Invoke(null, new object[] { .004f }) == "<1%" &&
                (string)label.Invoke(null, new object[] { 0f }) == "0%" &&
                (string)label.Invoke(null, new object[] { .996f }) == ">99%" &&
                (string)label.Invoke(null, new object[] { 1f }) == "100%",
                "Production audio-volume labels distinguish near-endpoint values from exact mute/full volume");
        }

        private static bool TryAudioSliderChange(float current, float requested, out float next)
        {
            MethodInfo method = FindMethod(typeof(AuroraSettingsOverlay), "TryGetAudioSliderChange", 3);
            next = float.NaN;
            if (method == null) return false;
            object[] args = { current, requested, 0f };
            bool changed = (bool)method.Invoke(null, args);
            next = (float)args[2];
            return changed;
        }

        private static void TestControlHintLayoutMatrix(AuroraGameSettings settings)
        {
            MethodInfo layout = FindMethod(typeof(AuroraIslandCamera), "GetControlHintsRect", 5);
            MethodInfo measure = FindMethod(typeof(AuroraIslandCamera), "MeasureControlHints", 2);
            Type navigationHudType = typeof(AuroraIslandCamera).Assembly.GetType("TeslaRoadster.UI.AuroraNavigationHud");
            MethodInfo minimapLayout = FindMethod(navigationHudType, "GetMinimapRect", 2);
            BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            FieldInfo padXField = typeof(AuroraIslandCamera).GetField("ControlHintsPadX", flags);
            FieldInfo padYField = typeof(AuroraIslandCamera).GetField("ControlHintsPadY", flags);
            FieldInfo scrollbarField = typeof(AuroraIslandCamera).GetField("ControlHintsScrollbarWidth", flags);
            FieldInfo hintsField = typeof(AuroraIslandCamera).GetField("ControlHints", flags);
            bool available = layout != null && measure != null && minimapLayout != null && padXField != null && padYField != null && scrollbarField != null && hintsField != null;
            Check(available, "Production control-hint layout/measurement helpers and padding are available");
            if (!available) return;
            Array hints = hintsField.GetValue(null) as Array;
            bool hasHornHint = false;
            if (hints != null)
                foreach (object hint in hints) hasHornHint |= TryGetMember(hint, "Key", out object key) && (string)key == "H";
            Check(hints != null && hints.Length == 13 && hasHornHint,
                "Production control-hint data retains all 13 controls including horn key H");
            float padX = (float)padXField.GetRawConstantValue(), padY = (float)padYField.GetRawConstantValue();
            float scrollbar = (float)scrollbarField.GetRawConstantValue();
            int[,] resolutions = { { 960, 600 }, { 1280, 720 }, { 1366, 768 }, { 1920, 1080 }, { 2560, 1440 } };
            float[] scales = { .85f, 1f, 1.25f };
            float savedScale = settings.UiScale;
            try
            {
                foreach (float scale in scales)
                {
                    settings.UiScale = scale;
                    for (int r = 0; r < resolutions.GetLength(0); r++)
                    {
                        float sw = resolutions[r, 0] / AuroraLiquidGlass.Scale;
                        float sh = resolutions[r, 1] / AuroraLiquidGlass.Scale;
                        // Supply the current OnGUI reserved HUD regions. Wrapping, panel sizing and
                        // scroll-content height are calculated by the actual production helpers.
                        const float speedoWidth = 320f, speedoHeight = 153f, margin = 16f, gap = 12f;
                        float bottom = sh - margin;
                        Rect minimap = (Rect)minimapLayout.Invoke(null, new object[] { sw, bottom });
                        Rect speedometer = new Rect(sw - speedoWidth - margin, bottom - speedoHeight, speedoWidth, speedoHeight);
                        float left = minimap.xMax + gap, right = speedometer.x - gap;
                        object[] args = { left, bottom, right, Mathf.Min(minimap.height, speedometer.height), 0f };
                        Rect rect = (Rect)layout.Invoke(null, args);
                        float contentHeight = (float)args[4];
                        float viewportHeight = rect.height - padY * 2f;
                        bool scroll = contentHeight > viewportHeight;
                        float innerWidth = rect.width - padX * 2f - (scroll ? scrollbar : 0f);
                        object[] measureArgs = { innerWidth, 0f };
                        float measuredHeight = (float)measure.Invoke(null, measureArgs);
                        bool fits = rect.width > 0f && rect.height > 0f && innerWidth > 0f &&
                            rect.xMin >= left - .01f && rect.xMax <= right + .01f && rect.yMin >= 0f &&
                            rect.yMax <= bottom + .01f && rect.height <= speedometer.height + .01f &&
                            !rect.Overlaps(minimap) && !rect.Overlaps(speedometer) &&
                            contentHeight > 0f && Mathf.Abs(contentHeight - measuredHeight) < .01f;
                        Check(fits, "Production hint layout remains visible/bounded with complete measured content at " +
                            resolutions[r, 0] + "x" + resolutions[r, 1] + " UI scale " + scale.ToString("0.00") +
                            " (available=" + (right - left).ToString("0.000") + ", content=" + contentHeight +
                            ", viewport=" + viewportHeight + ", scroll=" + scroll + ")");
                    }
                }
            }
            finally { settings.UiScale = savedScale; }
            Record("Hint coverage: production layout/measurement helper calculations for 15 resolution/scale cases; no screenshot, pointer or actual scroll-input acceptance.");
        }

        private static void TestTeleport(RoadsterIslandDrive driver)
        {
            Vector3 target = driver.transform.position + new Vector3(4f, 0f, 3f);
            driver.TeleportToPose(target, Vector3.forward);
            Vector2 actualXZ = new Vector2(driver.transform.position.x, driver.transform.position.z);
            Vector2 targetXZ = new Vector2(target.x, target.z);
            Check(Vector2.Distance(actualXZ, targetXZ) < .05f && !float.IsNaN(driver.transform.position.y),
                "Vehicle teleport API places the live car at the requested ground-projected pose");
        }

        private static void TestCameraCycle(AuroraIslandCamera island, AuroraGameSettings settings)
        {
            MethodInfo cycle = FindMethod(typeof(AuroraIslandCamera), "CycleCameraMode", 0);
            if (cycle == null) { Check(false, "Camera cycle handler exists"); return; }
            for (int i = 0; i < 3; i++)
            {
                Invoke(cycle, island, Array.Empty<object>());
                Check(TryGetMember(settings, "DriveCamera", out object value) &&
                      Enum.IsDefined(typeof(AuroraGameSettings.CameraMode), value),
                    "Camera cycle handler call " + (i + 1) + " leaves a defined camera-mode setting");
            }
        }

        private static IEnumerator TestWeatherTransitions(AuroraGameSettings settings, AuroraAudioSystem audio)
        {
            if (!TryGetMember(settings, "Weather", out object weatherValue) || !(weatherValue is AuroraGameSettings.WeatherMode))
            {
                Check(false, "Weather setting is available for rain/storm audio transition test");
                yield break;
            }
            object oldWeather = weatherValue;
            AudioSource rain = GetField(audio, "rainSource") as AudioSource;
            AudioSource wind = GetField(audio, "windSource") as AudioSource;
            if (rain == null || wind == null) { Check(false, "Rain and wind ambience sources exist"); yield break; }

            SetMember(settings, "Weather", AuroraGameSettings.WeatherMode.Clear);
            ApplyAndSave(settings);
            SetMember(settings, "Weather", AuroraGameSettings.WeatherMode.Rain);
            ApplyAndSave(settings);
            float rainStart = (float)EditorApplication.timeSinceStartup;
            while (EditorApplication.timeSinceStartup - rainStart < 1.4) yield return null;
            float rainLevel = rain.volume;
            Check(AuroraEnvironmentController.Current != null && AuroraEnvironmentController.Current.IsRainActive && rainLevel > .005f,
                "Rain setting transitions environment and rain audio source to active");

            SetMember(settings, "Weather", AuroraGameSettings.WeatherMode.Storm);
            ApplyAndSave(settings);
            float stormStart = (float)EditorApplication.timeSinceStartup;
            while (EditorApplication.timeSinceStartup - stormStart < 1.4) yield return null;
            Check(AuroraEnvironmentController.Current != null && AuroraEnvironmentController.Current.IsRainActive && rain.volume > rainLevel,
                "Storm intensifies rain ambience compared with ordinary rain");
            Check(wind.volume > .005f, "Storm retains a non-empty wind ambience source");

            SetMember(settings, "Weather", oldWeather);
            ApplyAndSave(settings);
        }

        private static IEnumerator TestContactCueStateTransitions(AuroraGameModeController game,
            RoadsterIslandDrive driver, AuroraAudioSystem audio)
        {
            game.StartMode(AuroraPlayMode.FreeRoam);
            yield return WaitFrames(2);
            AuroraVehicleAudio vehicleAudio = driver.GetComponent<AuroraVehicleAudio>();
            MethodInfo sample = FindMethod(typeof(AuroraVehicleAudio), "UpdateGroundContact", 3);
            MethodInfo reset = FindMethod(typeof(AuroraVehicleAudio), "ResetContactAudio", 0);
            RoadsterHUD hud = FindHud(game);
            bool available = vehicleAudio != null && sample != null && reset != null && hud != null;
            Check(available, "Production grounded-contact/settle helpers are available for injected state-transition tests");
            if (!available) { game.OpenLobby(); yield break; }
            bool savedEnabled = driver.enabled;
            int savedModel = driver.VehicleModelIndex;
            try
            {
                Invoke(reset, vehicleAudio, Array.Empty<object>());
                int before = ReadIntMember(audio, "effectsCursor");
                InjectLandingSamples(sample, vehicleAudio, .25f, 9f, true);
                Check(ReadIntMember(audio, "effectsCursor") == before,
                    "ResetContactAudio settle window suppresses an immediately injected qualifying landing");

                yield return ResetAndWaitForContactCues(driver, vehicleAudio, reset, "unarmed spawn history");
                before = ReadIntMember(audio, "effectsCursor");
                InjectLandingSamples(sample, vehicleAudio, .25f, 9f, false);
                Check(ReadIntMember(audio, "effectsCursor") == before,
                    "Injected spawn-style airborne history without observed ground does not emit HardLanding");

                float[,] cases = { { .17f, 8f, 0f }, { .20f, 4.4f, 0f }, { .18f, 4.5f, 1f }, { .24f, 8f, 1f } };
                for (int i = 0; i < cases.GetLength(0); i++)
                {
                    yield return ResetAndWaitForContactCues(driver, vehicleAudio, reset, "landing threshold case " + i);
                    before = ReadIntMember(audio, "effectsCursor");
                    InjectLandingSamples(sample, vehicleAudio, cases[i, 0], cases[i, 1], true);
                    bool expectedCue = cases[i, 2] > 0f;
                    bool actualCue = ReadIntMember(audio, "effectsCursor") == before + 1 && FindCueSince(audio, before, "HardLanding") != null;
                    Check(expectedCue ? actualCue : ReadIntMember(audio, "effectsCursor") == before,
                        "Injected ground-air-ground samples " + (expectedCue ? "emit" : "suppress") + " HardLanding at airtime=" +
                        cases[i, 0].ToString("0.00") + "s and downward speed=" + cases[i, 1].ToString("0.0") + "m/s");
                    if (expectedCue)
                    {
                        int afterFirst = ReadIntMember(audio, "effectsCursor");
                        InjectLandingSamples(sample, vehicleAudio, .25f, 9f, true);
                        Check(ReadIntMember(audio, "effectsCursor") == afterFirst,
                            "Immediate repeated injected landing is suppressed by the contact-sound cooldown");
                    }
                }

                Action[] guards =
                {
                    () => driver.TeleportToPose(driver.transform.position, driver.transform.forward),
                    () => driver.Restart(),
                    () => driver.SetShowcaseParked(true),
                    () => driver.SetShowcaseParked(false),
                    () => hud.SwitchModel((savedModel + 1) % 5)
                };
                string[] guardNames = { "TeleportToPose", "Restart", "park", "unpark", "model switch" };
                for (int i = 0; i < guards.Length; i++)
                {
                    before = ReadIntMember(audio, "effectsCursor");
                    guards[i]();
                    bool resetTelemetry = ReadIntMember(driver, "GroundedWheelCount") == 0;
                    bool settleGuard = ReadFloatMember(vehicleAudio, "contactAudioSuppressedUntil") >= Time.time + .60f;
                    InjectLandingSamples(sample, vehicleAudio, .25f, 9f, true);
                    Check(resetTelemetry && settleGuard && ReadIntMember(audio, "effectsCursor") == before,
                        "Production " + guardNames[i] + " clears wheel telemetry and suppresses injected false landing cues");
                }
                Record("Landing state coverage: production UpdateGroundContact/ResetContactAudio with injected contact/velocity/deltaTime sequences; these are not physical drops.");
            }
            finally
            {
                driver.enabled = savedEnabled;
                driver.SetShowcaseParked(false);
                hud.SwitchModel(savedModel);
                game.OpenLobby();
            }
            yield return WaitFrames(2);
        }

        private static IEnumerator ResetAndWaitForContactCues(RoadsterIslandDrive driver,
            AuroraVehicleAudio vehicleAudio, MethodInfo reset, string context)
        {
            // Prevent ordinary FixedUpdate samples from arming history during this controlled reset.
            driver.enabled = false;
            Invoke(reset, vehicleAudio, Array.Empty<object>());
            double deadline = EditorApplication.timeSinceStartup + 3f;
            while (Time.time < ReadFloatMember(vehicleAudio, "contactAudioSuppressedUntil") &&
                   EditorApplication.timeSinceStartup < deadline) yield return null;
            driver.enabled = true;
            Check(Time.time >= ReadFloatMember(vehicleAudio, "contactAudioSuppressedUntil"),
                "Contact-audio settle interval expires before " + context);
        }

        private static void InjectLandingSamples(MethodInfo sample, AuroraVehicleAudio vehicleAudio,
            float airborneSeconds, float downwardSpeed, bool observedGround)
        {
            if (observedGround) Invoke(sample, vehicleAudio, new object[] { 4, Vector3.zero, .02f });
            Invoke(sample, vehicleAudio, new object[] { 0, Vector3.down * downwardSpeed, airborneSeconds });
            Invoke(sample, vehicleAudio, new object[] { 4, Vector3.zero, .02f });
        }

        private static AudioSource FindCueSince(AuroraAudioSystem audio, int before, string clipName)
        {
            AudioSource[] pool = GetField(audio, "effectsVoices") as AudioSource[];
            int after = ReadIntMember(audio, "effectsCursor");
            if (pool == null || pool.Length == 0 || after <= before) return null;
            for (int cursor = Mathf.Max(before, after - pool.Length); cursor < after; cursor++)
            {
                AudioSource voice = pool[cursor % pool.Length];
                if (voice != null && voice.clip != null && voice.clip.name == "Aurora Synth " + clipName) return voice;
            }
            return null;
        }

        private static IEnumerator TestAirborneContactAudio(AuroraGameModeController game,
            RoadsterIslandDrive driver, AuroraGameSettings settings)
        {
            game.StartMode(AuroraPlayMode.FreeRoam);
            yield return WaitFrames(2);
            AuroraVehicleAudio vehicleAudio = driver.GetComponent<AuroraVehicleAudio>();
            Rigidbody body = driver.GetComponent<Rigidbody>();
            WheelCollider[] wheels = GetField(driver, "wheels") as WheelCollider[];
            MethodInfo driveStep = FindMethod(typeof(RoadsterIslandDrive), "FixedUpdate", 0);
            MethodInfo audioStep = FindMethod(typeof(AuroraVehicleAudio), "Update", 0);
            bool available = vehicleAudio != null && body != null && wheels != null && wheels.Length == 4 &&
                driveStep != null && audioStep != null;
            Check(available, "Live vehicle exposes four WheelColliders and component ticks for contact-audio regression");
            if (!available) { game.OpenLobby(); yield break; }

            bool savedDriverEnabled = driver.enabled, savedAudioEnabled = vehicleAudio.enabled;
            bool savedGravity = body.useGravity;
            RigidbodyConstraints savedConstraints = body.constraints;
            Vector3 savedPosition = body.position;
            Quaternion savedRotation = body.rotation;
            float savedMaster = settings.MasterVolume, savedEffects = settings.EffectsVolume;
            GameObject pad = null;
            try
            {
                // Keep the driver active: production contact-audio guards require an enabled driver.
                // Its real physics contact samples continue; explicit ticks supply the test inputs.
                driver.enabled = true;
                vehicleAudio.enabled = false;
                settings.MasterVolume = settings.EffectsVolume = 1f;
                ApplyAndSave(settings);
                pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pad.name = "Regression real-wheel-contact pad";
                pad.hideFlags = HideFlags.DontSave;
                pad.transform.position = new Vector3(savedPosition.x, 1500f, savedPosition.z);
                pad.transform.localScale = new Vector3(80f, 1f, 80f);
                pad.GetComponent<MeshRenderer>().enabled = false;
                body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ |
                    RigidbodyConstraints.FreezeRotation;
                body.useGravity = true;
                body.rotation = Quaternion.identity;
                body.position = pad.transform.position + Vector3.up * 2f;
                body.linearVelocity = body.angularVelocity = Vector3.zero;
                SetMember(driver, "pedal", 0f);
                SetMember(driver, "brake", false);
                SetMember(driver, "nitroRequested", false);
                Invoke(driveStep, driver, Array.Empty<object>());
                Physics.SyncTransforms();
                yield return WaitEditorSeconds(.15f);
                yield return WaitUntil(() => CountActualWheelContacts(wheels) >= 2, 5f,
                    "real WheelCollider contacts settle on the raised regression pad");
                Record("Contact fixture: model=" + driver.VehicleModelIndex + ", mass=" + body.mass +
                    ", constraints=" + body.constraints + ", collider=" + driver.GetComponent<BoxCollider>().bounds);
                yield return TickControlledContactAudio(driver, vehicleAudio, body, driveStep, audioStep, .35f);
                RecordContactStimulus("ground assertion", driver, body);
                Check(CountActualWheelContacts(wheels) >= 2 &&
                    driver.GroundedWheelCount >= 2 && driver.SpeedKmh > 60f && driver.Braking,
                    "Real ground contacts persist under controlled speed and braking inputs");

                body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ |
                    RigidbodyConstraints.FreezeRotation;
                body.useGravity = false;
                body.position = pad.transform.position + Vector3.up * 30f;
                Physics.SyncTransforms();
                yield return WaitEditorSeconds(.15f);
                yield return WaitUntil(() => CountActualWheelContacts(wheels) == 0, 3f,
                    "all four WheelColliders lose real ground contact above the pad");
                yield return TickControlledContactAudio(driver, vehicleAudio, body, driveStep, audioStep, .60f);
                RecordContactStimulus("air assertion", driver, body);
                bool[] sampledContacts = GetField(driver, "wheelGrounded") as bool[];
                bool noSampledContacts = sampledContacts != null && sampledContacts.Length == 4;
                if (sampledContacts != null)
                    for (int i = 0; i < sampledContacts.Length; i++) noSampledContacts &= !sampledContacts[i];
                Check(CountActualWheelContacts(wheels) == 0 && noSampledContacts &&
                    ReadIntMember(driver, "GroundedWheelCount") == 0 && driver.SpeedKmh > 60f && driver.Braking,
                    "Airborne precondition uses actual zero wheel hits plus controlled fast/braking state");

                int fallCursor = ReadIntMember(AuroraAudioSystem.Instance, "effectsCursor");
                body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ |
                    RigidbodyConstraints.FreezeRotation;
                body.useGravity = true;
                body.position = pad.transform.position + Vector3.up * 3.5f;
                body.linearVelocity = body.angularVelocity = Vector3.zero;
                SetMember(driver, "brake", false);
                Invoke(driveStep, driver, Array.Empty<object>());
                Physics.SyncTransforms();
                yield return WaitEditorSeconds(.15f);
                yield return WaitUntil(() => CountActualWheelContacts(wheels) >= 2, 5f,
                    "real wheel contacts return after airborne contact-audio test");
                yield return TickControlledContactAudio(driver, vehicleAudio, body, driveStep, audioStep, .35f);
                RecordContactStimulus("recovery assertion", driver, body);
                Check(CountActualWheelContacts(wheels) >= 2 &&
                    driver.GroundedWheelCount >= 2 && driver.SpeedKmh > 60f && driver.Braking,
                    "Vehicle telemetry reports wheel contact again after landing");
                bool physicalLanding = FindCueSince(AuroraAudioSystem.Instance, fallCursor, "HardLanding") != null;
                bool physicalImpact = FindCueSince(AuroraAudioSystem.Instance, fallCursor, "Impact") != null;
                Check(physicalLanding || physicalImpact,
                    "Controlled real fall/contact emits a HardLanding or body-Impact cue through runtime integration");
                Record("Real fall cue observation: HardLanding=" + physicalLanding + ", Impact=" + physicalImpact +
                    ". Body impacts can share the landing cooldown; injected-state tests independently require HardLanding.");
                yield return TestRealBodyCollision(driver, vehicleAudio, body, wheels, pad, AuroraAudioSystem.Instance);
                Record("Contact coverage: real WheelCollider hits on a fixture pad; Rigidbody speed/brake inputs and component ticks are controlled. No driven-course claim.");
            }
            finally
            {
                body.constraints = savedConstraints;
                body.useGravity = savedGravity;
                body.position = savedPosition;
                body.rotation = savedRotation;
                body.linearVelocity = body.angularVelocity = Vector3.zero;
                SetMember(driver, "pedal", 0f);
                SetMember(driver, "brake", false);
                driver.enabled = savedDriverEnabled;
                vehicleAudio.enabled = savedAudioEnabled;
                settings.MasterVolume = savedMaster;
                settings.EffectsVolume = savedEffects;
                ApplyAndSave(settings);
                if (pad != null) UnityEngine.Object.Destroy(pad);
                game.OpenLobby();
                Physics.SyncTransforms();
            }
        }

        private static int CountActualWheelContacts(WheelCollider[] wheels)
        {
            int count = 0;
            if (wheels == null) return count;
            for (int i = 0; i < wheels.Length; i++)
                if (wheels[i] != null && wheels[i].GetGroundHit(out _)) count++;
            return count;
        }

        private static IEnumerator TestRealBodyCollision(RoadsterIslandDrive driver, AuroraVehicleAudio vehicleAudio,
            Rigidbody body, WheelCollider[] wheels, GameObject pad, AuroraAudioSystem audio)
        {
            BoxCollider chassis = driver.GetComponent<BoxCollider>();
            MethodInfo reset = FindMethod(typeof(AuroraVehicleAudio), "ResetContactAudio", 0);
            bool available = chassis != null && reset != null;
            Check(available, "Live chassis collider and production reset path are available for real wall collisions");
            if (!available) yield break;
            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Regression real body-impact wall";
            wall.hideFlags = HideFlags.DontSave;
            wall.transform.position = pad.transform.position + new Vector3(0f, 3f, 8f);
            wall.transform.localScale = new Vector3(24f, 6f, 1f);
            wall.GetComponent<MeshRenderer>().enabled = false;
            Collider obstacle = wall.GetComponent<Collider>();
            Bounds wallBoundsBeforeSync = obstacle.bounds;
            Physics.SyncTransforms();
            Record("Wall geometry synchronization: transform=" + wall.transform.position.ToString("F3") +
                ", before=" + wallBoundsBeforeSync + ", after=" + obstacle.bounds);
            AuroraAudioRegressionCollisionProbe probe = driver.gameObject.AddComponent<AuroraAudioRegressionCollisionProbe>();
            bool savedAudioEnabled = vehicleAudio.enabled;
            try
            {
                vehicleAudio.enabled = true;
                float groundY = body.position.y;
                float centerOffset = chassis.bounds.center.z - body.position.z;
                float frontExtent = chassis.bounds.extents.z;
                float[] speeds = { 12f, 2f, 12f };
                string[] cases = { "significant impact", "below-threshold impact", "reset-suppressed impact" };
                for (int i = 0; i < speeds.Length; i++)
                {
                    body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ |
                        RigidbodyConstraints.FreezeRotation;
                    body.position = new Vector3(pad.transform.position.x, groundY,
                        obstacle.bounds.min.z - frontExtent - centerOffset - 1.2f);
                    body.linearVelocity = body.angularVelocity = Vector3.zero;
                    SetMember(driver, "pedal", 0f);
                    SetMember(driver, "brake", false);
                    Physics.SyncTransforms();
                    yield return WaitEditorSeconds(.15f);
                    Invoke(reset, vehicleAudio, Array.Empty<object>());
                    if (i != 2)
                        yield return WaitUntil(() => Time.time >= ReadFloatMember(vehicleAudio, "contactAudioSuppressedUntil"),
                            3f, "contact settle guard expires before real " + cases[i]);
                    int before = ReadIntMember(audio, "effectsCursor");
                    probe.Begin(obstacle, body);
                    body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezeRotation;
                    body.linearVelocity = Vector3.forward * speeds[i];
                    Record("Wall stimulus " + cases[i] + ": position=" + body.position.ToString("F3") +
                        ", requestedSpeed=" + speeds[i].ToString("F3") + ", appliedVelocity=" + body.linearVelocity.ToString("F3") +
                        ", frontGap=" + (obstacle.bounds.min.z - chassis.bounds.max.z).ToString("F3") +
                        ", model=" + driver.VehicleModelIndex + ", gravity=" + body.useGravity);
                    double deadline = EditorApplication.timeSinceStartup + 4f;
                    while (probe.EnterCount == 0 && EditorApplication.timeSinceStartup < deadline) yield return null;
                    Record("Native wall diagnostics " + cases[i] + ": " + probe.Summary +
                        ", endVelocity=" + body.linearVelocity.ToString("F3") + ", time=" + Time.time.ToString("F3") +
                        ", suppressedUntil=" + ReadFloatMember(vehicleAudio, "contactAudioSuppressedUntil").ToString("F3") +
                        ", nextCue=" + ReadFloatMember(vehicleAudio, "nextContactSoundTime").ToString("F3"));
                    Check(probe.EnterCount > 0 && probe.BodyContactCount > 0,
                        "Controlled rigidbody makes a real chassis/wall contact for " + cases[i]);
                    Check(probe.EnterCount > 0 && (i == 1
                            ? probe.NormalSpeed > 0f && probe.NormalSpeed < 3f
                            : probe.NormalSpeed >= 3f && probe.ImpulseSpeed >= .6f),
                        "Native collision stimulus " + (i == 1 ? "is below the 3m/s normal-speed threshold" :
                            "exceeds both 3m/s normal-speed and 0.6m/s impulse-speed thresholds") + " for " + cases[i]);
                    bool emitted = FindCueSince(audio, before, "Impact") != null;
                    Check(i == 0 ? emitted : !emitted,
                        "Real chassis collision " + (i == 0 ? "emits Impact above thresholds" :
                            i == 1 ? "suppresses Impact below the 3m/s normal-speed threshold" :
                            "suppresses Impact during ResetContactAudio's settle window"));
                    if (i == 0)
                    {
                        int beforeSharedCooldown = ReadIntMember(audio, "effectsCursor");
                        bool cooldownActive = Time.time < ReadFloatMember(vehicleAudio, "nextContactSoundTime");
                        InjectLandingSamples(FindMethod(typeof(AuroraVehicleAudio), "UpdateGroundContact", 3),
                            vehicleAudio, .25f, 9f, true);
                        Check(cooldownActive && ReadIntMember(audio, "effectsCursor") == beforeSharedCooldown,
                            "Real Impact's shared cooldown suppresses an immediately injected qualifying HardLanding");
                    }
                    if (i == 2)
                        Check(probe.EnterCount > 0 && probe.ContactTime < ReadFloatMember(vehicleAudio, "contactAudioSuppressedUntil") &&
                            Time.time < ReadFloatMember(vehicleAudio, "contactAudioSuppressedUntil"),
                            "Reset-suppression collision actually occurs within the production settle interval");
                }
                Record("Impact integration coverage: actual chassis/static-wall physics callbacks with controlled initial Rigidbody speeds. No Collision object or callback is fabricated.");
            }
            finally
            {
                body.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ |
                    RigidbodyConstraints.FreezeRotation;
                body.linearVelocity = body.angularVelocity = Vector3.zero;
                vehicleAudio.enabled = savedAudioEnabled;
                UnityEngine.Object.Destroy(probe);
                UnityEngine.Object.Destroy(wall);
            }
        }

        private static IEnumerator TickControlledContactAudio(RoadsterIslandDrive driver,
            AuroraVehicleAudio vehicleAudio, Rigidbody body, MethodInfo driveStep, MethodInfo audioStep, float seconds)
        {
            double deadline = EditorApplication.timeSinceStartup + seconds;
            // Frozen translation axes discard the assigned velocity immediately in Unity 6.
            // Let the live body move on the wide pad while sampling real WheelCollider hits.
            body.constraints = RigidbodyConstraints.FreezeRotation;
            bool first = true;
            int samples = 0;
            float minimumSpeed = float.PositiveInfinity;
            bool allBraking = true;
            do
            {
                yield return null;
                // Contact flags come from actual physics. Only the velocity/input stimulus is injected.
                body.linearVelocity = driver.transform.forward * 30f + driver.transform.right * 8f;
                SetMember(driver, "pedal", 0f);
                SetMember(driver, "brake", true);
                if (first) RecordContactStimulus("before Drive.FixedUpdate", driver, body);
                Invoke(driveStep, driver, Array.Empty<object>());
                if (first) RecordContactStimulus("after Drive.FixedUpdate", driver, body);
                Invoke(audioStep, vehicleAudio, Array.Empty<object>());
                if (first) RecordContactStimulus("after Audio.Update", driver, body);
                first = false;
                samples++;
                minimumSpeed = Mathf.Min(minimumSpeed, driver.SpeedKmh);
                allBraking &= driver.Braking;
            } while (EditorApplication.timeSinceStartup < deadline);
            // Return on the controlled tick, before native Update/FixedUpdate can replace its inputs.
            Check(samples > 0 && minimumSpeed > 60f && allBraking,
                "Every controlled contact-audio sample sees actual speed above 60km/h and production braking telemetry" +
                " (samples=" + samples + ", minSpeed=" + minimumSpeed.ToString("F3") + ")");
        }

        private static void RecordContactStimulus(string context, RoadsterIslandDrive driver, Rigidbody body)
        {
            Record("Contact stimulus " + context + ": velocity=" + body.linearVelocity.ToString("F3") +
                ", speedKmh=" + driver.SpeedKmh.ToString("F3") + ", brakeInput=" + ReadBoolField(driver, "brake") +
                ", braking=" + driver.Braking + ", actualWheels=" + CountActualWheelContacts(GetField(driver, "wheels") as WheelCollider[]) +
                ", sampledWheels=" + driver.GroundedWheelCount +
                ", position=" + body.position.ToString("F3") + ", constraints=" + body.constraints);
        }

        private static IEnumerator WaitEditorSeconds(float seconds)
        {
            double deadline = EditorApplication.timeSinceStartup + seconds;
            while (EditorApplication.timeSinceStartup < deadline) yield return null;
        }

        private static IEnumerator TestPauseAndMap(AuroraIslandCamera island, AuroraGameModeController game, AuroraAudioSystem audio)
        {
            game.StartMode(AuroraPlayMode.FreeRoam);
            MethodInfo openMap = FindMethod(typeof(AuroraIslandCamera), "OpenNavigationMap", 0);
            Check(openMap != null, "Navigation map open path exists");
            if (openMap != null) Invoke(openMap, island, Array.Empty<object>());
            yield return WaitFrames(3);
            Check(Mathf.Approximately(Time.timeScale, 0f) && ReadBoolField(island, "navigationOpen"),
                "Map opens over the world and freezes simulation");
            CheckWorldPaused(audio, "Navigation map");
            TestUiVoiceWhilePaused(audio);
            Check(Invoke(FindMethod(typeof(AuroraIslandCamera), "CloseNavigationMap", 0), island, Array.Empty<object>()),
                "Navigation map close handler restores world");
            yield return WaitFrames(2);
            Check(Time.timeScale > 0f && !ReadBoolField(island, "navigationOpen"), "Map close restores previous time scale");

            object navigation = GetField(island, "navigation");
            int savedHotControl = GUIUtility.hotControl;
            const int mapControl = 48731;
            if (openMap != null) Invoke(openMap, island, Array.Empty<object>());
            bool pointerPrepared = navigation != null && SetMember(navigation, "mapControl", mapControl);
            GUIUtility.hotControl = pointerPrepared ? mapControl : savedHotControl;
            RoadsterIslandDrive driver = FindDriver(game);
            bool driverDetached = SetMember(island, "driver", null);
            Invoke(FindMethod(typeof(AuroraIslandCamera), "Update", 0), island, Array.Empty<object>());
            SetMember(island, "driver", driver);
            Check(pointerPrepared && driverDetached && GUIUtility.hotControl == 0 &&
                !ReadBoolField(island, "navigationOpen") && Time.timeScale > 0f &&
                ReadIntMember(navigation, "mapControl") == 0,
                "Vehicle loss closes the overview, releases navigation pointer capture and restores time");
            GUIUtility.hotControl = savedHotControl;
        }

        private static IEnumerator TestAudioHostLifecycle(AuroraAudioSystem audio)
        {
            AudioSource[] loops =
            {
                GetField(audio, "oceanSource") as AudioSource,
                GetField(audio, "windSource") as AudioSource,
                GetField(audio, "rainSource") as AudioSource,
                GetField(audio, "musicSource") as AudioSource
            };
            bool configured = true;
            for (int i = 0; i < loops.Length; i++)
                configured &= loops[i] != null && loops[i].loop && loops[i].clip != null;
            Check(configured, "Audio host owns four configured background loops for lifecycle validation");
            if (!configured) yield break;

            float savedTimeScale = Time.timeScale;
            try
            {
                Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
                Invoke(FindMethod(typeof(AuroraAudioSystem), "UpdatePauseState", 0), audio, Array.Empty<object>());
                yield return WaitFrames(2);
                Check(BackgroundLoopsPlaying(loops), "Background loops are playing before host deactivation");

                audio.gameObject.SetActive(false);
                Check(audio.WorldAudioPaused, "Disabling the audio host pauses world audio");
                audio.gameObject.SetActive(true);
                yield return WaitFrames(3);
                Check(AuroraAudioSystem.Current == audio && !audio.WorldAudioPaused && BackgroundLoopsPlaying(loops),
                    "Re-enabling the audio host restarts stopped background loops");

                Time.timeScale = 0f;
                Invoke(FindMethod(typeof(AuroraAudioSystem), "UpdatePauseState", 0), audio, Array.Empty<object>());
                CheckWorldPaused(audio, "Paused audio host lifecycle setup");
                audio.gameObject.SetActive(false);
                audio.gameObject.SetActive(true);
                yield return WaitFrames(2);
                Check(audio.WorldAudioPaused && BackgroundLoopsStopped(loops),
                    "Re-enabling the audio host does not restart loops while world audio remains paused");

                Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
                Invoke(FindMethod(typeof(AuroraAudioSystem), "UpdatePauseState", 0), audio, Array.Empty<object>());
                yield return WaitFrames(3);
                Check(!audio.WorldAudioPaused && BackgroundLoopsPlaying(loops),
                    "Background loops resume after the paused host is re-enabled and world audio unpauses");
            }
            finally
            {
                if (!audio.gameObject.activeSelf) audio.gameObject.SetActive(true);
                Time.timeScale = savedTimeScale;
                Invoke(FindMethod(typeof(AuroraAudioSystem), "UpdatePauseState", 0), audio, Array.Empty<object>());
            }
        }

        private static bool BackgroundLoopsPlaying(AudioSource[] loops)
        {
            if (loops == null) return false;
            for (int i = 0; i < loops.Length; i++)
                if (loops[i] == null || !loops[i].isPlaying) return false;
            return true;
        }

        private static bool BackgroundLoopsStopped(AudioSource[] loops)
        {
            if (loops == null) return false;
            for (int i = 0; i < loops.Length; i++)
                if (loops[i] == null || loops[i].isPlaying) return false;
            return true;
        }

        private static IEnumerator TestFreeRoam(AuroraGameModeController game, AuroraIslandCamera island, AuroraAudioSystem audio)
        {
            game.StartMode(AuroraPlayMode.FreeRoam);
            yield return null;
            Check(game.Mode == AuroraPlayMode.FreeRoam && GetRace(game) == null, "FreeRoam starts without a race session");
            Check(FindDriver(game) != null, "FreeRoam keeps a live player vehicle component");
            game.RestartActiveMode();
            yield return null;
            Check(game.Mode == AuroraPlayMode.FreeRoam, "FreeRoam restart remains in the selected mode");
            game.OpenLobby();
            yield return null;
            Check(game.Mode == AuroraPlayMode.Lobby && GetRace(game) == null, "FreeRoam returns cleanly to lobby");
        }

        private static IEnumerator TestRaceMode(AuroraGameModeController game, AuroraPlayMode mode, bool street)
        {
            int effectsCursorBefore = ReadIntMember(AuroraAudioSystem.Instance, "effectsCursor");
            game.StartMode(mode);
            yield return null;
            object race = GetRace(game);
            Check(race != null, mode + " creates a real race session");
            if (race == null) yield break;
            int effectsCursorAfterStart = ReadIntMember(AuroraAudioSystem.Instance, "effectsCursor");
            Check(effectsCursorAfterStart > effectsCursorBefore,
                mode + " race-session construction assigns a fresh countdown cue");
            Check(CountRaceRoots() == 1, mode + " creates one race root");
            float initialCountdown = ReadFloatMember(race, "Countdown");
            Check(initialCountdown > 2.5f && initialCountdown <= 3.01f, mode + " begins with a three-second countdown");
            if (street) CheckTrafficClosed();

            // Pause while a race is live. The controller's real FixedUpdate must leave elapsed
            // race time untouched; world one-shots are suppressed while UI remains routable.
            float beforePause = ReadFloatMember(race, "Elapsed");
            AuroraSettingsOverlay.Open(0);
            yield return WaitFrames(3);
            Invoke(FindMethod(typeof(AuroraGameModeController), "FixedUpdate", 0), game, Array.Empty<object>());
            Check(Mathf.Approximately(beforePause, ReadFloatMember(race, "Elapsed")), mode + " simulation does not step under settings pause");
            CheckWorldPaused(AuroraAudioSystem.Instance, mode + " settings pause");
            TestUiVoiceWhilePaused(AuroraAudioSystem.Instance);
            AuroraSettingsOverlay.Close();

            float countdownDeadline = (float)EditorApplication.timeSinceStartup + 5.5f;
            while (ReadFloatMember(race, "Countdown") > 0f && EditorApplication.timeSinceStartup < countdownDeadline)
                yield return null;
            yield return WaitFrames(3);
            Check(ReadFloatMember(race, "Countdown") <= .01f, mode + " countdown reaches green");
            Check(ReadIntMember(AuroraAudioSystem.Instance, "effectsCursor") > effectsCursorAfterStart,
                mode + " race countdown emits a fresh go cue at green");

            int progressAudioCursor = ReadIntMember(AuroraAudioSystem.Instance, "effectsCursor");
            bool completed = TravelCourseWithGps(game, race);
            Check(completed, mode + " records a continuous GPS trace without seeded progress");
            Check(ReadBoolMember(race, "Finished"), mode + " GPS detects the finish in the direction of travel");
            Check(ReadIntMember(AuroraAudioSystem.Instance, "effectsCursor") >= progressAudioCursor + 4,
                mode + " emits three progress cues and a GPS finish cue");
            Array standings = GetField(race, "provisionalStandings") as Array;
            Check(standings != null && standings.Length == (mode == AuroraPlayMode.RaceCircuit ? 6 : 4),
                mode + " shows every starter in the results table");

            object priorRace = race;
            game.RestartActiveMode();
            object restarted = GetRace(game);
            Check(restarted != null && !ReferenceEquals(priorRace, restarted), mode + " restart replaces its race session");
            Check(restarted != null && !ReadBoolMember(restarted, "Finished") &&
                  Mathf.Approximately(ReadFloatMember(restarted, "Countdown"), 3f),
                mode + " restart resets finish and countdown state");
            yield return WaitFrames(2);
            Check(CountRaceRoots() == 1, mode + " restart does not leak rival/grid roots");
            if (street) CheckTrafficClosed();

            game.OpenLobby();
            yield return WaitFrames(2);
            Check(game.Mode == AuroraPlayMode.Lobby && GetRace(game) == null, mode + " returns to lobby and disposes race");
            if (street) CheckTrafficOpen();
            Check(CountRaceRoots() == 0, mode + " teardown destroys race root");
        }

        private static bool TravelCourseWithGps(AuroraGameModeController game, object race)
        {
            RoadsterIslandDrive driver = FindDriver(game);
            MethodInfo pose = FindMethod(race.GetType(), "Pose", 4);
            MethodInfo fixedUpdate = FindMethod(typeof(AuroraGameModeController), "FixedUpdate", 0);
            float length = ReadFloatMember(race, "length");
            if (driver == null || pose == null || fixedUpdate == null || length <= 0f) return false;

            for (float station = -1f; station < length; station += 4f)
            {
                PlaceAtRaceDistance(driver, race, station, pose);
                Invoke(fixedUpdate, game, Array.Empty<object>());
                if (ReadBoolMember(race, "Finished")) return false;
            }
            PlaceAtRaceDistance(driver, race, length + .6f, pose);
            Invoke(fixedUpdate, game, Array.Empty<object>());
            return ReadBoolMember(race, "Finished");
        }

        private static void PlaceAtRaceDistance(RoadsterIslandDrive driver, object race, float distance, MethodInfo pose)
        {
            object[] args = { distance, 0f, Vector3.zero, Quaternion.identity };
            pose.Invoke(race, args);
            driver.transform.SetPositionAndRotation((Vector3)args[2], (Quaternion)args[3]);
        }

        private static void TestUiVoiceWhilePaused(AuroraAudioSystem audio)
        {
            if (audio == null) { Check(false, "UI audio system remains available while paused"); return; }
            MethodInfo method = FindMethod(typeof(AuroraAudioSystem), "PlayUiClickIfAvailable", 0);
            if (method == null) method = FindMethod(typeof(AuroraAudioSystem), "PlayUiClick", 0);
            AudioSource[] uiVoices = GetField(audio, "uiVoices") as AudioSource[];
            int cursorBefore = ReadIntMember(audio, "uiCursor");
            bool invoked = Invoke(method, method != null && method.IsStatic ? null : audio, Array.Empty<object>());
            int cursorAfter = ReadIntMember(audio, "uiCursor");
            AudioSource voice = uiVoices != null && uiVoices.Length > 0 && cursorAfter > cursorBefore
                ? uiVoices[(cursorAfter - 1) % uiVoices.Length] : null;
            bool hasUiRoute = voice != null && voice.clip != null &&
                voice.clip.name.IndexOf("UiClick", StringComparison.OrdinalIgnoreCase) >= 0 &&
                voice.ignoreListenerPause;
            Check(invoked && hasUiRoute, "UI click is assigned to an ignore-pause UI voice while world is paused");
        }

        private static void CheckWorldPaused(AuroraAudioSystem audio, string context)
        {
            bool paused = ReadBoolField(audio, "worldPaused");
            IEnumerable worldSources = GetField(audio, "worldSources") as IEnumerable;
            int inspected = 0;
            bool allStopped = worldSources != null;
            if (worldSources != null)
            {
                foreach (object item in worldSources)
                {
                    AudioSource source = item as AudioSource;
                    if (source == null) continue;
                    inspected++;
                    if (source.isPlaying) allStopped = false;
                }
            }
            Check(paused && allStopped && inspected > 0,
                context + " pauses registered world audio sources (checked=" + inspected + ")");
        }

        private static void CheckTrafficClosed()
        {
            AuroraStreetTraffic traffic = UnityEngine.Object.FindAnyObjectByType<AuroraStreetTraffic>();
            Check(traffic != null && ReadBoolField(traffic, "raceClosed"), "Street race closes ambient traffic");
            if (traffic == null) return;
            IList actors = GetField(traffic, "actors") as IList;
            bool allHidden = actors != null && actors.Count > 0;
            if (actors != null)
            {
                foreach (object actor in actors)
                {
                    Transform root = GetField(actor, "root") as Transform;
                    if (root != null && root.gameObject.activeSelf) allHidden = false;
                }
            }
            Check(allHidden, "Street race hides every ambient traffic actor");
        }

        private static void CheckTrafficOpen()
        {
            AuroraStreetTraffic traffic = UnityEngine.Object.FindAnyObjectByType<AuroraStreetTraffic>();
            Check(traffic != null && !ReadBoolField(traffic, "raceClosed"), "Street traffic is restored after race teardown");
            if (traffic == null) return;
            IList actors = GetField(traffic, "actors") as IList;
            bool allVisible = actors != null && actors.Count > 0;
            if (actors != null)
            {
                foreach (object actor in actors)
                {
                    Transform root = GetField(actor, "root") as Transform;
                    if (root != null && !root.gameObject.activeSelf) allVisible = false;
                }
            }
            Check(allVisible, "Lobby restores ambient traffic actor objects");
            AudioSource[] sources = traffic.GetComponentsInChildren<AudioSource>(true);
            Check(!Array.Exists(sources, source => source.name.StartsWith("Traffic Proximity Audio ", StringComparison.Ordinal)),
                "Restored street traffic has no proximity audio sources");
        }

        private static int CountRaceRoots()
        {
            int count = 0;
            Transform[] transforms = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);
            for (int i = 0; i < transforms.Length; i++)
                if (transforms[i] != null && transforms[i].name == "Aurora Race") count++;
            return count;
        }

        private static int CountVoiceClips(AuroraAudioSystem audio, string clipName)
        {
            if (audio == null) return 0;
            int count = 0;
            AudioSource[] sources = UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include);
            for (int i = 0; i < sources.Length; i++)
                if (sources[i] != null && sources[i].clip != null &&
                    sources[i].clip.name.IndexOf(clipName, StringComparison.OrdinalIgnoreCase) >= 0) count++;
            return count;
        }

        private static float MaxVoiceVolume(AuroraAudioSystem audio, string clipName)
        {
            float maximum = 0f;
            if (audio == null) return maximum;
            AudioSource[] sources = UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include);
            for (int i = 0; i < sources.Length; i++)
                if (sources[i] != null && sources[i].clip != null &&
                    sources[i].clip.name.IndexOf(clipName, StringComparison.OrdinalIgnoreCase) >= 0)
                    maximum = Mathf.Max(maximum, sources[i].volume);
            return maximum;
        }

        private static bool HasVoiceClip(AuroraAudioSystem audio, string clipName) => CountVoiceClips(audio, clipName) > 0;

        private static RoadsterIslandDrive FindDriver(AuroraGameModeController game) =>
            GetField(game, "driver") as RoadsterIslandDrive ?? UnityEngine.Object.FindAnyObjectByType<RoadsterIslandDrive>();

        private static RoadsterHUD FindHud(AuroraGameModeController game) => GetField(game, "hud") as RoadsterHUD;
        private static object GetRace(AuroraGameModeController game) => GetField(game, "race");

        private static IEnumerator ReloadIslandViaEntryScene(string description)
        {
            Scene previousIsland = SceneManager.GetActiveScene();
            Scene nextIsland = default(Scene);
            bool entryLoaded = false;
            UnityEngine.Events.UnityAction<Scene, LoadSceneMode> onLoaded = (scene, mode) =>
            {
                if (mode != LoadSceneMode.Single) return;
                if (scene.name == "MainScene") entryLoaded = true;
                else if (entryLoaded && scene.name == "AuroraIsland" && scene.handle != previousIsland.handle)
                    nextIsland = scene;
            };
            SceneManager.sceneLoaded += onLoaded;
            try
            {
                // LoadScene completes on a later player frame. Until then the outgoing island
                // still satisfies name/object predicates, even while the editor pumps updates
                // during loading. Charge that work to the scene-load deadline, not WaitFrames.
                SceneManager.LoadScene("MainScene", LoadSceneMode.Single);
                yield return WaitUntil(() =>
                {
                    if (!entryLoaded || !nextIsland.IsValid() || !nextIsland.isLoaded ||
                        SceneManager.GetActiveScene().handle != nextIsland.handle) return false;
                    AuroraIslandCamera camera = UnityEngine.Object.FindAnyObjectByType<AuroraIslandCamera>();
                    RoadsterIslandDrive player = UnityEngine.Object.FindAnyObjectByType<RoadsterIslandDrive>();
                    return camera != null && camera.gameObject.scene.handle == nextIsland.handle &&
                        player != null && player.gameObject.scene.handle == nextIsland.handle;
                }, 100f, description);
            }
            finally
            {
                SceneManager.sceneLoaded -= onLoaded;
            }
            yield return WaitFrames(3);
        }

        private static IEnumerator WaitUntil(Func<bool> predicate, float seconds, string description)
        {
            double deadline = EditorApplication.timeSinceStartup + seconds;
            while (!predicate() && EditorApplication.timeSinceStartup < deadline) yield return null;
            Check(predicate(), "Wait: " + description);
        }

        private static IEnumerator WaitFrames(int frames)
        {
            // Advance() runs on EditorApplication.update, which can fire more than once per
            // player frame. Deferred Destroy, audio Update, and scene callbacks need real frames.
            int firstFrame = Time.frameCount;
            double deadline = EditorApplication.timeSinceStartup + 15f;
            while (Time.frameCount - firstFrame < frames)
            {
                if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup >= deadline)
                    throw new TimeoutException("Player did not advance " + frames + " frames during the regression wait.");
                yield return null;
            }
        }

        private static void ApplyAndSave(AuroraGameSettings settings) =>
            Invoke(FindMethod(typeof(AuroraGameSettings), "ApplyAndSave", 0), settings, Array.Empty<object>());

        private static float ReadFloatMember(object target, string name)
        {
            if (!TryGetMember(target, name, out object value) || value == null) return float.NaN;
            try { return Convert.ToSingle(value); } catch { return float.NaN; }
        }

        private static int ReadIntMember(object target, string name)
        {
            if (!TryGetMember(target, name, out object value) || value == null) return int.MinValue;
            try { return Convert.ToInt32(value); } catch { return int.MinValue; }
        }

        private static bool ReadBoolMember(object target, string name) =>
            TryGetMember(target, name, out object value) && value is bool b && b;

        private static bool ReadBoolField(object target, string name) => GetField(target, name) is bool b && b;

        private static float ReadFloatMember(UnityEngine.Object target, string name)
        {
            if (target is Component component) return ReadFloatMember((object)component, name);
            return float.NaN;
        }

        private static object GetField(object target, string name)
        {
            if (target == null) return null;
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(field.IsStatic ? null : target);
            }
            return null;
        }

        private static bool TryGetMember(object target, string name, out object value)
        {
            value = null;
            if (target == null) return false;
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (property != null && property.GetIndexParameters().Length == 0)
                {
                    value = property.GetValue(property.GetMethod != null && property.GetMethod.IsStatic ? null : target);
                    return true;
                }
                FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    value = field.GetValue(field.IsStatic ? null : target);
                    return true;
                }
            }
            return false;
        }

        private static bool SetMember(object target, string name, object value)
        {
            if (target == null) return false;
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (property != null && property.GetIndexParameters().Length == 0 && property.SetMethod != null)
                {
                    property.SetValue(property.SetMethod.IsStatic ? null : target, ConvertValue(value, property.PropertyType));
                    return true;
                }
                FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    field.SetValue(field.IsStatic ? null : target, ConvertValue(value, field.FieldType));
                    return true;
                }
            }
            return false;
        }

        private static object ConvertValue(object value, Type destination)
        {
            if (value == null || destination.IsInstanceOfType(value)) return value;
            if (destination.IsEnum) return value is string text ? Enum.Parse(destination, text) : Enum.ToObject(destination, value);
            return Convert.ChangeType(value, destination);
        }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null) return null;
            for (Type current = type; current != null; current = current.BaseType)
            {
                MethodInfo[] methods = current.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                for (int i = 0; i < methods.Length; i++)
                    if (methods[i].Name == name && methods[i].GetParameters().Length == parameterCount) return methods[i];
            }
            return null;
        }

        private static bool Invoke(MethodInfo method, object target, object[] args)
        {
            if (method == null) return false;
            method.Invoke(method.IsStatic ? null : target, args);
            return true;
        }

        private static void Check(bool condition, string description)
        {
            checks++;
            if (!condition) failed = true;
            Record((condition ? "PASS: " : "FAIL: ") + description);
        }

        private static void Record(string text)
        {
            Results.Add(text);
            Debug.Log("[AuroraAudioRegression] " + text);
        }

        private static string ReportPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ReportName));

        private static void WriteReport(string outcome)
        {
            try
            {
                var reportLines = new List<string>(Results)
                {
                    "Checks: " + checks,
                    "Outcome: " + outcome
                };
                File.WriteAllLines(ReportPath, reportLines.ToArray());
            }
            catch (Exception ex) { Debug.LogError("Could not write regression report: " + ex); }
        }

        private static void FinishAfterCleanup()
        {
            int leaked = 0;
            leaked += CountNonPersistent<AuroraAudioSystem>();
            leaked += CountNonPersistent<AuroraVehicleAudio>();
            leaked += CountNonPersistent<AuroraSettingsOverlay>();
            leaked += CountNonPersistent<AuroraGameSettings>();
            leaked += CountNonPersistent<AuroraEnvironmentController>();
            AudioClip[] clips = Resources.FindObjectsOfTypeAll<AudioClip>();
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null && clips[i].name.StartsWith("Aurora Synth ", StringComparison.Ordinal) && !EditorUtility.IsPersistent(clips[i]))
                {
                    leaked++;
                    Record("Leaked generated clip: " + clips[i].name + " (hash=" + clips[i].GetHashCode() + ")");
                }
            bool cleanupOk = leaked == 0;
            Check(cleanupOk, "Play Mode teardown releases runtime audio/settings/environment objects (leaks=" + leaked + ")");
            WriteReport(failed ? "FAIL" : "PASS");
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.delayCall += () => EditorApplication.Exit(failed ? 1 : 0);
        }

        private static int CountNonPersistent<T>() where T : UnityEngine.Object
        {
            T[] objects = Resources.FindObjectsOfTypeAll<T>();
            int count = 0;
            for (int i = 0; i < objects.Length; i++)
            {
                T item = objects[i];
                if (item == null || EditorUtility.IsPersistent(item)) continue;
                count++;
                string scene = item is Component component ? component.gameObject.scene.name : "(not a component)";
                Record("Leaked runtime object: " + typeof(T).Name + " / " + item.name + " / scene=" + scene +
                    " / flags=" + item.hideFlags + " / hash=" + item.GetHashCode());
            }
            return count;
        }
    }

    public sealed class AuroraAudioRegressionCollisionProbe : MonoBehaviour
    {
        private Collider target;
        private Rigidbody body;
        private string firstContact;

        public int EnterCount { get; private set; }
        public int BodyContactCount { get; private set; }
        public float NormalSpeed { get; private set; }
        public float ImpulseSpeed { get; private set; }
        public float ContactTime { get; private set; }
        public string Summary => "enters=" + EnterCount + (firstContact == null ? "" : ", first={" + firstContact + "}");

        public void Begin(Collider obstacle, Rigidbody vehicleBody)
        {
            target = obstacle;
            body = vehicleBody;
            EnterCount = BodyContactCount = 0;
            NormalSpeed = ImpulseSpeed = 0f;
            ContactTime = float.NaN;
            firstContact = null;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.collider != target) return;
            EnterCount++;
            if (firstContact != null) return;
            float normalSpeed = 0f;
            int bodyContacts = 0;
            for (int i = 0; i < collision.contactCount; i++)
            {
                ContactPoint contact = collision.GetContact(i);
                if (contact.thisCollider is WheelCollider) continue;
                bodyContacts++;
                normalSpeed = Mathf.Max(normalSpeed, Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal)));
            }
            BodyContactCount = bodyContacts;
            NormalSpeed = normalSpeed;
            ImpulseSpeed = collision.impulse.magnitude / Mathf.Max(1f, body.mass);
            ContactTime = Time.time;
            firstContact = "time=" + Time.time.ToString("F3") + ", relativeVelocity=" + collision.relativeVelocity.ToString("F3") +
                ", normalSpeed=" + normalSpeed.ToString("F3") + ", impulse=" + collision.impulse.ToString("F3") +
                ", impulseSpeed=" + ImpulseSpeed.ToString("F3") +
                ", bodyContacts=" + bodyContacts + ", bodyVelocity=" + body.linearVelocity.ToString("F3");
        }
    }
}
