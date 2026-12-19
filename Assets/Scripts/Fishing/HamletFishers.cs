using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// A professional fisher at each pontoon hamlet: the hamlet whose bank (« Shore_Hamlet_* »,
/// <see cref="WaterSource.Kind.Shore"/>) holds a <see cref="FishingPost"/>.
///   - new worlds: the populator asks the AI for a fisher in the zones by the water
///     (<see cref="PromptLine"/>); this pass then makes sure each pontoon hamlet has one;
///   - existing saves (no fisher anywhere before this lot): after a load, the same pass turns the
///     least needed resident of the pontoon hamlet into « Pêcheur » / « Pêcheuse », by the gender of
///     its role and description. Never the mentor, a quest giver (any quest of the journal), a
///     shopkeeper, a travelling merchant, a metal worker, the keeper of a pen (<see cref="HamletPenKeepers"/>,
///     which runs after this pass with the same rules), nor the trade the hamlet is named after
///     (the carpenter of « Maison du charpentier »). Order: no trade first, then a trade another
///     resident of the hamlet also has, then a trade someone else in the world has. If every
///     resident is needed, a newcomer fisher settles in the hamlet instead.
/// Idempotent: a hamlet that already has a fisher among its residents is left alone, and the new
/// role is saved like any other. Console: « peche pecheurs [applique] ».
/// </summary>
public static class HamletFishers
{
    const float PostToShore = 40f;      // a fishing post this close to a hamlet's bank belongs to that hamlet (m)
    const float PostToZone = 150f;      // populator: a fishing post this close to a zone (m)
    const float ZoneShore = 80f;        // populator: a fishing bank this close to a zone (m)
    const float StartDelay = 1.5f;      // s (real time) after the load or the population
    const float ReadyTimeout = 15f;     // s (real time) waiting for every NPC to start (home known)
    const float BusyTimeout = 30f;      // a pass older than this is considered dead (its host was destroyed)

    static readonly string[] IdleWords =
    {
        "habitant", "villageois", "colon", "resident", "vagabond", "oisif", "sans metier", "sans emploi",
        "retraite", "desoeuvre", "errant"
    };

    static float busySince = -1f;

    static bool Debugging => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Init()
    {
        busySince = -1f;
        SaveGameManager.OnGameLoaded -= OnGameLoaded;
        SaveGameManager.OnGameLoaded += OnGameLoaded;
    }

    static void OnGameLoaded()
    {
        if (SaveGameManager.Instance != null) Schedule(SaveGameManager.Instance, "chargement", false);
    }

    // ───────────────────────── Pass ─────────────────────────

    /// <summary>
    /// Runs the pass on <paramref name="host"/> once every NPC has started. <paramref name="updateDevCache"/>:
    /// rewrite the editor population cache when a hamlet changed (population origins only, not a save).
    /// </summary>
    public static void Schedule(MonoBehaviour host, string origin, bool updateDevCache)
    {
        if (host == null || !host.isActiveAndEnabled) return;
        host.StartCoroutine(Run(origin, updateDevCache));
    }

    static IEnumerator Run(string origin, bool updateDevCache)
    {
        yield return new WaitForSecondsRealtime(StartDelay);
        while (busySince >= 0f && Time.realtimeSinceStartup - busySince < BusyTimeout) yield return null;
        busySince = Time.realtimeSinceStartup;
        float end = Time.realtimeSinceStartup + ReadyTimeout;
        while (!AllStarted() && Time.realtimeSinceStartup < end) yield return null;
        int changed = 0;
        try
        {
            changed = EnsureAll(origin);
            changed += HamletPenKeepers.EnsureAll(origin);   // the hamlets with a pen get their keeper (same rules)
            // village_fusion: the newcomers above start first (their beds claimed), then 5 to 8 residents per hamlet.
            float settle = Time.realtimeSinceStartup + ReadyTimeout;
            do yield return null; while (!AllStarted() && Time.realtimeSinceStartup < settle);
            changed += HamletSettlers.EnsureAll(origin, updateDevCache);
        }
        finally { busySince = -1f; }
        if (changed > 0 && updateDevCache) DevPopulationCache.Write();
    }

