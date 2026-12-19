using System.Collections.Generic;

/// <summary>
/// One piece of functional equipment sold in shops. Owning it changes gameplay
/// (see EquipmentEffects, Binoculars, FaunaScanner). Data only.
/// </summary>
public class EquipmentDefinition
{
    public string id;            // snake_case, also the ShopItem.itemName
    public string displayName;   // French, shown in UI
    public string description;   // French, short, shown in the shop
    public int basePrice;        // credits, before the per-shop +/-10 % variation
    public string usageHint;     // French, shown on purchase; keys as %Action% tokens: show UsageHint, not this

    /// <summary>The hint with its keys named for the device in use (« maintenir E » / « maintenir B »).</summary>
    public string UsageHint => GameInput.Expand(usageHint);
    public string[] sellerRoleKeywords; // lower-case fragments of NPC roles likely to sell it
    public string iconName;      // sprite name in ItemIconLibrary (Assets/UI/Icons/Icon_*.png), null = none yet
    public bool notSold;         // never on the shelves (given at start: the hunting knife)

    public EquipmentDefinition(string id, string displayName, string description, int basePrice,
        string usageHint, params string[] sellerRoleKeywords)
    {
        this.id = id;
        this.displayName = displayName;
        this.description = description;
        this.basePrice = basePrice;
        this.usageHint = usageHint;
        this.sellerRoleKeywords = sellerRoleKeywords;
    }
}

/// <summary>
/// Static table of the equipment the player can buy. Prices are balanced
/// against QuestRewardScale (a typical quest pays 40-100 credits): the cheapest
/// item costs about 1-2 quests, the most expensive 4-5.
/// Tune prices and effects here only (effect values: EquipmentEffects / item components).
/// </summary>
public static class EquipmentCatalog
{
    public const string Binoculars = "jumelles";
    public const string OilLantern = "lanterne_a_huile";
    public const string Wetsuit = "combinaison_etanche";
    /// <summary>
    /// « Carnet du naturaliste »: the fauna notebook (K) and the identification of the creature aimed at (N), one
    /// object (user decision 2026-12-18, BUG-20261218-104651). Given at the start of a new game; without it, neither K
    /// nor N, and nothing is noted. The id stays the old guide's (data: saves, shops).
    /// </summary>
    public const string NaturalistGuide = "guide_du_naturaliste";
    public const string CarryBelt = "ceinture_de_portage";
    /// <summary>No effect of its own: the fossil-hunt quest checks PlayerEquipment.Has(DiggingShovel) to allow digging.</summary>
    public const string DiggingShovel = "pelle_de_fouille";
    /// <summary>Breaks stones off the big rocks (GatherKind.Boulder, MaterialCatalog); carried on the back (PlayerBackGear).</summary>
    public const string Pickaxe = "pioche";
    /// <summary>Fells and bucks trees (PlayerLumber, SPEC_bucheronnage §6); the billets go on the shoulder, not in the bag.</summary>
    public const string Axe = LumberConfig.AxeId;
    // Survival (SPEC_survie P2): flask charges live in PlayerVitals; tent + bedroll = PlayerCamp.
    public const string Flask = "gourde";
    /// <summary>Wicker back basket: carried on the back (PlayerBackGear). No carrying limit exists yet, so it is cosmetic.</summary>
    public const string BackBasket = "hotte";
    public const string Tent = "tente";
    public const string Bedroll = "sac_de_couchage";
    /// <summary>The player's own fire (P3); no effect in P2.</summary>
    public const string FlintAndTinder = "silex_et_amadou";
    // Hunting weapons (SPEC_survie P3): combat numbers in WeaponCatalog, same ids. No firearm (2026-12-16).
    public const string HuntingKnife = WeaponCatalog.Knife;
    public const string Spear = WeaponCatalog.Spear;
    public const string HuntingBow = WeaponCatalog.Bow;
    /// <summary>
    /// « Carte du pays »: the colonists' hand-drawn map. Owning it lifts the map fog around every hamlet and major
    /// place (CountryMap, read by MapExplorationTracker); the places stay to be discovered on foot.
    /// </summary>
    public const string CountryMap = "carte_du_pays";

