using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Rewrites the four role prompt assets (<see cref="AIPromptConfig"/>) for two points of the backlog,
/// idempotent (re-running changes nothing):
///   - the old « INTERDIT : ne dites JAMAIS « suivez-moi » » rule contradicts the dialogue actions
///     (NPCActionPrompt: the NPC may walk the traveller to a near seat): it now says to lead him only
///     to the place named by the game, and to give directions for anything farther;
///   - the last science / military tone (« professeur », « mes recherches », « Affirmatif »,
///     « zones autorisées ») becomes a rustic colonist's (BACKLOG 925).
/// Assets only, no scene. Menu: Tools/Claudius/AI/Prompts des rôles - réalisme et actions.
/// </summary>
public static class NPCPromptAssetsRealism
{
    const string Folder = "Assets/Scripts/AI/Prompts";

    static readonly Regex OldFollowRule = new Regex(
        @"- INTERDIT : ne dites JAMAIS ""suivez-moi"".*?ne le faites pas suivre\.", RegexOptions.Singleline);

    const string NewFollowRule =
        "- Vous ne conduisez le joueur QUE jusqu'à l'endroit tout proche que le jeu vous indique plus loin " +
        "(« CE QUE VOUS POUVEZ VRAIMENT FAIRE »). Pour tout autre lieu, indiquez-lui le chemin (lieu, " +
        "direction, repère) sans l'accompagner.";

    // (old, new) pairs, plain text, applied to every field of every asset.
    static readonly string[,] Replacements =
    {
        // Naturaliste (ScientifiquePrompts)
        { "avec enthousiasme scientifique :", "avec l'enthousiasme d'un naturaliste :" },
        { "Joueur : Bonjour, professeur.", "Joueur : Bonjour." },
        { "Scientifique : Ah, un visiteur ! Mes recherches sur la faune de cette planète avancent à grands pas.",
          "Naturaliste : Ah, un visiteur ! J'ai encore relevé des traces de raptor au gué ce matin, regardez mon carnet." },
        { "Scientifique : Parfait timing ! Il me faudrait des plumes de raptor pour mes études,",
          "Naturaliste : Ça tombe bien ! Il me faudrait des plumes de raptor pour mes carnets," },
        { "avec parfois des mots savants.", "avec des mots simples de coureur des bois." },
        // Garde
        { "de manière directe et un peu militaire,", "de manière directe et un peu sèche," },
        { "répondez de façon militaire et brève :", "répondez de façon sèche et brève :" },
        { "Garde : Salutations, voyageur. Restez dans les zones autorisées.",
          "Garde : Salut, voyageur. Restez sur les sentiers, les raptors rôdent." },
        { "Garde : Affirmatif. Une activité suspecte a été signalée dans les ruines,",
          "Garde : Justement. On a vu des traces suspectes près des ruines," },
        // Marchand
        { "un marchand  cupide", "un marchand cupide" },
    };

    [MenuItem("Tools/Claudius/AI/Prompts des rôles - réalisme et actions")]
    public static void Apply()
    {
        int changed = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:AIPromptConfig", new[] { Folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var config = AssetDatabase.LoadAssetAtPath<AIPromptConfig>(path);
            if (config == null) continue;
            string p = Fix(config.npcPersonality), g = Fix(config.globalInstructions), e = Fix(config.roleSpecificExamples);
            if (p == config.npcPersonality && g == config.globalInstructions && e == config.roleSpecificExamples) continue;
            Undo.RecordObject(config, "Prompts des rôles");
            config.npcPersonality = p;
            config.globalInstructions = g;
            config.roleSpecificExamples = e;
            EditorUtility.SetDirty(config);
            changed++;
            Debug.Log($"[Prompts] {path} mis à jour.");
        }
        if (changed > 0) AssetDatabase.SaveAssets();
        Debug.Log($"[Prompts] Prompts des rôles : {changed} asset(s) modifié(s) (0 = déjà à jour).");
    }

    static string Fix(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string s = OldFollowRule.Replace(text, NewFollowRule);
        for (int i = 0; i < Replacements.GetLength(0); i++) s = s.Replace(Replacements[i, 0], Replacements[i, 1]);
        return s;
    }
}
