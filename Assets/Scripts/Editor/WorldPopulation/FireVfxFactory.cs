using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Fire shared by every fire prop (village campfire, hamlet cook tripod, player torch):
    /// flames / smoke / embers particle systems, a warm point light and a crackle AudioSource
    /// slot. One <see cref="Style"/> per prop scales the same recipe. Runtime behaviour lives in
    /// FireFx / Campfire / HandTorch.
    /// Flames use the hand-painted flipbooks of Unity's Particle Pack (MediumFlame01 10x10,
    /// TinyFlame 11x11) through local copies of its materials with a tamed emission (no bloom
    /// blow-out); the smoke uses its lit smoke (Particles/Lit, lit by the fire and the sky).
    /// Without the pack, falls back to the procedural soft dot.
    /// </summary>
    public static class FireVfxFactory
    {
        // The materials were first made for the campfire: kept there so existing prefabs keep their references.
        const string MaterialFolder = "Assets/Prefabs/World/Campfire";
        const string ParticleShader = "Universal Render Pipeline/Particles/Unlit";
        const string LitShader = "Universal Render Pipeline/Lit";

        // Particle Pack sources (copied into MaterialFolder, so a pack trim only drops the textures they use).
        const string PackFire = "Assets/UnityTechnologies/ParticlePack/EffectExamples/Fire & Explosion Effects/Materials/";
        const string PackSmoke = "Assets/UnityTechnologies/ParticlePack/EffectExamples/Smoke & Steam Effects/Materials/";
        /// <summary>Scales the pack's HDR flame emission: only the flame cores reach the bloom threshold.</summary>
        const float FlameEmissionScale = 0.45f;

        public enum FlameSheet { Medium, Tiny }

        struct SheetInfo
        {
            public string Source, Copy;
            public int Tiles;
            public SheetInfo(string source, string copy, int tiles) { Source = source; Copy = copy; Tiles = tiles; }
        }

        static SheetInfo Sheet(FlameSheet sheet) => sheet == FlameSheet.Tiny
            ? new SheetInfo(PackFire + "TinyFlame.mat", "Fire_FlameSheet_Tiny", 11)
            : new SheetInfo(PackFire + "MediumFlame01.mat", "Fire_FlameSheet_Medium", 10);

        public struct Style
        {
            /// <summary>Size of the fire (1 = campfire, ~0.3 = torch head).</summary>
            public float Scale;
            /// <summary>Multiplier on the emission rates.</summary>
            public float Rate;
            /// <summary>Multiplier on the smoke lifetime (short plume for a torch).</summary>
            public float SmokeLifetime;
            /// <summary>
            /// Extra world-space upward speed (m/s). A held torch tilts: its cone
            /// barely pushes and this makes flames and smoke rise straight up anyway.
            /// </summary>
            public float WorldRise;
            /// <summary>Flipbook used for the flames (Tiny for a torch head).</summary>
            public FlameSheet Sheet;
            /// <summary>
            /// Flames simulated in the emitter's space, short-lived and dense: one tongue
            /// stuck to a moving head. In world space a swung torch (first-person view
            /// follows the camera) left a trail of separate flipbook cards (BUG-20261215-212942).
            /// </summary>
            public bool LocalFlames;

            public static Style Campfire => new Style { Scale = 1f, Rate = 1f, SmokeLifetime = 1f, WorldRise = 0f, Sheet = FlameSheet.Medium };
            public static Style Torch => new Style { Scale = 0.32f, Rate = 0.7f, SmokeLifetime = 0.4f, WorldRise = 0.45f, Sheet = FlameSheet.Tiny, LocalFlames = true };
        }

        public struct Fire
        {
            public ParticleSystem Flames, Smoke, Embers;
        }

        /// <summary>Flames, smoke and embers under <paramref name="parent"/>, base of the fire at <paramref name="origin"/>.</summary>
        public static Fire Build(Transform parent, Vector3 origin, Style style)
        {
            Texture2D soft = SoftParticleTexture();
            Material emberMat = ParticleMaterial("Campfire_Flame", soft, true);
            SheetInfo sheet = Sheet(style.Sheet);
            Material flameSheet = PackCopy(sheet.Source, sheet.Copy, FlameEmissionScale);
            Material smokeLit = PackCopy(PackSmoke + "SmokeLight.mat", "Fire_SmokeLit", 1f);
            return new Fire
            {
                Flames = flameSheet != null ? SheetFlames(parent, origin, flameSheet, sheet.Tiles, style) : Flames(parent, origin, emberMat, style),
                Smoke = Smoke(parent, origin, smokeLit != null ? smokeLit : ParticleMaterial("Campfire_Smoke", soft, false), smokeLit != null, style),
                Embers = Embers(parent, origin, emberMat, style),
            };
        }

        public static Light FireLight(Transform parent, Vector3 position, float range, float intensity)
        {
            GameObject go = Adopt(new GameObject("FireLight"), parent);
            go.transform.localPosition = position;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.55f, 0.22f);
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
            return light;
        }

        /// <summary>Looping 3D AudioSource with no clip: drop a crackle loop in it.</summary>
        public static AudioSource Crackle(Transform parent, Vector3 position, float maxDistance, float volume)
        {
            GameObject go = Adopt(new GameObject("Crackle"), parent);
            go.transform.localPosition = position;
            var audio = go.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.loop = true;
            audio.spatialBlend = 1f;
            audio.rolloffMode = AudioRolloffMode.Linear;
            audio.minDistance = Mathf.Min(2f, maxDistance * 0.2f);
            audio.maxDistance = maxDistance;
            audio.volume = volume;
            return audio;
        }

        /// <summary>New objects appear in the active scene: move them next to their parent first.</summary>
        public static GameObject Adopt(GameObject go, Transform parent)
        {
            if (go.scene != parent.gameObject.scene) SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
            go.transform.SetParent(parent, false);
            return go;
        }

        public static Material LitMaterial(string folder, string name, Color color, float smoothness = 0.1f)
        {
            Material m = LoadOrNewMaterial(folder, name, LitShader);
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(m);
            return m;
        }

        // ------------------------------------------------------------------ particle systems

        static ParticleSystem NewSystem(Transform parent, string name, Material mat, Vector3 position)
        {
            GameObject go = Adopt(new GameObject(name), parent);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // cone emits along +Y
            var ps = go.AddComponent<ParticleSystem>();
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        static void Rise(ParticleSystem ps, float min, float max, float driftX, float driftZ)
        {
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(0f, driftX);
            velocity.y = new ParticleSystem.MinMaxCurve(min, max);
            velocity.z = new ParticleSystem.MinMaxCurve(0f, driftZ);
        }

        static ParticleSystem Flames(Transform parent, Vector3 origin, Material mat, Style st)
        {
            float s = st.Scale;
            ParticleSystem ps = NewSystem(parent, "Flames", mat, origin + new Vector3(0f, 0.15f * s, 0f));
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f * s, 1.3f * s);
            main.startSize = new ParticleSystem.MinMaxCurve(0.45f * s, 0.8f * s);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(1f, 0.75f, 0.35f, 1f);
            main.maxParticles = 120;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 45f * st.Rate;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 8f;
            shape.radius = 0.28f * s;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = MakeGradient(new[] { new Color(1f, 0.9f, 0.5f), new Color(1f, 0.45f, 0.1f), new Color(0.6f, 0.1f, 0.05f) },
                                       new[] { 0f, 0.9f, 0.7f, 0f });
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.8f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.15f)));
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.35f * s;
            noise.frequency = 1.5f / Mathf.Sqrt(s);
            noise.scrollSpeed = 1f;
            if (st.WorldRise > 0f) Rise(ps, st.WorldRise * 0.7f, st.WorldRise, 0f, 0f);
            return ps;
        }

        static ParticleSystem Smoke(Transform parent, Vector3 origin, Material mat, bool litSheet, Style st)
        {
            float s = st.Scale;
            ParticleSystem ps = NewSystem(parent, "Smoke", mat, origin + new Vector3(0f, 0.9f * s, 0f));
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4f * st.SmokeLifetime, 6f * st.SmokeLifetime);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f * s, 0.9f * s);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f * s, 1f * s);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.35f, 0.33f, 0.32f, 1f);
            main.maxParticles = 60;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 5f * st.Rate / Mathf.Max(0.25f, st.SmokeLifetime);   // short plumes need more puffs
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.2f * s;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = MakeGradient(new[] { new Color(0.4f, 0.38f, 0.36f), new Color(0.5f, 0.5f, 0.5f), new Color(0.6f, 0.6f, 0.6f) },
                                       litSheet ? new[] { 0f, 0.28f, 0.15f, 0f } : new[] { 0f, 0.35f, 0.2f, 0f });
            if (litSheet)
            {
                // Pack smoke puffs: 5x5 sheet, one random puff per particle (no animation), lit by the fire light.
                var sheet = ps.textureSheetAnimation;
                sheet.enabled = true;
                sheet.numTilesX = 5;
                sheet.numTilesY = 5;
                sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
                sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 24.99f);
            }
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 3f)));
            Rise(ps, st.WorldRise, st.WorldRise * 1.4f, 0.35f * Mathf.Sqrt(s), 0.15f * Mathf.Sqrt(s));   // light drift
            return ps;
        }

        /// <summary>
        /// Flames from a pack flipbook: fewer, larger, upright particles that play the whole sheet once
        /// (the painted frames carry the licking motion), alpha in / out, no tint (the texture has the colours).
        /// </summary>
        static ParticleSystem SheetFlames(Transform parent, Vector3 origin, Material mat, int tiles, Style st)
        {
            float s = st.Scale;
            ParticleSystem ps = NewSystem(parent, "Flames", mat, origin + new Vector3(0f, 0.05f * s, 0f));
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f * s, 0.4f * s);
            main.startSize = new ParticleSystem.MinMaxCurve(0.9f * s, 1.3f * s);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.12f, 0.12f);   // upright, slight lean
            main.startColor = Color.white;
            main.maxParticles = 40;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 12f * st.Rate;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 8f;
            shape.radius = 0.18f * s;

            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.numTilesX = tiles;
            sheet.numTilesY = tiles;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, 1f));
            sheet.cycleCount = 1;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = MakeGradient(new[] { Color.white, Color.white }, new[] { 0f, 1f, 1f, 0.6f, 0f });
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.8f), new Keyframe(1f, 1.1f)));
            if (st.WorldRise > 0f) Rise(ps, st.WorldRise, st.WorldRise * 1.3f, 0f, 0f);
            if (st.LocalFlames) MakeTongue(ps, st);
            return ps;
        }

        /// <summary>
        /// Torch head: many small, short flipbook particles in local space overlap into
        /// one continuous flame that follows the torch and tapers at the top.
        /// </summary>
        static void MakeTongue(ParticleSystem ps, Style st)
        {
            float s = st.Scale;
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f * s, 1.9f * s);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f * s, 0.85f * s);
            main.maxParticles = 48;

            var emission = ps.emission;
            emission.rateOverTime = 40f * st.Rate;
            var shape = ps.shape;
            shape.angle = 4f;
            shape.radius = 0.12f * s;

            // Each particle plays a random quarter of the sheet: about the sheet's authored
            // speed over the short lifetime, and neighbours never show the same frame.
            var sheet = ps.textureSheetAnimation;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(1f,
                AnimationCurve.Linear(0f, 0f, 1f, 0.25f), AnimationCurve.Linear(0f, 0.75f, 1f, 1f));

            var color = ps.colorOverLifetime;
            color.color = MakeGradient(new[] { Color.white, Color.white }, new[] { 0f, 1f, 1f, 0.9f, 0f });
            var size = ps.sizeOverLifetime;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.45f)));

            // Light upward bias kept in world space so the tongue still leans up when the torch tilts.
            if (st.WorldRise > 0f) Rise(ps, st.WorldRise * 0.3f, st.WorldRise * 0.45f, 0f, 0f);
        }

        static ParticleSystem Embers(Transform parent, Vector3 origin, Material mat, Style st)
        {
            float s = st.Scale;
            ParticleSystem ps = NewSystem(parent, "Embers", mat, origin + new Vector3(0f, 0.3f * s, 0f));
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f * Mathf.Sqrt(s), 2.8f * Mathf.Sqrt(s));
            main.startSpeed = new ParticleSystem.MinMaxCurve(1f * Mathf.Sqrt(s), 2.2f * Mathf.Sqrt(s));
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f * Mathf.Sqrt(s), 0.08f * Mathf.Sqrt(s));
            main.startColor = new Color(1f, 0.55f, 0.15f, 1f);
            main.gravityModifier = -0.05f;
            main.maxParticles = 40;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 6f * st.Rate;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 20f;
            shape.radius = 0.25f * s;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = MakeGradient(new[] { new Color(1f, 0.7f, 0.3f), new Color(1f, 0.4f, 0.1f), new Color(0.8f, 0.2f, 0.05f) },
                                       new[] { 1f, 1f, 0.8f, 0f });
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.8f * Mathf.Sqrt(s);
            noise.frequency = 2f;
            if (st.WorldRise > 0f) Rise(ps, st.WorldRise * 0.5f, st.WorldRise, 0f, 0f);
            return ps;
        }

        // ------------------------------------------------------------------ assets

        /// <summary>Colors spread evenly; alpha keys spread evenly too.</summary>
        static Gradient MakeGradient(Color[] colors, float[] alphas)
        {
            var g = new Gradient();
            var ck = new GradientColorKey[colors.Length];
            for (int i = 0; i < colors.Length; i++) ck[i] = new GradientColorKey(colors[i], i / (float)(colors.Length - 1));
            var ak = new GradientAlphaKey[alphas.Length];
            for (int i = 0; i < alphas.Length; i++) ak[i] = new GradientAlphaKey(alphas[i], i / (float)(alphas.Length - 1));
            g.SetKeys(ck, ak);
            return g;
        }

        static Texture2D SoftParticleTexture()
        {
            Vegetation.TerrainPrototypeBaker.EnsureFolder(MaterialFolder);
            string path = MaterialFolder + "/Campfire_SoftParticle.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Campfire_SoftParticle", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    a = a * a * (3f - 2f * a);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            AssetDatabase.CreateAsset(tex, path);
            return tex;
        }

        static Material ParticleMaterial(string name, Texture2D tex, bool additive)
        {
            Material m = LoadOrNewMaterial(MaterialFolder, name, ParticleShader);
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Surface", 1f);                       // transparent
            m.SetFloat("_Blend", additive ? 2f : 0f);         // additive / alpha
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>
        /// Local copy of a Particle Pack material (same shader, keywords and texture), refreshed from the
        /// source on every build, with its HDR emission scaled. Null if the pack material is missing.
        /// </summary>
        static Material PackCopy(string sourcePath, string name, float emissionScale)
        {
            var source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            if (source == null) return null;
            Vegetation.TerrainPrototypeBaker.EnsureFolder(MaterialFolder);
            string path = MaterialFolder + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(source) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            else
            {
                m.shader = source.shader;
                m.CopyPropertiesFromMaterial(source);
            }
            m.shaderKeywords = source.shaderKeywords;
            m.renderQueue = source.renderQueue;
            // Flipbook blending needs the UV2 / AnimBlend vertex streams on every renderer: off, the sheets are dense enough.
            m.DisableKeyword("_FLIPBOOKBLENDING_ON");
            if (m.HasProperty("_FlipbookBlending")) m.SetFloat("_FlipbookBlending", 0f);
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", source.GetColor("_EmissionColor") * emissionScale);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material LoadOrNewMaterial(string folder, string name, string shaderName)
        {
            Vegetation.TerrainPrototypeBaker.EnsureFolder(folder);
            string path = folder + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find(shaderName);
            if (m != null) { if (shader != null) m.shader = shader; return m; }
            m = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { name = name };
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
