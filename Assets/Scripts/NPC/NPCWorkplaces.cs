using System.Collections.Generic;
using UnityEngine;

/// <summary>Hands-on task of the day near home (<see cref="NPCRoutine"/>, NPCRoutine.Chores.cs).</summary>
// Sweep, Rake, Hay, Scythe (corvees2): broom at the house threshold, rake at the beds, pitchfork at the hay
// bales and the pens, scythe in the tall grass at the forest edge. Appended: the values are not saved.
// Smith, Wheelwright (outils_pnj): the artisans' work at the forge's stations (WorkStations), hammer in hand.
public enum ChoreKind { None, Field, Hides, Woodpile, Woodcut, Gather, Fish, Sweep, Rake, Hay, Scythe, Smith, Wheelwright }

/// <summary>
/// Where NPCs work and shop: maps the free-text role given by the AI
/// (« Charron du hameau », « Garde du poste »...) to a <see cref="QuestZoneType"/>,
/// and finds the settlements (non-wild <see cref="QuestZone"/>s) of a type.
/// </summary>
public static class NPCWorkplaces
{
    /// <summary>Workplaces farther than this from home are ignored (m).</summary>
    public const float MaxCommute = 350f;

    // First match wins: the most specific words first (« charretier forgeron » drives carts).
    static readonly KeyValuePair<string, QuestZoneType>[] RoleKeywords =
    {
        // Rustic trades of the colony (de-sci-fi pass). Hangar = la grange, Engineering = la forge,
        // Laboratory = l'herboristerie, MedicalBay = la maison du guérisseur, Storage = le grenier.
        Pair("palefrenier", QuestZoneType.Hangar), Pair("charretier", QuestZoneType.Hangar),
        Pair("bouvier", QuestZoneType.Hangar), Pair("vacher", QuestZoneType.Hangar),
        Pair("charron", QuestZoneType.Engineering), Pair("retameu", QuestZoneType.Engineering),
        Pair("guetteu", QuestZoneType.SecurityArea),
        Pair("herbori", QuestZoneType.Laboratory), Pair("naturalist", QuestZoneType.Laboratory),
        Pair("rebouteu", QuestZoneType.MedicalBay), Pair("sage femme", QuestZoneType.MedicalBay),
        Pair("meunier", QuestZoneType.Storage),
        // Older (space-opera) trades: matching aliases only, so NPCs of existing saves
        // still find their workplace. Never suggested to the AI.
        Pair("pilote", QuestZoneType.Hangar), Pair("navigat", QuestZoneType.Hangar),
        Pair("ingenieu", QuestZoneType.Engineering), Pair("mecanicien", QuestZoneType.Engineering),
        Pair("technicien", QuestZoneType.Engineering), Pair("reparat", QuestZoneType.Engineering),
        Pair("forgeron", QuestZoneType.Engineering), Pair("electricien", QuestZoneType.Engineering),
        Pair("medecin", QuestZoneType.MedicalBay), Pair("soign", QuestZoneType.MedicalBay),
        Pair("infirmi", QuestZoneType.MedicalBay), Pair("guerisseu", QuestZoneType.MedicalBay),
        Pair("docteur", QuestZoneType.MedicalBay), Pair("chirurgien", QuestZoneType.MedicalBay),
        Pair("garde", QuestZoneType.SecurityArea), Pair("soldat", QuestZoneType.SecurityArea),
        Pair("securite", QuestZoneType.SecurityArea), Pair("sentinelle", QuestZoneType.SecurityArea),
        Pair("patrouill", QuestZoneType.SecurityArea), Pair("milicien", QuestZoneType.SecurityArea),
        Pair("scientifique", QuestZoneType.Laboratory), Pair("chercheu", QuestZoneType.Laboratory),
        Pair("biolog", QuestZoneType.Laboratory), Pair("chimiste", QuestZoneType.Laboratory),
        Pair("laborant", QuestZoneType.Laboratory), Pair("botaniste", QuestZoneType.Laboratory),
        Pair("xeno", QuestZoneType.Laboratory), Pair("savant", QuestZoneType.Laboratory),
        Pair("magasinier", QuestZoneType.Storage), Pair("intendant", QuestZoneType.Storage),
        Pair("logisti", QuestZoneType.Storage), Pair("manutention", QuestZoneType.Storage),
        Pair("archeolog", QuestZoneType.Ruins), Pair("historien", QuestZoneType.Ruins),
        Pair("pretre", QuestZoneType.Ruins), Pair("pretresse", QuestZoneType.Ruins),
        Pair("moine", QuestZoneType.Ruins), Pair("oracle", QuestZoneType.Ruins), Pair("erudit", QuestZoneType.Ruins),
        Pair("marchand", QuestZoneType.Market), Pair("commer", QuestZoneType.Market),
        Pair("vendeu", QuestZoneType.Market), Pair("negocian", QuestZoneType.Market),
        Pair("boutiqu", QuestZoneType.Market), Pair("epicier", QuestZoneType.Market),
        Pair("colporteu", QuestZoneType.Market), Pair("trader", QuestZoneType.Market),
    };