    static bool AllStarted()
    {
        foreach (NPCRoutine r in Object.FindObjectsByType<NPCRoutine>(FindObjectsSortMode.None))
            if (r != null && r.isActiveAndEnabled && !r.IsReady) return false;
        return true;
    }

    /// <summary>Gives a fisher to every pontoon hamlet that has none. Returns the hamlets changed.</summary>
    public static int EnsureAll(string origin)
    {
        int changed = 0;
        foreach (NPCHamlet h in PontoonHamlets())
            if (EnsureFisher(h, origin)) changed++;
        return changed;
    }

    static bool EnsureFisher(NPCHamlet hamlet, string origin)
    {
        string zone = HamletStores.KeyOf(hamlet);
        List<NPC> residents = ResidentsOf(hamlet);
        foreach (NPC n in residents)
        {
            if (!NPCWorkplaces.IsFisherRole(n.npcRole)) continue;
            if (Debugging) Debug.Log($"[NPC] Pêcheur du ponton ({origin}) : {zone} a déjà {n.npcName} ({n.npcRole}).");
            return false;
        }

        NPC pick = PickCandidate(hamlet, residents, out int tier);
        if (pick != null)
        {
            string old = pick.npcRole;
            Convert(pick, tier);
            Debug.Log($"[NPC] Pêcheur du ponton ({origin}) : {pick.npcName} ({old}) devient {pick.npcRole} au hameau {zone} " +
                      $"({TierLabel(tier)}).");
            return true;
        }

        NPC newcomer = SpawnNewcomer(hamlet);
        if (newcomer == null)
        {
            Debug.LogWarning($"[NPC] Pêcheur du ponton ({origin}) : aucun habitant disponible à {zone} et nouveau venu impossible.");
            return false;
        }
        Debug.Log($"[NPC] Pêcheur du ponton ({origin}) : aucun habitant disponible à {zone}, {newcomer.npcName} " +
                  $"({newcomer.npcRole}) s'installe au hameau.");
        return true;
    }

    // ───────────────────────── Hamlets ─────────────────────────

    /// <summary>Hamlets with a fishing post on their bank (the pontoon), each once.</summary>
    public static List<NPCHamlet> PontoonHamlets()
    {
        var list = new List<NPCHamlet>();
        foreach (FishingPost post in FishingPost.All)
        {
            if (post == null) continue;
            NPCHamlet h = HamletOfPost(post.StandPoint);
            if (h != null && !list.Contains(h)) list.Add(h);
        }
        return list;
    }

    /// <summary>The hamlet whose bank (Shore_&lt;hamlet&gt;, HamletWaterPlacer) is next to <paramref name="post"/>; else the nearest hamlet.</summary>
    static NPCHamlet HamletOfPost(Vector3 post)
    {
        WaterSource bank = null;
        float best = PostToShore * PostToShore;
        foreach (WaterSource w in WaterSource.All)
        {
            if (w == null || w.SourceKind != WaterSource.Kind.Shore) continue;
            float d = FlatSq(w.transform.position, post);
            if (d < best) { best = d; bank = w; }
        }
        if (bank != null)
            foreach (NPCHamlet h in NPCHamlet.All)
                if (h != null && bank.name == "Shore_" + h.name) return h;
        return NPCHamlet.Nearest(post);
    }

    /// <summary>NPCs living in <paramref name="hamlet"/> (started, home known).</summary>
    internal static List<NPC> ResidentsOf(NPCHamlet hamlet)
    {
        var list = new List<NPC>();
        foreach (NPCRoutine r in Object.FindObjectsByType<NPCRoutine>(FindObjectsSortMode.None))
        {
            if (r == null || !r.isActiveAndEnabled || !r.IsReady || r.HomeHamlet != hamlet) continue;
            NPC npc = r.GetComponent<NPC>();
            if (npc != null) list.Add(npc);
        }
        list.Sort((a, b) => string.CompareOrdinal(a.npcName, b.npcName));
        return list;
    }

    // ───────────────────────── Candidates ─────────────────────────

