using UnityEngine;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// Sizes the particle systems of a Waterfall prefab instance to its fall:
    /// mist clouds rising and drifting from the pool, white-water splash at the
    /// impact, a light spray along the lip. The root sits at the impact point on
    /// the water surface, +Z pointing away from the cliff.
    /// </summary>
    public static class WaterfallParticles
    {
        /// <param name="width">width of the falling water at the bottom (m)</param>
        /// <param name="drop">height of the fall (m)</param>
        /// <param name="lipLocal">lip centre in the root's local space</param>
        public static void Configure(Transform root, float width, float drop, Vector3 lipLocal, bool big = false)
        {
            float power = Mathf.Clamp01((width * drop) / 1200f); // 0 thin ribbon .. 1 big fall
            ConfigureMist(Find(root, WaterfallAssets.MistChild), width, big ? Mathf.Max(power, 0.8f) : power);
            ConfigurePlume(Find(root, WaterfallAssets.PlumeChild), width, big);
            ConfigureSplash(Find(root, WaterfallAssets.SplashChild), width, power);
            ConfigureLip(Find(root, WaterfallAssets.LipSprayChild), width, lipLocal);

            Transform foam = root.Find(WaterfallAssets.PoolFoamChild);
            if (foam != null)
            {
                float d = Mathf.Clamp(width * 1.6f + 6f, 8f, 40f);
                foam.localPosition = new Vector3(0f, 0.04f, d * 0.2f);
                foam.localScale = new Vector3(d, d, 1f);
            }
            Transform roar = root.Find(WaterfallAssets.RoarChild);
            if (roar != null) roar.localPosition = new Vector3(0f, Mathf.Min(drop * 0.25f, 12f), 0f);
        }

        static ParticleSystem Find(Transform root, string child)
        {
            Transform t = root.Find(child);
            return t != null ? t.GetComponent<ParticleSystem>() : null;
        }

        /// <summary>
        /// Low, wide, turbulent cloud rolling out over the pool from the impact (local:
        /// lives ~20-30 m at most), drifting up slowly. Many faint particles, not one blob.
        /// </summary>
        static void ConfigureMist(ParticleSystem ps, float width, float power)
        {
            if (ps == null) return;
            ps.transform.localPosition = new Vector3(0f, 0.6f, 2f);
            ps.transform.localRotation = Quaternion.identity;

            var main = ps.main;
            main.duration = 8f;
            main.loop = true;
            main.prewarm = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5f, 9f);
            main.startSpeed = 0f;
            float size = Mathf.Lerp(3f, 10f, power);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size * 1.3f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, Mathf.Lerp(0.07f, 0.11f, power)),
                                                                  new Color(0.92f, 0.95f, 0.96f, Mathf.Lerp(0.13f, 0.2f, power)));
            main.maxParticles = Mathf.RoundToInt(Mathf.Lerp(50f, 320f, power));
            main.gravityModifier = 0f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = Mathf.Lerp(7f, 45f, power);

            // a flat band along the foot of the fall
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(Mathf.Max(2f, width * 2f), 1.2f, Mathf.Max(2f, width * 0.4f));
            shape.rotation = Vector3.zero;

            // rolls outwards over the water and spreads sideways, rises slowly
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            float out_ = Mathf.Lerp(1.5f, 4f, power);
            vel.x = new ParticleSystem.MinMaxCurve(-out_ * 0.9f, out_ * 0.9f);
            vel.y = new ParticleSystem.MinMaxCurve(0.15f, Mathf.Lerp(0.6f, 1.2f, power));
            vel.z = new ParticleSystem.MinMaxCurve(out_ * 0.5f, out_ * 1.3f);
            vel.speedModifier = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1.4f), new Keyframe(1f, 0.3f)));

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = new ParticleSystem.MinMaxCurve(Mathf.Lerp(0.8f, 1.6f, power));
            noise.frequency = 0.35f;
            noise.scrollSpeed = 0.4f;
            noise.octaveCount = 2;
            noise.quality = ParticleSystemNoiseQuality.Medium;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Fade(0.15f, 0.45f);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(1f, 2.2f)));

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
        }

        /// <summary>
        /// Big falls only: the far read of the spray: a wide, low cloud rolling over the pool plus
        /// a slow column above the impact (huge, faint particles; the near mist is culled past
        /// 150 m, and the plume material fades out within 200 m of the camera).
        /// </summary>
        static void ConfigurePlume(ParticleSystem ps, float width, bool big)
        {
            if (ps != null) ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = WaterfallAssets.PlumeMaterial;
            if (ps == null) return;
            ps.gameObject.SetActive(big);
            if (!big) return;
            ps.transform.localPosition = new Vector3(0f, 2f, 1f);
            ps.transform.localRotation = Quaternion.identity;

            var main = ps.main;
            main.duration = 10f;
            main.loop = true;
            main.prewarm = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 12f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(width * 0.6f, width * 1.1f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, 0.12f), new Color(0.95f, 0.97f, 0.98f, 0.24f));
            main.maxParticles = 70;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 6f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(width * 1.6f, 2f, width * 0.5f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(-2f, 2f);
            vel.y = new ParticleSystem.MinMaxCurve(0.3f, 6f); // low ones spread over the pool
            vel.z = new ParticleSystem.MinMaxCurve(0.5f, 2.5f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.8f;
            noise.frequency = 0.08f;
            noise.quality = ParticleSystemNoiseQuality.Low;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Fade(0.2f, 0.5f);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 1.8f)));

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.1f, 0.1f);
        }

        static void ConfigureSplash(ParticleSystem ps, float width, float power)
        {
            if (ps == null) return;
            ps.transform.localPosition = new Vector3(0f, 0.1f, 0f);
            ps.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // cone up

            var main = ps.main;
            main.duration = 4f;
            main.loop = true;
            main.prewarm = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(Mathf.Lerp(2f, 5f, power), Mathf.Lerp(5f, 11f, power));
            float size = Mathf.Lerp(0.8f, 2.6f, power);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.4f, size * 1.4f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, 0.35f), new Color(1f, 1f, 1f, 0.65f));
            main.gravityModifier = 0.9f;
            main.maxParticles = Mathf.RoundToInt(Mathf.Lerp(40f, 160f, power));

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = Mathf.Lerp(14f, 50f, power);
            // irregular bursts of white water
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Lerp(4f, 18f, power), (short)Mathf.Lerp(10f, 40f, power), 3, 0.7f) });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 40f;
            shape.radius = Mathf.Max(0.6f, width * 0.45f);
            shape.radiusThickness = 1f;
            shape.randomDirectionAmount = 0.25f;
            shape.rotation = Vector3.zero;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Fade(0.05f, 0.5f);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 1.8f)));

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
        }

        static void ConfigureLip(ParticleSystem ps, float width, Vector3 lipLocal)
        {
            if (ps == null) return;
            ps.transform.localPosition = lipLocal + new Vector3(0f, 0.2f, 0.6f);
            ps.transform.localRotation = Quaternion.Euler(25f, 0f, 0f); // outwards and a little down

            var main = ps.main;
            main.duration = 4f;
            main.loop = true;
            main.prewarm = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.3f, 1.1f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, 0.2f), new Color(1f, 1f, 1f, 0.45f));
            main.gravityModifier = 0.6f;
            main.maxParticles = Mathf.RoundToInt(Mathf.Clamp(width * 6f, 15f, 80f));

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = Mathf.Clamp(width * 2.5f, 4f, 40f);

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(Mathf.Max(0.5f, width * 0.8f), 0.3f, 0.3f);
            shape.rotation = Vector3.zero;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Fade(0.1f, 0.5f);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 1.6f)));
        }

        /// <summary>Alpha 0 -> 1 -> 0 (fadeIn, fadeOutStart as fractions of the lifetime).</summary>
        public static ParticleSystem.MinMaxGradient Fade(float fadeIn, float fadeOutStart)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, fadeIn),
                              new GradientAlphaKey(1f, fadeOutStart), new GradientAlphaKey(0f, 1f) });
            return new ParticleSystem.MinMaxGradient(g);
        }
    }
}
