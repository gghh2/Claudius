using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds Resources/Quest/QuestVisualProps.asset: the look of quest items (a container picked from
/// the item name) and of INTERACT objects (engraved stone). Re-runnable: entries already in the
/// asset keep their keywords and sizes; only their model list is completed with the models found
/// on this machine. Models of packs kept out of the repository are listed after the versioned ones
/// when both do the job.
/// </summary>
public static class QuestVisualPropsMenu
{
    const string AssetFolder = "Assets/Resources/Quest";
    const string AssetPath = AssetFolder + "/QuestVisualProps.asset";

    const string Crates = "Assets/Crates And Barrels Pack Volume 1 - Free Version/Prefabs/";      // versioned
    const string Bottles = "Assets/APOO_GLB_bottle/GLB_prefab/";                                 // versioned
    const string Ruins = "Assets/AssetsStore/Columns ancient  ruins/Prefab/";                    // versioned
    const string Rpg = "Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/";           // not in the repository
    const string Pots = "Assets/3D Game Kit Clay Pot/Prefabs/";                                  // not in the repository

    class Spec
    {
        public string id; public float height; public string[] keywords; public string[] models;
        public Spec(string id, float height, string[] keywords, params string[] models) { this.id = id; this.height = height; this.keywords = keywords; this.models = models; }
    }

    // Order matters: the first entry with a matching keyword wins (« potion » must reach the bottle before « pot »).
    static readonly Spec[] Containers =
    {
        new Spec("bouteille", 0.32f,
            new[] { "bouteille", "fiole", "flacon", "gourde", "potion", "elixir", "vin", "liqueur", "alcool", "sirop", "tisane", "remede", "antidote", "teinture", "eau" },
            Bottles + "GLB_Bottle_Wicker_S_02_01.prefab", Bottles + "GLB_Bottle_Wicker_L_01.prefab"),
        new Spec("coffre", 0.55f,
            new[] { "coffre", "malle", "cassette", "ecrin", "tresor", "bijou", "chest", "trunk" },
            Crates + "Prefab_BigCrate_color01.prefab", Rpg + "Crate1.prefab"),   // RPG « Trunk » is a tree stump, not a chest
        new Spec("caisse", 0.55f,
            new[] { "caisse", "cageot", "boite", "cargaison", "marchandise", "outil", "clou", "crate", "box" },
            Crates + "Prefab_SmallCrate01_color01.prefab", Rpg + "Crate1.prefab"),
        new Spec("pot", 0.5f,
            new[] { "pot", "jarre", "cruche", "vase", "urne", "amphore", "miel", "huile", "onguent", "baume", "graisse" },
            Pots + "pot3.prefab", Pots + "pot1.prefab", Bottles + "GLB_Bottle_Wicker_L_01.prefab"),
    };
    // No sack model on disk yet: the default stays empty and the game builds a sack of primitives.
    static readonly Spec DefaultItem = new Spec("sac", 0.45f, new string[0]);
    static readonly Spec Inscription = new Spec("inscription", 1.3f, new string[0],
        Ruins + "stone panel 1.prefab", Ruins + "stone panel 2.prefab");

    [MenuItem("Tools/Claudius/Quests/Quest - Visual Props")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets/Resources", "Quest");
        var props = AssetDatabase.LoadAssetAtPath<QuestVisualProps>(AssetPath);
        if (props == null)
        {
            props = ScriptableObject.CreateInstance<QuestVisualProps>();
            AssetDatabase.CreateAsset(props, AssetPath);
        }

        int missing = 0;
        var list = new List<QuestVisualProps.Entry>(props.containers ?? new QuestVisualProps.Entry[0]);
        foreach (Spec spec in Containers)
        {
            QuestVisualProps.Entry e = list.Find(x => x != null && x.id == spec.id);
            if (e == null)
            {
                e = new QuestVisualProps.Entry { id = spec.id, keywords = spec.keywords, height = spec.height };
                list.Add(e);
            }
            Fill(e, spec, ref missing);
        }
        props.containers = list.ToArray();
        props.defaultItem = Ensure(props.defaultItem, DefaultItem, ref missing);
        props.inscription = Ensure(props.inscription, Inscription, ref missing);

        EditorUtility.SetDirty(props);
        AssetDatabase.SaveAssetIfDirty(props);
        Debug.Log($"[QUEST] {AssetPath} : {props.containers.Length} contenants + sac par défaut + inscription, {missing} modèle(s) absent(s) sur cette machine.");
    }

    static QuestVisualProps.Entry Ensure(QuestVisualProps.Entry e, Spec spec, ref int missing)
    {
        if (e == null) e = new QuestVisualProps.Entry { height = spec.height };
        if (string.IsNullOrEmpty(e.id)) e.id = spec.id;
        Fill(e, spec, ref missing);
        return e;
    }

    /// <summary>Completes the model list: models already set are kept, then the spec's models found here, in order.</summary>
    static void Fill(QuestVisualProps.Entry e, Spec spec, ref int missing)
    {
        var models = new List<GameObject>();
        if (e.prefabs != null) foreach (GameObject p in e.prefabs) if (p != null && !models.Contains(p)) models.Add(p);
        bool tuned = models.Count > 0;   // a list set by hand keeps its order; the spec only appends
        foreach (string path in spec.models)
        {
            var p = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (p == null) { missing++; Debug.LogWarning("[QUEST] Modèle absent sur cette machine : " + path); continue; }
            if (!models.Contains(p)) models.Add(p);
        }
        if (!tuned && models.Count == 0 && spec.models.Length > 0)
            Debug.LogWarning($"[QUEST] « {spec.id} » : aucun modèle présent, le repli s'applique.");
        e.prefabs = models.ToArray();
    }
}
