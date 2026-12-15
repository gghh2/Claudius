using UnityEngine;

/// <summary>
/// What quest objects look like in the world (<see cref="QuestObjectVisuals"/>): a container picked
/// from the item's name for FETCH items, an engraved stone for INTERACT (« inscription »).
/// One asset in Resources (<see cref="ResourcePath"/>) so the build carries the references; no asset
/// path is read at runtime. Built by « Tools/Claudius/Quests/Quest - Visual Props ».
/// Several packs are kept out of the repository: every entry lists its models in order of
/// preference and the first one present is used; with none, the item gets the default container,
/// and the default falls back to a sack made of primitives.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Quest Visual Props", fileName = "QuestVisualProps")]
public class QuestVisualProps : ScriptableObject
{
    public const string ResourcePath = "Quest/QuestVisualProps";

    [System.Serializable]
    public class Entry
    {
        [Tooltip("Label (debug only).")]
        public string id;
        [Tooltip("Words of the item name (snake_case, no accents) that pick this container. A word matches when it starts with a keyword: « caisse » matches caisses_de_clous.")]
        public string[] keywords = new string[0];
        [Tooltip("Models, best first. The first one present on this machine is used.")]
        public GameObject[] prefabs = new GameObject[0];
        [Tooltip("Height of the model once placed (metres).")]
        public float height = 0.5f;
        [Tooltip("Turn the model at random around the vertical.")]
        public bool randomYaw = true;

        /// <summary>First model present, or null.</summary>
        public GameObject Model()
        {
            if (prefabs == null) return null;
            foreach (GameObject p in prefabs) if (p != null) return p;
            return null;
        }
    }

    [Header("FETCH items: first entry whose keyword is in the item name")]
    public Entry[] containers = new Entry[0];
    [Header("FETCH items matching nothing (no model = sack of primitives)")]
    public Entry defaultItem = new Entry { id = "sac", height = 0.45f };
    [Header("INTERACT: engraved ruin stone")]
    public Entry inscription = new Entry { id = "inscription", height = 1.3f, randomYaw = true };

    static QuestVisualProps cached;
    static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; loaded = false; }

    /// <summary>The asset from Resources, or null (items are sacks of primitives then).</summary>
    public static QuestVisualProps Load()
    {
        if (!loaded)
        {
            loaded = true;
            cached = Resources.Load<QuestVisualProps>(ResourcePath);
        }
        return cached;
    }

    /// <summary>The container for an item called <paramref name="objectName"/>, or null when nothing matches.</summary>
    public Entry Match(string objectName)
    {
        if (containers == null || string.IsNullOrEmpty(objectName)) return null;
        string[] words = Normalize(objectName).Split(new[] { '_', ' ', '-' }, System.StringSplitOptions.RemoveEmptyEntries);
        foreach (Entry e in containers)
        {
            if (e == null || e.keywords == null) continue;
            foreach (string k in e.keywords)
            {
                if (string.IsNullOrEmpty(k)) continue;
                foreach (string w in words) if (w.StartsWith(k, System.StringComparison.Ordinal)) return e;
            }
        }
        return null;
    }

    /// <summary>Lower case, accents removed (item names come from the AI: « boîte », « Coffre »).</summary>
    public static string Normalize(string s)
    {
        string d = s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(d.Length);
        foreach (char c in d)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }
}
