using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// The protoceratops' steps made small (BUG-20261217-214805: « les protos ne doivent pas tout faire vibrer »).
    /// The prefab was made from the Brachiosaurus template (DinosaurAssetsBuilder) and kept its heavy steps: camera
    /// shake 0.9 within 50 m (90 m for the x1.8 pack beast), 25 dust particles x5, steps heard at full volume within
    /// 15 m and up to 80 m. Here: no shake, a little dust, steps heard close only; its bite no longer shakes the camera
    /// much. Set on Assets/Prefabs/Creatures/Protoceratops.prefab; the domestic variant inherits them (overrides of
    /// these fields on the variant are reverted). The scene is not touched. Idempotent. (<see cref="CreatureStepsTuning"/>)
    /// </summary>
    public static class ProtoceratopsStepsMenu
    {
        const string BasePrefab = "Assets/Prefabs/Creatures/Protoceratops.prefab";
        const string DomesticVariant = "Assets/Prefabs/Creatures/Domestic/Protoceratops_Domestic.prefab";

        static readonly CreatureStepsTuning.Settings Light = new CreatureStepsTuning.Settings
        {
            shake = 0f,             // was 0.9
            shakeRadius = 30f,      // was 50 (unused at 0)
            dustParticles = 6,      // was 25
            dustScale = 1.2f,       // was 5
            volume = 0.3f,          // was 0.5
            minDistance = 1.5f,     // was 15
            maxDistance = 14f,      // was 80
            rayStartHeight = 1f,    // was 3 (inside the body: back ~0.65 m at scale 1)
            rayLength = 2.5f,       // was 6
            biteShake = 0.2f,       // was 0.7
        };

        [MenuItem("Tools/Claudius/Fauna/Protoceratops - Light Steps")]
        public static void Apply()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Fauna] Pas en Play."); return; }
            var report = new StringBuilder("[Fauna] Protoceratops - Light Steps\n");
            CreatureStepsTuning.Apply("Protoceratops", BasePrefab, Light, report, DomesticVariant);
            AssetDatabase.SaveAssets();
            Debug.Log(report.ToString());
        }
    }
}
