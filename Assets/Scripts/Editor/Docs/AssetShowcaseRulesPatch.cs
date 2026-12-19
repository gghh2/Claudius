using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Docs
{
    /// <summary>
    /// BACKLOG 1284 : la vitrine rangeait les visuels de points de collecte (Prefabs/Props/Gather/) dans
    /// « À classer » et la clôture basse (Hamlet_LowFence2m, « Props rustiques ») hors de l'allée des clôtures.
    /// Ajoute en tête des règles (la première qui correspond gagne) les deux règles manquantes, si elles n'y sont
    /// pas déjà. Relançable. L'asset de règles reste la source de vérité.
    /// </summary>
    public static class AssetShowcaseRulesPatch
    {
        static readonly (string pattern, string theme)[] Missing =
        {
            ("Assets/Prefabs/Props/Gather/", "Quête et gameplay"),
            ("LowFence", "Clôtures, chemins et bois d'œuvre"),
        };

        [MenuItem("Tools/Claudius/Docs/Vitrine - règles collecte et clôture basse", priority = 64)]
        public static void Apply()
        {
            AssetShowcaseRules rules = AssetShowcaseRules.LoadOrCreate();
            int added = 0;
            for (int i = Missing.Length - 1; i >= 0; i--)
            {
                var (pattern, theme) = Missing[i];
                if (rules.rules.Exists(r => r != null && r.pattern == pattern)) continue;
                if (!rules.themes.Contains(theme)) { Debug.LogWarning("[Vitrine] Thème absent des règles : " + theme + " (règle « " + pattern + " » ignorée)."); continue; }
                rules.rules.Insert(0, new AssetShowcaseRules.Rule(pattern, theme));
                added++;
            }
            if (added > 0) { EditorUtility.SetDirty(rules); AssetDatabase.SaveAssets(); }
            Debug.Log("[Vitrine] Règles ajoutées : " + added + " (relancer « Construire la scène vitrine »).");
        }
    }
}