    /// <summary>The least needed resident (lowest tier, a known gender first, then by name); null if none may change.</summary>
    static NPC PickCandidate(NPCHamlet hamlet, List<NPC> residents, out int tier) => PickCandidate(hamlet, residents, null, out tier);

    /// <summary>Same, never one that <paramref name="skip"/> keeps (another trade pass: the pen keeper, HamletPenKeepers).</summary>
    internal static NPC PickCandidate(NPCHamlet hamlet, List<NPC> residents, System.Predicate<NPC> skip, out int tier)
    {
        NPC[] everyone = Object.FindObjectsByType<NPC>(FindObjectsSortMode.None);
        NPC best = null;
        tier = -1;
        bool bestKnown = false;
        foreach (NPC n in residents)
        {
            if (skip != null && skip(n)) continue;
            int t = Tier(n, hamlet, residents, everyone, out _);
            if (t < 0) continue;
            bool known = GenderOf(n) != 'n';
            if (best == null || t < tier || (t == tier && known && !bestKnown))
            {
                best = n;
                tier = t;
                bestKnown = known;
            }
        }
        return best;
    }

    /// <summary>
    /// -1: never changed (<paramref name="why"/>); 0: no trade; 1: a trade another resident of the
    /// hamlet also has; 2: a trade someone elsewhere has; -1 too for the only one of its trade.
    /// </summary>
    internal static int Tier(NPC npc, NPCHamlet hamlet, List<NPC> residents, NPC[] everyone, out string why)
    {
        string role = npc.npcRole ?? "";
        if (IsMentor(npc.npcName)) { why = "mentor"; return -1; }
        if (IsQuestGiver(npc.npcName)) { why = "donneur de quête"; return -1; }
        if (npc.GetComponent<TravellingMerchant>() != null) { why = "marchand itinérant"; return -1; }
        Shop shop = npc.GetComponent<Shop>();
        if (shop != null && shop.catalog != null && shop.catalog.Count > 0) { why = "tient boutique"; return -1; }
        if (CraftStations.IsMetalWorker(role)) { why = "travaille le métal"; return -1; }
        if (IsNamesake(role, hamlet)) { why = "métier qui nomme le hameau"; return -1; }
        if (HamletPenKeepers.KeepsPen(npc, hamlet)) { why = "palefrenier de l'enclos"; return -1; }
        string key = TradeKey(role);
        if (key == null) { why = "sans métier"; return 0; }
        foreach (NPC other in residents)
            if (other != npc && TradeKey(other.npcRole) == key) { why = "métier partagé au hameau"; return 1; }
        foreach (NPC other in everyone)
            if (other != null && other != npc && other.GetComponent<TravellingMerchant>() == null && TradeKey(other.npcRole) == key)
            { why = "métier partagé ailleurs"; return 2; }
        why = "seul de son métier";
        return -1;
    }

    internal static string TierLabel(int tier)
    {
        return tier == 0 ? "sans métier" : tier == 1 ? "métier partagé au hameau" : "métier partagé ailleurs";
    }

