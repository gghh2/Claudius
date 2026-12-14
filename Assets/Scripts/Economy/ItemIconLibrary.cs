using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Item icons (Assets/UI/Icons/Icon_*.png) reachable at runtime by name.
/// The asset lives in Resources (Resources/UI/ItemIconLibrary.asset) and is
/// (re)built by the editor menu Tools/Claudius/Dev/De-sci-fi : construire la
/// bibliothèque d'icônes. Equipment points to its icon through
/// EquipmentDefinition.iconName (see EquipmentCatalog.IconFor).
/// </summary>
[CreateAssetMenu(fileName = "ItemIconLibrary", menuName = "Claudius/Item Icon Library")]
public class ItemIconLibrary : ScriptableObject
{
    public const string ResourcePath = "UI/ItemIconLibrary";

    [System.Serializable]
    public class Entry
    {
        public string name;   // file name without extension, e.g. Icon_OilLantern
        public Sprite sprite;
    }

    public List<Entry> icons = new List<Entry>();

    static ItemIconLibrary instance;
    static bool loadAttempted;
    Dictionary<string, Sprite> byName;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; loadAttempted = false; }

    /// <summary>Sprite named <paramref name="iconName"/>, or null (unknown name or library not built).</summary>
    public static Sprite Get(string iconName)
    {
        if (string.IsNullOrEmpty(iconName)) return null;
        if (instance == null && !loadAttempted)
        {
            loadAttempted = true;
            instance = Resources.Load<ItemIconLibrary>(ResourcePath);
        }
        if (instance == null) return null;
        if (instance.byName == null)
        {
            instance.byName = new Dictionary<string, Sprite>();
            foreach (Entry e in instance.icons)
                if (e != null && !string.IsNullOrEmpty(e.name) && e.sprite != null) instance.byName[e.name] = e.sprite;
        }
        Sprite s;
        return instance.byName.TryGetValue(iconName, out s) ? s : null;
    }

    void OnValidate() { byName = null; }
}
