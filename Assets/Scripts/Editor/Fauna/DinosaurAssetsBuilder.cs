using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// Wires the Made_Rex dinosaurs (FBX exported by scratchpad proto/scripts/export_dino.py, Blender
    /// -Y forward: the Model child is turned 180 degrees like the older prefabs):
    ///   1. import settings (Generic, no material import, one clip per Blender action, loops),
    ///      textures (normal map, linear MetallicSmoothness), URP Lit material;
    ///   2. one Animator controller per species: Locomotion blend (Idle / Walk / Run on Speed),
    ///      Attack trigger, Eat bool (herbivores: Idle2 grazing), Display bool (BattleIdle, the defence
    ///      stance), Hit trigger (flinch), Dead trigger (Die, held) - the CreatureLife / CreatureBrain contract;
    ///   3. prefabs: the three existing ones are re-wired in place (animator, speeds, capsule, head / jaw /
    ///      feet bones); the new species are made from the Brachiosaurus prefab (same components);
    ///   4. EcosystemConfig: missing profiles and diet entries appended (tuning kept), prefabs assigned.
    /// Idempotent. The pterodactyl has its own menu (flyer, Prefab render mode).
    /// </summary>
    public static class DinosaurAssetsBuilder
    {
        const string ModelRoot = "Assets/Models/Dinosaurs/";
        const string PrefabRoot = "Assets/Prefabs/Creatures/";
        const string EcosystemConfigPath = "Assets/Settings/Ecosystem/Resources/EcosystemConfig.asset";
        const string TemplatePrefab = PrefabRoot + "Brachiosaurus.prefab";

        static readonly string[] LoopingClips = { "Idle", "Idle1", "Idle2", "Walk", "Run", "BattleIdle", "Sturn", "Fly", "Stand" };

        class Spec
        {
            public string Name;
            /// <summary>Clip m/s at scale 1 (stride measured in Blender: the feet do not slide).</summary>
            public float Walk, Run;
            public string Idle = "Idle", Attack = "Attack1", Eat;
            public bool Quadruped;
            public float PrintSize, StrideLength;
            /// <summary>Default voice / steps (null = keep the prefab's), see <see cref="Voices"/>.</summary>
            public VoiceDefaults Voice;
        }

        /// <summary>
        /// Placeholder sounds borrowed from the existing dinosaurs until the species' own calls are made
        /// (SOUND_REQUESTS S31-S43). Applied only while the voice lists of the prefab are EMPTY: to use the
        /// real sounds, assign the clips on the prefab's CreatureVoice and set its pitch back to 1.
        /// Search patterns are AudioClip names under Assets/Sounds/Dinosaurs/ (the Brachiosaurus folder is
        /// empty: the ankylosaurus grunts are T-rex idle calls pitched up a lot).
        /// </summary>
        class VoiceDefaults
        {
            public string Idle, Alert, Attack;
            public float Pitch, RoarShake;
            public string StepBank;
            public float StepPitch, StepVolume;
        }

        const string SoundRoot = "Assets/Sounds/Dinosaurs";
        static readonly VoiceDefaults SmallVoice = new VoiceDefaults
        {
            Idle = "velociraptor_idle", Alert = "velociraptor_alert", Attack = "velociraptor_attack",
            // Higher than the raptor: a small animal (BUG-20261217-214219; volume, range: ProtoceratopsVoiceMenu).
            Pitch = 1.35f, RoarShake = 0f, StepBank = "RaptorFootstepBank", StepPitch = 1.15f, StepVolume = 0.5f
        };
        static readonly VoiceDefaults TriceratopsVoice = new VoiceDefaults
        {
            Idle = "trex_idle", Alert = "trex_alert", Attack = "trex_alert",
            Pitch = 1.25f, RoarShake = 0.3f, StepBank = "HeavyFootstepBank", StepPitch = 1f, StepVolume = 0.9f
        };
        static readonly VoiceDefaults AnkylosaurusVoice = new VoiceDefaults
        {
            Idle = "trex_idle", Alert = "trex_idle", Attack = "trex_alert",
            Pitch = 1.6f, RoarShake = 0.15f, StepBank = "HeavyFootstepBank", StepPitch = 1.15f, StepVolume = 0.8f
        };

        /// <summary>
        /// Brachiosaurus (Sounds/Dinosaurs/Brachiosaurus is empty, SOUND_REQUESTS « brachio »): the T-rex idle
        /// calls an octave down, as distant low rumbles; no attack sound (it never attacks), steps kept.
        /// </summary>
        static readonly VoiceDefaults BrachiosaurusVoice = new VoiceDefaults
        {
            Idle = "trex_idle", Alert = "trex_idle", Attack = null,
            Pitch = 0.5f, RoarShake = 0f, StepBank = null
        };

        static readonly Spec[] Specs =
        {
            new Spec { Name = "Velociraptor", Walk = 0.73f, Run = 2.9f, Eat = null, Quadruped = false, PrintSize = 0.3f, StrideLength = 1.2f },
            new Spec { Name = "TRex", Walk = 2.65f, Run = 6.7f, Eat = null, Quadruped = false, PrintSize = 0.9f, StrideLength = 3f },
            new Spec { Name = "Brachiosaurus", Walk = 2.2f, Run = 2.7f, Eat = "Idle2", Quadruped = true, PrintSize = 1.3f, StrideLength = 2.5f, Voice = BrachiosaurusVoice },
            new Spec { Name = "Protoceratops", Walk = 0.29f, Run = 0.64f, Eat = "Idle2", Quadruped = true, PrintSize = 0.16f, StrideLength = 0.45f, Voice = SmallVoice },
            new Spec { Name = "Triceratops", Walk = 0.75f, Run = 2f, Eat = "Idle2", Quadruped = true, PrintSize = 0.5f, StrideLength = 1.6f, Voice = TriceratopsVoice },
            // Attack2 is the tail swing (the club travels ~10 m in Blender); Attack1 / 3 are head butts.
            new Spec { Name = "Ankylosaurus", Walk = 0.43f, Run = 1.6f, Idle = "Idle1", Attack = "Attack2", Eat = "Idle2", Quadruped = true, PrintSize = 0.45f, StrideLength = 1.2f, Voice = AnkylosaurusVoice },
        };

        [MenuItem("Tools/Claudius/Fauna/Dinosaurs - Build Animators, Prefabs And Config")]
        public static void BuildAll()
        {
            var report = new StringBuilder("[Fauna] Dinosaurs\n");
            var built = new Dictionary<string, GameObject>();
            foreach (Spec spec in Specs)
            {
                GameObject prefab = BuildSpecies(spec, report);
                if (prefab != null) built[spec.Name] = prefab;
            }
            UpdateEcosystemConfig(built, report);
            AssetDatabase.SaveAssets();
            // The controllers are re-created each run: re-import the prefabs, or the loaded copies keep a dead controller reference.
            foreach (GameObject prefab in built.Values)
                AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(prefab), ImportAssetOptions.ForceUpdate);
            Debug.Log(report.ToString());
        }

        /// <summary>Only the brachiosaurus' provisional voice (no re-import, no re-wiring); nothing if it already has sounds.</summary>
        [MenuItem("Tools/Claudius/Fauna/Brachiosaurus - Provisional Voice")]
        public static void BrachiosaurusProvisionalVoice()
        {
            string path = PrefabRoot + "Brachiosaurus.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { Debug.LogError("[Fauna] No " + path); return; }
            var report = new StringBuilder("[Fauna] Brachiosaurus voice\n");
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                ApplyVoiceDefaults(root, BrachiosaurusVoice, report, "Brachiosaurus");
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            Debug.Log(report.Length > 30 ? report.ToString() : report + "  nothing done (the voice already has sounds)");
        }

        static GameObject BuildSpecies(Spec spec, StringBuilder report)
        {
            string folder = ModelRoot + spec.Name + "/";
            string fbx = folder + spec.Name + ".fbx";
            if (AssetImporter.GetAtPath(fbx) == null) { report.AppendFormat("  ! {0}: no {1}\n", spec.Name, fbx); return null; }

            ConfigureModel(fbx);
            ConfigureTextures(folder, spec.Name);
            Material material = BuildMaterial(folder, spec.Name);
            Dictionary<string, AnimationClip> clips = LoadClips(fbx);
            // New name: the old Velociraptor.controller (base of the old override controllers) is left untouched.
            AnimatorController controller = BuildController(folder + spec.Name + "Animator.controller", spec, clips, report);

            string path = PrefabRoot + spec.Name + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
            {
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    Wire(root, spec, controller, material, report);
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
                report.AppendFormat("  {0}: prefab re-wired\n", spec.Name);
            }
            else
            {
                var template = AssetDatabase.LoadAssetAtPath<GameObject>(TemplatePrefab);
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
                if (template == null || model == null) { report.AppendFormat("  ! {0}: template or model missing\n", spec.Name); return null; }
                var root = (GameObject)PrefabUtility.InstantiatePrefab(template);
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                try
                {
                    root.name = spec.Name;
                    root.transform.localScale = Vector3.one;
                    Transform old = root.transform.Find("Model");
                    if (old != null) Object.DestroyImmediate(old.gameObject);
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
                    instance.name = "Model";
                    instance.transform.SetParent(root.transform, false);
                    instance.transform.localPosition = Vector3.zero;
                    instance.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    Wire(root, spec, controller, material, report);
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { Object.DestroyImmediate(root); }
                report.AppendFormat("  {0}: prefab created from the Brachiosaurus template\n", spec.Name);
            }
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        // ===== Import =====

        /// <summary>Generic rig, no imported materials, one clip per take (« Armature|Walk » -> « Walk »).</summary>
        static void ConfigureModel(string path)
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(path);
            imp.animationType = ModelImporterAnimationType.Generic;
            imp.importAnimation = true;
            imp.materialImportMode = ModelImporterMaterialImportMode.None;
            var clips = new List<ModelImporterClipAnimation>();
            foreach (ModelImporterClipAnimation c in imp.defaultClipAnimations)
            {
                string take = c.takeName;
                c.name = take.Contains("|") ? take.Substring(take.LastIndexOf('|') + 1) : take;
                c.loopTime = LoopingClips.Contains(c.name);
                clips.Add(c);
            }
            imp.clipAnimations = clips.ToArray();
            imp.SaveAndReimport();
        }

        static void ConfigureTextures(string folder, string name)
        {
            SetTexture(folder + "Textures/" + name + "_Normal.png", t => t.textureType = TextureImporterType.NormalMap);
            SetTexture(folder + "Textures/" + name + "_MetallicSmoothness.png", t => t.sRGBTexture = false);
            SetTexture(folder + "Textures/" + name + "_BaseColor.png", t => t.sRGBTexture = true);
        }

        static void SetTexture(string path, System.Action<TextureImporter> edit)
        {
            var t = AssetImporter.GetAtPath(path) as TextureImporter;
            if (t == null) return;
            edit(t);
            t.maxTextureSize = 2048;
            t.SaveAndReimport();
        }

        static Material BuildMaterial(string folder, string name)
        {
            string path = folder + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (m == null)
            {
                m = new Material(lit) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != lit) m.shader = lit;
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "Textures/" + name + "_BaseColor.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "Textures/" + name + "_Normal.png");
            var metal = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "Textures/" + name + "_MetallicSmoothness.png");
            m.SetTexture("_BaseMap", baseMap);
            m.SetTexture("_MainTex", baseMap);
            m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_BumpMap", normal);
            m.SetFloat("_BumpScale", 1f);
            m.SetTexture("_MetallicGlossMap", metal);
            m.SetFloat("_Metallic", 0f);
            // Matte skin: the maps' smoothness (1 - glTF roughness, about 0.5) looked wet; URP Lit multiplies
            // the map alpha by _Smoothness, so 0.4 leaves 0.15-0.2 on the skin, a slight sheen at most.
            m.SetFloat("_Smoothness", SkinSmoothness);
            m.SetFloat("_SmoothnessTextureChannel", 0f);
            // No sky cubemap on the skin (it tinted the highlights blue), like the fur materials.
            m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            if (normal != null) m.EnableKeyword("_NORMALMAP"); else m.DisableKeyword("_NORMALMAP");
            if (metal != null) m.EnableKeyword("_METALLICSPECGLOSSMAP"); else { m.DisableKeyword("_METALLICSPECGLOSSMAP"); m.SetFloat("_Smoothness", 0.15f); }
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Multiplier of the MetallicSmoothness map alpha (URP Lit): matte skin.</summary>
        public const float SkinSmoothness = 0.4f;

        static Dictionary<string, AnimationClip> LoadClips(string path)
        {
            var clips = new Dictionary<string, AnimationClip>();
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var clip = o as AnimationClip;
                if (clip != null && !clip.name.StartsWith("__preview__")) clips[clip.name] = clip;
            }
            return clips;
        }

        static AnimationClip Clip(Dictionary<string, AnimationClip> clips, string name)
        {
            AnimationClip c;
            return !string.IsNullOrEmpty(name) && clips.TryGetValue(name, out c) ? c : null;
        }

        // ===== Animator =====

        static AnimatorController BuildController(string path, Spec spec, Dictionary<string, AnimationClip> clips, StringBuilder report)
        {
            AssetDatabase.DeleteAsset(path);
            AnimatorController c = AnimatorController.CreateAnimatorControllerAtPath(path);
            c.AddParameter("Speed", AnimatorControllerParameterType.Float);
            c.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
            c.AddParameter("Hit", AnimatorControllerParameterType.Trigger);
            c.AddParameter("Dead", AnimatorControllerParameterType.Trigger);
            c.AddParameter("Display", AnimatorControllerParameterType.Bool);
            // Predators have no Eat parameter: CreatureBrain then tears at the carcass with Attack.
            AnimationClip eat = Clip(clips, spec.Eat);
            if (eat != null) c.AddParameter("Eat", AnimatorControllerParameterType.Bool);
            AnimatorStateMachine sm = c.layers[0].stateMachine;

            BlendTree tree;
            AnimatorState locomotion = c.CreateBlendTreeInController("Locomotion", out tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "Speed";
            tree.useAutomaticThresholds = false;
            tree.AddChild(Clip(clips, spec.Idle), 0f);
            tree.AddChild(Clip(clips, "Walk"), spec.Walk);
            tree.AddChild(Clip(clips, "Run"), spec.Run);
            sm.defaultState = locomotion;

            AnimatorState display = AddToggled(sm, locomotion, "Display", Clip(clips, "BattleIdle"));
            if (eat != null) AddToggled(sm, locomotion, "Eat", eat);

            AnimationClip attackClip = Clip(clips, spec.Attack);
            if (attackClip != null)
            {
                AnimatorState attack = sm.AddState("Attack");
                attack.motion = attackClip;
                foreach (AnimatorState from in new[] { locomotion, display })
                {
                    if (from == null) continue;
                    AnimatorStateTransition enter = from.AddTransition(attack);
                    enter.AddCondition(AnimatorConditionMode.If, 0f, "Attack");
                    enter.hasExitTime = false;
                    enter.duration = 0.1f;
                }
                AnimatorStateTransition back = attack.AddTransition(locomotion);
                back.hasExitTime = true;
                back.exitTime = 0.92f;
                back.duration = 0.15f;
            }

            AnimationClip hitClip = Clip(clips, "Hit");
            if (hitClip != null)
            {
                AnimatorState hit = sm.AddState("Hit");
                hit.motion = hitClip;
                AnimatorStateTransition t = sm.AddAnyStateTransition(hit);
                t.AddCondition(AnimatorConditionMode.If, 0f, "Hit");
                t.duration = 0.08f;
                t.canTransitionToSelf = false;
                AnimatorStateTransition back = hit.AddTransition(locomotion);
                back.hasExitTime = true;
                back.exitTime = 0.85f;
                back.duration = 0.15f;
            }

            AnimationClip dieClip = Clip(clips, "Die");
            if (dieClip != null)
            {
                AnimatorState dead = sm.AddState("Dead");
                dead.motion = dieClip;   // not looping: the last frame is held
                AnimatorStateTransition t = sm.AddAnyStateTransition(dead);
                t.AddCondition(AnimatorConditionMode.If, 0f, "Dead");
                t.duration = 0.1f;
                t.canTransitionToSelf = false;
            }

            var missing = new[] { spec.Idle, "Walk", "Run", spec.Attack, "BattleIdle", "Hit", "Die", spec.Eat }
                .Where(n => !string.IsNullOrEmpty(n) && Clip(clips, n) == null).ToArray();
            if (missing.Length > 0) report.AppendFormat("  ! {0}: clips missing: {1}\n", spec.Name, string.Join(", ", missing));
            EditorUtility.SetDirty(c);
            return c;
        }

        static AnimatorState AddToggled(AnimatorStateMachine sm, AnimatorState from, string flag, AnimationClip clip)
        {
            if (clip == null) return null;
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
            return s;
        }

        // ===== Prefab =====

        static void Wire(GameObject root, Spec spec, AnimatorController controller, Material material, StringBuilder report)
        {
            Transform model = root.transform.Find("Model");
            if (model == null)
            {
                Animator any = root.GetComponentInChildren<Animator>();
                model = any != null ? any.transform : root.transform;
            }
            Animator animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = material;
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.On;
            }

            Transform head = Bone(model, "Head"), jaw = Bone(model, "Jaw");
            Transform lFoot = Bone(model, "L_Foot"), rFoot = Bone(model, "R_Foot");
            Transform lHand = Bone(model, "L_Hand"), rHand = Bone(model, "R_Hand");

            // The FBX exports do not all face the same way: turn the model so that the head is ahead of the root (+Z).
            if (head != null && model != root.transform && root.transform.InverseTransformPoint(head.position).z < 0f)
            {
                model.localRotation = Quaternion.Euler(0f, 180f, 0f) * model.localRotation;
                report.AppendFormat("  {0}: model turned 180 degrees (head was behind)\n", spec.Name);
            }

            var capsule = root.GetComponent<CapsuleCollider>();
            if (capsule != null) FitCapsule(capsule, root.transform, model.gameObject);

            Configure(root.GetComponent<CreatureLocomotion>(), so =>
            {
                Set(so, "animator", animator);
                SetFloat(so, "walkSpeed", spec.Walk);
                SetFloat(so, "runSpeed", spec.Run);
            });
            Configure(root.GetComponent<CreaturePerception>(), so => Set(so, "eye", head));
            Configure(root.GetComponent<CreatureVoice>(), so => { Set(so, "jawBone", jaw); Set(so, "headBone", head); });
            if (spec.Eat != null) // herbivores (the predators keep their hand-tuned chase)
                Configure(root.GetComponent<CreatureBrain>(), so => { SetFloat(so, "chaseSpeed", spec.Run); SetFloat(so, "searchSpeed", spec.Walk); });

            var feet = new List<Transform>();
            if (spec.Quadruped) { feet.Add(lHand); feet.Add(rHand); }
            feet.Add(lFoot); feet.Add(rFoot);
            feet.RemoveAll(t => t == null);
            var steps = root.GetComponent<CharacterFootsteps>();
            if (steps != null)
            {
                steps.feet = feet.ToArray();
                steps.strideLength = spec.StrideLength;
                EditorUtility.SetDirty(steps);
            }
            var prints = root.GetComponent<CreatureFootprints>();
            if (prints != null)
            {
                prints.manusFeet = spec.Quadruped ? new[] { lHand, rHand }.Where(t => t != null).ToArray() : new Transform[0];
                prints.printSize = new Vector2(spec.PrintSize, spec.PrintSize * (spec.Quadruped ? 1f : 1.3f));
                prints.manusPrintSize = Vector2.one * spec.PrintSize * 0.6f;
                EditorUtility.SetDirty(prints);
            }
            if (spec.Voice != null) ApplyVoiceDefaults(root, spec.Voice, report, spec.Name);
            if (head == null || lFoot == null) report.AppendFormat("  ! {0}: bones Head / L_Foot not found\n", spec.Name);
        }

        static void ApplyVoiceDefaults(GameObject root, VoiceDefaults v, StringBuilder report, string name)
        {
            // Only while the voice is still empty: once real sounds are assigned, nothing here is touched again.
            var voice = root.GetComponent<CreatureVoice>();
            if (voice == null) return;
            var so = new SerializedObject(voice);
            if (so.FindProperty("idleSounds").arraySize > 0 || so.FindProperty("alertSounds").arraySize > 0
                || so.FindProperty("attackSounds").arraySize > 0) return;
            {
                {
                    FillClips(so.FindProperty("idleSounds"), v.Idle);
                    FillClips(so.FindProperty("alertSounds"), v.Alert);
                    FillClips(so.FindProperty("attackSounds"), v.Attack);
                    SetFloat(so, "pitch", v.Pitch);
                    SetFloat(so, "roarShakeStrength", v.RoarShake);
                    so.ApplyModifiedPropertiesWithoutUndo();
                    report.AppendFormat("  {0}: provisional voice ({1} x{2})\n", name, v.Idle, v.Pitch);
                }
            }
            var steps = root.GetComponent<CharacterFootsteps>();
            if (steps != null && !string.IsNullOrEmpty(v.StepBank))
            {
                string guid = AssetDatabase.FindAssets(v.StepBank + " t:FootstepSoundBank", new[] { SoundRoot }).FirstOrDefault();
                var bank = guid != null ? AssetDatabase.LoadAssetAtPath<FootstepSoundBank>(AssetDatabase.GUIDToAssetPath(guid)) : null;
                if (bank != null) steps.soundBank = bank;
                steps.basePitch = v.StepPitch;
                steps.volume = v.StepVolume;
                EditorUtility.SetDirty(steps);
            }
        }

        static void FillClips(SerializedProperty list, string namePrefix)
        {
            if (list == null || string.IsNullOrEmpty(namePrefix)) return;
            AudioClip[] clips = AssetDatabase.FindAssets(namePrefix + " t:AudioClip", new[] { SoundRoot })
                .Select(g => AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(c => c != null && c.name.StartsWith(namePrefix)).OrderBy(c => c.name).ToArray();
            list.arraySize = clips.Length;
            for (int i = 0; i < clips.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
        }

        static Transform Bone(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        /// <summary>Capsule along the body (Z) from the skinned mesh bounds, in root space.</summary>
        static void FitCapsule(CapsuleCollider c, Transform root, GameObject model)
        {
            Renderer[] rs = model.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return;
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            float s = Mathf.Max(0.0001f, root.lossyScale.y);
            Vector3 center = root.InverseTransformPoint(b.center);
            Vector3 ext = b.extents / s;
            c.direction = 2;
            c.radius = Mathf.Min(ext.x, ext.y) * 0.9f;
            c.height = Mathf.Max(ext.z * 2f, c.radius * 2f);
            c.center = new Vector3(0f, center.y, center.z);
        }

        static void Configure(Object target, System.Action<SerializedObject> edit)
        {
            if (target == null) return;
            var so = new SerializedObject(target);
            edit(so);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void Set(SerializedObject so, string field, Object value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p != null) p.objectReferenceValue = value;
        }

        static void SetFloat(SerializedObject so, string field, float value)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p != null) p.floatValue = value;
        }

        // ===== Ecosystem =====

        static void UpdateEcosystemConfig(Dictionary<string, GameObject> prefabs, StringBuilder report)
        {
            var config = AssetDatabase.LoadAssetAtPath<EcosystemConfig>(EcosystemConfigPath);
            if (config == null) { report.Append("  ! EcosystemConfig missing: run Ecosystem > Create Or Update Assets first\n"); return; }
            string added = config.AppendMissingDefaults();
            foreach (KeyValuePair<string, GameObject> kv in prefabs)
            {
                CreatureSpeciesId id = CreatureSpecies.Identify(kv.Key);
                EcosystemSpeciesProfile p = config.Profile(id);
                if (p != null && p.prefab == null) p.prefab = kv.Value;
            }
            EditorUtility.SetDirty(config);
            report.AppendFormat("  EcosystemConfig: {0}\n", added.Length > 0 ? "added " + added : "nothing to add (tuning kept)");
        }
    }
}