    // Trades done outdoors near home: their day is a chore, not a workplace.
    static readonly KeyValuePair<string, ChoreKind>[] ChoreKeywords =
    {
        new KeyValuePair<string, ChoreKind>("cultivat", ChoreKind.Field), new KeyValuePair<string, ChoreKind>("paysan", ChoreKind.Field),
        new KeyValuePair<string, ChoreKind>("maraich", ChoreKind.Field), new KeyValuePair<string, ChoreKind>("jardini", ChoreKind.Field),
        new KeyValuePair<string, ChoreKind>("fermier", ChoreKind.Field),
        new KeyValuePair<string, ChoreKind>("laboureu", ChoreKind.Field), new KeyValuePair<string, ChoreKind>("moissonn", ChoreKind.Field),
        new KeyValuePair<string, ChoreKind>("tanneu", ChoreKind.Hides), new KeyValuePair<string, ChoreKind>("peaussi", ChoreKind.Hides),
        new KeyValuePair<string, ChoreKind>("pelletier", ChoreKind.Hides), new KeyValuePair<string, ChoreKind>("corroyeu", ChoreKind.Hides),
        new KeyValuePair<string, ChoreKind>("bucheron", ChoreKind.Woodcut), new KeyValuePair<string, ChoreKind>("charbonnier", ChoreKind.Woodcut),
        new KeyValuePair<string, ChoreKind>("taillebois", ChoreKind.Woodcut),
        new KeyValuePair<string, ChoreKind>("fendeu", ChoreKind.Woodpile),
        new KeyValuePair<string, ChoreKind>("cueilleu", ChoreKind.Gather), new KeyValuePair<string, ChoreKind>("glaneu", ChoreKind.Gather),
        new KeyValuePair<string, ChoreKind>("ramasseu", ChoreKind.Gather),
        new KeyValuePair<string, ChoreKind>("faucheu", ChoreKind.Scythe), new KeyValuePair<string, ChoreKind>("faneu", ChoreKind.Hay),
        new KeyValuePair<string, ChoreKind>("palefreni", ChoreKind.Hay), new KeyValuePair<string, ChoreKind>("bouvi", ChoreKind.Hay),
        new KeyValuePair<string, ChoreKind>("vacher", ChoreKind.Hay), new KeyValuePair<string, ChoreKind>("balayeu", ChoreKind.Sweep),
    };

    // Herb trades (Lot 4c): their day is gathering, mostly herbs (ChoreYield.HerbGather). Checked
    // before the workplaces: the herbalist and the healer pick their plants instead of waiting indoors.
    static readonly string[] HerbGatherKeywords = { "herbori", "guerisseu", "cueilleu", "fouilleu" };

    /// <summary>True if <paramref name="role"/> gathers herbs for a living (herboriste, guérisseur, cueilleur, fouilleur).</summary>
    public static bool IsHerbGatherer(string role)
    {
        if (string.IsNullOrEmpty(role)) return false;
        string key = QuestTokenDetector.NormalizeForMatch(role);
        foreach (string word in HerbGatherKeywords)
            if (key.Contains(word)) return true;
        return false;
    }

    /// <summary>
    /// True if <paramref name="role"/> gathers herbs in the morning only (guérisseur, fouilleur): the
    /// afternoon goes to its usual workplace (<see cref="ChoreYield.MorningChoreEndHour"/>). The
    /// herbalist and the cueilleur gather all day.
    /// </summary>
    public static bool GathersMorningOnly(string role)
    {
        if (!IsHerbGatherer(role)) return false;
        string key = QuestTokenDetector.NormalizeForMatch(role);
        return !key.Contains("herbori") && !key.Contains("cueilleu");
    }

    /// <summary>True if <paramref name="role"/> is a healer (guérisseur): prepares remedies in the afternoon (<see cref="HealerRemedies"/>).</summary>
    public static bool IsHealer(string role)
    {
        return !string.IsNullOrEmpty(role) && QuestTokenDetector.NormalizeForMatch(role).Contains("guerisseu");
    }

