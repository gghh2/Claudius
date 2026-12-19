using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// Pterodactyl (seth the yutyrannus, CC-BY 4.0) replacing the home-made pterosaur mesh: the FBX
    /// « Fly » take is split into Glide (frames 0-34) and Flap (34-123), Dive is the folded pose around
    /// frame 64, Perched is « Stand ». Controller driven by FlyerRenderer (prefab mode): Flap (float,
    /// 0 glide - 1 flapping), Perched (bool), TakeOff (trigger), Dive (bool, FlyerState.Diving).
    /// The Pterosaurs config switches to the Prefab render mode; its flight tuning is kept.
    /// The old Pterosaur prefab / mesh stay (Setup Flyer Placeholders still rebuilds them).
    /// </summary>
    public static class PterodactylAssetsBuilder
    {
        const string Folder = "Assets/Models/Fauna/Pterodactyl/";
        const string Fbx = Folder + "Pterodactyl.fbx";
        const string PrefabPath = "Assets/Prefabs/Creatures/Flyers/Pterodactyl.prefab";
        const string ConfigPath = "Assets/Settings/Fauna/Resources/Flyers/Pterosaurs.asset";

        struct Cut { public string name, take; public float first, last; public bool loop; }

        static readonly Cut[] Cuts =
        {
            new Cut { name = "Glide", take = "Fly", first = 0f, last = 34f, loop = true },
            new Cut { name = "Flap", take = "Fly", first = 34f, last = 123f, loop = true },
            new Cut { name = "Dive", take = "Fly", first = 63f, last = 66f, loop = true },
            new Cut { name = "Perched", take = "Stand", first = -1f, last = -1f, loop = true },
            new Cut { name = "Walk", take = "Walk", first = -1f, last = -1f, loop = true },
        };

        [MenuItem("Tools/Claudius/Fauna/Pterodactyl - Build Animator, Prefab And Config")]
        public static void Build()
        {
            var imp = AssetImporter.GetAtPath(Fbx) as ModelImporter;
            if (imp == null) { Debug.LogError("[Fauna] Pterodactyl: no " + Fbx); return; }

            imp.animationType = ModelImporterAnimationType.Generic;
            imp.importAnimation = true;
            imp.materialImportMode = ModelImporterMaterialImportMode.None;
            var defaults = new Dictionary<string, ModelImporterClipAnimation>();
            foreach (ModelImporterClipAnimation c in imp.defaultClipAnimations)
            {
                string take = c.takeName;
                defaults[take.Contains("|") ? take.Substring(take.LastIndexOf('|') + 1) : take] = c;
            }
            var clips = new List<ModelImporterClipAnimation>();
            foreach (Cut cut in Cuts)
            {
                ModelImporterClipAnimation d;
                if (!defaults.TryGetValue(cut.take, out d)) { Debug.LogWarning("[Fauna] Pterodactyl: take missing " + cut.take); continue; }
                clips.Add(new ModelImporterClipAnimation
                {
                    name = cut.name, takeName = d.takeName,
                    firstFrame = cut.first >= 0f ? cut.first : d.firstFrame,
                    lastFrame = cut.last >= 0f ? cut.last : d.lastFrame,
                    loopTime = cut.loop
                });
            }
            imp.clipAnimations = clips.ToArray();
            imp.SaveAndReimport();

            SetTexture(Folder + "Textures/Pterodactyl_Normal.png", t => t.textureType = TextureImporterType.NormalMap);
            SetTexture(Folder + "Textures/Pterodactyl_MetallicSmoothness.png", t => t.sRGBTexture = false);
            Material material = BuildMaterial();
            AnimatorController controller = BuildController();
            GameObject prefab = BuildPrefab(controller, material);

            var cfg = AssetDatabase.LoadAssetAtPath<FlyingCreatureConfig>(ConfigPath);
            if (cfg != null && prefab != null)
            {
                cfg.renderMode = FlyerRenderMode.Prefab;
                cfg.prefab = prefab;
                cfg.modelScale = 1f;               // exported at 6.5 m wingspan
                cfg.modelEuler = Vector3.zero;     // the Model child is already turned to face +Z
                cfg.modelOffset = Vector3.zero;    // pivot = body center bone
                EditorUtility.SetDirty(cfg);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[Fauna] Pterodactyl: clips " + clips.Count + ", prefab " + PrefabPath + (cfg != null ? ", Pterosaurs config -> Prefab mode" : ", ! config missing"));
        }

        static void SetTexture(string path, System.Action<TextureImporter> edit)
        {
            var t = AssetImporter.GetAtPath(path) as TextureImporter;
            if (t == null) return;
            edit(t);
            t.maxTextureSize = 2048;
            t.SaveAndReimport();
        }

        static Material BuildMaterial()
        {
            string path = Folder + "Pterodactyl.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Pterodactyl" };
                AssetDatabase.CreateAsset(m, path);
            }
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "Textures/Pterodactyl_BaseColor.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "Textures/Pterodactyl_Normal.png");
            var metal = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "Textures/Pterodactyl_MetallicSmoothness.png");
            m.SetTexture("_BaseMap", baseMap);
            m.SetTexture("_MainTex", baseMap);
            m.SetTexture("_BumpMap", normal);
            m.SetTexture("_MetallicGlossMap", metal);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Smoothness", DinosaurAssetsBuilder.SkinSmoothness);   // matte skin (map alpha x this)
            m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            if (normal != null) m.EnableKeyword("_NORMALMAP");
            if (metal != null) m.EnableKeyword("_METALLICSPECGLOSSMAP");
            // Wing membranes: seen from below against the sky, both faces render.
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)CullMode.Off);
            EditorUtility.SetDirty(m);
            return m;
        }

        static AnimationClip Clip(string name)
        {
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(Fbx))
            {
                var c = o as AnimationClip;
                if (c != null && c.name == name) return c;
            }
            return null;
        }

        static AnimatorController BuildController()
        {
            string path = Folder + "PterodactylAnimator.controller";
            AssetDatabase.DeleteAsset(path);
            AnimatorController c = AnimatorController.CreateAnimatorControllerAtPath(path);
            c.AddParameter("Flap", AnimatorControllerParameterType.Float);
            c.AddParameter("Perched", AnimatorControllerParameterType.Bool);
            c.AddParameter("TakeOff", AnimatorControllerParameterType.Trigger);
            c.AddParameter("Dive", AnimatorControllerParameterType.Bool);
            AnimatorStateMachine sm = c.layers[0].stateMachine;

            BlendTree tree;
            AnimatorState flight = c.CreateBlendTreeInController("Flight", out tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "Flap";
            tree.useAutomaticThresholds = false;
            tree.AddChild(Clip("Glide"), 0f);
            tree.AddChild(Clip("Flap"), 1f);
            sm.defaultState = flight;

            AnimatorState perched = sm.AddState("Perched");
            perched.motion = Clip("Perched");
            Transition(flight, perched, AnimatorConditionMode.If, "Perched", 0.4f);
            Transition(perched, flight, AnimatorConditionMode.IfNot, "Perched", 0.25f);
            AnimatorStateTransition takeOff = perched.AddTransition(flight);
            takeOff.AddCondition(AnimatorConditionMode.If, 0f, "TakeOff");
            takeOff.hasExitTime = false;
            takeOff.duration = 0.2f;

            AnimatorState dive = sm.AddState("Dive");
            dive.motion = Clip("Dive");
            Transition(flight, dive, AnimatorConditionMode.If, "Dive", 0.5f);
            Transition(dive, flight, AnimatorConditionMode.IfNot, "Dive", 0.4f);
            EditorUtility.SetDirty(c);
            return c;
        }

        static void Transition(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, string param, float duration)
        {
            AnimatorStateTransition t = from.AddTransition(to);
            t.AddCondition(mode, 0f, param);
            t.hasExitTime = false;
            t.duration = duration;
        }

        static GameObject BuildPrefab(AnimatorController controller, Material material)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
            if (model == null) return null;
            var root = new GameObject("Pterodactyl");
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
                instance.name = "Model";
                instance.transform.SetParent(root.transform, false);
                instance.transform.localRotation = Quaternion.identity;   // FBX already faces +Z (BUG-20261216-092859: 180 made them fly backwards)
                var animator = instance.GetComponent<Animator>();
                if (animator == null) animator = instance.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = material;
                    r.sharedMaterials = mats;
                }
                return PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
