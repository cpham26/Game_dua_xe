using UnityEngine;
using UnityEngine.Rendering;

namespace TeslaRoadster.UI
{
    /// <summary>Two bounded particle pools; footsteps never allocate a new object per impact.</summary>
    internal sealed class AuroraFootstepEffects
    {
        private readonly Transform owner;
        private ParticleSystem dust, splash;
        private Material material;
        private int sequence;

        internal AuroraFootstepEffects(Transform owner) => this.owner = owner;

        internal void Emit(Vector3 position, Vector3 normal, bool looseGround, float wetness, bool heavy)
        {
            if (owner == null || (AuroraGameSettings.HasInstance && !AuroraGameSettings.Instance.FootstepEffects)) return;
            bool wet = wetness > .18f;
            if (!wet && !looseGround) return;
            if (material == null)
            {
                Shader shader = Resources.Load<Shader>("Shaders/AuroraFootstepParticle");
                if (shader == null || !shader.isSupported) return;
                material = new Material(shader) { name = "Aurora Footstep Particles", hideFlags = HideFlags.DontSave };
            }
            if (wet && splash == null) splash = Create("Aurora foot splashes", true);
            if (!wet && dust == null) dust = Create("Aurora foot dust", false);
            ParticleSystem particles = wet ? splash : dust;
            if (!particles.isPlaying) particles.Play();
            int count = wet ? (heavy ? 15 : 8) : (heavy ? 8 : 4);
            for (int i = 0; i < count; i++)
            {
                float seed = ++sequence * 2.399963f;
                float fraction = Mathf.Repeat(sequence * .618034f, 1f);
                Vector3 radial = Vector3.ProjectOnPlane(new Vector3(Mathf.Cos(seed), 0f, Mathf.Sin(seed)), normal).normalized;
                var particle = new ParticleSystem.EmitParams
                {
                    position = position + normal * .025f + radial * (.025f + fraction * .06f),
                    velocity = radial * (wet ? .35f + fraction * .8f : .10f + fraction * .30f) * (heavy ? 1.35f : 1f)
                        + normal * (wet ? .65f + fraction * 1.25f : .12f + fraction * .24f),
                    startLifetime = wet ? .18f + fraction * .22f : .38f + fraction * .38f,
                    startSize = wet ? .016f + fraction * .028f : .10f + fraction * .14f,
                    startColor = wet ? new Color(.69f, .80f, .88f, .40f) : new Color(.55f, .45f, .32f, .20f * (1f - wetness)),
                    rotation = fraction * 360f,
                    randomSeed = (uint)sequence + 1u
                };
                particles.Emit(particle, 1);
            }
        }

        private ParticleSystem Create(string name, bool water)
        {
            var root = new GameObject(name) { hideFlags = HideFlags.DontSave };
            root.transform.SetParent(owner, false);
            var particles = root.AddComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = 96;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = water ? .65f : .015f;
            main.cullingMode = ParticleSystemCullingMode.Automatic;
            var emission = particles.emission;
            emission.enabled = false;
            var shape = particles.shape;
            shape.enabled = false;
            var color = particles.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .08f), new GradientAlphaKey(0f, 1f) });
            color.color = gradient;
            var size = particles.sizeOverLifetime;
            size.enabled = !water;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, .5f, 1f, 1.7f));
            var renderer = particles.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.maxParticleSize = .035f;
            particles.Play();
            return particles;
        }

        internal void Clear()
        {
            if (dust != null) dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (splash != null) splash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        internal void Dispose()
        {
            Clear();
            if (dust != null) Object.Destroy(dust.gameObject);
            if (splash != null) Object.Destroy(splash.gameObject);
            if (material != null) Object.Destroy(material);
            dust = splash = null;
            material = null;
        }
    }
}
