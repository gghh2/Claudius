using System.Collections.Generic;
using System.Text;

/// <summary>Where a recipe is made (Lot C2).</summary>
public enum CraftStation
{
    /// <summary>Anywhere, by hand.</summary>
    Hand,
    /// <summary>At a fire that burns: a hamlet fire or the player's (<see cref="CampfireCooking.FindFire"/>).</summary>
    Fire,
    /// <summary>A hamlet workbench (<see cref="CraftWorkbench"/>): the forge or the hide rack.</summary>
    Workbench,
}

/// <summary>Which hamlet workbench a <see cref="CraftStation.Workbench"/> recipe needs.</summary>
public enum CraftWorkbench
{
    None,
    /// <summary>The forge (an Engineering zone), with its metal worker (the rétameur) present.</summary>
    Forge,
    /// <summary>A hide rack of a hamlet (Hamlet_HideRack, path dressing data).</summary>
    HideRack,
}

/// <summary>What a recipe does besides adding its output.</summary>
public enum CraftEffect
{
    None,
    /// <summary>Places a campfire in front of the player (<see cref="PlayerCampfires"/>), no item.</summary>
    PlaceCampfire,
}

/// <summary>One input of a recipe. <see cref="prefix"/>: any id starting with <see cref="id"/> (viande_grillee_ of any species).</summary>
public class CraftInput
{
    public string id;
    public int quantity;
    public bool prefix;

    public CraftInput(string id, int quantity, bool prefix = false)
    {
        this.id = id;
        this.quantity = quantity;
        this.prefix = prefix;
    }
}

/// <summary>A recipe of the craft (Lot C2). Data only; made by <see cref="CraftService"/>.</summary>
public class CraftRecipe
{
    public string id;               // snake_case
    public string displayName;      // French
    public string description;      // French, short
    public string iconName;         // ItemIconLibrary sprite (the output's, by default)
    public CraftStation station;
    public CraftWorkbench workbench;
    /// <summary>Seconds of work (real time, kneeling), cancelled by moving away or being hurt.</summary>
    public float seconds = 3f;
    /// <summary>
    /// Input sets, first satisfied one used: most recipes have one; the bedroll takes a bear fur OR
    /// 4 rabbit hides + 2 fibres, the iron points a claw OR a tooth.
    /// </summary>
    public List<CraftInput[]> options = new List<CraftInput[]>();
    /// <summary>Equipment needed but not consumed (silex_et_amadou for the campfire).</summary>
    public string[] tools = new string[0];
    public string outputId;         // null for an effect without item (the campfire)
    public int outputQuantity = 1;
    /// <summary>Credits paid to the artisan of the workbench (the smith).</summary>
    public int creditCost;
    /// <summary>Hamlet stores drawn by the workbench (the forge burns the hamlet's wood, ADR 0002). Units 0: none.</summary>
    public HamletResource storeFee;
    public int storeFeeUnits;
    /// <summary>Takes one charge of the flask (the infusion's water).</summary>
    public bool needsFlaskCharge;
    public CraftEffect effect;
    /// <summary>Role words of the NPCs who know this recipe is made at their place (dialogue line), and teach it (station recipes).</summary>
    public string[] artisans = new string[0];
    /// <summary>Credits asked to teach it (0: the station's default, <see cref="CraftingCatalog.TeachCost"/>).</summary>
    public int teachCost;

    /// <summary>The output is equipment (granted, not stacked): only made if not owned yet.</summary>
    public bool OutputIsEquipment => !string.IsNullOrEmpty(outputId) && EquipmentCatalog.IsEquipment(outputId);
}