    /// <summary>True if <paramref name="role"/> is an herbalist proper (its hamlet stocks every herb article).</summary>
    public static bool IsHerbalist(string role)
    {
        return !string.IsNullOrEmpty(role) && QuestTokenDetector.NormalizeForMatch(role).Contains("herbori");
    }

    // Hunters (Lot 5): no workplace nor chore, they leave at dawn when the hamlet needs meat (HamletHunts).
    static readonly string[] HunterKeywords = { "chasseu", "traqueu", "pisteu", "trappeu", "braconn" };

    /// <summary>True if <paramref name="role"/> names a hunter (« Chasseuse », « Pisteur des collines »...).</summary>
    public static bool IsHunterRole(string role)
    {
        if (string.IsNullOrEmpty(role)) return false;
        string key = QuestTokenDetector.NormalizeForMatch(role);
        foreach (string word in HunterKeywords)
            if (key.Contains(word)) return true;
        return false;
    }

    // Fishers (SPEC_peche §5.1): their chore is the fishing, mornings and evenings (ChoreYield.IsFishingHour).
    static readonly string[] FisherKeywords = { "pecheu", "peche" };

    /// <summary>True if <paramref name="role"/> names a fisher (« Pêcheur », « Pêcheuse de l'étang », « Maître de pêche »).</summary>
    public static bool IsFisherRole(string role)
    {
        if (string.IsNullOrEmpty(role)) return false;
        string key = QuestTokenDetector.NormalizeForMatch(role);
        foreach (string word in FisherKeywords)
            if (key.Contains(word)) return true;
        return false;
    }

    /// <summary>Chore named by <paramref name="role"/> (« Cultivatrice », « Bûcheron », « Pêcheuse »...); false if none.</summary>
    public static bool TryGetChoreKind(string role, out ChoreKind kind)
    {
        if (IsHerbGatherer(role)) { kind = ChoreKind.Gather; return true; }
        if (IsFisherRole(role)) { kind = ChoreKind.Fish; return true; }
        string key = QuestTokenDetector.NormalizeForMatch(role);
        foreach (var pair in ChoreKeywords)
        {
            if (key.Contains(pair.Key)) { kind = pair.Value; return true; }
        }
        kind = ChoreKind.None;
        return false;
    }

    static KeyValuePair<string, QuestZoneType> Pair(string word, QuestZoneType type)
    {
        return new KeyValuePair<string, QuestZoneType>(word, type);
    }

    /// <summary>Zone type of the trade named by <paramref name="role"/>; false if no word is recognised.</summary>
    public static bool TryGetWorkType(string role, out QuestZoneType type)
    {
        string key = QuestTokenDetector.NormalizeForMatch(role);
        foreach (var pair in RoleKeywords)
        {
            if (key.Contains(pair.Key)) { type = pair.Value; return true; }
        }
        type = QuestZoneType.Residential;
        return false;
    }

    /// <summary>Settlements of <paramref name="type"/> within <paramref name="maxDistance"/> of <paramref name="from"/>, nearest first.</summary>
    public static List<QuestZone> ZonesOfType(QuestZoneType type, Vector3 from, float maxDistance)
    {
        var zones = new List<QuestZone>();
        foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            if (z == null || z.IsWild || z.zoneType != type) continue;
            if (WorldRouteGraph.FlatDistance(z.transform.position, from) <= maxDistance) zones.Add(z);
        }
        zones.Sort((a, b) => WorldRouteGraph.FlatDistance(a.transform.position, from)
                             .CompareTo(WorldRouteGraph.FlatDistance(b.transform.position, from)));
        return zones;
    }

    /// <summary>Nearest settlement (non-wild zone) to <paramref name="position"/>, or null.</summary>
    public static QuestZone NearestSettlement(Vector3 position)
    {
        QuestZone best = null;
        float bestDistance = float.MaxValue;
        foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
        {
            if (z == null || z.IsWild) continue;
            float d = (z.transform.position - position).sqrMagnitude;
            if (d < bestDistance) { bestDistance = d; best = z; }
        }
        return best;
    }

    /// <summary>A dry point to stand at in <paramref name="zone"/> (one of its spawn points when possible).</summary>
    public static Vector3 SpotIn(QuestZone zone)
    {
        IReadOnlyList<Vector3> points = zone.SpawnPoints;
        for (int i = 0; i < 6 && points.Count > 0; i++)
        {
            Vector3 p = points[Random.Range(0, points.Count)];
            if (NPCMovement.IsDryPoint(p)) return p;
        }
        return NPCTravel.DryPointNear(zone.transform.position, Mathf.Max(2f, zone.spawnRadius));
    }
}
