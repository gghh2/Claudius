using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// BACKLOG 1338 : les 7 dalles `JungleMossSlab` du gué « Ford_Path7 » sont d'un vert de mousse trop vif.
    /// Leur donne une copie du matériau (JungleMossSlab_Ford.mat) teintée pierre humide : vert retiré, un peu plus
    /// sombre. Seules les dalles du gué changent (les autres JungleMossSlab gardent la mousse). Relançable.
    /// Copie de la scène avant modification (Library/ClaudiusDev/SceneBackups/) ; scène marquée modifiée, non sauvée.
    /// Retour arrière : menu « Archives (ponctuel)/Gué du sentier 7 - remettre la mousse ».
    /// </summary>
    public static class FordStoneTintMenu
    {
        const string FordName = "Ford_Path7";
        const string SourcePath = "Assets/Materials/TerrainBlend/JungleMossSlab_TerrainBlend.mat";
        const string FordMaterialPath = "Assets/Materials/TerrainBlend/JungleMossSlab_Ford.mat";
        static readonly Color WetStone = new Color(0.82f, 0.72f, 0.70f, 1f);

        [MenuItem("Tools/Claudius/World/Archives (ponctuel)/Gué du sentier 7 - moins de mousse", priority = 500)]
        static void LessMoss() => Apply(true);

        [MenuItem("Tools/Claudius/World/Archives (ponctuel)/Gué du sentier 7 - remettre la mousse", priority = 501)]
        static void RestoreMoss() => Apply(false);

        static void Apply(bool tint)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Paths] Pas en Play."); return; }
            GameObject ford = GameObject.Find(FordName);
            if (ford == null) { Debug.LogWarning("[Paths] « " + FordName + " » introuvable dans la scène ouverte."); return; }
            var source = AssetDatabase.LoadAssetAtPath<Material>(SourcePath);
            if (source == null) { Debug.LogWarning("[Paths] " + SourcePath + " introuvable."); return; }

            Material target = source;
            if (tint)
            {
                target = AssetDatabase.LoadAssetAtPath<Material>(FordMaterialPath);
                if (target == null)
                {
                    target = new Material(source);
                    AssetDatabase.CreateAsset(target, FordMaterialPath);
                }
                else target.CopyPropertiesFromMaterial(source);
                target.SetColor("_BaseColor", WetStone);
                if (target.HasProperty("_Color")) target.SetColor("_Color", WetStone);
                EditorUtility.SetDirty(target);
                AssetDatabase.SaveAssets();
            }
            var fordMaterial = AssetDatabase.LoadAssetAtPath<Material>(FordMaterialPath);

            Backup(ford.scene);
            int changed = 0;
            foreach (Renderer r in ford.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                bool dirty = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    bool isSlab = mats[i] == source || (fordMaterial != null && mats[i] == fordMaterial);
                    if (!isSlab || mats[i] == target) continue;
                    mats[i] = target;
                    dirty = true;
                }
                if (!dirty) continue;
                r.sharedMaterials = mats;
                EditorUtility.SetDirty(r);
                changed++;
            }
            EditorSceneManager.MarkSceneDirty(ford.scene);
            Debug.Log("[Paths] Gué n°7 : " + changed + " dalle(s) " + (tint ? "en pierre humide (moins de mousse)" : "remise(s) en mousse") + ". Scène modifiée, non sauvée.");
        }

        static void Backup(UnityEngine.SceneManagement.Scene scene)
        {
            if (string.IsNullOrEmpty(scene.path)) return;
            string dir = System.IO.Path.Combine("Library", "ClaudiusDev", "SceneBackups");
            System.IO.Directory.CreateDirectory(dir);
            string backup = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(scene.path) + "_" +
                                                  System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_before_ford.unity");
            System.IO.File.Copy(scene.path, backup, true);
        }
    }
}
