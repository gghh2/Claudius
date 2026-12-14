using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Single lookup for the UI icons (Assets/UI/Icons, « Icon_X » sprites, already
/// coloured: never tinted).
/// - <see cref="ForItem"/>: item / equipment id -> icon. Order: consumables
///   (ConsumableCatalog, survival), equipment
///   (<see cref="EquipmentDefinition.iconName"/> in EquipmentCatalog), then the
///   name convention below (keywords of the snake_case id), then Icon_Document
///   for readable items. Null when nothing fits: callers keep the slot empty.
/// - <see cref="Get"/>: an icon by name (Icon_Coins, Icon_Hourglass...).
/// - <see cref="Need"/>: survival gauge icons, for the HUD gauges.
/// Sprites: <see cref="ItemIconLibrary"/> (Resources/UI/ItemIconLibrary.asset,
/// rebuilt by Tools/Claudius/Dev/De-sci-fi/4 when icons are added).
/// Sizes: <see cref="ListSize"/> in lists, <see cref="DetailSize"/> in detail panes.
/// </summary>
public static class UIIcons
{
    public const float ListSize = 32f;
    public const float DetailSize = 64f;

    public const string Coins = "Icon_Coins";
    public const string Document = "Icon_Document";
    public const string Hourglass = "Icon_Hourglass";
    public const string Bed = "Icon_Bed";

    public enum SurvivalNeed { Health, Hunger, Thirst, Fatigue }

    /// <summary>Sprite of an icon by name (« Icon_Coins »), null if unknown.</summary>
    public static Sprite Get(string iconName) =>
        string.IsNullOrEmpty(iconName) ? null : ItemIconLibrary.Get(iconName);

    /// <summary>Survival gauge icon (Icon_Health, Icon_Hunger, Icon_Thirst, Icon_Fatigue).</summary>
    public static Sprite Need(SurvivalNeed need) => Get("Icon_" + need);

    /// <summary>Icon of an item or equipment id; <paramref name="readable"/>: a note / document.</summary>
    public static Sprite ForItem(string itemId, bool readable = false) => Get(IconNameForItem(itemId, readable));

    /// <summary>Icon name of an item id (library, then convention), null when nothing fits.</summary>
    public static string IconNameForItem(string itemId, bool readable = false)
    {
        if (!string.IsNullOrEmpty(itemId))
        {
            // Survival consumables: their catalogue entry decides (meat by prefix).
            ConsumableDefinition consumable = ConsumableCatalog.Get(itemId);
            if (consumable != null) return consumable.iconName;

            // Equipment: its catalogue entry decides (null = no icon yet, e.g. jumelles).
            EquipmentDefinition equipment = EquipmentCatalog.Get(itemId);
            if (equipment != null) return equipment.iconName;

            string[] tokens = Tokens(itemId);
            foreach (KeyValuePair<string[], string> rule in Convention)
                if (Matches(tokens, rule.Key)) return rule.Value;
        }
        return readable ? Document : null;
    }

    // Name convention: first rule whose words all appear in the id wins
    // (accents, case, plural « s » ignored). Specific rules first.
    // A new item: add its icon to the library asset, or a rule here.
    static readonly List<KeyValuePair<string[], string>> Convention = new List<KeyValuePair<string[], string>>
    {
        R("Icon_MeatCooked", "viande", "cuite"), R("Icon_MeatCooked", "viande", "grillee"), R("Icon_MeatCooked", "cooked"),
        R("Icon_MeatRaw", "viande"), R("Icon_MeatRaw", "meat"),
        R("Icon_SleepingBag", "sac", "couchage"), R("Icon_SleepingBag", "sleeping"),
        R("Icon_OilLantern", "lanterne"), R("Icon_OilLantern", "lantern"),
        R("Icon_NaturalistGuide", "guide"), R("Icon_NaturalistGuide", "naturaliste"),
        R("Icon_CarryBelt", "ceinture"), R("Icon_CarryBelt", "belt"),
        R("Icon_SwimSuit", "combinaison"), R("Icon_SwimSuit", "wetsuit"),
        R("Icon_Ration", "ration"),
        R("Icon_Flask", "gourde"), R("Icon_Flask", "flasque"), R("Icon_Flask", "flask"),
        R("Icon_Hide", "peau"), R("Icon_Hide", "cuir"), R("Icon_Hide", "hide"),
        R("Icon_Claw", "griffe"), R("Icon_Claw", "claw"), R("Icon_Claw", "dent"),
        R("Icon_Flint", "silex"), R("Icon_Flint", "flint"),
        R("Icon_Cartridge", "cartouche"), R("Icon_Cartridge", "munition"), R("Icon_Cartridge", "cartridge"),
        R("Icon_Rifle", "fusil"), R("Icon_Rifle", "carabine"), R("Icon_Rifle", "rifle"),
        R("Icon_Knife", "couteau"), R("Icon_Knife", "knife"),
        R("Icon_Arrow", "fleche"), R("Icon_Arrow", "arrow"),
        R("Icon_Bow", "arc"), R("Icon_Bow", "bow"),
        R("Icon_Spear", "lance"), R("Icon_Spear", "sagaie"), R("Icon_Spear", "spear"),
        R("Icon_Tent", "tente"), R("Icon_Tent", "tent"),
        R("Icon_Document", "note"), R("Icon_Document", "lettre"), R("Icon_Document", "message"),
        R("Icon_Document", "parchemin"), R("Icon_Document", "document"), R("Icon_Document", "carnet"),
        R("Icon_Document", "journal"), R("Icon_Document", "plan"), R("Icon_Document", "schema"),
    };

    static KeyValuePair<string[], string> R(string icon, params string[] words) =>
        new KeyValuePair<string[], string>(words, icon);

    static bool Matches(string[] tokens, string[] words)
    {
        foreach (string w in words)
            if (Array.IndexOf(tokens, w) < 0) return false;
        return true;
    }

    /// <summary>« Viandes_Grillées » -> { "viande", "grillee" }.</summary>
    static string[] Tokens(string id)
    {
        string d = id.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (char ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }
        string[] parts = sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length > 3 && parts[i].EndsWith("s")) parts[i] = parts[i].Substring(0, parts[i].Length - 1);
        return parts;
    }

    /// <summary>
    /// Square, untinted, non-raycast icon image (hidden when <paramref name="sprite"/> is null,
    /// the slot keeps its size so rows stay aligned).
    /// </summary>
    public static Image CreateImage(Transform parent, Sprite sprite, float size, string name = "Icon")
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        img.preserveAspect = true;
        img.color = Color.white;
        ((RectTransform)go.transform).sizeDelta = new Vector2(size, size);
        SetSprite(img, sprite);
        return img;
    }

    /// <summary>Assigns the sprite; an empty slot is invisible.</summary>
    public static void SetSprite(Image img, Sprite sprite)
    {
        if (img == null) return;
        img.sprite = sprite;
        img.enabled = sprite != null;
    }
}
