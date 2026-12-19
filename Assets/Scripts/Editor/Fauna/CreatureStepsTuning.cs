using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// Sets the weight of a creature's steps on its prefab (<see cref="CharacterFootsteps"/>: camera shake, dust, sound,
    /// ground probe; <see cref="CreatureBrain"/>: bite shake). Shared by the step menus (protoceratops, triceratops and
    /// ankylosaurus). A field left null is not touched. Overrides of the touched fields on the given variants are
    /// reverted (they inherit the base). Scenes untouched. Idempotent.
    /// </summary>
    public static class CreatureStepsTuning
    {
        public class Settings
        {
            public float? shake, shakeRadius, dustScale, volume, minDistance, maxDistance, rayStartHeight, rayLength, biteShake;
            public int? dustParticles;
        }

        /// <summary>Applies <paramref name="s"/> on <paramref name="basePrefab"/>; one report line per prefab.</summary>
        public static void Apply(string label, string basePrefab, Settings s, StringBuilder report, params string[] variants)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(basePrefab) == null) { report.AppendLine("  " + label + " : prefab absent (" + basePrefab + ")"); return; }
            var stepFields = new List<string>();
            var brainFields = new List<string>();
            GameObject root = PrefabUtility.LoadPrefabContents(basePrefab);
            try
            {
                CharacterFootsteps steps = root.GetComponentInChildren<CharacterFootsteps>(true);
                if (steps == null) { report.AppendLine("  " + label + " : pas de CharacterFootsteps"); return; }
                var so = new SerializedObject(steps);
                Set(so, "cameraShakeStrength", s.shake, stepFields);
                Set(so, "cameraShakeRadius", s.shakeRadius, stepFields);
                if (s.dustParticles.HasValue) { so.FindProperty("particlesPerStep").intValue = s.dustParticles.Value; stepFields.Add("particlesPerStep"); }
                Set(so, "dustScale", s.dustScale, stepFields);
                Set(so, "volume", s.volume, stepFields);
                Set(so, "minDistance", s.minDistance, stepFields);
                Set(so, "maxDistance", s.maxDistance, stepFields);
                Set(so, "rayStartHeight", s.rayStartHeight, stepFields);
                Set(so, "rayLength", s.rayLength, stepFields);
                so.ApplyModifiedPropertiesWithoutUndo();

                CreatureBrain brain = root.GetComponentInChildren<CreatureBrain>(true);
                if (brain != null && s.biteShake.HasValue)
                {
                    var bso = new SerializedObject(brain);
                    Set(bso, "biteShakeStrength", s.biteShake, brainFields);
                    bso.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(root, basePrefab);
                report.AppendFormat("  {0} : tremblement des pas {1} sur {2} m, poussière {3} x{4}{5}{6}\n", label,
                    steps.cameraShakeStrength, steps.cameraShakeRadius, steps.particlesPerStep, steps.dustScale,
                    s.volume.HasValue ? $", pas {steps.volume} ({steps.minDistance}-{steps.maxDistance} m)" : "",
                    s.biteShake.HasValue && brain != null ? ", morsure " + s.biteShake.Value : "");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }

            foreach (string variant in variants)
                report.AppendLine("    variante " + System.IO.Path.GetFileNameWithoutExtension(variant) + " : "
                                  + RevertVariantOverrides(variant, stepFields.ToArray(), brainFields.ToArray()));
        }

        static void Set(SerializedObject so, string field, float? value, List<string> touched)
        {
            if (!value.HasValue) return;
            SerializedProperty p = so.FindProperty(field);
            if (p == null) return;
            p.floatValue = value.Value;
            touched.Add(field);
        }

        static string RevertVariantOverrides(string variantPath, string[] stepFields, string[] brainFields)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(variantPath) == null) return "absente (rien à faire)";
            GameObject root = PrefabUtility.LoadPrefabContents(variantPath);
            int reverted = 0;
            try
            {
                CharacterFootsteps steps = root.GetComponentInChildren<CharacterFootsteps>(true);
                if (steps != null) reverted += Revert(steps, stepFields);
                CreatureBrain brain = root.GetComponentInChildren<CreatureBrain>(true);
                if (brain != null) reverted += Revert(brain, brainFields);
                if (reverted > 0) PrefabUtility.SaveAsPrefabAsset(root, variantPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return reverted > 0 ? reverted + " surcharge(s) retirée(s)" : "hérite déjà de la base";
        }

        static int Revert(Object target, string[] fields)
        {
            var so = new SerializedObject(target);
            int n = 0;
            foreach (string field in fields)
            {
                SerializedProperty p = so.FindProperty(field);
                if (p == null || !p.prefabOverride) continue;
                PrefabUtility.RevertPropertyOverride(p, InteractionMode.AutomatedAction);
                n++;
            }
            return n;
        }
    }
}