/// <summary>
/// The recipes of the craft (Lot C2), same shape as the other catalogues: data only, tuned here.
/// Hand recipes are known from the start; the station recipes (fire, hide rack, forge) are learnt from the
/// artisan of the trade (BACKLOG 1044, <see cref="PlayerRecipes"/>). The service
/// (<see cref="CraftService"/>) checks the station, takes the inputs all at once and gives the output.
/// </summary>
public static class CraftingCatalog
{
    // Artisan keywords, matched on the role without accents (QuestTokenDetector.NormalizeForMatch).
    static readonly string[] Smiths = { "retameu", "forgeron", "forgeu", "armurier", "marechal", "ferronn", "chaudronn" };
    static readonly string[] Tanners = { "tanneu", "pelleti", "corroyeu", "maroquini" };
    static readonly string[] Healers = { "guerisseu", "guérisseu", "herbori", "apothicai", "medecin", "médecin", "soigneu", "druide" };
    // Teachers of the fire recipes that are no healer's (recettes, BACKLOG 1044).
    static readonly string[] Fishers = { "pecheu" };
    static readonly string[] Hunters = { "chasseu", "traqueu", "pisteu", "trappeu" };

    // Teaching price by station (credits, × the artisan's regard: PlayerRecipes.TeachPrice; free for « un des nôtres »).
    // User decision 2026-12-16: 10 at the fire, 15 at the hide rack, 25 at the forge.
    const int TeachFire = 10, TeachHideRack = 15, TeachForge = 25;

    static CraftInput I(string id, int qty) => new CraftInput(id, qty);

