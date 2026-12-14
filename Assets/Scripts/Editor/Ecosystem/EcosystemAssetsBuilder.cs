using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Ecosystem
{
    /// <summary>
    /// Builds the ecosystem assets: URP materials of the imported bear / rabbit
    /// (from the Kingdoms project, HDRP materials), their Animator controllers
    /// (same contract as the dinosaurs: float Speed, trigger Attack, plus bool
    /// Eat / Sleep and trigger Dead), the Claudius prefabs in
    /// Assets/Prefabs/Creatures/, and the <see cref="EcosystemConfig"/> asset.
    /// Idempotent: run it again after changing the sources.
    /// </summary>
    public static class EcosystemAssetsBuilder
    {
        const string BearRoot = "Assets/AssetsStore/Blink/Art/Animals/Stylized/Bear/";
        const string RabbitRoot = "Assets/AssetsStore/Rabbits/";
        const string CreaturePrefabs = "Assets/Prefabs/Creatures/";
        const string AnimatorFolder = "Assets/Prefabs/Creatures/Animators/";
        const string ConfigFolder = "Assets/Settings/Ecosystem/Resources/";
        const string ConfigPath = ConfigFolder + "EcosystemConfig.asset";

        // Target heights (m, standing) on this planet: a big rabbit, a stocky bear.
        const float RabbitHeight = 0.45f;
        const float BearHeight = 1.6f;

        class AnimalSpec
        {
            public string Name;
            public string ModelPath;
            public string[] ClipFiles;
            public string Idle, Walk, Run, Attack, Eat, Sleep, Dead;
            public float DefaultWalk, DefaultRun;
            /// <summary>Speed wanted for the Run clip (clip m/s at scale 1); the clip is played faster to match. 0 = measured.</summary>
            public float ForcedRun;
            public float TargetHeight;
            public bool Hunter;
        }

        [MenuItem("Tools/Claudius/Ecosystem/Create Or Update Assets")]
        public static void BuildAll()
        {
            var report = new StringBuilder("[Ecosystem] Build assets\n");
            EnsureFolder(AnimatorFolder.TrimEnd('/'));
            EnsureFolder(ConfigFolder.TrimEnd('/'));

            ConvertMaterials(BearRoot, report);
            ConvertMaterials(RabbitRoot + "Materials/", report);

            var bear = new AnimalSpec
            {
                Name = "Bear", ModelPath = BearRoot + "Bear_Meshes/Bear.fbx",
                ClipFiles = Directory.GetFiles(BearRoot + "Bear_Animations", "*.fbx").Select(p => p.Replace('\\', '/')).ToArray(),
                Idle = "Bear_Idle", Walk = "Bear_WalkForward", Run = "Bear_RunForward", Attack = "Bear_Attack1",
                Eat = "Bear_Eat", Sleep = "Bear_Sleep", Dead = "Bear_Death",
                DefaultWalk = 1.2f, DefaultRun = 4.5f, TargetHeight = BearHeight, Hunter = true
            };
            var rabbit = new AnimalSpec
            {
                Name = "Rabbit", ModelPath = RabbitRoot + "Model/Rabbit.fbx",
                ClipFiles = new[] { RabbitRoot + "Prefabs/Rabbit@Idle.fbx", RabbitRoot + "Prefabs/Rabbit@Run.fbx", RabbitRoot + "Prefabs/Rabbit@Dead.fbx" },
                Idle = "Idle", Walk = null, Run = "Run", Attack = null, Eat = null, Sleep = null, Dead = "Dead",
                // The hop clip travels ~1.2 m/s (slow motion): played x6 a rabbit dashes at ~3.5 m/s.
                DefaultWalk = 0.6f, DefaultRun = 2.5f, ForcedRun = 7f, TargetHeight = RabbitHeight, Hunter = false
            };

            GameObject bearPrefab = BuildAnimal(bear, report);
            GameObject rabbitPrefab = BuildAnimal(rabbit, report);
            BuildConfig(bearPrefab, rabbitPrefab, report);

            AssetDatabase.SaveAssets();
            Debug.Log(report.ToString());
        }

        // ===== Materials =====

        /// <summary>HDRP / Standard materials -> URP Lit, same textures (no magenta).</summary>
        static void ConvertMaterials(string folder, StringBuilder report)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { folder.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null || (m.shader == lit && m.GetTexture("_BaseMap") != null)) continue;

                // The HDRP shader does not exist here (error shader): read the saved properties.
                Texture baseMap = Saved(m, "_BaseColorMap") ?? Saved(m, "_BaseMap") ?? Saved(m, "_MainTex");
                Texture normal = Saved(m, "_NormalMap") ?? Saved(m, "_BumpMap");
                Texture occlusion = Saved(m, "_OcclusionMap");
                Color color = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor")
                            : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;

                m.shader = lit;
                m.SetTexture("_BaseMap", baseMap);
                m.SetTexture("_MainTex", baseMap);
                m.SetColor("_BaseColor", color);
                m.SetColor("_Color", color);
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_Smoothness", 0.2f);
                if (normal != null)
                {
                    m.SetTexture("_BumpMap", normal);
                    m.EnableKeyword("_NORMALMAP");
                }
                // HDRP keywords (emission, mask map...) would make the URP material glow white.
                var keywords = new List<string>();
                if (normal != null) keywords.Add("_NORMALMAP");
                if (occlusion != null) { m.SetTexture("_OcclusionMap", occlusion); keywords.Add("_OCCLUSIONMAP"); }
                m.shaderKeywords = keywords.ToArray();
                m.SetTexture("_EmissionMap", null);
                m.SetColor("_EmissionColor", Color.black);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                EditorUtility.SetDirty(m);
                report.AppendFormat("  material {0} -> URP Lit (base {1}, normal {2})\n", path, baseMap != null ? baseMap.name : "-", normal != null ? normal.name : "-");
            }
        }

        /// <summary>Texture saved in the material file under <paramref name="property"/>, whatever its shader.</summary>
        static Texture Saved(Material m, string property)
        {
            SerializedProperty envs = new SerializedObject(m).FindProperty("m_SavedProperties.m_TexEnvs");
            for (int i = 0; envs != null && i < envs.arraySize; i++)
            {
                SerializedProperty e = envs.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("first").stringValue != property) continue;
                var tex = e.FindPropertyRelative("second.m_Texture").objectReferenceValue as Texture;
                if (tex != null) return tex;
            }
            return null;
        }

        // ===== Animals =====

        static GameObject BuildAnimal(AnimalSpec spec, StringBuilder report)
        {
            foreach (string file in spec.ClipFiles) ConfigureClipImport(file, spec);
            Dictionary<string, AnimationClip> clips = LoadClips(spec.ClipFiles);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(spec.ModelPath);
            if (model == null) { report.AppendFormat("  ! model missing: {0}\n", spec.ModelPath); return null; }

            float walk = MeasureSpeed(model, Clip(clips, spec.Walk), spec.DefaultWalk, report);
            float run = MeasureSpeed(model, Clip(clips, spec.Run), spec.DefaultRun, report);
            float runTimeScale = 1f;
            if (spec.ForcedRun > 0f) { runTimeScale = spec.ForcedRun / run; run = spec.ForcedRun; }
            if (spec.Walk == null) walk = run * 0.35f;

            AnimatorController controller = BuildController(spec, clips, walk, run, runTimeScale);

            // Prefab: root (logic) + Model child (mesh + Animator), like the dinosaurs.
            var root = new GameObject(spec.Name);
            var modelInstance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(modelInstance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            modelInstance.name = "Model";
            modelInstance.transform.SetParent(root.transform, false);
            foreach (Animator old in modelInstance.GetComponentsInChildren<Animator>()) Object.DestroyImmediate(old);
            var animator = modelInstance.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            AssignMaterials(spec, modelInstance);

            Bounds bounds = RendererBounds(modelInstance);
            float scale = bounds.size.y > 0.01f ? spec.TargetHeight / bounds.size.y : 1f;
            root.transform.localScale = Vector3.one * scale;

            // Components (order: same as the dinosaur prefabs).
            var audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.rolloffMode = AudioRolloffMode.Linear;
            audio.minDistance = 3f;
            audio.maxDistance = 40f;
            var body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            var capsule = root.AddComponent<CapsuleCollider>();
            FitCapsule(capsule, bounds);
            root.AddComponent<CreatureLocomotion>();
            root.AddComponent<CreaturePerception>();
            root.AddComponent<CreatureVoice>();
            root.AddComponent<CreatureBrain>();

            Configure(root.GetComponent<CreatureLocomotion>(), so =>
            {
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("walkSpeed").floatValue = walk;
                so.FindProperty("runSpeed").floatValue = run;
                so.FindProperty("turnSpeed").floatValue = spec.Hunter ? 200f : 360f;
            });
            Configure(root.GetComponent<CreaturePerception>(), so =>
            {
                so.FindProperty("eye").objectReferenceValue = FindHead(modelInstance.transform);
                so.FindProperty("viewDistance").floatValue = spec.Hunter ? 22f : 14f;
                so.FindProperty("awarenessRadius").floatValue = spec.Hunter ? 6f : 4f;
            });
            Configure(root.GetComponent<CreatureBrain>(), so =>
            {
                so.FindProperty("huntsPlayer").boolValue = false;
                so.FindProperty("roamRadius").floatValue = spec.Hunter ? 30f : 12f;
                so.FindProperty("leashRadius").floatValue = spec.Hunter ? 80f : 40f;
                so.FindProperty("chaseSpeed").floatValue = run;
                so.FindProperty("searchSpeed").floatValue = walk;
                so.FindProperty("runChance").floatValue = spec.Hunter ? 0.1f : 0.4f;
                so.FindProperty("idleDuration").vector2Value = spec.Hunter ? new Vector2(4f, 10f) : new Vector2(2f, 6f);
                so.FindProperty("alertRadius").floatValue = spec.Hunter ? 8f : 0f;
                so.FindProperty("snapChance").floatValue = spec.Hunter ? 0.3f : 0f;
                so.FindProperty("alertSoundChance").floatValue = 0f;
                so.FindProperty("biteReach").floatValue = spec.Hunter ? 0.8f : 0.3f;
                so.FindProperty("maxChaseDuration").floatValue = 12f;
            });

            string path = CreaturePrefabs + spec.Name + ".prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            report.AppendFormat("  prefab {0}: scale {1:0.###}, walk {2:0.00}, run {3:0.00} (clip m/s at scale 1)\n", path, scale, walk, run);
            return prefab;
        }

        static readonly string[] LoopingKeywords = { "idle", "walk", "run", "eat", "sleep", "sit", "stunned" };

        static void ConfigureClipImport(string path, AnimalSpec spec)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) return;
            ModelImporterClipAnimation[] clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
            bool changed = false;
            foreach (ModelImporterClipAnimation c in clips)
            {
                string n = c.name.ToLowerInvariant();
                bool loop = LoopingKeywords.Any(k => n.Contains(k))
                            && !n.Contains("tpose") && !n.Contains("death") && !n.Contains("dead");
                if (c.loopTime == loop) continue;
                c.loopTime = loop;
                changed = true;
            }
            if (!changed) return;
            importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }

        static Dictionary<string, AnimationClip> LoadClips(string[] files)
        {
            var clips = new Dictionary<string, AnimationClip>();
            foreach (string file in files)
                foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(file))
                {
                    var clip = o as AnimationClip;
                    if (clip == null || clip.name.StartsWith("__preview__")) continue;
                    clips[clip.name] = clip;
                }
            return clips;
        }

        static AnimationClip Clip(Dictionary<string, AnimationClip> clips, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            AnimationClip c;
            return clips.TryGetValue(name, out c) ? c : null;
        }

        /// <summary>
        /// Speed of a clip with root motion (largest horizontal travel of a bone
        /// over the clip). In-place clips (no travel) keep the default.
        /// </summary>
        static float MeasureSpeed(GameObject model, AnimationClip clip, float fallback, StringBuilder report)
        {
            if (clip == null) return fallback;
            var go = (GameObject)Object.Instantiate(model);
            try
            {
                Transform[] bones = go.GetComponentsInChildren<Transform>();
                clip.SampleAnimation(go, 0f);
                var start = bones.Select(b => b.position).ToArray();
                clip.SampleAnimation(go, clip.length * 0.999f);
                float best = 0f;
                for (int i = 0; i < bones.Length; i++)
                {
                    Vector3 d = bones[i].position - start[i];
                    d.y = 0f;
                    best = Mathf.Max(best, d.magnitude);
                }
                float speed = best / Mathf.Max(0.01f, clip.length);
                report.AppendFormat("  clip {0}: travel {1:0.00} m in {2:0.00} s -> {3}\n", clip.name, best, clip.length,
                    speed > 0.2f ? speed.ToString("0.00") + " m/s" : "in place, default " + fallback);
                return speed > 0.2f ? speed : fallback;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        static AnimatorController BuildController(AnimalSpec spec, Dictionary<string, AnimationClip> clips, float walk, float run, float runTimeScale)
        {
            string path = AnimatorFolder + spec.Name + ".controller";
            AssetDatabase.DeleteAsset(path);
            AnimatorController c = AnimatorController.CreateAnimatorControllerAtPath(path);
            c.AddParameter("Speed", AnimatorControllerParameterType.Float);
            c.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
            c.AddParameter("Eat", AnimatorControllerParameterType.Bool);
            c.AddParameter("Sleep", AnimatorControllerParameterType.Bool);
            c.AddParameter("Dead", AnimatorControllerParameterType.Trigger);
            AnimatorStateMachine sm = c.layers[0].stateMachine;

            BlendTree tree;
            AnimatorState locomotion = c.CreateBlendTreeInController("Locomotion", out tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "Speed";
            tree.useAutomaticThresholds = false;
            tree.AddChild(Clip(clips, spec.Idle), 0f);
            if (Clip(clips, spec.Walk) != null) tree.AddChild(Clip(clips, spec.Walk), walk);
            else tree.AddChild(Clip(clips, spec.Run), walk); // no walk clip: slow hops
            tree.AddChild(Clip(clips, spec.Run) ?? Clip(clips, spec.Walk), run);
            ChildMotion[] children = tree.children;
            children[children.Length - 1].timeScale = runTimeScale;
            if (Clip(clips, spec.Walk) == null) children[1].timeScale = runTimeScale * walk / run;
            tree.children = children;
            sm.defaultState = locomotion;

            AddTriggered(sm, locomotion, "Attack", Clip(clips, spec.Attack));
            AddToggled(sm, locomotion, "Eat", Clip(clips, spec.Eat));
            AddToggled(sm, locomotion, "Sleep", Clip(clips, spec.Sleep));

            AnimationClip deadClip = Clip(clips, spec.Dead);
            if (deadClip != null)
            {
                AnimatorState dead = sm.AddState("Dead");
                dead.motion = deadClip;
                AnimatorStateTransition t = sm.AddAnyStateTransition(dead);
                t.AddCondition(AnimatorConditionMode.If, 0f, "Dead");
                t.duration = 0.1f;
                t.canTransitionToSelf = false;
            }
            EditorUtility.SetDirty(c);
            return c;
        }

        static void AddTriggered(AnimatorStateMachine sm, AnimatorState from, string trigger, AnimationClip clip)
        {
            if (clip == null) return;
            AnimatorState s = sm.AddState(trigger);
            s.motion = clip;
            AnimatorStateTransition enter = from.AddTransition(s);
            enter.AddCondition(AnimatorConditionMode.If, 0f, trigger);
            enter.hasExitTime = false;
            enter.duration = 0.1f;
            AnimatorStateTransition back = s.AddTransition(from);
            back.hasExitTime = true;
            back.exitTime = 0.92f;
            back.duration = 0.15f;
        }

        static void AddToggled(AnimatorStateMachine sm, AnimatorState from, string flag, AnimationClip clip)
        {
            if (clip == null) return;
            AnimatorState s = sm.AddState(flag);
            s.motion = clip;
            AnimatorStateTransition enter = from.AddTransition(s);
            enter.AddCondition(AnimatorConditionMode.If, 0f, flag);
            enter.AddCondition(AnimatorConditionMode.Less, 0.1f, "Speed");
            enter.hasExitTime = false;
            enter.duration = 0.3f;
            AnimatorStateTransition back = s.AddTransition(from);
            back.AddCondition(AnimatorConditionMode.IfNot, 0f, flag);
            back.hasExitTime = false;
            back.duration = 0.25f;
            AnimatorStateTransition moving = s.AddTransition(from);
            moving.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");
            moving.hasExitTime = false;
            moving.duration = 0.2f;
        }

        static void AssignMaterials(AnimalSpec spec, GameObject model)
        {
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>())
            {
                // The realistic copies (EcosystemFurMaterials) win over the converted Asset Store materials.
                Material m;
                if (spec.Name == "Bear")
                    m = AssetDatabase.LoadAssetAtPath<Material>(EcosystemFurMaterials.BearMaterialPath)
                        ?? AssetDatabase.LoadAssetAtPath<Material>(BearRoot + "Bear_Materials/Bear_4.mat");
                else if (r.name.IndexOf("eye", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    m = AssetDatabase.LoadAssetAtPath<Material>(RabbitRoot + "Materials/Rabbit_Eyes.mat");
                else
                    m = AssetDatabase.LoadAssetAtPath<Material>(EcosystemFurMaterials.RabbitMaterialPath)
                        ?? AssetDatabase.LoadAssetAtPath<Material>(RabbitRoot + "Materials/Rabbit1.mat");
                if (m == null) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = m;
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.On;
            }
        }

        static Bounds RendererBounds(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            Bounds b = renderers[0].bounds;
            foreach (Renderer r in renderers) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>Capsule along the body (Z), in root space (the root is at the origin, scale applied after).</summary>
        static void FitCapsule(CapsuleCollider c, Bounds b)
        {
            c.direction = 2;
            c.radius = Mathf.Min(b.extents.x, b.extents.y) * 0.9f;
            c.height = Mathf.Max(b.size.z, c.radius * 2f);
            c.center = new Vector3(0f, b.center.y, b.center.z);
        }

        static Transform FindHead(Transform root)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>())
                if (t.name.Equals("head", System.StringComparison.OrdinalIgnoreCase) || t.name.EndsWith("Head")) return t;
            foreach (Transform t in root.GetComponentsInChildren<Transform>())
                if (t.name.IndexOf("head", System.StringComparison.OrdinalIgnoreCase) >= 0) return t;
            return null;
        }

        static void Configure(Object target, System.Action<SerializedObject> edit)
        {
            var so = new SerializedObject(target);
            edit(so);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ===== Config =====

        static void BuildConfig(GameObject bear, GameObject rabbit, StringBuilder report)
        {
            var config = AssetDatabase.LoadAssetAtPath<EcosystemConfig>(ConfigPath);
            bool created = config == null;
            if (created)
            {
                config = ScriptableObject.CreateInstance<EcosystemConfig>();
                config.ResetToDefaults();
                AssetDatabase.CreateAsset(config, ConfigPath);
            }
            AssignPrefab(config, CreatureSpeciesId.Bear, bear);
            AssignPrefab(config, CreatureSpeciesId.Rabbit, rabbit);
            AssignPrefab(config, CreatureSpeciesId.Velociraptor, AssetDatabase.LoadAssetAtPath<GameObject>(CreaturePrefabs + "Velociraptor.prefab"));
            AssignPrefab(config, CreatureSpeciesId.TRex, AssetDatabase.LoadAssetAtPath<GameObject>(CreaturePrefabs + "TRex.prefab"));
            AssignPrefab(config, CreatureSpeciesId.Brachiosaurus, AssetDatabase.LoadAssetAtPath<GameObject>(CreaturePrefabs + "Brachiosaurus.prefab"));
            EditorUtility.SetDirty(config);
            report.AppendFormat("  config {0} ({1})\n", ConfigPath, created ? "created with defaults" : "prefabs updated, tuning kept");
        }

        static void AssignPrefab(EcosystemConfig config, CreatureSpeciesId species, GameObject prefab)
        {
            EcosystemSpeciesProfile p = config.Profile(species);
            if (p != null && prefab != null && p.prefab == null) p.prefab = prefab;
        }

        [MenuItem("Tools/Claudius/Ecosystem/Reset Config To Defaults")]
        static void ResetConfig()
        {
            var config = AssetDatabase.LoadAssetAtPath<EcosystemConfig>(ConfigPath);
            if (config == null) { BuildAll(); return; }
            if (!EditorUtility.DisplayDialog("Ecosystem", "Reset all the ecosystem tuning to the defaults?", "Reset", "Cancel")) return;
            config.ResetToDefaults();
            BuildConfig(AssetDatabase.LoadAssetAtPath<GameObject>(CreaturePrefabs + "Bear.prefab"),
                        AssetDatabase.LoadAssetAtPath<GameObject>(CreaturePrefabs + "Rabbit.prefab"), new StringBuilder());
            AssetDatabase.SaveAssets();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
