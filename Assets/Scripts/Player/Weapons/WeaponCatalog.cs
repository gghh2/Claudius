using System.Collections.Generic;

/// <summary>What the player can hold (<see cref="PlayerWeapon"/>): the three weapons, and the fishing rod (not a weapon).
/// No firearm in the colony (user decision 2026-12-16): the rifle is gone, taken out of the saves without compensation (<see cref="ItemIdMigration"/>).</summary>
public enum WeaponKind { Knife, Spear, Bow, Rod }

/// <summary>
/// One hunting weapon (SPEC_survie §1.9). Data only. Owning it = the equipment of the same id
/// (<see cref="EquipmentCatalog"/>: price, shop, icon); this table holds the combat numbers.
/// Damage is in bite units (see <see cref="DamageInfo"/>).
/// </summary>
public class WeaponDefinition
{
    public string id;
    public WeaponKind kind;
    public string displayName;
    public float damage;
    public float range;
    /// <summary>Seconds between two attacks.</summary>
    public float cooldown;
    /// <summary>Inventory item spent per attack (fleche); null = none.</summary>
    public string ammoId;
    /// <summary>No sound for the fauna (stealth).</summary>
    public bool silent;
    /// <summary>A hit near the head deals ×2.</summary>
    public bool headshotBonus;
    /// <summary>Spear only: thrown (hold the click), damage and range of the throw.</summary>
    public float throwDamage, throwRange;
    /// <summary>Number key (1-3, 4 = the fishing rod; user decision 2026-12-16, it was 5 while the rifle had 4).</summary>
    public int slot;

    public bool IsRanged { get { return kind == WeaponKind.Bow; } }
}

/// <summary>Ammunition and trophies: inventory items that are neither food nor equipment. Data only.</summary>
public class HuntItemDefinition
{
    public string id;
    public string displayName;
    public string description;
    public int basePrice;
    public string iconName;
    public string[] sellerRoleKeywords;

    public HuntItemDefinition(string id, string displayName, string description, int basePrice, string iconName,
        params string[] sellerRoleKeywords)
    {
        this.id = id;
        this.displayName = displayName;
        this.description = description;
        this.basePrice = basePrice;
        this.iconName = iconName;
        this.sellerRoleKeywords = sellerRoleKeywords;
    }
}

/// <summary>What a butchered animal gives (SPEC_survie §2.3 / §2.4).</summary>
public class HuntYield
{
    public CreatureSpeciesId species;
    /// <summary>Suffix of the meat ids: viande_crue_ + word.</summary>
    public string word;
    /// <summary>Raw meat portions from a whole adult carcass.</summary>
    public int portions;
    /// <summary>Trophy item (only from an animal killed by a human).</summary>
    public string trophyId;

    public HuntYield(CreatureSpeciesId species, string word, int portions, string trophyId)
    {
        this.species = species;
        this.word = word;
        this.portions = portions;
        this.trophyId = trophyId;
    }

    public string RawMeatId { get { return ConsumableCatalog.RawMeatPrefix + word; } }
    public string CookedMeatId { get { return ConsumableCatalog.CookedMeatPrefix + word; } }
}

/// <summary>
/// Static tables of the hunt: the three weapons (knife, spear, bow), ammunition, trophies and butchering yields.
/// Same shape as <see cref="EquipmentCatalog"/>; tune the numbers here only.
/// </summary>
public static class WeaponCatalog
{
    public const string Knife = "couteau_de_chasse";
    public const string Spear = "lance";
    public const string Bow = "arc_de_chasse";

    public const string Arrow = "fleche";
    /// <summary>Iron-tipped arrow, made at the forge (Lot C2): <see cref="IronArrowDamageFactor"/> × the bow damage. Shot first.</summary>
    public const string IronArrow = "fleche_ferree";
    public const float IronArrowDamageFactor = 1.3f;
    /// <summary>
    /// Stone-flake arrow (lot « ressources »): a point knapped from two stones, by hand, when there is no flint.
    /// <see cref="FlakeArrowDamageFactor"/> × the bow damage, recovered less often (<see cref="FlakeArrowRecoverChance"/>:
    /// the flake snaps). Shot last.
    /// </summary>
    public const string FlakeArrow = "fleche_eclat";
    public const float FlakeArrowDamageFactor = 0.85f;
    public const float FlakeArrowRecoverChance = 0.45f;
    /// <summary>An arrow that hit can be picked up again with this probability.</summary>
    public const float ArrowRecoverChance = 0.6f;