    static readonly List<CraftRecipe> all = new List<CraftRecipe>
    {
        // ── By hand ──
        new CraftRecipe
        {
            id = "fagot", displayName = "Fagot", station = CraftStation.Hand, seconds = 2.5f,
            description = "Quatre branches liées : pour un feu, à vendre, ou pour ranimer un feu éteint.",
            options = { new[] { I(MaterialCatalog.Branch, 4) } },
            outputId = MaterialCatalog.Faggot, iconName = "Icon_Firewood",
        },
        new CraftRecipe
        {
            id = "fleches", displayName = "Flèches", station = CraftStation.Hand, seconds = 4f,
            description = "Quatre flèches : hampes de branche, pointes de silex, empennage lié de fibre.",
            options = { new[] { I(MaterialCatalog.Branch, 1), I(MaterialCatalog.Flint, 1), I(MaterialCatalog.Fibre, 1) } },
            outputId = WeaponCatalog.Arrow, outputQuantity = 4, iconName = "Icon_Arrow",
        },
        // Lot « ressources » (BUG-20261215-210225): stones everywhere, flint rare. Two stones knock off a flake,
        // a makeshift point for the arrows and the spear; flint stays for the fire steel and the best points.
        new CraftRecipe
        {
            id = "tailler_eclat", displayName = "Tailler un éclat", station = CraftStation.Hand, seconds = 3f,
            description = "Deux pierres frappées l'une contre l'autre : un éclat tranchant, pointe de fortune (le silex reste meilleur).",
            options = { new[] { I(MaterialCatalog.Stone, 2) } },
            outputId = MaterialCatalog.StoneFlake, iconName = "Icon_StoneFlake",
        },
        new CraftRecipe
        {
            id = "fleches_eclat", displayName = "Flèches à éclat", station = CraftStation.Hand, seconds = 4f,
            description = "Quatre flèches à pointe d'éclat de pierre : moins de dégâts que le silex (×0,85), elles cassent plus souvent.",
            options = { new[] { I(MaterialCatalog.Branch, 1), I(MaterialCatalog.StoneFlake, 1), I(MaterialCatalog.Fibre, 1) } },
            outputId = WeaponCatalog.FlakeArrow, outputQuantity = 4, iconName = "Icon_ArrowFlake",
        },
        new CraftRecipe
        {
            id = EquipmentCatalog.BackBasket, displayName = "Hotte d'osier", station = CraftStation.Hand, seconds = 8f,
            description = "Des branches fendues en éclisses, tressées et liées de fibre : une hotte à porter dans le dos.",
            options = { new[] { I(MaterialCatalog.Branch, 6), I(MaterialCatalog.Fibre, 4) } },
            outputId = EquipmentCatalog.BackBasket, iconName = "Icon_BackBasket",
        },
        new CraftRecipe
        {
            id = "lance", displayName = "Lance", station = CraftStation.Hand, seconds = 6f,
            description = "Une hampe droite, une pointe de silex ligaturée : frapper et lancer. Sans silex, deux éclats de pierre font la pointe.",
            options =
            {
                new[] { I(MaterialCatalog.Branch, 2), I(MaterialCatalog.Flint, 1), I(MaterialCatalog.Fibre, 2) },
                // Lot « ressources »: the flake point, a weaker one, costs two flakes (four stones).
                new[] { I(MaterialCatalog.Branch, 2), I(MaterialCatalog.StoneFlake, 2), I(MaterialCatalog.Fibre, 2) },
            },
            outputId = WeaponCatalog.Spear, iconName = "Icon_Spear",
        },
        new CraftRecipe
        {
            id = "bandage", displayName = "Bandage", station = CraftStation.Hand, seconds = 2.5f,
            description = "Fibres tressées serrées : +15 PV quand on l'applique.",
            options = { new[] { I(MaterialCatalog.Fibre, 3) } },
            outputId = ConsumableCatalog.Bandage, iconName = "Icon_Bandage",
        },
        new CraftRecipe
        {
            id = "feu_de_camp", displayName = "Feu de camp", station = CraftStation.Hand, seconds = 5f,
            description = "Un fagot allumé au silex devant soi : il brûle quelques heures, on y cuit et on y dort mieux.",
            options = { new[] { I(MaterialCatalog.Faggot, 1) } },
            tools = new[] { EquipmentCatalog.FlintAndTinder },
            effect = CraftEffect.PlaceCampfire, iconName = "Icon_Campfire",
        },
        // ── Fishing (SPEC_peche §4.1) ──
        new CraftRecipe
        {
            id = "hamecons_d_os", displayName = "Hameçons", station = CraftStation.Hand, seconds = 3f,
            description = "Quatre petits crochets taillés dans une griffe, ou dans un éclat de silex collé à la résine.",
            options =
            {
                new[] { I("griffe_raptor", 1) },
                new[] { I(MaterialCatalog.Flint, 1), I(MaterialCatalog.Resin, 1) },
            },
            outputId = FishCatalog.Hooks, outputQuantity = 4, iconName = "Icon_Hooks",
        },
        new CraftRecipe
        {
            id = FishCatalog.Line, displayName = "Ligne de pêche", station = CraftStation.Hand, seconds = 6f,
            description = "Une canne de branche, un fil de fibre tressée et un hameçon : pêcher au bord de l'eau.",
            options = { new[] { I(MaterialCatalog.Branch, 1), I(MaterialCatalog.Fibre, 4), I(FishCatalog.Hooks, 1) } },
            outputId = FishCatalog.Line, iconName = "Icon_FishingLine",
        },
        new CraftRecipe
        {
            id = FishCatalog.StrongLine, displayName = "Ligne renforcée", station = CraftStation.Workbench,
            workbench = CraftWorkbench.HideRack, seconds = 8f,
            description = "Votre ligne garnie d'une lanière de cuir tanné, au séchoir du hameau : elle tient le grand dos-vert.",
            options = { new[] { I(MaterialCatalog.Leather, 1), I(MaterialCatalog.Fibre, 2) } },
            tools = new[] { FishCatalog.Line },
            outputId = FishCatalog.StrongLine, iconName = "Icon_FishingLine", artisans = Tanners,
        },
        new CraftRecipe
        {
            id = FishCatalog.FishSpear, displayName = "Foëne", station = CraftStation.Hand, seconds = 6f,
            description = "Un harpon à trois pointes de silex : pêcher dans l'eau jusqu'aux genoux, au gué ou dans les roseaux.",
            options = { new[] { I(MaterialCatalog.Branch, 2), I(MaterialCatalog.Flint, 2), I(MaterialCatalog.Fibre, 2) } },
            outputId = FishCatalog.FishSpear, iconName = "Icon_FishSpear",
        },
        new CraftRecipe
        {
            id = FishCatalog.Bait, displayName = "Appât", station = CraftStation.Hand, seconds = 2f,
            description = "Un morceau de viande crue coupé en trois : le poisson mord plus vite (un appât par lancer).",
            options = { new[] { new CraftInput(ConsumableCatalog.RawMeatPrefix, 1, true) } },
            outputId = FishCatalog.Bait, outputQuantity = 3, iconName = "Icon_MeatRaw",
        },
        // ── At a fire ──
        new CraftRecipe
        {
            id = FishCatalog.Dried, displayName = "Poisson séché", station = CraftStation.Fire, seconds = 5f,
            description = "Trois poissons crus fendus et fumés au feu : deux poissons séchés qui se gardent longtemps.",
            options = { new[] { new CraftInput(FishCatalog.RawPrefix, 3, true) } },
            outputId = FishCatalog.Dried, outputQuantity = 2, iconName = "Icon_FishDried", artisans = Fishers,
        },
        new CraftRecipe
        {
            id = "cataplasme", displayName = "Cataplasme", station = CraftStation.Fire, seconds = 4f,
            description = "Herbes chauffées et liées de fibre : +35 PV sur deux heures.",
            options = { new[] { I(MaterialCatalog.Herbs, 2), I(MaterialCatalog.Fibre, 1) } },
            outputId = ConsumableCatalog.Poultice, iconName = "Icon_Poultice", artisans = Healers,
        },
        new CraftRecipe
        {
            id = "infusion", displayName = "Infusion tonique", station = CraftStation.Fire, seconds = 3f,
            description = "Une herbe dans l'eau de la gourde, chauffée au feu : chasse la fatigue.",
            options = { new[] { I(MaterialCatalog.Herbs, 1) } },
            needsFlaskCharge = true,
            outputId = ConsumableCatalog.TonicInfusion, iconName = "Icon_Flask", artisans = Healers,
        },
        new CraftRecipe
        {
            id = "viande_sechee", displayName = "Viande séchée", station = CraftStation.Fire, seconds = 5f,
            description = "Deux viandes grillées fumées aux herbes : des provisions de route qui se gardent.",
            options = { new[] { new CraftInput(ConsumableCatalog.CookedMeatPrefix, 2, true), I(MaterialCatalog.Herbs, 1) } },
            outputId = ConsumableCatalog.TrailRations, iconName = "Icon_Ration", artisans = Hunters,
        },
        // ── At a hamlet workbench ──
        new CraftRecipe
        {
            id = "sac_de_couchage", displayName = "Sac de couchage", station = CraftStation.Workbench,
            workbench = CraftWorkbench.HideRack, seconds = 6f,
            description = "Une peau d'ours, ou quatre peaux de lapin cousues de fibre, au séchoir du hameau.",
            options =
            {
                new[] { I("peau_ours", 1) },
                new[] { I("peau_lapin", 4), I(MaterialCatalog.Fibre, 2) },
            },
            outputId = EquipmentCatalog.Bedroll, iconName = "Icon_SleepingBag", artisans = Tanners,
        },
        new CraftRecipe
        {
            id = "cuir", displayName = "Cuir tanné", station = CraftStation.Workbench,
            workbench = CraftWorkbench.HideRack, seconds = 5f,
            description = "Deux peaux de lapin tendues au séchoir du hameau : un cuir souple.",
            options = { new[] { I("peau_lapin", 2) } },
            outputId = MaterialCatalog.Leather, iconName = "Icon_Leather", artisans = Tanners,
        },
        new CraftRecipe
        {
            id = "pointes_de_fer", displayName = "Pointes de fer", station = CraftStation.Workbench,
            workbench = CraftWorkbench.Forge, seconds = 5f,
            description = "À la forge, le rétameur bat quatre pointes de fer sur un modèle de griffe ou de dent : flèches ferrées, dégâts ×1,3. 2 crédits, un peu du bois du hameau.",
            options =
            {
                new[] { I("griffe_raptor", 1) },
                new[] { I("dent_trex", 1) },
            },
            creditCost = 2, storeFee = HamletResource.Firewood, storeFeeUnits = 1,
            outputId = WeaponCatalog.IronArrow, outputQuantity = 4, iconName = "Icon_ArrowIron", artisans = Smiths,
        },
        // The pickaxe for the big rocks (GatherKind.Boulder): the smith gives the iron head and fits it on the
        // traveller's handle (two branches, bound with fibre). Learnt (25) + made (5) = 30, then 5 a pickaxe: well under
        // the price (40) once known (user decision of 2026-12-16), as the axe (10 made, 45 bought); it costs the wood.
        new CraftRecipe
        {
            id = EquipmentCatalog.Pickaxe, displayName = "Pioche", station = CraftStation.Workbench,
            workbench = CraftWorkbench.Forge, seconds = 6f,
            description = "À la forge, le rétameur bat un fer de pioche et l'emmanche sur vos branches, ligaturées de fibre : de quoi casser les gros rochers. 5 crédits, un peu du bois du hameau.",
            options = { new[] { I(MaterialCatalog.Branch, 2), I(MaterialCatalog.Fibre, 1) } },
            creditCost = 5, storeFee = HamletResource.Firewood, storeFeeUnits = 1,
            outputId = EquipmentCatalog.Pickaxe, iconName = "Icon_Pickaxe", artisans = Smiths,
        },
        // The woodcutter's axe (SPEC_bucheronnage §6), besides buying it (45): the smith beats the iron head and fits it
        // on the traveller's handle (two branches bound with fibre); flint to whet the edge, or four iron points
        // (fleches ferrees) melted back into the head. Learnt (25) + made (10) = 35, under the price (45), but it costs the
        // materials and the hamlet's wood.
        new CraftRecipe
        {
            id = EquipmentCatalog.Axe, displayName = "Hache de bûcheron", station = CraftStation.Workbench,
            workbench = CraftWorkbench.Forge, seconds = 7f,
            description = "À la forge, le rétameur bat un fer de hache, l'emmanche sur vos branches ligaturées de fibre et l'affûte au silex (ou refond quatre pointes de fer dans le fer). 10 crédits, un peu du bois du hameau.",
            options =
            {
                new[] { I(MaterialCatalog.Branch, 2), I(MaterialCatalog.Fibre, 2), I(MaterialCatalog.Flint, 1) },
                new[] { I(MaterialCatalog.Branch, 2), I(MaterialCatalog.Fibre, 2), I(WeaponCatalog.IronArrow, 4) },
            },
            creditCost = 10, storeFee = HamletResource.Firewood, storeFeeUnits = 1,
            outputId = EquipmentCatalog.Axe, iconName = "Icon_Axe", artisans = Smiths,
        },
    };

