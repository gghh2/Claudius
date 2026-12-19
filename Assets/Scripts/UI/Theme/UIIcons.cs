using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Single lookup for the UI icons (Assets/UI/Icons, « Icon_X » sprites, already
/// coloured: never tinted).
/// - <see cref="ForItem"/>: item / equipment id -> icon, never empty for a known or
///   invented id (no more initials). Resolution (<see cref="Resolve"/>):
///   1. the catalogue entry (ConsumableCatalog, EquipmentCatalog, WeaponCatalog hunt
///      items, MaterialCatalog, then the CraftingCatalog recipe that makes the id);
///   2. the name convention below (keywords of the snake_case id, word families);
///   3. Icon_Document for readable items;
///   4. a generic icon of the item's category (<see cref="ShopGoods.Classify"/>).
///   Each wanted icon is tried as delivered (« Icon_X »), then as its automatic 3D
///   render (« Icon_X_auto », <see cref="ItemIconLibrary"/>), then through
///   <see cref="Substitutes"/> (an icon not drawn yet borrows a close one).
/// - <see cref="Get"/>: an icon by name (Icon_Coins, Icon_Hourglass...).
/// - <see cref="Need"/>: survival gauge icons, for the HUD gauges.
/// Missing icons are listed by Tools/Claudius/Docs/Icônes manquantes (IMAGE_REQUESTS.md).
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
    /// <summary>Last resort for an item nothing describes (a canvas bag).</summary>
    public const string Generic = "Icon_DroppedBag";

    public enum SurvivalNeed { Health, Hunger, Thirst, Fatigue }

    /// <summary>Where the icon of an item comes from.</summary>
    public enum IconSource { None, Catalog, Convention, Readable, Category }

    /// <summary>
    /// Result of <see cref="Resolve"/>: <see cref="wanted"/> is the icon the item should have
    /// (null when only its category is known), <see cref="resolved"/> the sprite name actually
    /// shown (may be an « _auto » render or a substitute).
    /// </summary>
    public struct IconResolution
    {
        public string wanted;
        public string resolved;
        public IconSource source;

        /// <summary>The icon shown is not the item's own drawn icon (auto render, substitute, category).</summary>
        public bool IsFallback => resolved == null || wanted == null || resolved != wanted;
        public bool IsAuto => resolved != null && resolved.EndsWith(ItemIconLibrary.AutoSuffix, StringComparison.Ordinal);
    }

    /// <summary>Sprite of an icon by name (« Icon_Coins »), null if unknown.</summary>
    public static Sprite Get(string iconName) =>
        string.IsNullOrEmpty(iconName) ? null : ItemIconLibrary.Get(iconName);

    /// <summary>
    /// Sprite shown for a wanted icon name: the drawn icon, its « _auto » render, a substitute,
    /// else the generic bag. For names that are not item ids (recipe icons: Icon_Campfire).
    /// </summary>
    public static Sprite Shown(string iconName) =>
        Get(TryShow(iconName, out string shown) ? shown : Generic);

    /// <summary>Survival gauge icon (Icon_Health, Icon_Hunger, Icon_Thirst, Icon_Fatigue).</summary>
    public static Sprite Need(SurvivalNeed need) => Get("Icon_" + need);

    /// <summary>Icon of an item or equipment id; <paramref name="readable"/>: a note / document.</summary>
    public static Sprite ForItem(string itemId, bool readable = false) => Get(Resolve(itemId, readable).resolved);

    /// <summary>Name of the icon shown for an item id, null for an empty id.</summary>
    public static string IconNameForItem(string itemId, bool readable = false) => Resolve(itemId, readable).resolved;

    /// <summary>Full resolution of an item's icon (see the class summary).</summary>
    public static IconResolution Resolve(string itemId, bool readable = false)
    {
        var r = new IconResolution();
        if (string.IsNullOrEmpty(itemId)) return r;

        string catalog = CatalogIcon(itemId);
        string convention = ConventionIcon(itemId);
        // An item no catalogue or rule knows (shop inventions) takes the icon named after its id
        // when one is drawn: « anneau_de_fer » -> Icon_AnneauDeFer (the name « Icônes manquantes » asks for).
        string named = catalog == null && convention == null && ItemIconLibrary.HasDrawn(NamedIcon(itemId)) ? NamedIcon(itemId) : null;
        r.wanted = catalog ?? convention ?? named ?? (readable ? Document : null);

        if (TryShow(catalog, out r.resolved)) { r.source = IconSource.Catalog; return r; }
        if (TryShow(convention, out r.resolved)) { r.source = IconSource.Convention; return r; }
        if (TryShow(named, out r.resolved)) { r.source = IconSource.Convention; return r; }
        if (readable && TryShow(Document, out r.resolved)) { r.source = IconSource.Readable; return r; }
        if (TryShow(CategoryIcon(itemId), out r.resolved) || TryShow(Generic, out r.resolved)) r.source = IconSource.Category;
        return r;
    }

    /// <summary>The icon of the catalogue entry, null when no catalogue knows the id.</summary>
    public static string CatalogIcon(string itemId)
    {
        ConsumableDefinition consumable = ConsumableCatalog.Get(itemId);
        if (consumable != null) return consumable.iconName;
        EquipmentDefinition equipment = EquipmentCatalog.Get(itemId);
        if (equipment != null && !string.IsNullOrEmpty(equipment.iconName)) return equipment.iconName;
        HuntItemDefinition huntItem = WeaponCatalog.GetItem(itemId);
        if (huntItem != null) return huntItem.iconName;
        MaterialDefinition material = MaterialCatalog.Get(itemId);
        if (material != null && !string.IsNullOrEmpty(material.iconName)) return material.iconName;
        foreach (CraftRecipe recipe in CraftingCatalog.All)
            if (recipe.outputId == itemId && !string.IsNullOrEmpty(recipe.iconName)) return recipe.iconName;
        return null;
    }

    /// <summary>Icon named after the id, as « Icônes manquantes » lists it: anneau_de_fer -> Icon_AnneauDeFer.</summary>
    public static string NamedIcon(string itemId)
    {
        var sb = new StringBuilder("Icon_");
        foreach (string part in itemId.Trim().Split('_'))
            if (part.Length > 0) sb.Append(char.ToUpperInvariant(part[0])).Append(part.Substring(1));
        return sb.ToString();
    }

    /// <summary>The icon of the first convention rule matching the id, or null.</summary>
    public static string ConventionIcon(string itemId)
    {
        string[] tokens = Tokens(itemId);
        foreach (KeyValuePair<string[], string> rule in Convention)
            if (Matches(tokens, rule.Key)) return rule.Value;
        return null;
    }

    /// <summary>Generic icon of the item's category (shop classification), never null.</summary>
    public static string CategoryIcon(string itemId)
    {
        ShopGoods.Good good = ShopGoods.Classify(itemId);
        switch (good.kind)
        {
            case ShopGoodKind.Ammunition: return "Icon_Arrow";
            case ShopGoodKind.Water: return "Icon_Flask";
            case ShopGoodKind.Service: return Coins;
            case ShopGoodKind.Hamlet:
                switch (good.resource)
                {
                    case HamletResource.Food: return "Icon_Ration";
                    case HamletResource.Firewood: return "Icon_Firewood";
                    case HamletResource.Hides: return "Icon_Hide";
                    default: return "Icon_Herbs";
                }
            default: return Generic;
        }
    }

    /// <summary>
    /// Shows <paramref name="iconName"/>, its « _auto » render, or a substitute (and theirs).
    /// False when none exists in the library.
    /// </summary>
    static bool TryShow(string iconName, out string shown)
    {
        for (int guard = 0; guard < 4 && !string.IsNullOrEmpty(iconName); guard++)
        {
            if (ItemIconLibrary.Get(iconName) != null) { shown = ItemIconLibrary.ShownName(iconName); return true; }
            if (!Substitutes.TryGetValue(iconName, out iconName)) break;
        }
        shown = null;
        return false;
    }

    /// <summary>Public string field or property <paramref name="member"/> of an object, or null.</summary>
    public static string ReadString(object o, string member)
    {
        if (o == null) return null;
        Type t = o.GetType();
        FieldInfo f = t.GetField(member, BindingFlags.Public | BindingFlags.Instance);
        if (f != null && f.FieldType == typeof(string)) return (string)f.GetValue(o);
        PropertyInfo p = t.GetProperty(member, BindingFlags.Public | BindingFlags.Instance);
        if (p != null && p.PropertyType == typeof(string)) return (string)p.GetValue(o, null);
        return null;
    }

    // ───────────────────────── Convention ─────────────────────────

    // Name convention: first rule whose words all appear in the id wins
    // (accents, case, plural « s » ignored). Specific rules first.
    // A new item: add its icon to Assets/UI/Icons, or a rule here.
    static readonly List<KeyValuePair<string[], string>> Convention = new List<KeyValuePair<string[], string>>
    {
        // Fishing (SPEC_peche, sheet v3): ids planned, not in the catalogues yet. Cooked and dried
        // before the trophy (« poisson_grille_grand_dos_vert » is cooked), the trophy before raw fish.
        R("Icon_FishCooked", "poisson", "grille"), R("Icon_FishCooked", "poisson", "cuit"),
        R("Icon_FishDried", "poisson", "seche"), R("Icon_FishDried", "poisson", "fume"),
        R("Icon_FishTrophy", "dos", "vert"),
        R("Icon_FishRaw", "poisson"), R("Icon_FishRaw", "anguille"), R("Icon_FishRaw", "fish"),
        R("Icon_FishingLine", "ligne", "peche"), R("Icon_FishingLine", "ligne", "renforcee"), R("Icon_FishingLine", "canne"),
        R("Icon_FishSpear", "foene"), R("Icon_FishSpear", "harpon"),
        R("Icon_Hooks", "hamecon"),
        R("Icon_MeatCooked", "viande", "cuite"), R("Icon_MeatCooked", "viande", "grillee"), R("Icon_MeatCooked", "cooked"),
        R("Icon_MeatRaw", "viande"), R("Icon_MeatRaw", "meat"),
        R("Icon_SleepingBag", "sac", "couchage"), R("Icon_SleepingBag", "sleeping"),
        R("Icon_FoodSack", "sac", "vivre"), R("Icon_FoodSack", "sac", "provision"),
        R("Icon_OilLantern", "lanterne"), R("Icon_OilLantern", "lantern"),
        R("Icon_NaturalistGuide", "guide"), R("Icon_NaturalistGuide", "naturaliste"),
        R("Icon_CarryBelt", "ceinture"), R("Icon_CarryBelt", "belt"),
        R("Icon_SwimSuit", "combinaison"), R("Icon_SwimSuit", "wetsuit"),
        R("Icon_Ration", "ration"),
        R("Icon_Ration", "pain"), R("Icon_Ration", "galette"), R("Icon_Ration", "fromage"), R("Icon_Ration", "fruit"),
        R("Icon_Infusion", "infusion"), R("Icon_Infusion", "tisane"), R("Icon_Infusion", "onguent"), R("Icon_Infusion", "baume"),
        R("Icon_Poultice", "cataplasme"),
        R("Icon_Bandage", "bandage"), R("Icon_Bandage", "pansement"),
        R("Icon_Flask", "gourde"), R("Icon_Flask", "flasque"), R("Icon_Flask", "flask"),
        R("Icon_Bottle", "bouteille"), R("Icon_Bottle", "fiole"),
        R("Icon_Hide", "peau"), R("Icon_Leather", "cuir"), R("Icon_Hide", "hide"),
        R("Icon_Claw", "griffe"), R("Icon_Claw", "claw"), R("Icon_Claw", "dent"),
        R("Icon_Flint", "silex", "amadou"), R("Icon_FlintStone", "silex"), R("Icon_Flint", "flint"),
        R("Icon_Arrow", "munition"),
        R("Icon_Knife", "couteau"), R("Icon_Knife", "knife"),
        R("Icon_ArrowIron", "fleche", "ferree"), R("Icon_ArrowIron", "pointe", "fer"),
        R("Icon_ArrowFlake", "fleche", "eclat"), R("Icon_StoneFlake", "eclat"),
        R("Icon_Stone", "pierre"), R("Icon_Stone", "caillou"),
        R("Icon_Arrow", "fleche"), R("Icon_Arrow", "arrow"),
        R("Icon_Bow", "arc"), R("Icon_Bow", "bow"),
        R("Icon_Spear", "lance"), R("Icon_Spear", "sagaie"), R("Icon_Spear", "spear"),
        R("Icon_Campfire", "feu", "camp"), R("Icon_Campfire", "campfire"),
        R("Icon_Tent", "tente"), R("Icon_Tent", "tent"),
        R("Icon_Shovel", "pelle"),
        R("Icon_Hammer", "marteau"), R("Icon_Axe", "hache"), R("Icon_Pickaxe", "pioche"),
        R("Icon_BackBasket", "hotte"), R("Icon_Basket", "panier"), R("Icon_Bucket", "seau"), R("Icon_Plank", "planche"),
        R("Icon_Document", "schema", "charbon"), // lore note « Schéma au charbon », not firewood
        R("Icon_Firewood", "fagot"), R("Icon_Firewood", "buche"), R("Icon_Firewood", "charbon"), R("Icon_Firewood", "bois"),
        R("Icon_Branch", "branche"), R("Icon_Branch", "baton"),
        R("Icon_Fiber", "fibre"), R("Icon_Fiber", "liane"), R("Icon_Fiber", "corde"),
        R("Icon_Resin", "resine"), R("Icon_Resin", "seve"),
        R("Icon_Herbs", "herbe"), R("Icon_Herbs", "feuille"), R("Icon_Herbs", "tige"), R("Icon_Herbs", "fleur"),
        R("Icon_Herbs", "racine"), R("Icon_Herbs", "rameau"), R("Icon_Herbs", "plante"),
        R("Icon_Relic", "relique"), R("Icon_Relic", "fossile"), R("Icon_Relic", "talisman"), R("Icon_Relic", "amulette"),
        R("Icon_Document", "note"), R("Icon_Document", "lettre"), R("Icon_Document", "message"),
        R("Icon_Document", "parchemin"), R("Icon_Document", "document"), R("Icon_Document", "carnet"),
        R("Icon_Document", "journal"), R("Icon_Document", "plan"), R("Icon_Document", "schema"),
        R("Icon_Document", "carte"), R("Icon_Document", "manuscrit"),
        // Lore notes (LoreContentLibrary titles: « Ordre de mission », « Reçu froissé »...). A save
        // keeps only their name, so after a load they are no longer « readable »: the title says it.
        R("Icon_Document", "ordre"), R("Icon_Document", "page"), R("Icon_Document", "recu"),
        R("Icon_Document", "bordereau"), R("Icon_Document", "liste"), R("Icon_Document", "priere"),
        R("Icon_Document", "inscription"), R("Icon_Document", "avertissement"), R("Icon_Document", "chant"),
        R("Icon_Document", "rapport"), R("Icon_Document", "registre"),
    };

    /// <summary>
    /// Icons not drawn yet borrow a close existing one (after their own « _auto » render).
    /// A real icon dropped in Assets/UI/Icons replaces the substitute at once.
    /// </summary>
    static readonly Dictionary<string, string> Substitutes = new Dictionary<string, string>
    {
        { "Icon_Infusion", "Icon_Flask" },
        { "Icon_Bottle", "Icon_Flask" },
        { "Icon_Poultice", "Icon_Herbs" },
        { "Icon_FoodSack", "Icon_Ration" },
        { "Icon_Leather", "Icon_Hide" },
        { "Icon_FlintStone", "Icon_Flint" },
        { "Icon_ArrowIron", "Icon_Arrow" },
        { "Icon_ArrowFlake", "Icon_Arrow" },
        { "Icon_StoneFlake", "Icon_FlintStone" },
        { "Icon_Stone", "Icon_FlintStone" },
        { "Icon_Campfire", "Icon_Firewood" },
        { "Icon_Branch", "Icon_Firewood" },
        { "Icon_Fiber", "Icon_Herbs" },
        { "Icon_Bandage", Generic },
        { "Icon_Resin", Generic },
        { "Icon_Herbs", Generic },
        { "Icon_Firewood", Generic },
        { "Icon_Relic", Generic },
        { "Icon_FishCooked", "Icon_MeatCooked" },
        { "Icon_FishRaw", "Icon_MeatRaw" },
        { "Icon_FishDried", "Icon_Ration" },
        { "Icon_FishTrophy", "Icon_FishRaw" },
        { "Icon_FishingLine", "Icon_Fiber" },
        { "Icon_FishSpear", "Icon_Spear" },
        { "Icon_BackBasket", "Icon_Basket" },
        { "Icon_Basket", "Icon_Fiber" },
        { "Icon_Hooks", "Icon_Claw" },
        { "Icon_Pickaxe", "Icon_Shovel" },
    };

    /// <summary>Every icon name the convention and the substitutes can ask for (missing-icon report).</summary>
    public static IEnumerable<string> ConventionIconNames()
    {
        var seen = new HashSet<string>();
        foreach (KeyValuePair<string[], string> rule in Convention)
            if (seen.Add(rule.Value)) yield return rule.Value;
    }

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
