using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// NPCs who want a word (F7 BUG-20261218-105507, user decision « "!" discret + interpellation »): an NPC with a
/// REAL need shows a small « ! » above the head (<see cref="NPCNameDisplay.SetOfferMarker"/>) and hails a player
/// who comes close (« Voyageur, un mot ? », a speech bubble, with a cooldown). Talking to it opens the dialogue
/// with that need in mind: <see cref="NPCErrandContext"/> tells the chat call what worries the NPC, and the quest
/// analysis call (architecture B2) which mission answers it; the analysis alone still decides to propose one.
///
/// Real needs only:
/// - the hamlet's stores run short (<see cref="HamletStores"/>, under <see cref="HamletNeedsAnalysis.NeedLevel"/>):
///   firewood, food, hides, herbs, the same FETCH as <see cref="HamletNeedsAnalysis"/>; the resident whose trade
///   uses it speaks (the smith for the wood, the hunter for the meat, the healer for the herbs), else anyone;
/// - a dangerous beast prowls around the hamlet (user decision of 2026-12-18): a resident knows a fresh raid or
///   sighting of a raptor, a bear or a T-rex there (<see cref="NPCFactBook"/>: the night raids and the sightings of
///   <see cref="HamletThreats"/>, what the NPCs saw), and a territory of that species with a living animal lies within
///   the raids' reach (<see cref="HuntQuestRules.FindThreat"/>): a guard or a hunter of the hamlet asks for it to be
///   killed, a HUNT quest (<see cref="HuntQuestRules"/>). One per hamlet at a time, none while that beast is already hunted;
/// - now and then, in a hamlet that lacks nothing, someone has lost a tool of their trade in the wild (a FETCH of 1).
/// Few at a time: one per hamlet, two in a hamlet of four residents or more. Not the travelling merchant, not an NPC
/// who already gave the player a mission running. Nobody at all while the guided start runs (user decision of
/// 2026-12-18): no « ! » and no hail until the mentor's thread is over.
///
/// The « ! » goes once a mission is proposed, accepted or declined in the dialogue with that NPC
/// (<see cref="DialogueHistoryMarks.Logged"/>): a day before it may ask again, three after a refusal. It also goes
/// when the need is met (the stores back over half), when the NPC sleeps or is away (back after).
///
/// World system (ADR 0003): reasons on the players near an NPC, never on « the player ». Saved on the world side
/// (<see cref="NPCErrandSaveData"/>, user decision of 2026-12-18): the per-NPC delays in game minutes (GameClock), the
/// hamlet delays of the hunts, the lost tool in progress and the day its chance was drawn; the other needs are read
/// again from the stores and the news. Older saves: no delay. No AI call here. Self-installed in the Game scene.
/// </summary>
public class NPCErrandBoard : MonoBehaviour
{
    const float ScanSeconds = 5f;
    /// <summary>A player who comes this close is hailed (m).</summary>
    const float HailRadius = 9f;
    /// <summary>He is hailed again only after going this far (m), and the cooldown.</summary>
    const float HailRearmDistance = 20f;
    /// <summary>Real seconds between two hails of the same NPC.</summary>
    const float HailCooldown = 90f;
    /// <summary>Real seconds without a hail after the player talked to the NPC (he heard it already).</summary>
    const float TalkedHailPause = 600f;
    /// <summary>Game minutes before an NPC may want a word again: after a mission proposed or accepted, after a refusal.</summary>
    const float OfferCooldownMinutes = 24f * 60f;
    const float DeclineCooldownMinutes = 3f * 24f * 60f;
    /// <summary>The need is over once the store is back over this level (hysteresis over NeedLevel).</summary>
    const float RecoverLevel = 0.5f;
    /// <summary>Chance, once a game day for each hamlet lacking nothing, that someone has lost a tool.</summary>
    const float LostItemChancePerDay = 0.25f;
    /// <summary>A raid or a sighting of a dangerous beast older than this (game minutes) no longer makes a hunt errand.</summary>
    const float ThreatNewsMaxAgeMinutes = 36f * 60f;
    /// <summary>Scans a saved lost-tool errand waits for its NPC (the residents come up after a load) before it is dropped.</summary>
    const int PendingLostScans = 60;
    /// <summary>Key prefix of a hamlet's hunt delay in <see cref="cooldownUntil"/> (one hunt asked per hamlet at a time).</summary>
    const string HuntCooldownPrefix = "hunt:";
    /// <summary>Trades who ask for a beast to be killed (besides the hamlet's hunters, <see cref="HunterRoster"/>).</summary>
    static readonly string[] GuardTrades = { "garde", "guetteu", "sentinel", "veilleu", "chasseu", "traqueu", "pisteu", "trappeu" };