    public static IReadOnlyList<CraftRecipe> All => all;

    public static CraftRecipe Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        for (int i = 0; i < all.Count; i++)
            if (all[i].id == id) return all[i];
        return null;
    }

    /// <summary>A station recipe (fire, hide rack, forge): learnt from its artisan. Hand recipes are known from the start.</summary>
    public static bool NeedsLearning(CraftRecipe r) => r != null && r.station != CraftStation.Hand;

    /// <summary>An NPC of <paramref name="role"/> teaches <paramref name="r"/> (its trade makes it).</summary>
    public static bool Teaches(string role, CraftRecipe r)
    {
        if (!NeedsLearning(r) || string.IsNullOrEmpty(role)) return false;
        string key = QuestTokenDetector.NormalizeForMatch(role);
        foreach (string k in r.artisans) if (key.Contains(QuestTokenDetector.NormalizeForMatch(k))) return true;
        return false;
    }

    /// <summary>Base teaching price of <paramref name="r"/> (credits, before the artisan's regard).</summary>
    public static int TeachCost(CraftRecipe r)
    {
        if (r == null) return 0;
        if (r.teachCost > 0) return r.teachCost;
        if (r.station == CraftStation.Fire) return TeachFire;
        return r.workbench == CraftWorkbench.Forge ? TeachForge : TeachHideRack;
    }

    /// <summary>« forgeron (rétameur) » : the trade that teaches <paramref name="r"/>, for the craft panel.</summary>
    public static string TeacherLabel(CraftRecipe r)
    {
        if (r == null || r.artisans == null || r.artisans.Length == 0) return "artisan du hameau";
        if (r.artisans == Smiths) return "forgeron (rétameur)";
        if (r.artisans == Tanners) return "tanneur";
        if (r.artisans == Healers) return "guérisseur ou herboriste";
        if (r.artisans == Fishers) return "pêcheur";
        if (r.artisans == Hunters) return "chasseur";
        return "artisan du hameau";
    }

    public static string StationLabel(CraftRecipe r)
    {
        switch (r.station)
        {
            case CraftStation.Fire: return "au feu";
            case CraftStation.Workbench: return r.workbench == CraftWorkbench.Forge ? "à la forge" : "au séchoir à peaux";
            default: return "à la main";
        }
    }

    /// <summary>« Sert à : Fagot, Flèches » for an item some recipe uses, or null.</summary>
    public static string UsedInLabel(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return null;
        var names = new List<string>();
        foreach (CraftRecipe r in all)
        {
            bool uses = false;
            foreach (CraftInput[] set in r.options)
                foreach (CraftInput input in set)
                    if (input.prefix ? itemId.StartsWith(input.id, System.StringComparison.Ordinal) : input.id == itemId) uses = true;
            foreach (string t in r.tools) if (t == itemId) uses = true;
            if (uses && !names.Contains(r.displayName)) names.Add(r.displayName);
        }
        return names.Count > 0 ? "Sert à : " + string.Join(", ", names) : null;
    }

    /// <summary>
    /// For the NPC context: what an artisan (smith, tanner, healer) knows is made at their place,
    /// or null for other roles. One short line (the context has a token budget).
    /// </summary>
    public static string ArtisanLine(string role)
    {
        if (string.IsNullOrEmpty(role)) return null;
        string r = QuestTokenDetector.NormalizeForMatch(role);
        var names = new List<string>();
        CraftWorkbench place = CraftWorkbench.None;
        bool fire = false, herbs = false;
        foreach (CraftRecipe recipe in all)
        {
            bool match = false;
            foreach (string k in recipe.artisans) if (r.Contains(QuestTokenDetector.NormalizeForMatch(k))) { match = true; break; }
            if (!match) continue;
            names.Add(recipe.displayName.ToLowerInvariant() + (recipe.creditCost > 0 ? $" ({recipe.creditCost} crédits)" : ""));
            if (recipe.station == CraftStation.Workbench) place = recipe.workbench;
            else if (recipe.station == CraftStation.Fire) { fire = true; herbs |= recipe.artisans == Healers; }
        }
        if (names.Count == 0) return null;
        var sb = new StringBuilder("Fabrication : chez vous, le voyageur peut faire ");
        sb.Append(string.Join(", ", names));
        if (place == CraftWorkbench.Forge)
        {
            // The rétameur is the colony's smith (user decision 2026-12-15): he knows he works metal.
            sb.Insert(0, "Métier : vous travaillez le métal pour la colonie (étamage des marmites, réparations, ferrures, pointes de fer, fers de pioche) : vous êtes le forgeron du coin. ");
            sb.Append(" à votre forge, avec vous présent (pour les pointes, il apporte une griffe de raptor ou une dent de T-rex ; pour la pioche, le manche : deux branches et de la fibre)");
        }
        else if (place == CraftWorkbench.HideRack) sb.Append(" au séchoir à peaux du hameau (il apporte les peaux)");
        else if (fire) sb.Append(herbs ? " à un feu, avec des herbes médicinales qu'il cueille lui-même" : " à un feu");
        sb.Append(". Ce savoir-faire est le vôtre : le voyageur doit l'apprendre de vous avant de pouvoir le faire.");
        return sb.ToString();
    }
}
