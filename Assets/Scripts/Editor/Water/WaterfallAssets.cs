using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// Shared assets of the waterfalls and rapids: materials (sheet, foam patches,
    /// spray particles), the soft spray texture, the moss variants of the rock
    /// materials and the Waterfall prefab (particles, foam, audio slot, culler).
    /// Everything is created on demand and reused; "Rebuild" overwrites the prefab.
    /// </summary>
    public static class WaterfallAssets
    {
        public const string MaterialFolder = "Assets/Materials/Water/Waterfalls";
        public const string MossFolder = MaterialFolder + "/Moss";
        public const string TextureFolder = "Assets/Textures/Water";
        public const string PrefabFolder = "Assets/Prefabs/Water";
        public const string MeshFolder = PrefabFolder + "/GeneratedSheets";
        public const string PrefabPath = PrefabFolder + "/Waterfall.prefab";

        const string SprayTexturePath = TextureFolder + "/WaterSpray_Puff.png";

        public const string SheetChild = "Sheet";
        public const string MistChild = "Mist";
        public const string PlumeChild = "Plume";
        public const string SplashChild = "Splash";
        public const string LipSprayChild = "LipSpray";
        public const string PoolFoamChild = "PoolFoam";
        public const string RoarChild = "Roar";
        public const string WetChild = "WetRock";

        /// <summary>Realistic tuning: thin, semi-transparent sheet breaking into streaks lower down.</summary>
        public static Material SheetMaterial => GetMaterial("Waterfall_Sheet", "Claudius/WaterfallURP", m =>
        {
            m.SetFloat("_Opacity", 0.72f);
            m.SetFloat("_LipClarity", 0.7f);
            m.SetFloat("_Breakup", 0.8f);
            m.SetFloat("_StreakAcross", 1.9f);
            m.SetFloat("_EdgeSoftness", 0.22f);
        });
        public static Material WetRockMaterial => GetMaterial("WetRock_Streak", "Claudius/WetRockStreakURP", null);
        public static Material PoolFoamMaterial => GetMaterial("WaterFoam_Pool", "Claudius/WaterFoamPatchURP", m =>
        {
            m.SetFloat("_Radial", 1f);
            m.SetFloat("_Coverage", 0.6f);
            m.SetFloat("_FlowSpeed", 1.4f);
        });
        public static Material RapidsFoamMaterial => GetMaterial("WaterFoam_Rapids", "Claudius/WaterFoamPatchURP", m =>
        {
            m.SetFloat("_Radial", 0f);
            m.SetFloat("_Coverage", 0.5f);
            m.SetFloat("_FlowSpeed", 1.8f);
            m.SetFloat("_NoiseScale", 1.3f);
            m.SetFloat("_Intensity", 0.75f);
        });
        public static Material MistMaterial => GetMaterial("WaterSpray_Mist", "Claudius/WaterSprayParticleURP", m =>
        {
            m.SetTexture("_MainTex", SprayTexture());
            m.SetFloat("_SoftFade", 3f);
            m.SetFloat("_Scatter", 1.6f);
            m.SetFloat("_CameraFade", 4f);
        });
        /// <summary>Tall spray column over big falls: fades out within ~200 m of the camera so it
        /// reads from across the valley without whiting out the close view.</summary>
        public static Material PlumeMaterial => GetMaterial("WaterSpray_Plume", "Claudius/WaterSprayParticleURP", m =>
        {
            m.SetTexture("_MainTex", SprayTexture());
            m.SetFloat("_SoftFade", 6f);
            m.SetFloat("_Scatter", 1.6f);
            m.SetFloat("_CameraFade", 200f);
        });
        public static Material SplashMaterial => GetMaterial("WaterSpray_Splash", "Claudius/WaterSprayParticleURP", m =>
        {
            m.SetTexture("_MainTex", SprayTexture());
            m.SetFloat("_SoftFade", 0.6f);
            m.SetFloat("_Scatter", 1f);
            m.SetFloat("_CameraFade", 1.5f);
        });

        // ------------------------------------------------------------------ materials

        static Material GetMaterial(string name, string shaderName, System.Action<Material> setup)
        {
            EnsureFolder(MaterialFolder);
            string path = MaterialFolder + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError("[Water] Shader missing: " + shaderName);
                return null;
            }
            m = new Material(shader) { name = name, enableInstancing = true };
            setup?.Invoke(m);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>Soft, slightly cloudy puff (white RGB, alpha = density), 128 px.</summary>
        public static Texture2D SprayTexture()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(SprayTexturePath);
            if (existing != null) return existing;

            EnsureFolder(TextureFolder);
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float n = Mathf.PerlinNoise(x * 0.06f + 3.1f, y * 0.06f + 7.7f) * 0.6f
                            + Mathf.PerlinNoise(x * 0.17f + 11.3f, y * 0.17f + 2.9f) * 0.4f;
                    float falloff = Mathf.Clamp01(1f - r);
                    falloff = falloff * falloff * (3f - 2f * falloff);
                    float a = Mathf.Clamp01(falloff * (0.45f + 0.75f * n) - 0.04f);
                    byte shade = (byte)(225 + 30 * n);
                    pixels[y * size + x] = new Color32(shade, shade, shade, (byte)(a * 255f));
                }
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(SprayTexturePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(SprayTexturePath);

            var importer = (TextureImporter)AssetImporter.GetAtPath(SprayTexturePath);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(SprayTexturePath);
        }

        static readonly Dictionary<Material, Material> mossCache = new Dictionary<Material, Material>();

        /// <summary>Wet, moss-tinted copy of a rock material (cached as an asset).</summary>
        public static Material Moss(Material source)
        {
            if (source == null) return null;
            Material cached;
            if (mossCache.TryGetValue(source, out cached) && cached != null) return cached;

            EnsureFolder(MossFolder);
            string path = MossFolder + "/" + source.name + "_Moss.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(source) { name = source.name + "_Moss" };
                if (m.HasProperty("_BaseColor"))
                {
                    Color c = m.GetColor("_BaseColor");
                    m.SetColor("_BaseColor", new Color(c.r * 0.55f, c.g * 0.72f, c.b * 0.42f, c.a));
                }
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.55f); // wet
                if (m.HasProperty("_TerrainBlendTopCoverage")) m.SetFloat("_TerrainBlendTopCoverage", 0.55f);
                if (m.HasProperty("_TerrainBlendTopThreshold")) m.SetFloat("_TerrainBlendTopThreshold", 0.45f);
                AssetDatabase.CreateAsset(m, path);
            }
            mossCache[source] = m;
            return m;
        }

        public static void ApplyMoss(GameObject go)
        {
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || mats[i].shader == null) continue;
                    string s = mats[i].shader.name;
                    if (!s.Contains("Lit") || s.Contains("Impostor")) continue;
                    mats[i] = Moss(mats[i]);
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        // ------------------------------------------------------------------ prefab

        public static GameObject Prefab(bool rebuild)
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && !rebuild) return existing;

            EnsureFolder(PrefabFolder);
            var root = new GameObject("Waterfall");
            try
            {
                var sheet = new GameObject(SheetChild);
                sheet.transform.SetParent(root.transform, false);
                sheet.AddComponent<MeshFilter>();
                var sheetRenderer = sheet.AddComponent<MeshRenderer>();
                sheetRenderer.sharedMaterial = SheetMaterial;
                sheetRenderer.shadowCastingMode = ShadowCastingMode.Off;
                sheetRenderer.lightProbeUsage = LightProbeUsage.Off;
                sheetRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

                var wet = new GameObject(WetChild);
                wet.transform.SetParent(root.transform, false);
                wet.AddComponent<MeshFilter>();
                var wetRenderer = wet.AddComponent<MeshRenderer>();
                wetRenderer.sharedMaterial = WetRockMaterial;
                wetRenderer.shadowCastingMode = ShadowCastingMode.Off;
                wetRenderer.receiveShadows = false;
                wetRenderer.lightProbeUsage = LightProbeUsage.Off;
                wetRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

                var foam = new GameObject(PoolFoamChild);
                foam.transform.SetParent(root.transform, false);
                foam.transform.localPosition = new Vector3(0f, 0.04f, 0f);
                foam.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                foam.transform.localScale = new Vector3(16f, 16f, 1f);
                foam.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
                var foamRenderer = foam.AddComponent<MeshRenderer>();
                foamRenderer.sharedMaterial = PoolFoamMaterial;
                foamRenderer.shadowCastingMode = ShadowCastingMode.Off;
                foamRenderer.lightProbeUsage = LightProbeUsage.Off;
                foamRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

                GameObject mist = NewParticles(root.transform, MistChild, MistMaterial);
                NewParticles(root.transform, PlumeChild, PlumeMaterial);
                GameObject splash = NewParticles(root.transform, SplashChild, SplashMaterial);
                GameObject lip = NewParticles(root.transform, LipSprayChild, SplashMaterial);
                WaterfallParticles.Configure(root.transform, 12f, 50f, Vector3.up * 50f);

                var roar = new GameObject(RoarChild);
                roar.transform.SetParent(root.transform, false);
                roar.transform.localPosition = new Vector3(0f, 6f, 0f);
                ConfigureRoar(roar.AddComponent<AudioSource>());

                var culler = root.AddComponent<WaterFxCuller>();
                culler.cullDistance = 150f;
                culler.nearOnly = new[] { mist, splash, lip }; // the plume stays visible from afar (big falls only)

                return PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static GameObject NewParticles(Transform parent, string name, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = material;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.maxParticleSize = 4f;
            r.sortMode = ParticleSystemSortMode.Distance;
            return go;
        }

        // OGG, not MP3: MP3 encoder/decoder padding leaves a few ms of silence at each end
        // of the clip, heard as a "tic" every time a loop wraps (BUG-20261213-161344).
        public const string RoarBigPath = "Assets/Sounds/Water/WaterfallRoar_A.ogg";    // the stronger take (-14.5 dBFS RMS)
        public const string RoarRibbonPath = "Assets/Sounds/Water/WaterfallRoar_B.ogg"; // the softer take (-22.1 dBFS RMS)

        // Audible range (m). A big fall is still a distant rumble at 100+ m (BUG-20261213-161435).
        public const float RoarBigMaxDistance = 260f;
        public const float RoarRibbonMaxDistance = 110f;
        public const float RapidsMaxDistance = 60f;

        /// <summary>
        /// 3D roar, looped, random start (see RandomStartAudio). Big falls ~260 m, ribbons ~110 m.
        /// Same normalised rolloff shape for both (see <see cref="WaterRolloff"/>): only maxDistance
        /// differs, so ribbon instances override MaxDistance but share the prefab's curve.
        /// </summary>
        public static void ConfigureRoar(AudioSource a, bool big = true)
        {
            a.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(big ? RoarBigPath : RoarRibbonPath);
            a.loop = true;
            a.playOnAwake = false; // RandomStartAudio starts it at a random time
            a.spatialBlend = 1f;
            a.volume = big ? 1f : 0.9f;
            a.dopplerLevel = 0f;
            a.spread = big ? 140f : 90f;
            a.priority = big ? 90 : 110;
            a.maxDistance = big ? RoarBigMaxDistance : RoarRibbonMaxDistance;
            a.minDistance = a.maxDistance * WaterRolloffReference; // informative only with a custom curve
            a.rolloffMode = AudioRolloffMode.Custom;
            a.SetCustomCurve(AudioSourceCurveType.CustomRolloff, WaterRolloff());
            if (a.GetComponent<RandomStartAudio>() == null) a.gameObject.AddComponent<RandomStartAudio>();
        }

        /// <summary>Reference distance of <see cref="WaterRolloff"/>, as a fraction of maxDistance (full volume below).</summary>
        public const float WaterRolloffReference = 0.08f;

        /// <summary>
        /// Normalised (x = distance / maxDistance) rolloff for large water noises: full volume up
        /// to the reference distance, then the natural 1/d law (-6 dB per doubling), faded to
        /// silence over the last 40 % so the sound never cuts off abruptly at maxDistance.
        /// Big fall (260 m): about -9 dB at 60 m, -15 dB at 110 m, -24 dB at 200 m.
        /// </summary>
        public static AnimationCurve WaterRolloff()
        {
            const float r = WaterRolloffReference;
            float[] xs = { 0f, r, r * 1.5f, r * 2f, r * 3f, r * 4f, 0.45f, 0.6f, 0.75f, 0.9f, 1f };
            var keys = new Keyframe[xs.Length];
            for (int i = 0; i < xs.Length; i++)
            {
                float x = xs[i];
                const float h = 0.002f;
                float slope = (WaterGain(Mathf.Min(1f, x + h)) - WaterGain(Mathf.Max(0f, x - h))) /
                              (Mathf.Min(1f, x + h) - Mathf.Max(0f, x - h));
                keys[i] = new Keyframe(x, WaterGain(x), slope, slope);
            }
            keys[0].outTangent = 0f;
            keys[1].inTangent = 0f; // flat plateau up to the reference distance...
            keys[1].outTangent = -1f / r; // ...then the exact slope of r / x
            return new AnimationCurve(keys);
        }

        static float WaterGain(float x)
        {
            float inverse = x <= WaterRolloffReference ? 1f : WaterRolloffReference / x;
            float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 1f, x));
            return inverse * fade;
        }

        /// <summary>Quiet, muffled water noise for the outflow rapids (the soft roar, low-passed).</summary>
        public static void ConfigureRapidsAudio(AudioSource a)
        {
            a.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(RoarRibbonPath);
            a.loop = true;
            a.playOnAwake = false;
            a.spatialBlend = 1f;
            a.volume = 0.4f;
            a.dopplerLevel = 0f;
            a.spread = 60f;
            a.priority = 140;
            a.maxDistance = RapidsMaxDistance;
            a.minDistance = a.maxDistance * WaterRolloffReference;
            a.rolloffMode = AudioRolloffMode.Custom;
            a.SetCustomCurve(AudioSourceCurveType.CustomRolloff, WaterRolloff());
            AudioLowPassFilter lp = a.GetComponent<AudioLowPassFilter>();
            if (lp == null) lp = a.gameObject.AddComponent<AudioLowPassFilter>();
            lp.cutoffFrequency = 1600f;
            if (a.GetComponent<RandomStartAudio>() == null) a.gameObject.AddComponent<RandomStartAudio>();
        }

        public static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}
