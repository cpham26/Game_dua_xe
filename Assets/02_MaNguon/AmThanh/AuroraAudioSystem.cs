using System;
using System.Collections.Generic;
using TeslaRoadster.Vehicle;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeslaRoadster.UI
{
    /// <summary>
    /// Self-contained game audio. All clips are synthesized from oscillators and deterministic noise;
    /// no imported recordings, mixer assets, or third-party packages are required.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuroraAudioSystem : MonoBehaviour
    {
        private const int SampleRate = 22050;
        private const int EffectsVoiceCount = 16;

        private enum ClipId
        {
            EngineA, EngineB, EngineJeep, EngineBuggy, EngineMonster,
            Nitro, NitroIgnite, NitroRelease, Ocean, Wind, Rain,
            Thunder, Music, Horn, Indicator, LightSwitch, UiClick, Countdown, Go,
            Checkpoint, Finish, Impact, HardLanding
        }

        private static readonly float[,] MusicChords =
        {
            { 55f, 220f, 261.63f, 329.63f, 493.88f }, // Am(add9)
            { 43.65f, 174.61f, 220f, 261.63f, 329.63f }, // Fmaj7
            { 65.41f, 196f, 261.63f, 329.63f, 392f }, // C
            { 49f, 196f, 246.94f, 293.66f, 440f } // G(add9)
        };
        private static readonly int[] MusicArpeggio = { 1, 3, 2, 4, 1, 2, 3, 2, 1, 2, 4, 3, 2, 4, 3, 4 };

        private enum AudioBus
        {
            Effects,
            Engine,
            Ambience,
            Music
        }

        private static AuroraAudioSystem instance;
        private static bool shuttingDown;

        private readonly Dictionary<AudioListener, bool> listenersToRestore = new Dictionary<AudioListener, bool>();
        private readonly Dictionary<AudioSource, AudioBus> sourceBuses = new Dictionary<AudioSource, AudioBus>();
        private readonly Dictionary<AudioSource, float> sourceBaseGains = new Dictionary<AudioSource, float>();
        private readonly HashSet<AudioSource> ownedSources = new HashSet<AudioSource>();
        // Registered vehicle/caller sources are managed, but their GameObjects are not ours to destroy.
        private readonly HashSet<AudioSource> createdSources = new HashSet<AudioSource>();
        private readonly HashSet<AudioSource> worldSources = new HashSet<AudioSource>();
        private readonly List<AudioSource> destroyedSources = new List<AudioSource>();
        private readonly List<AudioListener> destroyedListeners = new List<AudioListener>();
        private readonly AudioClip[] clips = new AudioClip[(int)ClipId.HardLanding + 1];
        private readonly AudioSource[] effectsVoices = new AudioSource[EffectsVoiceCount];
        private readonly AudioSource[] uiVoices = new AudioSource[4];
        private AudioSource oceanSource;
        private AudioSource windSource;
        private AudioSource rainSource;
        private AudioSource musicSource;
        private AudioListener ownedListener;
        private int effectsCursor;
        private int uiCursor;
        private bool applicationPaused;
        private bool worldPaused;
        private bool backgroundLoopsNeedRestart;
        private bool initialized;
        private Camera listenerCamera;
        private float nextListenerScanTime;
        private float ambienceMusic = .16f;
        private float ambienceOcean;
        private float ambienceWind;
        private float ambienceRain;

        public static AuroraAudioSystem Instance
        {
            get
            {
                if (instance == null && Application.isPlaying && !shuttingDown) return Ensure();
                return instance;
            }
        }

        public static AuroraAudioSystem Current => instance;
        public bool WorldAudioPaused => worldPaused;

        public static bool HasRuntimeClips
        {
            get
            {
                if (instance == null || !instance.initialized || instance.clips.Length != (int)ClipId.HardLanding + 1) return false;
                for (int i = 0; i < instance.clips.Length; i++)
                    if (instance.clips[i] == null) return false;
                return true;
            }
        }
        public static int ActiveListenerCount
        {
            get
            {
                int count = 0;
                AudioListener[] listeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
                for (int i = 0; i < listeners.Length; i++)
                    if (listeners[i] != null && listeners[i].enabled && listeners[i].gameObject.activeInHierarchy) count++;
                return count;
            }
        }
        public static int RuntimeClipCount => instance != null ? instance.clips.Length : 0;
        public AudioClip MusicClip => GetClip(ClipId.Music);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            shuttingDown = false;
        }

        public static AuroraAudioSystem Ensure()
        {
            if (!Application.isPlaying || shuttingDown) return null;
            if (instance != null) return instance;

            instance = FindAnyObjectByType<AuroraAudioSystem>();
            if (instance == null)
            {
                var host = new GameObject("Aurora Audio System (Runtime)")
                {
                    hideFlags = HideFlags.DontSave
                };
                DontDestroyOnLoad(host);
                instance = host.AddComponent<AuroraAudioSystem>();
            }
            return instance;
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            gameObject.hideFlags = HideFlags.DontSave;
            DontDestroyOnLoad(gameObject);
            BuildRuntimeClips();
            BuildSources();
            RefreshAudioListener();
            ApplyVolumes();
            initialized = true;
        }

        private void OnEnable()
        {
            if (instance != this) return;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            Application.quitting += HandleApplicationQuitting;
            AuroraGameSettings.Changed += HandleSettingsChanged;
            if (initialized)
            {
                RefreshAudioListener();
                UpdatePauseState();
            }
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            Application.quitting -= HandleApplicationQuitting;
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            if (!initialized) return;
            backgroundLoopsNeedRestart = true;
            UpdatePauseState();
            RestoreAudioListeners(destroyOwned: false);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            Application.quitting -= HandleApplicationQuitting;
            AuroraGameSettings.Changed -= HandleSettingsChanged;
            Cleanup();
            if (instance == this) instance = null;
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            applicationPaused = pauseStatus;
            UpdatePauseState();
        }

        private void OnApplicationQuit()
        {
            HandleApplicationQuitting();
        }

        private void HandleApplicationQuitting()
        {
            shuttingDown = true;
            Cleanup();
            if (this != null) SafeDestroy(gameObject);
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RefreshAudioListener();
        }

        private void HandleSettingsChanged()
        {
            ApplyVolumes();
        }

        private void Update()
        {
            if (!initialized || shuttingDown) return;
            UpdatePauseState();
            RefreshAudioListener();
            UpdateIslandAmbience(Time.unscaledDeltaTime);
            ApplyVolumes();
        }

        private void UpdatePauseState()
        {
            bool shouldPause = !isActiveAndEnabled || applicationPaused || Time.timeScale <= 0f;
            if (worldPaused != shouldPause)
            {
                worldPaused = shouldPause;
                foreach (AudioSource source in worldSources)
                {
                    if (source == null) continue;
                    if (worldPaused) source.Pause();
                    else source.UnPause();
                }
            }

            if (worldPaused || !backgroundLoopsNeedRestart) return;
            RestartBackgroundLoop(oceanSource);
            RestartBackgroundLoop(windSource);
            RestartBackgroundLoop(rainSource);
            RestartBackgroundLoop(musicSource);
            backgroundLoopsNeedRestart = false;
        }

        private static void RestartBackgroundLoop(AudioSource source)
        {
            if (source != null && source.enabled && source.gameObject.activeInHierarchy && !source.isPlaying)
                source.Play();
        }

        private void RefreshAudioListener()
        {
            Camera main = Camera.main;
            if (main == null)
            {
                Camera[] cameras = FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
                for (int i = 0; i < cameras.Length; i++)
                {
                    Camera candidate = cameras[i];
                    if (candidate == null || !candidate.enabled || !candidate.gameObject.activeInHierarchy) continue;
                    if (main == null || candidate.depth > main.depth) main = candidate;
                }
            }
            if (Time.unscaledTime < nextListenerScanTime && main == listenerCamera) return;
            nextListenerScanTime = Time.unscaledTime + .5f;
            PruneDestroyedObjects();
            if (ownedListener != null && (main == null || ownedListener.gameObject != main.gameObject))
            {
                listenersToRestore.Remove(ownedListener);
                // Destroy is deferred until end of frame; silence the old listener now.
                ownedListener.enabled = false;
                SafeDestroy(ownedListener);
                ownedListener = null;
            }
            listenerCamera = main;
            AudioListener[] listeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Include);
            AudioListener selected = main != null ? main.GetComponent<AudioListener>() : null;
            if (main == null)
            {
                // Loading/UI scenes can have a listener without a camera. Keep one usable.
                for (int i = 0; i < listeners.Length; i++)
                {
                    AudioListener candidate = listeners[i];
                    if (candidate == null || candidate == ownedListener || !candidate.gameObject.activeInHierarchy) continue;
                    bool wasEnabled = listenersToRestore.TryGetValue(candidate, out bool original) ? original : candidate.enabled;
                    if (!wasEnabled) continue;
                    selected = candidate;
                    break;
                }
            }

            if (selected == null && main != null)
            {
                selected = main.gameObject.AddComponent<AudioListener>();
                ownedListener = selected;
                listenersToRestore[selected] = false;
            }
            else if (selected != null && !selected.enabled && !listenersToRestore.ContainsKey(selected))
            {
                listenersToRestore[selected] = false;
            }

            for (int i = 0; i < listeners.Length; i++)
            {
                AudioListener listener = listeners[i];
                if (listener == null || listener == selected || listener == ownedListener) continue;
                if (!listenersToRestore.ContainsKey(listener)) listenersToRestore.Add(listener, listener.enabled);
                if (listener.enabled) listener.enabled = false;
            }
            if (selected != null && !selected.enabled) selected.enabled = true;
        }

        private void PruneDestroyedObjects()
        {
            destroyedListeners.Clear();
            foreach (AudioListener listener in listenersToRestore.Keys)
                if (listener == null) destroyedListeners.Add(listener);
            for (int i = 0; i < destroyedListeners.Count; i++) listenersToRestore.Remove(destroyedListeners[i]);

            destroyedSources.Clear();
            foreach (AudioSource source in ownedSources)
                if (source == null) destroyedSources.Add(source);
            for (int i = 0; i < destroyedSources.Count; i++)
            {
                AudioSource source = destroyedSources[i];
                UnregisterWorldSource(source);
                createdSources.Remove(source);
            }
            destroyedSources.Clear();
            destroyedListeners.Clear();
        }

        private void RestoreAudioListeners(bool destroyOwned = true)
        {
            if (ownedListener != null)
            {
                ownedListener.enabled = false;
            }
            foreach (KeyValuePair<AudioListener, bool> item in listenersToRestore)
                if (item.Key != null && item.Key != ownedListener) item.Key.enabled = item.Value;
            listenersToRestore.Clear();
            if (destroyOwned && ownedListener != null)
            {
                SafeDestroy(ownedListener);
                ownedListener = null;
            }
            listenerCamera = null;
            nextListenerScanTime = 0f;
        }

        private void BuildRuntimeClips()
        {
            for (int i = 0; i < clips.Length; i++)
            {
                ClipId id = (ClipId)i;
                float seconds = id switch
                {
                    ClipId.NitroIgnite => .32f,
                    ClipId.NitroRelease => .23f,
                    ClipId.Ocean or ClipId.Wind or ClipId.Rain => 3.2f,
                    ClipId.Music => 16f,
                    ClipId.Thunder => 3.8f,
                    ClipId.Indicator => .066f,
                    ClipId.Horn => .48f,
                    ClipId.LightSwitch or ClipId.UiClick => .085f,
                    ClipId.Countdown => .22f,
                    ClipId.Go or ClipId.Checkpoint => .42f,
                    ClipId.Finish => 1.05f,
                    ClipId.Impact => .42f,
                    ClipId.HardLanding => .53f,
                    _ => 1f
                };
                clips[i] = CreateClip(id, seconds);
            }
        }

        private static AudioClip CreateClip(ClipId id, float seconds)
        {
            int count = Mathf.Max(64, Mathf.CeilToInt(SampleRate * seconds));
            var samples = new float[count];
            uint seed = 0x9E3779B9u ^ ((uint)id + 1u) * 0x85EBCA6Bu;
            float lowNoise = 0f;
            float midNoise = 0f;
            var engine = id switch
            {
                ClipId.EngineA => (48f, .28f, .20f, .09f, .065f, .028f, .018f),
                ClipId.EngineB => (59f, .19f, .17f, .07f, .14f, .038f, .040f),
                ClipId.EngineJeep => (45f, .27f, .22f, .14f, .058f, .060f, .019f),
                ClipId.EngineBuggy => (54f, .16f, .27f, .084f, .17f, .070f, .046f),
                ClipId.EngineMonster => (32f, .33f, .25f, .13f, .10f, .062f, .039f),
                _ => default
            };
            var (engineHz, fundamental, secondHarmonic, thirdHarmonic, fourthHarmonic, sixthHarmonic, ninthHarmonic) = engine;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float white = NextNoise(ref seed);
                lowNoise += (white - lowNoise) * .055f;
                midNoise += (white - midNoise) * .34f;
                float mid = midNoise - lowNoise;
                float high = white - midNoise;
                float value;
                switch (id)
                {
                    case ClipId.EngineA:
                    case ClipId.EngineB:
                    case ClipId.EngineJeep:
                    case ClipId.EngineBuggy:
                    case ClipId.EngineMonster:
                    {
                        float cycles = t * engineHz;
                        value = fundamental * Oscillate(cycles) + secondHarmonic * Oscillate(cycles * 2f + .03f)
                            + thirdHarmonic * Oscillate(cycles * 3f + .11f) + fourthHarmonic * Oscillate(cycles * 4f + .17f)
                            + sixthHarmonic * Oscillate(cycles * 6f + .21f) + ninthHarmonic * Oscillate(cycles * 9f + .19f);
                        break;
                    }
                    case ClipId.Nitro:
                        value = .25f * Oscillate(t * 93f) + .12f * Oscillate(t * 186f + .05f)
                            + .065f * Oscillate(t * 279f + .2f) + .032f * Oscillate(t * 465f);
                        break;
                    case ClipId.NitroIgnite:
                    {
                        float attack = Mathf.Clamp01(t / .008f);
                        float hit = Oscillate(77f * t + 1.1f * (1f - Mathf.Exp(-36f * t)));
                        value = attack * ((.37f * hit + .26f * mid) * Mathf.Exp(-14f * t)
                            + .11f * high * Mathf.Exp(-42f * t));
                        break;
                    }
                    case ClipId.NitroRelease:
                        value = Mathf.Clamp01(t / .008f) * (.19f * mid + .11f * Oscillate(62f * t))
                            * Mathf.Exp(-22f * t);
                        break;
                    case ClipId.Ocean:
                        value = lowNoise * .46f + mid * .036f;
                        break;
                    case ClipId.Wind:
                        value = lowNoise * .28f + mid * .050f;
                        break;
                    case ClipId.Rain:
                        value = mid * .19f + high * .095f;
                        break;
                    case ClipId.Thunder:
                    {
                        float attack = Mathf.Clamp01(t / .017f);
                        float rumble = .64f * Mathf.Exp(-1.42f * t)
                            + .36f * Mathf.Exp(-Mathf.Pow((t - .69f) / .33f, 2f));
                        value = attack * (lowNoise * 1.33f * rumble + mid * .23f * Mathf.Exp(-9f * t));
                        break;
                    }
                    case ClipId.Music:
                        value = SampleMusic(t, mid);
                        break;
                    case ClipId.Horn:
                    {
                        float envelope = Mathf.Clamp01(t / .018f) * Mathf.Clamp01((seconds - t) / .065f);
                        value = envelope * (.20f * Oscillate(t * 330f) + .16f * Oscillate(t * 415f)
                            + .045f * Oscillate(t * 660f) + .036f * Oscillate(t * 830f));
                        break;
                    }
                    case ClipId.Indicator:
                        value = Tone(t, .041f, 440f, .24f, .003f) + Tone(t, .019f, 730f, .095f, .003f);
                        break;
                    case ClipId.LightSwitch:
                        value = Tone(t, .053f, 310f, .13f, .003f) + Tone(t - .028f, .036f, 680f, .12f, .003f);
                        break;
                    case ClipId.UiClick:
                        value = Tone(t, .064f, 659.25f, .22f, .007f) + Tone(t, .023f, 1318.50f, .065f, .003f);
                        break;
                    case ClipId.Countdown:
                        value = Tone(t, .17f, 440f, .34f, .012f) + Tone(t, .086f, 880f, .12f, .012f);
                        break;
                    case ClipId.Go:
                        value = Tone(t, .26f, 659.25f, .29f, .014f) + Tone(t - .065f, .31f, 880f, .23f, .014f)
                            + Tone(t - .065f, .26f, 440f, .11f, .014f);
                        break;
                    case ClipId.Checkpoint:
                        value = Tone(t, .16f, 783.99f, .20f, .019f) + Tone(t - .083f, .23f, 987.77f, .16f, .019f);
                        break;
                    case ClipId.Finish:
                        value = Tone(t, .24f, 523.25f, .22f, .014f) + Tone(t - .13f, .22f, 659.25f, .21f, .014f)
                            + Tone(t - .26f, .44f, 783.99f, .24f, .018f) + Tone(t - .40f, .59f, 1046.50f, .18f, .024f)
                            + Tone(t - .40f, .58f, 261.63f, .17f, .026f);
                        break;
                    case ClipId.Impact:
                    {
                        float attack = Mathf.Clamp01(t / .004f);
                        float thud = Oscillate(75f * t + .95f * (1f - Mathf.Exp(-25f * t))) * .45f * Mathf.Exp(-23f * t);
                        float crunch = mid * .71f * Mathf.Exp(-29f * t) + high * .13f * Mathf.Exp(-60f * t);
                        value = attack * (thud + crunch + lowNoise * .42f * Mathf.Exp(-17f * t));
                        break;
                    }
                    case ClipId.HardLanding:
                    {
                        float attack = Mathf.Clamp01(t / .004f);
                        float thud = Oscillate(48f * t + .45f * (1f - Mathf.Exp(-20f * t))) * .52f * Mathf.Exp(-15f * t);
                        float suspension = Tone(t - .068f, .27f, 86f, .18f, .008f);
                        value = attack * (thud + suspension + lowNoise * .62f * Mathf.Exp(-13f * t));
                        break;
                    }
                    default:
                        value = 0f;
                        break;
                }
                samples[i] = Mathf.Clamp(value, -0.98f, 0.98f);
            }

            if (id is ClipId.Ocean or ClipId.Wind or ClipId.Rain)
                samples = MakeSeamlessLoop(samples, Mathf.RoundToInt(SampleRate * .18f));
            else if (!IsLoopedClip(id))
            {
                // Transients keep their original attack and silent tail. Never splice the
                // beginning into the end as a loop seam would do; release to exactly zero.
                int releaseSamples = Mathf.Min(count / 2, Mathf.RoundToInt(SampleRate * .008f));
                for (int i = 0; i < releaseSamples; i++)
                    samples[count - 1 - i] *= Mathf.SmoothStep(0f, 1f, i / (float)(releaseSamples - 1));
            }

            count = samples.Length;
            AudioClip clip = AudioClip.Create("Aurora Synth " + id, count, 1, SampleRate, false);
            clip.hideFlags = HideFlags.DontSave;
            clip.SetData(samples, 0);
            return clip;
        }

        private static float SampleMusic(float time, float midNoise)
        {
            // Eight bars at 120 BPM. Every voice releases before its next attack, including the loop boundary.
            int bar = (int)(time / 2f);
            int chord = bar % MusicChords.GetLength(0);
            float barTime = time - bar * 2f;
            int step = (int)(barTime * 4f);
            float stepTime = barTime - step * .25f;
            float beatTime = barTime % .5f;
            float bassHz = MusicChords[chord, 0];
            float leadHz = MusicChords[chord, MusicArpeggio[(bar < 4 ? 0 : 8) + step]];

            float bass = Tone(beatTime, .48f, bassHz, .18f, .021f) + Tone(beatTime, .28f, bassHz * 2f, .055f, .017f);
            float arp = Tone(stepTime, .22f, leadHz, .064f, .011f)
                + Tone(stepTime, .09f, leadHz * 2f, .022f, .009f);
            float kick = Mathf.Clamp01(beatTime / .006f) * Mathf.Clamp01((.24f - beatTime) / .025f)
                * .17f * Mathf.Exp(-23f * beatTime) * Oscillate(48f * beatTime + 2f * (1f - Mathf.Exp(-36f * beatTime)));
            float hat = Tone(stepTime, .063f, 3680f, .018f, .005f)
                + midNoise * .045f * Mathf.Clamp01(stepTime / .004f) * Mathf.Clamp01((.072f - stepTime) / .06f);
            return bass + arp + kick + hat;
        }

        private static float Oscillate(float cycles) => Mathf.Sin(cycles * (Mathf.PI * 2f));

        private static float Tone(float time, float duration, float frequency, float amplitude, float attack)
        {
            if (time < 0f || time >= duration) return 0f;
            float attackGain = time / Mathf.Max(.001f, attack);
            float releaseGain = (duration - time) / Mathf.Max(.001f, duration * .20f);
            float envelope = Mathf.Min(attackGain, releaseGain);
            return Oscillate(time * frequency) * amplitude * Mathf.Clamp01(envelope);
        }

        private static bool IsLoopedClip(ClipId id) => id is ClipId.EngineA or ClipId.EngineB or ClipId.EngineJeep or ClipId.EngineBuggy or ClipId.EngineMonster or
            ClipId.Nitro or ClipId.Ocean or ClipId.Wind or ClipId.Rain or ClipId.Music;

        private static float[] MakeSeamlessLoop(float[] samples, int crossfadeSamples)
        {
            if (samples == null || samples.Length < crossfadeSamples * 3 || crossfadeSamples < 2) return samples;

            // Overlap the original ending with the beginning, then remove both overlapped regions.
            // The crossfade becomes the loop tail and lands on the new first sample without a click.
            int keptLength = samples.Length - crossfadeSamples;
            var loop = new float[keptLength];
            int middleLength = samples.Length - crossfadeSamples * 2;
            Array.Copy(samples, crossfadeSamples, loop, 0, middleLength);

            int tailStart = samples.Length - crossfadeSamples;
            int loopTailStart = middleLength;
            for (int i = 0; i < crossfadeSamples; i++)
            {
                float blend = i / (float)(crossfadeSamples - 1);
                loop[loopTailStart + i] = Mathf.Lerp(samples[tailStart + i], samples[i], blend);
            }
            return loop;
        }

        private static float NextNoise(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) / 8388607.5f - 1f;
        }

        private void BuildSources()
        {
            oceanSource = CreateSource(gameObject, "Island Ocean", ClipId.Ocean, true, false, world: true, bus: AudioBus.Ambience);
            windSource = CreateSource(gameObject, "Island Breeze", ClipId.Wind, true, false, world: true, bus: AudioBus.Ambience);
            rainSource = CreateSource(gameObject, "Island Rain", ClipId.Rain, true, false, world: true, bus: AudioBus.Ambience);
            musicSource = CreateSource(gameObject, "Aurora Original Score", ClipId.Music, true, false, world: true, bus: AudioBus.Music);
            oceanSource.Play();
            windSource.Play();
            rainSource.Play();
            musicSource.Play();
            UpdatePauseState();

            for (int i = 0; i < effectsVoices.Length; i++)
            {
                effectsVoices[i] = CreatePooledVoice("World Effect Voice " + (i + 1), world: true);
                Prewarm(effectsVoices[i]);
            }
            for (int i = 0; i < uiVoices.Length; i++)
            {
                uiVoices[i] = CreatePooledVoice("UI Effect Voice " + (i + 1), world: false);
                uiVoices[i].ignoreListenerPause = true;
                Prewarm(uiVoices[i]);
            }
        }

        private AudioSource CreatePooledVoice(string sourceName, bool world)
        {
            // A cue may move only its own emitter, never the manager or another voice.
            var host = new GameObject(sourceName) { hideFlags = HideFlags.DontSave };
            host.transform.SetParent(transform, false);
            return CreateSource(host, sourceName, null, false, false, world);
        }

        private void Prewarm(AudioSource source)
        {
            source.clip = GetClip(ClipId.UiClick);
            source.volume = 0f;
            source.Play();
            source.Stop();
            source.clip = null;
        }

        private AudioSource CreateSource(GameObject host, string sourceName, ClipId? id, bool loop, bool spatial,
            bool world = false, AudioBus bus = AudioBus.Effects)
        {
            AudioSource source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = spatial ? 1f : 0f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 4f;
            source.maxDistance = 90f;
            source.priority = loop ? 160 : 64;
            if (id.HasValue) source.clip = GetClip(id.Value);
            ownedSources.Add(source);
            createdSources.Add(source);
            sourceBuses[source] = bus;
            sourceBaseGains[source] = 1f;
            if (world) worldSources.Add(source);
            return source;
        }

        private AudioClip GetClip(ClipId id) => clips[(int)id];

        public AudioClip GetMotorClip(int modelIndex) => GetClip(modelIndex switch
        {
            1 => ClipId.EngineB,
            2 => ClipId.EngineJeep,
            3 => ClipId.EngineBuggy,
            4 => ClipId.EngineMonster,
            _ => ClipId.EngineA
        });
        public AudioClip NitroClip => GetClip(ClipId.Nitro);
        public float EffectsGain => EffectsLevel;
        public float EngineGain => MasterLevel * Mathf.Clamp01(AuroraGameSettings.Instance != null ? AuroraGameSettings.Instance.EngineVolume : .95f);

        public void RegisterWorldSource(AudioSource source)
        {
            if (source == null) return;
            ownedSources.Add(source);
            if (!sourceBuses.ContainsKey(source)) sourceBuses.Add(source, AudioBus.Effects);
            if (!sourceBaseGains.ContainsKey(source)) sourceBaseGains.Add(source, 1f);
            worldSources.Add(source);
            source.ignoreListenerPause = false;
            UpdatePauseState();
            if (worldPaused) source.Pause();
        }

        public void UnregisterWorldSource(AudioSource source)
        {
            if (ReferenceEquals(source, null)) return;
            worldSources.Remove(source);
            ownedSources.Remove(source);
            sourceBuses.Remove(source);
            sourceBaseGains.Remove(source);
        }

        public void SetEngineSourceGain(AudioSource source, float gain) => SetSourceGain(source, gain, AudioBus.Engine);
        public void SetEffectsSourceGain(AudioSource source, float gain) => SetSourceGain(source, gain, AudioBus.Effects);

        private void SetSourceGain(AudioSource source, float gain, AudioBus bus)
        {
            if (source == null) return;
            ownedSources.Add(source);
            sourceBuses[source] = bus;
            sourceBaseGains[source] = Mathf.Clamp01(gain);
            source.volume = sourceBaseGains[source] * GetBusLevel(bus);
        }

        public void PrepareVehicleSource(AudioSource source)
        {
            RegisterWorldSource(source);
            if (source != null && !worldPaused && !source.isPlaying) source.Play();
        }

        public void RegisterVehicleSource(AudioSource source)
        {
            RegisterWorldSource(source);
        }

        public void UnregisterVehicleSource(AudioSource source)
        {
            UnregisterWorldSource(source);
        }

        public static bool IsManagedSource(AudioSource source) => instance != null && source != null && instance.ownedSources.Contains(source);

        public void PlayRaceCountdown(int number)
        {
            if (number > 0) PlayOneShot(ClipId.Countdown, volume: .84f, pitch: 1f + Mathf.Clamp(number - 1, 0, 2) * .06f, world: true);
        }

        public void PlayRaceGo() => PlayOneShot(ClipId.Go, volume: .95f, world: true);
        public void PlayCheckpoint() => PlayOneShot(ClipId.Checkpoint, volume: .62f, world: true);
        public void PlayFinish() => PlayOneShot(ClipId.Finish, volume: .9f, world: true);
        public static void PlayUiClickIfAvailable()
        {
            if (instance != null) instance.PlayOneShot(ClipId.UiClick, volume: .55f, pitch: UnityEngine.Random.Range(.94f, 1.06f));
        }

        public void PlayUiClick() => PlayOneShot(ClipId.UiClick, volume: .55f, pitch: UnityEngine.Random.Range(.94f, 1.06f));

        public void PlayThunder(Vector3 position)
        {
            PlayOneShot(ClipId.Thunder, position, spatial: true, volume: .72f, pitch: UnityEngine.Random.Range(.90f, 1.05f), world: true);
        }

        public void PlayIndicator(Vector3 position) => PlayOneShot(ClipId.Indicator, position, spatial: true, volume: .42f, world: true);
        public void PlayLightSwitch(Vector3 position) => PlayOneShot(ClipId.LightSwitch, position, spatial: true, volume: .48f, world: true);
        public void PlayHorn(Vector3 position) => PlayOneShot(ClipId.Horn, position, spatial: true, volume: .72f, world: true);
        public void PlayNitroIgnite(Vector3 position) => PlayOneShot(ClipId.NitroIgnite, position, spatial: true, volume: .57f, world: true);
        public void PlayNitroRelease(Vector3 position) => PlayOneShot(ClipId.NitroRelease, position, spatial: true, volume: .41f, world: true);

        public void PlayImpact(Vector3 position, float severity)
        {
            severity = Mathf.Clamp01(severity);
            if (severity <= 0f) return;
            PlayOneShot(ClipId.Impact, position, spatial: true, volume: Mathf.Lerp(.28f, .88f, severity),
                pitch: Mathf.Lerp(1.12f, .82f, severity), world: true);
        }

        public void PlayHardLanding(Vector3 position, float severity)
        {
            severity = Mathf.Clamp01(severity);
            if (severity <= 0f) return;
            PlayOneShot(ClipId.HardLanding, position, spatial: true, volume: Mathf.Lerp(.34f, .82f, severity),
                pitch: Mathf.Lerp(1.08f, .80f, severity), world: true);
        }

        private void PlayOneShot(ClipId id, Vector3 position = default, bool spatial = false, float volume = 1f, float pitch = 1f, bool world = false)
        {
            if (!initialized || !isActiveAndEnabled || shuttingDown) return;
            if (world)
            {
                UpdatePauseState();
                if (worldPaused) return;
            }
            AudioSource[] pool = world ? effectsVoices : uiVoices;
            if (pool.Length == 0) return;
            AudioSource source = world ? effectsVoices[effectsCursor++ % effectsVoices.Length] : uiVoices[uiCursor++ % uiVoices.Length];
            if (source == null) return;
            source.Stop();
            source.clip = GetClip(id);
            source.loop = false;
            source.spatialBlend = spatial ? 1f : 0f;
            source.transform.position = position;
            source.pitch = pitch;
            SetSourceGain(source, volume, AudioBus.Effects);
            if (!world) source.ignoreListenerPause = true;
            source.Play();
        }

        private float MasterLevel => Mathf.Clamp01(AuroraGameSettings.Instance != null ? AuroraGameSettings.Instance.MasterVolume : .85f);
        private float EffectsLevel => MasterLevel * Mathf.Clamp01(AuroraGameSettings.Instance != null ? AuroraGameSettings.Instance.EffectsVolume : .85f);
        private float GetBusLevel(AudioBus bus)
        {
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            float category = bus switch
            {
                AudioBus.Engine => settings != null ? settings.EngineVolume : .95f,
                AudioBus.Ambience => settings != null ? settings.AmbienceVolume : .65f,
                AudioBus.Music => settings != null ? settings.MusicVolume : .55f,
                _ => settings != null ? settings.EffectsVolume : .80f
            };
            return MasterLevel * Mathf.Clamp01(category);
        }

        private void ApplyVolumes()
        {
            foreach (KeyValuePair<AudioSource, float> item in sourceBaseGains)
            {
                AudioSource source = item.Key;
                if (source != null && sourceBuses.TryGetValue(source, out AudioBus bus))
                    source.volume = item.Value * GetBusLevel(bus);
            }
            if (musicSource != null) SetSourceGain(musicSource, ambienceMusic, AudioBus.Music);
            if (oceanSource != null) SetSourceGain(oceanSource, ambienceOcean, AudioBus.Ambience);
            if (windSource != null) SetSourceGain(windSource, ambienceWind, AudioBus.Ambience);
            if (rainSource != null) SetSourceGain(rainSource, ambienceRain, AudioBus.Ambience);
        }

        private void UpdateIslandAmbience(float deltaTime)
        {
            AuroraEnvironmentController environment = AuroraEnvironmentController.Current;
            AuroraGameSettings settings = AuroraGameSettings.Instance;
            bool inIsland = environment != null;
            AuroraGameSettings.WeatherMode weather = settings != null ? settings.Weather : AuroraGameSettings.WeatherMode.Clear;
            bool rain = inIsland && (weather == AuroraGameSettings.WeatherMode.Rain || weather == AuroraGameSettings.WeatherMode.Storm);

            ambienceOcean = Mathf.MoveTowards(ambienceOcean, inIsland ? (rain ? .055f : .10f) : 0f, Mathf.Max(0f, deltaTime) * .28f);
            ambienceWind = Mathf.MoveTowards(ambienceWind, inIsland ? (weather == AuroraGameSettings.WeatherMode.Storm ? .30f : .17f) : 0f, Mathf.Max(0f, deltaTime) * .35f);
            ambienceRain = Mathf.MoveTowards(ambienceRain, rain ? (weather == AuroraGameSettings.WeatherMode.Storm ? .38f : .24f) : 0f, Mathf.Max(0f, deltaTime) * .42f);
        }

        private void Cleanup()
        {
            if (!initialized && clips[0] == null && listenersToRestore.Count == 0) return;
            initialized = false;
            worldPaused = true;
            RestoreAudioListeners();
            foreach (AudioSource source in ownedSources)
            {
                if (source == null) continue;
                source.Stop();
                if (!createdSources.Contains(source)) continue;
                if (source.gameObject == gameObject) SafeDestroy(source);
                else SafeDestroy(source.gameObject);
            }
            ownedSources.Clear();
            createdSources.Clear();
            worldSources.Clear();
            sourceBuses.Clear();
            sourceBaseGains.Clear();
            musicSource = null;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] != null) SafeDestroy(clips[i]);
                clips[i] = null;
            }
        }

        private static void SafeDestroy(UnityEngine.Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }

    /// <summary>3D motor and Nitro audio plus impact and landing cues for the active vehicle.</summary>
    [DisallowMultipleComponent]
    public sealed class AuroraVehicleAudio : MonoBehaviour
    {
        private const float ContactAudioSettleSeconds = .65f;
        private const float ContactSoundCooldown = .32f;
        private const float MinimumLandingAirTime = .18f;
        private const float MinimumLandingDescentSpeed = 4.5f;
        private const float MinimumImpactSpeed = 3f;
        private const float MinimumImpactImpulseSpeed = .6f;

        private RoadsterIslandDrive vehicle;
        private Rigidbody body;
        private AuroraAudioSystem audioSystem;
        private AudioSource motor;
        private AudioSource boost;
        private bool lastNitro;
        private bool lastLeftBlink;
        private bool lastRightBlink;
        private float motorLevel;
        private float boostLevel;
        private int lastModel = -1;
        private float contactAudioSuppressedUntil;
        private float nextContactSoundTime;
        private bool contactHistoryReady;
        private bool wasGrounded;
        private bool landingArmed;
        private float airborneSeconds;
        private float peakDescentSpeed;

        private void Awake()
        {
            vehicle = GetComponent<RoadsterIslandDrive>();
            body = GetComponent<Rigidbody>();
            ResetContactAudio();
            AuroraAudioSystem audio = AuroraAudioSystem.Ensure();
            if (audio == null) return;
            BindAudioSources(audio);
        }

        private void BindAudioSources(AuroraAudioSystem audio)
        {
            audioSystem = audio;
            if (motor == null) motor = CreateVehicleSource("Vehicle Engine");
            if (boost == null) boost = CreateVehicleSource("Vehicle Nitro");
            motor.Stop();
            boost.Stop();
            lastModel = vehicle != null ? vehicle.VehicleModelIndex : 0;
            motor.clip = audio.GetMotorClip(lastModel);
            boost.clip = audio.NitroClip;
            motor.loop = boost.loop = true;
            motorLevel = boostLevel = 0f;
            audio.SetEngineSourceGain(motor, motorLevel);
            audio.SetEffectsSourceGain(boost, boostLevel);
            audio.PrepareVehicleSource(motor);
            audio.PrepareVehicleSource(boost);
        }

        internal void ResetContactAudio()
        {
            contactHistoryReady = false;
            wasGrounded = false;
            landingArmed = false;
            airborneSeconds = 0f;
            peakDescentSpeed = 0f;
            contactAudioSuppressedUntil = Time.time + ContactAudioSettleSeconds;
            nextContactSoundTime = contactAudioSuppressedUntil;
        }

        private bool CanPlayContactAudio => vehicle != null && vehicle.isActiveAndEnabled && !vehicle.IsShowcaseParked &&
            body != null && !body.isKinematic && !AuroraSettingsOverlay.IsOpen && Time.timeScale > 0f;

        // Called from the driver's existing wheel-contact sample, once per physics step.
        // Render-frame timing cannot miss a brief airborne interval or count it twice.
        internal void UpdateGroundContact(int groundedWheelCount, Vector3 velocity, float deltaTime)
        {
            if (!CanPlayContactAudio || Time.time < contactAudioSuppressedUntil)
            {
                contactHistoryReady = false;
                landingArmed = false;
                airborneSeconds = peakDescentSpeed = 0f;
                return;
            }

            bool grounded = groundedWheelCount > 0;
            if (!contactHistoryReady)
            {
                contactHistoryReady = true;
                wasGrounded = grounded;
                landingArmed = grounded;
                return;
            }

            if (!grounded && landingArmed)
            {
                airborneSeconds += Mathf.Max(0f, deltaTime);
                peakDescentSpeed = Mathf.Max(peakDescentSpeed, -velocity.y);
            }
            else if (grounded)
            {
                if (!wasGrounded && landingArmed && airborneSeconds >= MinimumLandingAirTime &&
                    peakDescentSpeed >= MinimumLandingDescentSpeed && Time.time >= nextContactSoundTime)
                {
                    AuroraAudioSystem audio = AuroraAudioSystem.Current;
                    if (audio != null)
                    {
                        audio.PlayHardLanding(transform.position, Mathf.InverseLerp(3.5f, 14f, peakDescentSpeed));
                        nextContactSoundTime = Time.time + ContactSoundCooldown;
                    }
                }
                landingArmed = true;
                airborneSeconds = peakDescentSpeed = 0f;
            }
            wasGrounded = grounded;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!CanPlayContactAudio || collision == null || collision.contactCount == 0 ||
                Time.time < contactAudioSuppressedUntil || Time.time < nextContactSoundTime) return;

            // Use actual body contacts, not total vehicle speed: tangential scrapes and
            // small suspension impulses must not sound like a high-energy collision.
            float impulseSpeed = collision.impulse.magnitude / Mathf.Max(1f, body.mass);
            if (impulseSpeed < MinimumImpactImpulseSpeed) return;
            float normalImpactSpeed = 0f;
            Vector3 impactPosition = transform.position;
            for (int i = 0; i < collision.contactCount; i++)
            {
                ContactPoint contact = collision.GetContact(i);
                if (contact.thisCollider is WheelCollider) continue;
                float speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal));
                if (speed <= normalImpactSpeed) continue;
                normalImpactSpeed = speed;
                impactPosition = contact.point;
            }
            if (normalImpactSpeed < MinimumImpactSpeed) return;
            AuroraAudioSystem audio = AuroraAudioSystem.Current;
            if (audio == null) return;
            audio.PlayImpact(impactPosition, Mathf.InverseLerp(2f, 18f, Mathf.Max(normalImpactSpeed, impulseSpeed)));
            nextContactSoundTime = Time.time + ContactSoundCooldown;
        }

        private AudioSource CreateVehicleSource(string sourceName)
        {
            var sourceObject = new GameObject(sourceName);
            sourceObject.hideFlags = HideFlags.DontSave;
            sourceObject.transform.SetParent(transform, false);
            AudioSource source = sourceObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 2.5f;
            source.maxDistance = 105f;
            source.priority = 120;
            return source;
        }

        private void Update()
        {
            if (vehicle == null || body == null) return;
            // Teardown is intentional: only bootstrap/Ensure may create a service.
            AuroraAudioSystem audio = AuroraAudioSystem.Current;
            if (audio == null || !audio.isActiveAndEnabled) return;
            if (audioSystem != audio || motor == null || boost == null) BindAudioSources(audio);
            if (audio.WorldAudioPaused || Time.timeScale <= 0f) return;
            int model = vehicle.VehicleModelIndex;
            if (model != lastModel)
            {
                motor.Stop();
                motor.clip = audio.GetMotorClip(model);
                lastModel = model;
            }
            if (!motor.isPlaying) motor.Play();
            if (!boost.isPlaying) boost.Play();

            bool driving = vehicle.isActiveAndEnabled && !vehicle.IsShowcaseParked && !body.isKinematic;
            float speed01 = driving ? Mathf.Clamp01(vehicle.SpeedKmh / Mathf.Max(1f, vehicle.ModelTopSpeedKmh)) : 0f;
            float throttle = driving && !vehicle.Braking ? Mathf.Clamp01(Mathf.Abs(vehicle.ThrottleInput)) : 0f;
            bool nitroActive = driving && vehicle.NitroActive;
            if (nitroActive && !lastNitro) audio.PlayNitroIgnite(transform.position);
            else if (driving && !nitroActive && lastNitro) audio.PlayNitroRelease(transform.position);
            lastNitro = nitroActive;

            float targetMotor = driving ? .082f + throttle * .12f + speed01 * .034f : 0f;
            float targetBoost = nitroActive ? .16f : 0f;
            float dt = Mathf.Max(0f, Time.unscaledDeltaTime);
            motorLevel = Mathf.MoveTowards(motorLevel, targetMotor, dt * 1.2f);
            boostLevel = Mathf.MoveTowards(boostLevel, targetBoost, dt * 1.6f);

            float motorPitch = Mathf.Lerp(.81f, 1.85f, speed01) + throttle * .15f;
            motor.pitch = Mathf.MoveTowards(motor.pitch, motorPitch, dt * 2.2f);
            boost.pitch = Mathf.Lerp(.94f, 1.14f, speed01);

            audio.SetEngineSourceGain(motor, motorLevel);
            audio.SetEffectsSourceGain(boost, boostLevel);

            bool left = driving && vehicle.LeftSignalLit;
            bool right = driving && vehicle.RightSignalLit;
            if ((left && !lastLeftBlink) || (right && !lastRightBlink)) audio.PlayIndicator(transform.position);
            lastLeftBlink = left;
            lastRightBlink = right;
        }

        private void OnDisable()
        {
            if (motor != null) motor.Stop();
            if (boost != null) boost.Stop();
            ResetContactAudio();
        }

        private void OnDestroy()
        {
            AuroraAudioSystem audio = AuroraAudioSystem.Current;
            Unregister(motor, audio);
            Unregister(boost, audio);
        }

        private static void Unregister(AudioSource source, AuroraAudioSystem audio)
        {
            if (audio != null) audio.UnregisterVehicleSource(source);
            if (source == null) return;
            Destroy(source.gameObject);
        }
    }
}