    /// <summary>Bow damage factor of an arrow id: iron ×1.3, stone flake ×0.85, flint ×1.</summary>
    public static float ArrowDamageFactor(string arrowId) =>
        arrowId == IronArrow ? IronArrowDamageFactor : arrowId == FlakeArrow ? FlakeArrowDamageFactor : 1f;

    /// <summary>Chance that an arrow of this id can be picked up again after it hit.</summary>
    public static float ArrowRecoverChanceOf(string arrowId) =>
        arrowId == FlakeArrow ? FlakeArrowRecoverChance : ArrowRecoverChance;

    /// <summary>The arrows the bow shoots, in the order they are taken: iron-tipped, flint, stone flake.</summary>
    public static readonly string[] ArrowIds = { IronArrow, Arrow, FlakeArrow };

    static readonly string[] Armourers = { "armurier", "chasseu", "trappeu", "pisteu", "forgeron" };

    static readonly List<WeaponDefinition> weapons = new List<WeaponDefinition>
    {
        new WeaponDefinition { id = Knife, kind = WeaponKind.Knife, displayName = "Couteau de chasse", slot = 1,
            damage = 0.35f, range = 1.5f, cooldown = 0.6f, silent = true },
        new WeaponDefinition { id = Spear, kind = WeaponKind.Spear, displayName = "Lance", slot = 2,
            damage = 0.7f, range = 2.2f, cooldown = 1.1f, silent = true, throwDamage = 0.9f, throwRange = 25f },
        new WeaponDefinition { id = Bow, kind = WeaponKind.Bow, displayName = "Arc de chasse", slot = 3,
            damage = 0.6f, range = 40f, cooldown = 0.9f, ammoId = Arrow, silent = true, headshotBonus = true },
    };

    static readonly List<HuntItemDefinition> items = new List<HuntItemDefinition>
    {
        new HuntItemDefinition(Arrow, "Flèche", "Flèche de chasse empennée, pointe de pierre taillée.", 2, "Icon_Arrow", Armourers),
        // Craft only (forge, Lot C2): no seller, never stocked (AmmoStock stocks Arrow and the hooks only).
        new HuntItemDefinition(IronArrow, "Flèche ferrée", "Pointe de fer forgée : elle entre plus profond (dégâts ×1,3).", 3, "Icon_ArrowIron"),
        // Craft only (by hand, lot « ressources »): no seller, never stocked.
        new HuntItemDefinition(FlakeArrow, "Flèche à éclat", "Pointe d'éclat de pierre : elle entre moins bien que le silex (dégâts ×0,85) et casse plus souvent.", 1, "Icon_ArrowFlake"),
        // Fishing (SPEC_peche §4.1): stocked like the ammunition (AmmoStock), made by hand too.
        new HuntItemDefinition(FishCatalog.Hooks, "Hameçons", "Petits crochets d'os ou de silex : un se perd quand la ligne casse.", 1, "Icon_Hooks",
            "pecheu", "pêcheu", "marchand", "colporteu"),
        new HuntItemDefinition("peau_lapin", "Peau de lapin", "Une petite peau, douce.", 3, "Icon_Hide", "tanneu", "marchand"),
        new HuntItemDefinition("griffe_raptor", "Griffe de raptor", "La griffe recourbée d'un vélociraptor : un trophée.", 25, "Icon_Claw",
            "armurier", "chasseu", "marchand"),
        new HuntItemDefinition("peau_ours", "Peau d'ours", "Une lourde fourrure, très recherchée.", 60, "Icon_Hide", "tanneu", "marchand"),
        new HuntItemDefinition("peau_protoceratops", "Peau de protocératops", "Une peau épaisse et grenue, bonne pour le cuir.", 10, "Icon_Hide",
            "tanneu", "marchand"),
        new HuntItemDefinition("corne_triceratops", "Corne de tricératops", "Une corne plus longue qu'un bras, polie par les combats.", 60, "Icon_Claw",
            "armurier", "chasseu", "marchand"),
        new HuntItemDefinition("plaque_ankylosaure", "Plaque d'ankylosaure", "Une plaque osseuse de sa cuirasse, dure comme la pierre.", 50, "Icon_Hide",
            "armurier", "marchand"),
        new HuntItemDefinition("dent_trex", "Dent de T-rex", "Longue comme un avant-bras. Peu de chasseurs en possèdent.", 150, "Icon_Claw",
            "armurier", "chasseu", "marchand"),
    };