    static bool IsMentor(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name == GuidedStartSteps.MentorName) return true;
        GuidedStartDirector d = GuidedStartDirector.Instance;
        return d != null && name == d.MentorName;
    }

    static bool IsQuestGiver(string name)
    {
        if (string.IsNullOrEmpty(name) || QuestJournal.Instance == null) return false;
        foreach (JournalQuest q in QuestJournal.Instance.allQuests)
            if (q != null && q.giverNPCName == name) return true;
        return false;
    }

    /// <summary>A word of the role names the hamlet (« Charpentier » at « Maison du charpentier »).</summary>
    static bool IsNamesake(string role, NPCHamlet hamlet)
    {
        string zone = " " + QuestTokenDetector.NormalizeForMatch(HamletStores.KeyOf(hamlet)) + " ";
        foreach (string word in QuestTokenDetector.NormalizeForMatch(role).Split(' '))
            if (word.Length >= 5 && zone.Contains(" " + Stem(word))) return true;
        return false;
    }

    /// <summary>Comparison key of a trade (first word, masculine form); null for no trade.</summary>
    static string TradeKey(string role)
    {
        string key = QuestTokenDetector.NormalizeForMatch(role);
        if (key.Length == 0) return null;
        foreach (string idle in IdleWords)
            if (key.StartsWith(idle)) return null;
        return Stem(key.Split(' ')[0]);
    }

    /// <summary>Folds the feminine forms (guérisseuse, cultivatrice, fermière, gardienne) onto the masculine.</summary>
    static string Stem(string word)
    {
        if (word.EndsWith("euse")) return word.Substring(0, word.Length - 4) + "eur";
        if (word.EndsWith("trice")) return word.Substring(0, word.Length - 5) + "teur";
        if (word.EndsWith("ienne")) return word.Substring(0, word.Length - 5) + "ien";
        if (word.EndsWith("iere")) return word.Substring(0, word.Length - 4) + "ier";
        if (word.EndsWith("ere")) return word.Substring(0, word.Length - 3) + "er";
        return word;
    }

    // ───────────────────────── Change ─────────────────────────

    /// <summary>'f', 'm' or 'n' from the role and description, else from a known first name.</summary>
    internal static char GenderOf(NPC npc)
    {
        char g = NPCNames.GuessGender((npc.npcRole ?? "") + " " + (npc.npcDescription ?? ""));
        return g != 'n' ? g : NPCNames.GenderOfFirstName(npc.npcName);
    }

    /// <summary>« Pêcheuse » for a woman, else « Pêcheur ».</summary>
    public static string FisherRole(char gender) => gender == 'f' ? "Pêcheuse" : "Pêcheur";

    static void Convert(NPC npc, int tier)
    {
        string old = (npc.npcRole ?? "").Trim();
        npc.npcRole = FisherRole(GenderOf(npc));
        string desc = (npc.npcDescription ?? "").Trim();
        if (desc.Length > 0 && ".!?".IndexOf(desc[desc.Length - 1]) < 0) desc += ".";
        desc += " Depuis peu, la pêche au ponton du hameau est son métier";
        desc += tier > 0 && old.Length > 0 ? " (avant : " + old.ToLowerInvariant() + ")." : ".";
        npc.npcDescription = desc.Trim();
        NPCRoutine routine = npc.GetComponent<NPCRoutine>();
        if (routine != null) routine.RefreshTrade();
    }

    static NPC SpawnNewcomer(NPCHamlet hamlet) => SpawnNewcomer(hamlet, FisherRole,
        g => g == 'f'
            ? "Pêcheuse arrivée depuis peu au hameau, elle tend ses lignes depuis le ponton matin et soir. Patiente et peu bavarde, elle connaît chaque coin poissonneux des environs."
            : "Pêcheur arrivé depuis peu au hameau, il tend ses lignes depuis le ponton matin et soir. Patient et peu bavard, il connaît chaque coin poissonneux des environs.");

    /// <summary>A newcomer of trade <paramref name="role"/> (by gender) settles in <paramref name="hamlet"/>; null if impossible.</summary>
    internal static NPC SpawnNewcomer(NPCHamlet hamlet, System.Func<char, string> role, System.Func<char, string> description)
        => SpawnNewcomer(hamlet, FreeHouse(hamlet), role, description);

    /// <summary>Same, in <paramref name="house"/> (null: at the hamlet's fire, homeless) — HamletSettlers chooses the beds itself.</summary>
    internal static NPC SpawnNewcomer(NPCHamlet hamlet, NPCHome house, System.Func<char, string> role, System.Func<char, string> description)
    {
        GameObject prefab = Resources.Load<GameObject>("NPC_Template");
        if (prefab == null) return null;
        char gender = Random.value < 0.5f ? 'f' : 'm';
        string name = NPCNames.NewColonistName(gender);
        Vector3 at = house != null ? house.Door : hamlet.GatheringPoint;
        GameObject go = Object.Instantiate(prefab, at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        GameObject parent = GameObject.Find("NPC");
        if (parent != null) go.transform.SetParent(parent.transform, true);
        go.name = name;
        NPC npc = go.GetComponent<NPC>();
        if (npc == null) { Object.Destroy(go); return null; }
        npc.npcName = name;
        npc.npcRole = role(gender);
        npc.npcDescription = description(gender);
        npc.npcColor = Color.HSVToRGB(Random.value, Random.Range(0.55f, 0.85f), Random.Range(0.75f, 1f));
        // Home and house set before Start, as for a loaded NPC: left to itself it would take the house
        // of the nearest settlement zone, which may be another hamlet.
        if (house != null)
        {
            NPCRoutine.RestoreHome(go, house.Door);
            NPCRoutine.RestoreHouse(go, house.Door);
        }
        return npc;
    }

    /// <summary>The hamlet's house with the most free beds and a dry door (the newcomer settles there); null if none.</summary>
    static NPCHome FreeHouse(NPCHamlet hamlet)
    {
        NPCHome best = null;
        foreach (NPCHome home in hamlet.Homes)
            if (home != null && home.FreeBeds > 0 && (best == null || home.FreeBeds > best.FreeBeds)) best = home;
        return best != null && NPCMovement.IsDryPoint(best.Door) ? best : null;
    }

    // ───────────────────────── Populator ─────────────────────────

    /// <summary>
    /// Populator prompt line for <paramref name="zone"/>: a fisher is required next to a fishing post,
    /// welcome by a fishing bank; "" elsewhere.
    /// </summary>
    public static string PromptLine(QuestZone zone)
    {
        if (zone == null) return "";
        Vector3 p = zone.transform.position;
        foreach (FishingPost post in FishingPost.All)
            if (post != null && FlatSq(post.StandPoint, p) <= PostToZone * PostToZone)
                return "- Le lieu a un ponton de peche : UN des PNJ DOIT etre pecheur ou pecheuse de metier (role 'Pecheur' ou 'Pecheuse').\n";
        if (FishWaters.TryShore(p, ZoneShore, out _, out _))
            return "- Le lieu est au bord de l'eau : un des PNJ peut etre pecheur ou pecheuse de metier.\n";
        return "";
    }

    // ───────────────────────── Console ─────────────────────────

    /// <summary>« peche pecheurs »: the pontoon hamlets, their residents and the candidate; « applique » runs the pass now.</summary>
    public static string Describe(bool apply)
    {
        var sb = new StringBuilder();
        List<NPCHamlet> hamlets = PontoonHamlets();
        if (hamlets.Count == 0) return "Aucun ponton de pêche (FishingPost) dans la scène.";
        NPC[] everyone = Object.FindObjectsByType<NPC>(FindObjectsSortMode.None);
        foreach (NPCHamlet h in hamlets)
        {
            List<NPC> residents = ResidentsOf(h);
            sb.Append("Hameau du ponton : ").Append(HamletStores.KeyOf(h)).Append(" (").Append(residents.Count).Append(" habitants)\n");
            foreach (NPC n in residents)
            {
                int t = Tier(n, h, residents, everyone, out string why);
                sb.Append("  ").Append(n.npcName).Append(" — ").Append(n.npcRole).Append(" : ")
                  .Append(NPCWorkplaces.IsFisherRole(n.npcRole) ? "PÊCHEUR" : t < 0 ? "protégé (" + why + ")" : "candidat " + t + " (" + why + ")")
                  .Append(", genre ").Append(GenderOf(n)).Append('\n');
            }
            NPC pick = PickCandidate(h, residents, out int tier);
            if (residents.Exists(n => NPCWorkplaces.IsFisherRole(n.npcRole))) sb.Append("  -> déjà pourvu d'un pêcheur\n");
            else sb.Append("  -> ").Append(pick != null ? "choix : " + pick.npcName + " (" + TierLabel(tier) + ")" : "aucun candidat : un nouveau venu s'installerait").Append('\n');
        }
        if (apply)
        {
            int changed = EnsureAll("console");
            sb.Append(changed > 0 ? changed + " hameau(x) pourvu(s) d'un pêcheur (voir la console Unity)." : "Rien à faire : chaque hameau du ponton a déjà son pêcheur.");
        }
        return sb.ToString().TrimEnd();
    }

    static float FlatSq(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }
}
