using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Item icons (Assets/UI/Icons/Icon_*.png) reachable at runtime by name.
/// The asset lives in Resources (Resources/UI/ItemIconLibrary.asset) and is
/// (re)built by the editor menu Tools/Claudius/Dev/De-sci-fi : construire la
/// bibliothèque d'icônes. Equipment points to its icon through
/// EquipmentDefinition.iconName (see EquipmentCatalog.IconFor).
/// Automatic renders of 3D models (Assets/UI/Icons/Auto/Icon_X_auto.png, Tools/Claudius/Docs)
/// stand in for a missing drawn icon: <see cref="Get"/>("Icon_X") returns the drawn Icon_X when
/// it exists, else Icon_X_auto. A drawn icon always wins.
/// </summary>
[CreateAssetMenu(fileName = "ItemIconLibrary", menuName = "Claudius/Item Icon Library")]
public class ItemIconLibrary : ScriptableObject
{
    public const string ResourcePath = "UI/ItemIconLibrary";
    /// <summary>Suffix of the automatic 3D renders (« Icon_Firewood_auto »).</summary>
    public const string AutoSuffix = "_auto";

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

    /// <summary>Forgets the loaded library (editor: after it was rebuilt with new icons).</summary>
    public static void Invalidate()
    {
        if (instance != null) instance.byName = null;   // Resources.Load gives back the same object: drop its map too
        instance = null;
        loadAttempted = false;
    }

    /// <summary>
    /// Sprite named <paramref name="iconName"/>, else its automatic render (« _auto »), or null
    /// (unknown name or library not built).
    /// </summary>
    public static Sprite Get(string iconName)
    {
        string shown = ShownName(iconName);
        return shown != null ? Lookup(shown) : null;
    }

    /// <summary>Name of the sprite <see cref="Get"/> returns: the drawn icon, else the « _auto » render, else null.</summary>
    public static string ShownName(string iconName)
    {
        if (string.IsNullOrEmpty(iconName)) return null;
        if (Lookup(iconName) != null) return iconName;
        if (!iconName.EndsWith(AutoSuffix, System.StringComparison.Ordinal) && Lookup(iconName + AutoSuffix) != null)
            return iconName + AutoSuffix;
        return null;
    }

    /// <summary>True when the drawn icon (not an automatic render) exists.</summary>
    public static bool HasDrawn(string iconName) => !string.IsNullOrEmpty(iconName) && Lookup(iconName) != null;

    static Sprite Lookup(string iconName)
    {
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