    static readonly List<HuntYield> yields = new List<HuntYield>
    {
        new HuntYield(CreatureSpeciesId.Rabbit, "lapin", 2, "peau_lapin"),
        new HuntYield(CreatureSpeciesId.Velociraptor, "raptor", 4, "griffe_raptor"),
        new HuntYield(CreatureSpeciesId.Bear, "ours", 10, "peau_ours"),
        new HuntYield(CreatureSpeciesId.TRex, "trex", 12, "dent_trex"),
        new HuntYield(CreatureSpeciesId.Protoceratops, "protoceratops", 6, "peau_protoceratops"),
        new HuntYield(CreatureSpeciesId.Triceratops, "triceratops", 20, "corne_triceratops"),
        new HuntYield(CreatureSpeciesId.Ankylosaurus, "ankylosaure", 14, "plaque_ankylosaure"),
        // Brachiosaurus: untouchable by humans (no entry).
    };

    /// <summary>
    /// The fishing rod held in hand like a weapon (BUG-20261215-224131): key 4, the wheel, the inventory. Not a weapon:
    /// it is neither in <see cref="Weapons"/> nor found by <see cref="Get"/> (no damage, no shop « Arme » label); owned
    /// when either line is (<see cref="Fishing.HasRod"/>). Its id is the simple line's (saves keep it as the item in hand).
    /// </summary>
    public static readonly WeaponDefinition FishingRod = new WeaponDefinition
    {
        id = FishCatalog.Line, kind = WeaponKind.Rod, displayName = "Canne à pêche", slot = 4,
        damage = 0f, range = 12f, cooldown = 0.5f, silent = true,
    };

    /// <summary>Everything that can be taken in hand, in key / wheel order: the weapons, then the rod.</summary>
    static readonly List<WeaponDefinition> holdables = new List<WeaponDefinition>(weapons) { FishingRod };

    public static IReadOnlyList<WeaponDefinition> Weapons { get { return weapons; } }
    public static IReadOnlyList<WeaponDefinition> Holdables { get { return holdables; } }

    /// <summary>What <paramref name="id"/> puts in hand: a weapon, the rod for either line; null otherwise.</summary>
    public static WeaponDefinition Holdable(string id)
    {
        if (id == FishCatalog.Line || id == FishCatalog.StrongLine) return FishingRod;
        return Get(id);
    }

    /// <summary>The holdable of number key <paramref name="slot"/> (1-4), or null.</summary>
    public static WeaponDefinition HoldableBySlot(int slot)
    {
        for (int i = 0; i < holdables.Count; i++)
            if (holdables[i].slot == slot) return holdables[i];
        return null;
    }
    public static IReadOnlyList<HuntItemDefinition> Items { get { return items; } }

    public static WeaponDefinition Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        for (int i = 0; i < weapons.Count; i++)
            if (weapons[i].id == id) return weapons[i];
        return null;
    }

    public static WeaponDefinition BySlot(int slot)
    {
        for (int i = 0; i < weapons.Count; i++)
            if (weapons[i].slot == slot) return weapons[i];
        return null;
    }

    public static HuntItemDefinition GetItem(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        for (int i = 0; i < items.Count; i++)
            if (items[i].id == id) return items[i];
        return null;
    }

    public static HuntYield YieldOf(CreatureSpeciesId species)
    {
        for (int i = 0; i < yields.Count; i++)
            if (yields[i].species == species) return yields[i];
        return null;
    }

    /// <summary>Display name of a weapon, ammunition or trophy id; null if none of them.</summary>
    public static string DisplayName(string id)
    {
        WeaponDefinition w = Get(id);
        if (w != null) return w.displayName;
        HuntItemDefinition it = GetItem(id);
        return it != null ? it.displayName : null;
    }

    /// <summary>Untouchable by humans (SPEC_survie §2.4): no damage at all, adult or young.</summary>
    public static bool IsHumanProof(CreatureSpeciesId species)
    {
        return species == CreatureSpeciesId.Brachiosaurus;
    }
}
