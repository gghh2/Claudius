using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// What the world really holds, for the AI prompts: its animals, its food, its hamlets, and the
/// Earth livestock and crops it does NOT have (small local models invent horses, dogs, maize...).
/// Short French blocks for the chatter and the dialogue prompts, plus a word check for AI output.
/// Pack animals: the colony's beasts of burden are domesticated dinosaurs (an NPC already pulls
/// her cart with one), which keeps the « palefrenier », « bouvier » and « éleveur » roles true.
/// </summary>
public static class WorldGrounding
{
    /// <summary>Wild species living in the world (<see cref="CreatureSpecies.PluralName"/>).</summary>
    static readonly CreatureSpeciesId[] Species =
    {
        CreatureSpeciesId.Velociraptor, CreatureSpeciesId.TRex, CreatureSpeciesId.Brachiosaurus,
        CreatureSpeciesId.Bear, CreatureSpeciesId.Rabbit, CreatureSpeciesId.Protoceratops,
        CreatureSpeciesId.Triceratops, CreatureSpeciesId.Ankylosaurus,
    };

    /// <summary>What the colonists eat (hamlet chores, shops, hunting, gathering).</summary>
    public const string Foods =
        "gibier grillé ou séché (lapin, raptor), racines, baies, fruits, légumes du potager, galettes et pain dur";

    /// <summary>The colony's climate (SPEC_meteo §2): no snow, no frost, no winter talk.</summary>
    public const string Climate =
        "tropical humide, chaud toute l'année (de 20 à 33 degrés environ), une saison sèche et une saison des pluies, des orages l'après-midi ; jamais de neige ni de gel";

    public const string PackAnimals = "des protocératops domestiqués, petits herbivores lents et trapus";

    /// <summary>Earth animals and crops absent here (the player's pet hen is real: no hen in the list).</summary>
    public const string AbsentFromEarth = "ni chevaux, ni chiens, ni chats, ni vaches, moutons, chèvres, cochons, ânes, canards, ni maïs, pommes de terre ou tomates";

    /// <summary>
    /// The garden, in words that name no invented crop (BACKLOG 1057: « jardins lumineux », maize).
    /// The game has no crop list yet: the vegetable patch stays generic.
    /// </summary>
    public const string Garden =
        "le potager donne des légumes et des racines ; on cueille des baies, des fruits sauvages et des herbes";

    // Whole words only (« chiendent » stays out); plurals included. Bare « mais » is « but »: only « maïs ».
    static readonly Regex EarthOnlyWords = new Regex(
        @"\b(cheval|chevaux|chiens?|chiennes?|chiots?|vaches?|veaux?|bœufs?|boeufs?|taureaux?|moutons?|brebis|agneaux?|" +
        @"chèvres?|chevres?|cochons?|porcs?|truies?|poneys?|juments?|maïs|mais\s+grillé|" +
        @"chats?|chatons?|ânes?|canards?|dindes?|pommes?\s+de\s+terre|tomates?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>True when <paramref name="text"/> names an Earth animal or crop the world does not have.</summary>
    public static bool MentionsEarthOnly(string text) =>
        !string.IsNullOrEmpty(text) && EarthOnlyWords.IsMatch(text);

    /// <summary>Fish of the rivers and lakes (« galets-gris, écailles-cuivre… »), from <see cref="FishCatalog"/>.</summary>
    public static string FishList()
    {
        var names = new List<string>();
        foreach (FishSpecies f in FishCatalog.Species) if (f != null && !string.IsNullOrEmpty(f.plural)) names.Add(f.plural);
        return string.Join(", ", names);
    }

    /// <summary>« vélociraptors, T-rex, brachiosaures, ours, lapins ».</summary>
    public static string SpeciesList()
    {
        var names = new List<string>(Species.Length);
        foreach (CreatureSpeciesId s in Species) names.Add(CreatureSpecies.PluralName(s));
        names.Add(FaunaLore.Pterosaurs);   // the flying fauna (not a CreatureSpeciesId)
        return string.Join(", ", names);
    }

    /// <summary>Display names of the hamlets (« La Grange, Le Perche… »), or empty before the stores exist.</summary>
    public static string HamletList()
    {
        var names = new List<string>();
        foreach (HamletStores s in HamletStores.All)
        {
            string name = s != null ? HamletLabel.Of(s.ZoneId) : null;   // the zone's name, not the object's (« Hamlet_Grange »)
            if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
        }
        names.Sort(System.StringComparer.Ordinal);
        return string.Join(", ", names);
    }

    /// <summary>Compact block for the NPC chatter prompt.</summary>
    public static string ChatterBlock()
    {
        var sb = new StringBuilder("Ce monde-ci : bêtes sauvages = ").Append(SpeciesList())
            .Append(" ; bêtes de somme = ").Append(PackAnimals)
            .Append(" ; on mange ").Append(Foods);
        string fish = FishList();
        if (fish.Length > 0) sb.Append(" ; poissons : ").Append(fish);
        sb.Append(" ; ").Append(Garden).Append(" (ne nomme aucune plante cultivée précise)");
        string hamlets = HamletList();
        if (hamlets.Length > 0) sb.Append(" ; hameaux : ").Append(hamlets);
        sb.Append(" ; climat : ").Append(Climate);
        sb.Append(". Il n'y a ici ").Append(AbsentFromEarth).Append(". Ne cite aucune bête, plante, nourriture ni lieu hors de cette liste et du message.");
        return sb.ToString();
    }

    /// <summary>Block for the dialogue prompt (vouvoiement, like the rest of it). Species are in the fauna block.</summary>
    public static string DialogueBlock()
    {
        var sb = new StringBuilder("VIVRES ET BÊTES DE LA COLONIE : on mange ").Append(Foods)
            .Append(". Bêtes de somme : ").Append(PackAnimals)
            .Append(". Poissons des rivières et des lacs : ").Append(FishList())
            .Append(". Jardins : ").Append(Garden).Append(" (ne nommez aucune plante cultivée précise)")
            .Append(". Il n'y a ici ").Append(AbsentFromEarth).Append(" (restés sur Terre).")
            .Append("\nCLIMAT : ").Append(Climate).Append('.');
        string hamlets = HamletList();
        if (hamlets.Length > 0) sb.Append("\nHAMEAUX DE LA COLONIE : ").Append(hamlets).Append('.');
        return sb.ToString();
    }
}