    static NPCErrandBoard instance;
    static NPCErrandSaveData pendingLoad;
    static bool hasPendingLoad;

    sealed class Errand
    {
        public NPC npc;
        public NPCRoutine routine;
        public NPCNameDisplay label;
        public NPCMovement movement;
        public string zoneId;
        public bool lostItem;
        public HamletResource resource;
        /// <summary>A beast to kill (HUNT) rather than things to bring (FETCH).</summary>
        public bool hunt;
        public CreatureSpeciesId species;
        public int territoryId = -1;
        public string itemId;
        public int quantity;
        /// <summary>The worry, in French, for the prompts: « dans votre hameau « X », le bois manque : il faudrait 5 fagots de bois ».</summary>
        public string worry;
        public string hail;
        public float nextHail;
        public bool playerNear;
        public bool markerShown;
    }

    readonly List<Errand> errands = new List<Errand>();
    /// <summary>NPC name (or « hunt: » + hamlet) → game minute until which it does not ask (proposed, accepted, declined). Saved.</summary>
    readonly Dictionary<string, float> cooldownUntil = new Dictionary<string, float>();
    /// <summary>Lost-tool errands of a loaded save, waiting for their NPC (name, hamlet, tool, scans left).</summary>
    readonly List<NPCErrandLostItem> pendingLost = new List<NPCErrandLostItem>();
    readonly Dictionary<NPCErrandLostItem, int> pendingLostScans = new Dictionary<NPCErrandLostItem, int>();
    /// <summary>NPC name → hamlet of the hunt it last asked for (session only: a refusal right after the proposal).</summary>
    readonly Dictionary<string, string> huntAskerZone = new Dictionary<string, string>();
    /// <summary>Hamlet zone id → game day its lost-tool chance was rolled.</summary>
    readonly Dictionary<string, int> lostRollDay = new Dictionary<string, int>();
    readonly List<Transform> players = new List<Transform>(4);
    float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        pendingLoad = null;
        hasPendingLoad = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != SceneNames.Game || FindFirstObjectByType<NPCErrandBoard>() != null) return;
        var go = new GameObject("NPCErrandBoard");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<NPCErrandBoard>();
    }

    void Awake()
    {
        instance = this;
        if (hasPendingLoad) { hasPendingLoad = false; Apply(pendingLoad); pendingLoad = null; }
    }

    void OnEnable() { DialogueHistoryMarks.Logged += OnMissionLogged; }

    void OnDisable()
    {
        DialogueHistoryMarks.Logged -= OnMissionLogged;
        foreach (Errand e in errands) SetMarker(e, false);
        errands.Clear();
    }

    void OnDestroy() { if (instance == this) instance = null; }

    // ───────────────────────── Queries (NPCErrandContext) ─────────────────────────

    /// <summary>The worry of <paramref name="npcName"/>, for the chat call (empty when it has none).</summary>
    public static string ChatContextFor(string npcName)
    {
        Errand e = instance != null ? instance.Find(npcName) : null;
        if (e == null) return "";
        return $"VOTRE SOUCI DU MOMENT (réel) : {e.worry}. Vous venez d'interpeller le voyageur (« Voyageur, un mot ? ») " +
               "parce que vous cherchez de l'aide. Dans votre réponse, après un salut bref, dites-lui simplement ce qui vous " +
               "préoccupe, en une ou deux phrases, et demandez-lui s'il pourrait vous aider. Ne parlez ni de « mission » ni de " +
               "« quête », ne promettez pas de somme précise. Dites-le tout de suite, dans cette réplique : ne proposez pas d'en " +
               "parler plus tard ni ailleurs. S'il refuse ou parle d'autre chose, n'insistez pas.";
    }

    /// <summary>The mission that answers the worry, for the quest analysis call (empty when it has none).</summary>
    public static string AnalysisContextFor(string npcName)
    {
        Errand e = instance != null ? instance.Find(npcName) : null;
        if (e == null) return "";
        string who = TextFormatter.FormatName(e.npc.npcName);
        string token = e.hunt ? HuntQuestRules.Token(e.species, e.zoneId) : HamletNeedsAnalysis.FetchToken(e.itemId, e.quantity);
        string kind = e.hunt
            ? " C'est une mission de chasse (HUNT : abattre la bête et rapporter une preuve) ; ce token-là uniquement, recopié tel quel."
            : "";
        return $"BESOIN À L'ORIGINE DE CETTE CONVERSATION : {who} a interpellé le voyageur pour un souci réel ({e.worry}). " +
               "Si, dans son DERNIER message, le joueur accepte d'aider, propose son aide ou demande ce qu'il peut faire pour ce " +
               $"souci, la mission qui en découle est : {token}.{kind} " +
               "S'il refuse, hésite, change de sujet ou ne fait que bavarder : NONE.";
    }

    /// <summary>
    /// A guard or a hunter of its hamlet: the one who asks for a dangerous beast to be killed (the « ! » hunts, and
    /// <see cref="QuestProposalGuard"/> when a beast comes up in a talk).
    /// </summary>
    public static bool AsksForHunts(NPC npc)
    {
        if (npc == null) return false;
        NPCRoutine routine = npc.GetComponent<NPCRoutine>();
        return (routine != null && HunterRoster.IsHunter(routine)) || TradeMatches(npc, GuardTrades);
    }

    /// <summary>Has a need and wants a word (debug, bug reports).</summary>
    public static bool Wants(string npcName) => instance != null && instance.Find(npcName) != null;

    Errand Find(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;
        foreach (Errand e in errands)
            if (e.npc != null && e.npc.npcName == npcName) return e;
        return null;
    }

    // ───────────────────────── Live ─────────────────────────

    void Update()
    {
        // The guided start runs (user decision of 2026-12-18): nobody wants a word, no « ! », no hail.
        if (GuidedStartRunning())
        {
            if (errands.Count > 0) ClearAll("début guidé en cours");
            return;
        }
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + ScanSeconds;
            Scan();
        }
        Tick();
    }

    static bool GuidedStartRunning() => GuidedStartDirector.Instance != null && GuidedStartDirector.Instance.IsActive;

    /// <summary>Every « ! » goes, without any delay (the needs come back by themselves after).</summary>
    void ClearAll(string why)
    {
        for (int i = errands.Count - 1; i >= 0; i--) Remove(errands[i], why, 0f);
    }

    /// <summary>Markers and hails, every frame (cheap: a few NPCs at most).</summary>
    void Tick()
    {
        if (errands.Count == 0) return;
        bool hidden = SpeechBubbles.HiddenByUI();
        CollectPlayers();
        foreach (Errand e in errands)
        {
            if (e.npc == null) continue;
            bool available = IsAvailable(e.routine);
            SetMarker(e, available);
            if (e.movement != null && e.movement.IsInDialogue)
            {
                e.nextHail = Time.unscaledTime + TalkedHailPause;   // the player is talking to it
                e.playerNear = true;
                continue;
            }
            float nearest = NearestPlayerDistance(e.npc.transform.position);
            if (nearest > HailRearmDistance) e.playerNear = false;
            if (hidden || !available || e.playerNear || nearest > HailRadius) continue;
            e.playerNear = true;
            if (Time.unscaledTime < e.nextHail) continue;
            e.nextHail = Time.unscaledTime + HailCooldown;
            SpeechBubbles.Show(e.npc.transform, e.hail, SpeechBubbles.DurationFor(e.hail));
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[Errand] {e.npc.npcName} interpelle le voyageur : {e.hail}");
        }
    }

    /// <summary>
    /// The players around (ADR 0003). Single access point until the player registry: the character that
    /// carries the vitals, as <see cref="PlayerCraftGoal.Local"/>.
    /// </summary>
    void CollectPlayers()
    {
        players.Clear();
        if (PlayerRegistry.LocalVitals != null) players.Add(PlayerRegistry.LocalVitals.transform);
    }

    float NearestPlayerDistance(Vector3 at)
    {
        float best = float.MaxValue;
        foreach (Transform p in players)
            if (p != null) best = Mathf.Min(best, Vector3.Distance(p.position, at));
        return best;
    }

    /// <summary>Drops the needs that are over, then gives the hamlets' real needs to a resident (few at a time).</summary>
    void Scan()
    {
        for (int i = errands.Count - 1; i >= 0; i--)
        {
            Errand e = errands[i];
            string why = StillValid(e);
            if (why == null) continue;
            Remove(e, why, 0f);
        }
        RestorePendingLost();

        foreach (HamletStores store in HamletStores.All)
        {
            if (store == null || string.IsNullOrEmpty(store.ZoneId)) continue;
            List<NPCRoutine> residents = HamletLabel.Residents(store.ZoneId);
            if (residents.Count == 0) continue;
            int max = residents.Count >= 4 ? 2 : 1;
            int count = CountIn(store.ZoneId);
            bool anyShort = false;

            // A dangerous beast prowling around comes first: a guard or a hunter asks for it to be killed.
            if (count < max && !HasHuntErrand(store.ZoneId) && TryAddHuntErrand(store.ZoneId, residents)) count++;

            // The shortest resource first.
            var shortages = new List<HamletResource>();
            foreach (HamletResource r in HamletStores.Resources)
                if (store.Level01(r) < HamletNeedsAnalysis.NeedLevel && HamletNeedsAnalysis.TryNeed(r, out _, out _, out _))
                    shortages.Add(r);
            shortages.Sort((a, b) => store.Level01(a).CompareTo(store.Level01(b)));
            foreach (HamletResource r in shortages)
            {
                anyShort = true;
                if (count >= max) break;
                if (HasResourceErrand(store.ZoneId, r)) continue;
                NPCRoutine who = PickResident(residents, ResourceTrades(r));
                if (who == null) continue;
                if (AddStoreErrand(who, store.ZoneId, r)) count++;
            }

            if (anyShort || count > 0 || pendingLost.Count > 0) continue;
            int day = GameClock.Instance != null ? GameClock.Instance.Day : 1;
            if (lostRollDay.TryGetValue(store.ZoneId, out int rolled) && rolled == day) continue;
            lostRollDay[store.ZoneId] = day;
            if (AnyLostItemErrand() || Random.value >= LostItemChancePerDay) continue;
            NPCRoutine loser = PickResident(residents, null);
            if (loser != null) AddLostItemErrand(loser, store.ZoneId);
        }
    }

    /// <summary>Null while the need holds, else why it is over (log).</summary>
    string StillValid(Errand e)
    {
        if (e.npc == null || !e.npc.isActiveAndEnabled) return "PNJ absent";
        if (HasQuestRunningFrom(e.npc.npcName)) return "mission en cours avec le joueur";
        if (e.lostItem) return null;
        if (e.hunt) return HuntStillValid(e);
        HamletStores store = HamletStores.Get(e.zoneId);
        if (store == null) return "hameau introuvable";
        return store.Level01(e.resource) >= RecoverLevel ? "besoin comblé" : null;
    }

    int CountIn(string zoneId)
    {
        int n = 0;
        foreach (Errand e in errands) if (e.zoneId == zoneId) n++;
        return n;
    }

    bool HasResourceErrand(string zoneId, HamletResource r)
    {
        foreach (Errand e in errands) if (e.zoneId == zoneId && !e.lostItem && !e.hunt && e.resource == r) return true;
        return false;
    }

    bool HasHuntErrand(string zoneId)
    {
        foreach (Errand e in errands) if (e.zoneId == zoneId && e.hunt) return true;
        return false;
    }

    bool AnyLostItemErrand()
    {
        foreach (Errand e in errands) if (e.lostItem) return true;
        return false;
    }

    // ───────────────────────── Who asks ─────────────────────────

    /// <summary>A resident free to ask: the first whose trade matches <paramref name="trades"/>, else one at random.</summary>
    NPCRoutine PickResident(List<NPCRoutine> residents, string[] trades)
    {
        var free = new List<NPCRoutine>();
        foreach (NPCRoutine r in residents) if (CanAsk(r)) free.Add(r);
        if (free.Count == 0) return null;
        if (trades != null)
            foreach (NPCRoutine r in free)
                if (TradeMatches(r.GetComponent<NPC>(), trades)) return r;
        return free[Random.Range(0, free.Count)];
    }

    bool CanAsk(NPCRoutine r)
    {
        if (r == null || !IsAvailable(r)) return false;
        NPC npc = r.GetComponent<NPC>();
        if (npc == null || string.IsNullOrEmpty(npc.npcName) || !npc.isActiveAndEnabled) return false;
        if (Find(npc.npcName) != null) return false;
        if (cooldownUntil.TryGetValue(npc.npcName, out float until) && Now < until) return false;
        if (npc.GetComponent<TravellingMerchant>() != null) return false;
        if (GuidedStartDirector.IsMentorShopLocked(npc)) return false;   // the mentor, while the guided start runs
        if (HasQuestRunningFrom(npc.npcName)) return false;
        return NPCQuestTurnIn.FindReadyQuest(npc) == null;
    }

    /// <summary>Awake and at home: not asleep, not away, not on the road.</summary>
    static bool IsAvailable(NPCRoutine r)
    {
        if (r == null || !r.IsReady) return false;
        switch (r.Current)
        {
            case NPCRoutine.State.Rest:
            case NPCRoutine.State.Away:
            case NPCRoutine.State.Travel:
            case NPCRoutine.State.Sheltered:
                return false;
            default:
                return true;
        }
    }

    static bool HasQuestRunningFrom(string npcName) =>
        QuestJournal.Instance != null && QuestJournal.Instance.GetActiveQuestFrom(npcName) != null;

    static bool TradeMatches(NPC npc, string[] trades)
    {
        if (npc == null || string.IsNullOrEmpty(npc.npcRole) || trades == null) return false;
        string role = QuestTokenDetector.NormalizeForMatch(npc.npcRole);
        foreach (string t in trades) if (role.Contains(t)) return true;
        return false;
    }

    static string[] ResourceTrades(HamletResource r)
    {
        switch (r)
        {
            case HamletResource.Firewood: return new[] { "retameu", "forgeron", "forgeu", "bucheron" };
            case HamletResource.Food: return new[] { "chasseu", "cuisini", "fermier", "pecheu" };
            case HamletResource.Hides: return new[] { "tanneu", "pelleti", "chasseu" };
            case HamletResource.Herbs: return new[] { "guerisseu", "herbori", "soigneu", "apothicai" };
            default: return null;
        }
    }

    // ───────────────────────── Needs ─────────────────────────

    bool AddStoreErrand(NPCRoutine routine, string zoneId, HamletResource r)
    {
        if (!HamletNeedsAnalysis.TryNeed(r, out string itemId, out int quantity, out string shortage)) return false;
        string things = ThingsLabel(itemId);
        var e = NewErrand(routine, zoneId);
        if (e == null) return false;
        e.resource = r;
        e.itemId = itemId;
        e.quantity = quantity;
        e.worry = $"dans votre hameau « {HamletLabel.Of(zoneId)} », {shortage} : il faudrait {quantity} {things}";
        e.hail = HailLine(r);
        Add(e);
        return true;
    }

    void AddLostItemErrand(NPCRoutine routine, string zoneId, string itemId = null)
    {
        var e = NewErrand(routine, zoneId);
        if (e == null) return;
        e.lostItem = true;
        e.itemId = string.IsNullOrEmpty(itemId) ? LostItemFor(e.npc) : itemId;
        e.quantity = 1;
        e.worry = $"vous avez égaré votre {LostLabel(e.itemId)} quelque part dans la nature, pas très loin du hameau, " +
                  "et vos journées sont trop pleines pour aller le chercher";
        e.hail = Random.value < 0.5f ? "Voyageur, un mot ? J'ai perdu quelque chose." : "Hé, voyageur ! Vous auriez un instant ?";
        Add(e);
    }

    Errand NewErrand(NPCRoutine routine, string zoneId)
    {
        NPC npc = routine != null ? routine.GetComponent<NPC>() : null;
        if (npc == null) return null;
        // The dialogue reads the worry through this component (INPCDialogueContext).
        if (npc.GetComponent<NPCErrandContext>() == null) npc.gameObject.AddComponent<NPCErrandContext>();
        return new Errand
        {
            npc = npc,
            routine = routine,
            label = npc.GetComponent<NPCNameDisplay>(),
            movement = npc.GetComponent<NPCMovement>(),
            zoneId = zoneId,
            nextHail = Time.unscaledTime + Random.Range(0f, 10f),
        };
    }

    void Add(Errand e)
    {
        errands.Add(e);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Errand] {e.npc.npcName} ({HamletLabel.Of(e.zoneId)}) veut un mot : {e.worry}");
    }

    void Remove(Errand e, string why, float cooldownMinutes)
    {
        SetMarker(e, false);
        errands.Remove(e);
        if (e.npc != null && cooldownMinutes > 0f) SetCooldown(e.npc.npcName, cooldownMinutes);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Errand] {(e.npc != null ? e.npc.npcName : "?")} : plus de « ! » ({why})");
    }

    void SetCooldown(string npcName, float minutes)
    {
        float until = Now + minutes;
        if (!cooldownUntil.TryGetValue(npcName, out float current) || current < until) cooldownUntil[npcName] = until;
    }

    static void SetMarker(Errand e, bool show)
    {
        if (e.markerShown == show) return;
        e.markerShown = show;
        if (e.label == null && e.npc != null) e.label = e.npc.GetComponent<NPCNameDisplay>();
        if (e.label != null) e.label.SetOfferMarker(show);
    }

    /// <summary>A mission proposed, accepted or declined in a dialogue with an NPC who wanted a word: the « ! » goes.</summary>
    void OnMissionLogged(string npcName, string label)
    {
        bool declined = label == DialogueHistoryMarks.Declined;
        if (!declined && label != DialogueHistoryMarks.Proposed && label != DialogueHistoryMarks.Accepted) return;
        float cooldown = declined ? DeclineCooldownMinutes : OfferCooldownMinutes;
        Errand e = Find(npcName);
        if (e != null && e.hunt)
        {
            SetCooldown(HuntCooldownPrefix + e.zoneId, cooldown);   // nobody else of the hamlet asks for it at once
            huntAskerZone[npcName] = e.zoneId;                      // a refusal after the proposal delays the hamlet too
        }
        if (e != null) Remove(e, declined ? "mission refusée" : label == DialogueHistoryMarks.Accepted ? "mission acceptée" : "mission proposée", cooldown);
        else if (declined)
        {
            SetCooldown(npcName, cooldown);   // proposed first (the « ! » went then): a refusal waits longer
            if (huntAskerZone.TryGetValue(npcName, out string zone)) SetCooldown(HuntCooldownPrefix + zone, cooldown);
        }
    }

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time / 60f;

    // ───────────────────────── Hunts (HUNT) ─────────────────────────

    /// <summary>
    /// A dangerous beast prowls around <paramref name="zoneId"/> (fresh raid or sighting known by a resident, and a
    /// territory of that species with a living animal within reach) and nobody hunts it yet: a guard or a hunter of
    /// the hamlet wants a word. False if not, or if nobody fit to ask is free.
    /// </summary>
    bool TryAddHuntErrand(string zoneId, List<NPCRoutine> residents)
    {
        if (cooldownUntil.TryGetValue(HuntCooldownPrefix + zoneId, out float until) && Now < until) return false;
        if (!TryThreat(zoneId, residents, out CreatureSpeciesId species, out EcosystemTerritory territory)) return false;
        if (TerritoryHunted(territory.id)) return false;

        NPCRoutine who = null;
        foreach (NPCRoutine r in residents)
        {
            if (!CanAsk(r)) continue;
            if (HunterRoster.IsHunter(r) || TradeMatches(r.GetComponent<NPC>(), GuardTrades)) { who = r; break; }
        }
        if (who == null) return false;   // a guard or a hunter only

        var e = NewErrand(who, zoneId);
        if (e == null) return false;
        e.hunt = true;
        e.species = species;
        e.territoryId = territory.id;
        e.quantity = 1;
        string place = HamletLabel.Of(zoneId);
        string proof = HuntQuestRules.ProofPhrase(species);
        e.worry = species == CreatureSpeciesId.Velociraptor
            ? $"des vélociraptors rôdent autour de votre hameau « {place} » ces jours-ci : il faudrait en abattre un pour " +
              $"éloigner la bande avant qu'il y ait un blessé (qui s'en chargerait vous rapporterait {proof} en preuve)"
            : $"{CreatureSpecies.WithArticle(species)} rôde autour de votre hameau « {place} » ces jours-ci : il faudrait " +
              $"l'abattre avant qu'il y ait un blessé (qui s'en chargerait vous rapporterait {proof} en preuve)";
        e.hail = species == CreatureSpeciesId.Velociraptor
            ? "Voyageur, un mot ? Des raptors rôdent par ici."
            : $"Voyageur ! Un mot : {CreatureSpecies.WithArticle(species)} rôde autour du hameau.";
        Add(e);
        return true;
    }

    /// <summary>Null while the beast still prowls and nobody hunts it, else why the « ! » goes.</summary>
    string HuntStillValid(Errand e)
    {
        if (TerritoryHunted(e.territoryId)) return "bête déjà chassée";
        if (!TryThreat(e.zoneId, HamletLabel.Residents(e.zoneId), out CreatureSpeciesId species, out EcosystemTerritory territory))
            return "danger passé";
        if (species != e.species || territory.id != e.territoryId) return "autre bête";
        return null;
    }

    /// <summary>
    /// The freshest raid or sighting of a huntable beast at <paramref name="zoneId"/> known by a resident (first hand
    /// or told), younger than <see cref="ThreatNewsMaxAgeMinutes"/>, whose species has a living territory within
    /// reach of the hamlet (<see cref="HuntQuestRules.FindThreat"/>, the same rule as the quest token).
    /// </summary>
    static bool TryThreat(string zoneId, List<NPCRoutine> residents, out CreatureSpeciesId species, out EcosystemTerritory territory)
    {
        species = CreatureSpeciesId.Unknown;
        territory = null;
        if (!TryHamletCenter(zoneId, out Vector3 center)) return false;
        float now = NPCDayLogs.Now;
        float freshest = float.MinValue;
        foreach (NPCRoutine r in residents)
        {
            if (r == null) continue;
            foreach (NPCFact f in NPCFactBook.Of(r.NpcName))
            {
                if (f == null || f.zoneId != zoneId || (f.kind != NPCFactKind.Sighting && f.kind != NPCFactKind.Event)) continue;
                if (now - f.gameMinute > ThreatNewsMaxAgeMinutes || f.gameMinute <= freshest) continue;
                if (!System.Enum.TryParse(f.subject, out CreatureSpeciesId s) || !HuntQuestRules.IsHuntable(s)) continue;
                EcosystemTerritory t = HuntQuestRules.FindThreat(center, s);
                if (t == null) continue;
                freshest = f.gameMinute;
                species = s;
                territory = t;
            }
        }
        return territory != null;
    }

    static bool TryHamletCenter(string zoneId, out Vector3 center)
    {
        center = Vector3.zero;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null || HamletStores.KeyOf(h) != zoneId) continue;
            center = HamletThreats.Center(h);
            return true;
        }
        return false;
    }

    /// <summary>A HUNT quest already targets this territory (whoever gave it): nobody asks for it again.</summary>
    static bool TerritoryHunted(int territoryId)
    {
        if (QuestManager.Instance == null || territoryId < 0) return false;
        foreach (ActiveQuest q in QuestManager.Instance.activeQuests)
            if (q != null && !q.isCompleted && q.questData != null && q.questData.questType == QuestType.HUNT
                && HuntQuestRules.TerritoryId(q.questData) == territoryId) return true;
        return false;
    }

    // ───────────────────────── Save (world side) ─────────────────────────

    /// <summary>Delays, lost tool in progress, lost-tool draws (null without a board: an older save on load).</summary>
    public static NPCErrandSaveData CaptureSaveData()
    {
        NPCErrandBoard b = instance;
        if (b == null) return null;
        var data = new NPCErrandSaveData();
        float now = Now;
        foreach (KeyValuePair<string, float> kv in b.cooldownUntil)
            if (kv.Value > now) data.cooldowns.Add(new NPCErrandCooldown { key = kv.Key, untilMinute = kv.Value });
        foreach (Errand e in b.errands)
            if (e.lostItem && e.npc != null)
                data.lostItems.Add(new NPCErrandLostItem { npcName = e.npc.npcName, zoneId = e.zoneId, itemId = e.itemId });
        foreach (NPCErrandLostItem p in b.pendingLost) data.lostItems.Add(p);
        foreach (KeyValuePair<string, int> kv in b.lostRollDay) data.lostRolls.Add(new NPCErrandLostRoll { zoneId = kv.Key, day = kv.Value });
        return data;
    }

    /// <summary>Load: null (older save) = no delay, nothing lost. Applied when the board starts if it is not there yet.</summary>
    public static void ApplySaveData(NPCErrandSaveData data)
    {
        if (instance == null) { pendingLoad = data; hasPendingLoad = true; return; }
        instance.Apply(data);
    }

    void Apply(NPCErrandSaveData data)
    {
        ClearAll("chargement");
        cooldownUntil.Clear();
        lostRollDay.Clear();
        pendingLost.Clear();
        pendingLostScans.Clear();
        huntAskerZone.Clear();
        if (data == null) return;
        if (data.cooldowns != null)
            foreach (NPCErrandCooldown c in data.cooldowns)
                if (c != null && !string.IsNullOrEmpty(c.key)) cooldownUntil[c.key] = c.untilMinute;
        if (data.lostRolls != null)
            foreach (NPCErrandLostRoll r in data.lostRolls)
                if (r != null && !string.IsNullOrEmpty(r.zoneId)) lostRollDay[r.zoneId] = r.day;
        if (data.lostItems != null)
            foreach (NPCErrandLostItem l in data.lostItems)
                if (l != null && !string.IsNullOrEmpty(l.npcName) && !string.IsNullOrEmpty(l.itemId))
                {
                    pendingLost.Add(l);
                    pendingLostScans[l] = PendingLostScans;
                }
        nextScan = Time.unscaledTime + 1f;
    }

    /// <summary>A saved lost tool goes back to its NPC once the residents are up (dropped if the NPC never shows up).</summary>
    void RestorePendingLost()
    {
        for (int i = pendingLost.Count - 1; i >= 0; i--)
        {
            NPCErrandLostItem l = pendingLost[i];
            NPCRoutine owner = null;
            foreach (NPCRoutine r in HamletLabel.Residents(l.zoneId))
                if (r != null && r.NpcName == l.npcName) { owner = r; break; }
            if (owner != null)
            {
                if (!CanAsk(owner)) continue;   // asleep, away...: it waits for its owner
                pendingLost.RemoveAt(i);
                pendingLostScans.Remove(l);
                AddLostItemErrand(owner, l.zoneId, l.itemId);
                continue;
            }
            int left = pendingLostScans.TryGetValue(l, out int n) ? n - 1 : 0;
            if (left > 0) { pendingLostScans[l] = left; continue; }
            pendingLost.RemoveAt(i);
            pendingLostScans.Remove(l);
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[Errand] {l.npcName} : objet perdu de la sauvegarde abandonné (PNJ introuvable ou occupé)");
        }
    }

    static string HailLine(HamletResource r)
    {
        if (Random.value < 0.3f) return "Hé, voyageur ! Vous auriez un instant ?";
        switch (r)
        {
            case HamletResource.Firewood: return "Voyageur, un mot ? Le bois vient à manquer.";
            case HamletResource.Food: return "Voyageur, un mot ? On manque de vivres, ici.";
            case HamletResource.Hides: return "Voyageur ! Un mot, si vous avez un moment ?";
            case HamletResource.Herbs: return "Voyageur, un mot ? Mes herbes s'épuisent.";
            default: return "Voyageur, un mot ?";
        }
    }

    /// <summary>The FETCH object in French, plural: « fagots de bois », « peaux de bête ».</summary>
    static string ThingsLabel(string itemId)
    {
        switch (itemId)
        {
            case "fagots_de_bois": return "fagots de bois";
            case "viande_de_gibier": return "morceaux de viande de gibier";
            case "peaux_de_bete": return "peaux de bête";
            case "herbes_medicinales": return "poignées d'herbes médicinales";
            default: return itemId.Replace('_', ' ');
        }
    }

    static string LostLabel(string itemId)
    {
        switch (itemId)
        {
            case "sacoche_d_herbes": return "sacoche d'herbes";
            case "boite_a_hamecons": return "boîte à hameçons";
            case "grattoir_a_peaux": return "grattoir à peaux";
            case "pierre_a_aiguiser": return "pierre à aiguiser";
            default: return itemId.Replace('_', ' ');
        }
    }

    /// <summary>A tool of the NPC's trade (snake_case, the FETCH object), else a common belonging.</summary>
    static string LostItemFor(NPC npc)
    {
        if (TradeMatches(npc, new[] { "chasseu", "traqueu", "pisteu", "trappeu" })) return "couteau_de_chasse";
        if (TradeMatches(npc, new[] { "guerisseu", "herbori", "soigneu", "apothicai" })) return "sacoche_d_herbes";
        if (TradeMatches(npc, new[] { "retameu", "forgeron", "forgeu" })) return "pince_de_forge";
        if (TradeMatches(npc, new[] { "pecheu" })) return "boite_a_hamecons";
        if (TradeMatches(npc, new[] { "tanneu", "pelleti" })) return "grattoir_a_peaux";
        string[] common = { "gourde_en_cuir", "pierre_a_aiguiser", "bourse_de_cuir", "pipe_en_bois" };
        return common[Random.Range(0, common.Length)];
    }
}