    static readonly List<EquipmentDefinition> all = new List<EquipmentDefinition>
    {
        new EquipmentDefinition(Binoculars, "Jumelles",
            "Optique de prospecteur, grossissement x3.", 120,
            "maintenir %Observe% pour observer de loin (vue rapprochée)",
            "explorat", "chasseu", "eclaireu", "éclaireu", "guide", "pisteu", "garde", "marchand", "negociant", "négociant")
            { iconName = "Icon_Binoculars" },
        new EquipmentDefinition(OilLantern, "Lanterne à huile",
            "Mèche et réflecteur de cuivre : votre torche porte plus loin.", 150,
            "votre torche [%Torch%] éclaire plus loin",
            "forgeron", "artisan", "charron", "retameu", "rétameu", "mecanicien", "mécanicien", "marchand", "tavern", "auberg")
            { iconName = "Icon_OilLantern" },
        new EquipmentDefinition(Wetsuit, "Tenue de nage",
            "Tenue de nage en peau huilée : on nage plus vite et plus longtemps.", 180,
            "nage plus rapide et moins épuisante",
            "pecheu", "pêcheu", "plongeu", "batelier", "passeu", "marin", "tailleu", "couturi", "tanneu", "marchand")
            { iconName = "Icon_SwimSuit" },
        new EquipmentDefinition(NaturalistGuide, "Carnet du naturaliste",
            "Carnet de terrain relié de cuir, avec ses planches : on y note les bêtes observées, on reconnaît " +
            "celle qu'on vise et on mesure sa taille.", 60,
            "%FaunaNotebook% : ouvrir le carnet (une bête gardée en vue quelques secondes s'y note seule) ; %Identify% en visant une bête " +
            "(jusqu'à 120 m) : son nom, sa distance, et une observation notée avec sa taille exacte",
            "scientifi", "biolog", "naturalist", "chasseu", "druide", "herbori", "explorat", "archeolog", "archéolog")
            { iconName = "Icon_NaturalistGuide" },
        new EquipmentDefinition(CarryBelt, "Ceinture de portage",
            "Cuir et sangles qui répartissent la charge : endurance +50 %, récupération plus rapide.", 300,
            "endurance augmentée en permanence",
            "medecin", "médecin", "apothicai", "alchimist", "soigneu", "guerisseu", "guérisseu", "tanneu", "sellier", "armurier", "marchand")
            { iconName = "Icon_CarryBelt" },
        new EquipmentDefinition(DiggingShovel, "Pelle de fouille",
            "Indispensable pour dégager les fossiles enfouis.", 100,
            "permet de déterrer les fossiles",
            "explorat", "scientifi", "archeolog", "archéolog", "paleonto", "paléonto", "marchand", "negociant", "négociant")
            { iconName = "Icon_Shovel" },
        new EquipmentDefinition(Pickaxe, "Pioche",
            "Fer forgé emmanché de bois dur : on casse les gros rochers pour en tirer des pierres.", 40,
            "devant un gros rocher : maintenir %Interact% pour casser des pierres (parfois un silex dans les éboulis) ; se forge aussi chez le forgeron",
            "forgeron", "forgeu", "retameu", "rétameu", "ferronn", "mineur", "carrier", "tailleur de pierre", "macon", "maçon")
            { iconName = "Icon_Pickaxe" },
        new EquipmentDefinition(Axe, "Hache de bûcheron",
            "Fer lourd emmanché de frêne : on abat un arbre, on le débite en billes et on les porte à l'épaule jusqu'au tas de bois.", 45,
            "devant un arbre : maintenir %Interact% pour abattre ; devant un tronc couché : maintenir %Interact% pour débiter",
            "forgeron", "forgeu", "retameu", "rétameu", "ferronn", "bucheron", "bûcheron")
            { iconName = "Icon_Axe" },
        new EquipmentDefinition(Flask, "Gourde",
            "Gourde de cuir cousue : trois bonnes gorgées, se remplit à toute eau claire.", 30,
            "%Flask:touche X% pour boire, se remplit au bord de l'eau (%Interact%)",
            "marchand", "negociant", "négociant", "colporteu", "tanneu", "sellier", "pecheu", "pêcheu", "auberg", "tavern")
            { iconName = "Icon_Flask" },
        new EquipmentDefinition(BackBasket, "Hotte d'osier",
            "Panier d'osier tressé à bretelles, porté dans le dos : de quoi ramener sa cueillette.", 18,
            "se porte dans le dos ; se fabrique aussi à la main (6 branches, 4 fibres)",
            "marchand", "negociant", "négociant", "colporteu", "vannier", "cueilleu", "herbori", "fermier", "paysan")
            { iconName = "Icon_BackBasket" },
        new EquipmentDefinition(Tent, "Tente",
            "Toile huilée et piquets : un abri pour la nuit, loin des villages.", 45,
            "avec un sac de couchage : dormir (%TimeSkip%) hors des villages monte le campement",
            "marchand", "negociant", "négociant", "colporteu", "tailleu", "couturi", "tanneu", "chasseu", "explorat")
            { iconName = "Icon_Tent" },
        new EquipmentDefinition(Bedroll, "Sac de couchage",
            "Laine et peau : on dort mieux qu'à même le sol.", 25,
            "avec une tente : dormir (%TimeSkip%) hors des villages monte le campement",
            "marchand", "negociant", "négociant", "colporteu", "tailleu", "couturi", "tanneu", "chasseu", "auberg")
            { iconName = "Icon_SleepingBag" },
        new EquipmentDefinition(FlintAndTinder, "Silex et amadou",
            "De quoi allumer un feu de camp.", 8,
            "fabrication (%Craft%) : avec un fagot, un feu de camp devant soi (il n'est pas consommé)",
            "marchand", "colporteu", "forgeron", "chasseu", "explorat", "druide")
            { iconName = "Icon_Flint" },
        // Fishing (SPEC_peche §4.1): the lines are sold by fishers and merchants, the fish spear is made only.
        new EquipmentDefinition(FishCatalog.Line, "Ligne de pêche",
            "Canne de branche, fil de fibre tressée, un hameçon : pêcher au bord de l'eau.", 20,
            "%WeaponSlots:touche 4% pour prendre la canne en main ; au bord de l'eau, visez l'eau : maintenir %Interact% pour lancer, relâcher %Interact% à la touche (hameçons)",
            "pecheu", "pêcheu", "marchand", "colporteu")
            { iconName = "Icon_FishingLine" },
        new EquipmentDefinition(FishCatalog.StrongLine, "Ligne renforcée",
            "Fil doublé de cuir : elle tient le grand dos-vert sans casser.", 45,
            "comme la ligne de pêche (%WeaponSlots:touche 4% pour la prendre en main), mais elle ne casse pas sur les gros poissons",
            "pecheu", "pêcheu")
            { iconName = "Icon_FishingLine" },
        new EquipmentDefinition(FishCatalog.FishSpear, "Foëne",
            "Harpon de bois à trois pointes de silex.", 25,
            "dans l'eau jusqu'aux genoux : maintenir %Interact% 3 s, puis le coup part (anguilles, galets-gris)")
            { iconName = "Icon_FishSpear", notSold = true },
        new EquipmentDefinition(HuntingKnife, "Couteau de chasse",
            "Lame courte et solide : achever, dépecer.", 15,
            "%WeaponSlots:touche 1% pour l'avoir en main, %Attack:clic gauche% pour frapper ; dépecer (%Interact%) une carcasse")
            { iconName = "Icon_Knife", notSold = true },
        new EquipmentDefinition(Spear, "Lance",
            "Hampe de frêne et pointe de fer : on frappe, ou on la lance.", 35,
            "%WeaponSlots:touche 2% ; %Attack:clic% : estoc, maintenir puis relâcher : lancer (à ramasser ensuite, %Interact%)",
            "armurier", "forgeron", "chasseu", "pisteu", "trappeu")
            { iconName = "Icon_Spear" },
        new EquipmentDefinition(HuntingBow, "Arc de chasse",
            "Arc d'if, silencieux. Il faut des flèches.", 90,
            "%WeaponSlots:touche 3% ; maintenir %Attack:le clic% pour bander, relâcher pour tirer (flèches)",
            "armurier", "chasseu", "pisteu", "trappeu", "archer")
            { iconName = "Icon_Bow" },
        new EquipmentDefinition(CountryMap, "Carte du pays",
            "Relevé à la main par les premiers colons, sur peau tannée : les hameaux, les grands lieux, les sentiers qui les relient.", 70,
            "votre carte (%Map%) montre les abords de chaque hameau et des grands lieux ; à vous d'aller les voir",
            "explorat", "cartograph", "guide", "eclaireu", "éclaireu", "pisteu", "colporteu", "marchand", "negociant", "négociant"),
    };

