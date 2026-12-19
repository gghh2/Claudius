using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// Triceratops and ankylosaurus: lighter steps than the brachiosaurus (user decision 2026-12-17, « pas allégés »).
    /// Both prefabs were made from the Brachiosaurus template (DinosaurAssetsBuilder) and kept its quake: camera shake
    /// 0.9 within 50 m, 25 dust particles x5. Here the shake is kept but smaller and closer (triceratops 0.4 within 28 m,
    /// ankylosaurus 0.3 within 25 m, distances x the creature's scale as before) and the dust lighter. Their step sounds,
    /// ground probe and bite are unchanged; the T-rex and the brachiosaurus are not touched.
    /// Set on Assets/Prefabs/Creatures/Triceratops.prefab and Ankylosaurus.prefab (no variant, no scene override).
    /// The scene is not touched. Idempotent. (<see cref="CreatureStepsTuning"/>)
    /// </summary>
    public static class HeavyQuadrupedStepsMenu
    {
        const string Triceratops = "Assets/Prefabs/Creatures/Triceratops.prefab";
        const string Ankylosaurus = "Assets/Prefabs/Creatures/Ankylosaurus.prefab";

        static readonly CreatureStepsTuning.Settings TriceratopsSteps = new CreatureStepsTuning.Settings
        {
            shake = 0.4f,           // was 0.9 (brachiosaurus)
            shakeRadius = 28f,      // was 50
            dustParticles = 15,     // was 25
            dustScale = 3.5f,       // was 5
        };

        static readonly CreatureStepsTuning.Settings AnkylosaurusSteps = new CreatureStepsTuning.Settings
        {
            shake = 0.3f,           // was 0.9
            shakeRadius = 25f,      // was 50
            dustParticles = 12,     // was 25
            dustScale = 3f,         // was 5
        };

        [MenuItem("Tools/Claudius/Fauna/Triceratops et Ankylosaurus - Pas allégés")]
        public static void Apply()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Fauna] Pas en Play."); return; }
            var report = new StringBuilder("[Fauna] Triceratops et Ankylosaurus - Pas allégés\n");
            CreatureStepsTuning.Apply("Triceratops", Triceratops, TriceratopsSteps, report);
            CreatureStepsTuning.Apply("Ankylosaurus", Ankylosaurus, AnkylosaurusSteps, report);
            AssetDatabase.SaveAssets();
            Debug.Log(report.ToString());
        }
    }
}