    public static IReadOnlyList<EquipmentDefinition> All => all;

    // Ids renamed by the de-sci-fi pass (2026-12-14): old saves and old shop
    // catalogues still hold them. combinaison_etanche kept its id.
    static readonly Dictionary<string, string> LegacyIds = new Dictionary<string, string>
    {
        { "lanterne_a_plasma", OilLantern },
        { "scanner_faune", NaturalistGuide },
        { "module_endurance", CarryBelt },
    };

    /// <summary>Current id of an equipment id (old ids are migrated); other ids are returned unchanged.</summary>
    public static string ResolveId(string id)
    {
        id = ItemIdMigration.Resolve(id);   // ordinary items renamed too (baume_de_healing -> baume_de_soin)
        string current;
        return !string.IsNullOrEmpty(id) && LegacyIds.TryGetValue(id, out current) ? current : id;
    }

    /// <summary>Definition of an equipment id (old ids accepted), or null.</summary>
    public static EquipmentDefinition Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        id = ResolveId(id);
        foreach (var def in all)
            if (def.id == id) return def;
        return null;
    }

    /// <summary>Icon of an equipment id, or null (no icon yet, or library not built).</summary>
    public static UnityEngine.Sprite IconFor(string id)
    {
        EquipmentDefinition def = Get(id);
        return def != null ? ItemIconLibrary.Get(def.iconName) : null;
    }

    public static bool IsEquipment(string id) => Get(id) != null;
}
