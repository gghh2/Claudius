using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Why a hamlet's opinion of the traveller changed (SPEC_reputation).</summary>
public enum ReputationReason { Quest, SoldShortage, Gift, Gossip, RaidDefence, WoundedHealed, Vigil, Theft, Decay, Console, Livestock }

/// <summary>Standing of the traveller in a hamlet, from the score (see <see cref="HamletReputation.TierOf(float)"/>).</summary>
public enum ReputationTier { Wary, Cold, Neutral, Liked, OneOfUs }

/// <summary>
/// What each hamlet thinks of the traveller (SPEC_reputation, lots R1 and R5): a score per hamlet in
/// [-100, +100], 0 at the start. Prices, food gifts and workshop fees read it; the NPCs speak from it.
///   - <see cref="Add"/> is the one entry point (quests, sales, gifts, raids...). A notable act
///     (|applied| ≥ <see cref="DeedThreshold"/>) with a <c>sourceFact</c> becomes a piece of news
///     (<see cref="NPCFactKind.Deed"/>) its witness passes on; a hamlet that hears it from afar gains
///     <see cref="GossipShare"/> of it, divided by the number of tellings, once per act.
///   - The market hamlet has no score of its own: it reads the average of the other hamlets, and what
///     is done for it is shared by all of them (<see cref="MarketShare"/> each).
///   - Each NPC has a small personal bias (direct acts toward it): only its welcome uses it.
///   - Scores drift back toward 0 for each game day without contact (lazy catch-up, time skips included).
/// Static, saved by <see cref="ReputationSaveData"/>; reset when the world scene goes away.
/// </summary>
public static class HamletReputation
{
    public const float MinScore = -100f, MaxScore = 100f;
    public const float WaryBelow = -40f, ColdBelow = -10f, LikedFrom = 15f, OneOfUsFrom = 45f;
    public const float BiasLimit = 20f;
    /// <summary>An act at least this big (once applied) with a fact becomes news.</summary>
    public const float DeedThreshold = 4f;
    public const float GossipShare = 0.25f;
    public const float MarketShare = 1f / 3f;
    /// <summary>Share of the score lost per game day without contact (a negative score: half as fast).</summary>
    public const float DailyDecay = 0.01f, NegativeDailyDecay = 0.005f, BiasDailyDecay = 0.03f;
    public const int MaxCatchUpDays = 120;
    /// <summary>Deeds are forgotten after this many days (the news itself dies sooner, see NPCFactBook).</summary>
    public const int DeedLifeDays = 3;
    public const string DeedSubjectPrefix = "voyageur:";
    const int MaxLog = 30;

    public class Deed
    {
        public int id;
        public string zoneId;
        public float delta;
        public string text;
        public int day;
    }

    public class DailyGain
    {
        public int day;
        public float sold;
        public float gift;
    }

    static readonly Dictionary<string, float> scores = new Dictionary<string, float>();
    static readonly Dictionary<string, int> lastContact = new Dictionary<string, int>();
    static readonly Dictionary<string, float> bias = new Dictionary<string, float>();
    static readonly Dictionary<int, Deed> deeds = new Dictionary<int, Deed>();
    static readonly HashSet<string> credited = new HashSet<string>();
    static readonly Dictionary<string, DailyGain> gains = new Dictionary<string, DailyGain>();
    static readonly Dictionary<string, bool> marketCache = new Dictionary<string, bool>();
    static readonly List<string> log = new List<string>();
    static int nextDeedId = 1;
    static int lastDecayDay = -1;

    /// <summary>(hamletId, oldScore, newScore, reason, sourceFact). After every non-zero change, gossip and decay included.</summary>
    public static event Action<string, float, float, ReputationReason, string> Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Reset(); Changed = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        NPCFactBook.Learned -= OnFactLearned;
        NPCFactBook.Learned += OnFactLearned;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    static void OnSceneUnloaded(Scene scene)
    {
        marketCache.Clear();
        // The world went away (back to the menu): a new game starts unknown everywhere, a load replaces all.
        if (NPCHamlet.All.Count == 0) Reset();
    }

    /// <summary>Forgets everything (new game, console).</summary>
    public static void Reset()
    {
        scores.Clear(); lastContact.Clear(); bias.Clear(); deeds.Clear(); credited.Clear(); gains.Clear();
        marketCache.Clear(); log.Clear();
        nextDeedId = 1;
        lastDecayDay = -1;
    }

    static bool DebugOn => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);
    public static int Today => GameClock.Instance != null ? GameClock.Instance.Day : 1;

    // ───────────────────────── Reading ─────────────────────────

    /// <summary>Score of a hamlet (the market: average of the others). 0 when unknown.</summary>
    public static float Get(string hamletId)
    {
        if (string.IsNullOrEmpty(hamletId)) return 0f;
        CatchUp();
        if (IsMarket(hamletId)) return MarketAverage();
        return scores.TryGetValue(hamletId, out float s) ? s : 0f;
    }

    public static ReputationTier TierOf(string hamletId) => TierOf(Get(hamletId));

    public static ReputationTier TierOf(float score)
    {
        if (score < WaryBelow) return ReputationTier.Wary;
        if (score < ColdBelow) return ReputationTier.Cold;
        if (score < LikedFrom) return ReputationTier.Neutral;
        if (score < OneOfUsFrom) return ReputationTier.Liked;
        return ReputationTier.OneOfUs;
    }

    /// <summary>Personal bias of an NPC toward the traveller (±<see cref="BiasLimit"/>).</summary>
    public static float Bias(string npcName)
    {
        CatchUp();
        return !string.IsNullOrEmpty(npcName) && bias.TryGetValue(npcName, out float b) ? b : 0f;
    }

    /// <summary>Home hamlet of an NPC (zone key), or null (merchant, not ready).</summary>
    public static string HomeOf(string npcName)
    {
        NPCRoutine r = string.IsNullOrEmpty(npcName) ? null : NPCRoutine.Find(npcName);
        return r != null && r.IsReady ? r.HamletZoneId : null;
    }

    /// <summary>What <paramref name="npcName"/> feels: its hamlet's score plus its own bias.</summary>
    public static float Perceived(string npcName)
    {
        return Mathf.Clamp(Get(HomeOf(npcName)) + Bias(npcName), MinScore, MaxScore);
    }

    /// <summary>True if the hamlet holds the market zone (no score of its own).</summary>
    public static bool IsMarket(string hamletId)
    {
        if (string.IsNullOrEmpty(hamletId)) return false;
        if (marketCache.TryGetValue(hamletId, out bool cached)) return cached;
        QuestZone zone = QuestZone.FindById(hamletId);
        bool market = zone != null && zone.zoneType == QuestZoneType.Market;
        if (zone != null) marketCache[hamletId] = market;   // not cached before the zones exist
        return market;
    }

    /// <summary>Hamlets with a score of their own (every hamlet store but the market).</summary>
    public static List<string> ScoredHamlets()
    {
        var list = new List<string>();
        foreach (HamletStores s in HamletStores.All)
            if (s != null && !IsMarket(s.ZoneId)) list.Add(s.ZoneId);
        return list;
    }

    static float MarketAverage()
    {
        List<string> ids = ScoredHamlets();
        if (ids.Count == 0) return 0f;
        float sum = 0f;
        foreach (string id in ids) sum += scores.TryGetValue(id, out float s) ? s : 0f;
        return sum / ids.Count;
    }

    // ───────────────────────── Changing ─────────────────────────

    /// <summary>
    /// The traveller did something for (or against) <paramref name="hamletId"/>. <paramref name="amount"/>:
    /// signed points on the -100..+100 scale, applied as given (callers weigh by need, see
    /// <see cref="Urgency"/>). <paramref name="sourceFact"/>: short neutral French clause
    /// (« le voyageur a soigné Mariano »), the news if the act is notable. <paramref name="witness"/>:
    /// the NPC who lived it (it remembers it and tells it first); else residents of the hamlet.
    /// Returns the change actually applied (the market: what each hamlet got).
    /// </summary>
    public static float Add(string hamletId, float amount, ReputationReason reason, string sourceFact = null, string witness = null)
    {
        if (string.IsNullOrEmpty(hamletId) || Mathf.Approximately(amount, 0f)) return 0f;
        // Network client: the host's reputation is the truth (ReputationRequests); the expected change is returned.
        if (ReputationRequests.Forward(ReputationRequests.Op.Add, hamletId, amount, reason, 0f, sourceFact, witness)) return amount;
        CatchUp();
        if (IsMarket(hamletId))
        {
            float share = amount * MarketShare;
            foreach (string id in ScoredHamlets()) Apply(id, share, reason, sourceFact);
            lastContact[hamletId] = Today;
            if (Mathf.Abs(amount) >= DeedThreshold && !string.IsNullOrEmpty(sourceFact) && IsDeedReason(reason))
                CreateDeed(hamletId, share, sourceFact, witness);
            return share;
        }
        float applied = Apply(hamletId, amount, reason, sourceFact);
        if (Mathf.Abs(applied) >= DeedThreshold && !string.IsNullOrEmpty(sourceFact) && IsDeedReason(reason))
            CreateDeed(hamletId, applied, sourceFact, witness);
        return applied;
    }

    /// <summary>
    /// Like <see cref="Add"/>, but a hamlet gives at most <paramref name="dailyCap"/> per game day for
    /// sales (<see cref="ReputationReason.SoldShortage"/>) or gifts (<see cref="ReputationReason.Gift"/>).
    /// The day's total becomes news when it first reaches <see cref="DeedThreshold"/>.
    /// </summary>
    public static float AddCapped(string hamletId, float amount, ReputationReason reason, float dailyCap, string sourceFact, string witness)
    {
        if (string.IsNullOrEmpty(hamletId) || amount <= 0f) return 0f;
        if (ReputationRequests.Forward(ReputationRequests.Op.AddCapped, hamletId, amount, reason, dailyCap, sourceFact, witness))
        {
            // Expected change, from the host's copy of today's gains (read only here).
            float done = gains.TryGetValue(hamletId, out DailyGain mirror) && mirror.day == Today
                ? (reason == ReputationReason.Gift ? mirror.gift : mirror.sold) : 0f;
            return Mathf.Min(amount, Mathf.Max(0f, dailyCap - done));
        }
        CatchUp();
        if (!gains.TryGetValue(hamletId, out DailyGain g) || g.day != Today) gains[hamletId] = g = new DailyGain { day = Today };
        float before = reason == ReputationReason.Gift ? g.gift : g.sold;
        float give = Mathf.Min(amount, Mathf.Max(0f, dailyCap - before));
        if (give <= 0f) return 0f;
        float applied = Add(hamletId, give, reason, null, null);
        if (reason == ReputationReason.Gift) g.gift += give; else g.sold += give;
        float after = before + give;
        if (before < DeedThreshold && after >= DeedThreshold && !string.IsNullOrEmpty(sourceFact))
            CreateDeed(hamletId, IsMarket(hamletId) ? after * MarketShare : after, sourceFact, witness);
        return applied;
    }

    /// <summary>Personal feeling of one NPC (direct acts toward it), kept within ±<see cref="BiasLimit"/>.</summary>
    public static void AddBias(string npcName, float amount)
    {
        if (string.IsNullOrEmpty(npcName) || Mathf.Approximately(amount, 0f)) return;
        if (ReputationRequests.Forward(ReputationRequests.Op.Bias, npcName, amount, ReputationReason.Console, 0f, null, null)) return;
        CatchUp();
        bias.TryGetValue(npcName, out float b);
        bias[npcName] = Mathf.Clamp(b + amount, -BiasLimit, BiasLimit);
        Log($"{npcName} : biais {b:+0;-0;0} → {bias[npcName]:+0;-0;0}");
    }

    /// <summary>The traveller spent time with the hamlet (a talk with a resident): no decay today.</summary>
    public static void MarkContact(string hamletId)
    {
        if (!string.IsNullOrEmpty(hamletId)) lastContact[hamletId] = Today;
    }

    /// <summary>Weight of a gift of <c>res</c> by the store level before it: ×2 short, ×1 low, ×0.3 enough, ×0 full.</summary>
    public static float Urgency(float levelBefore)
    {
        if (levelBefore < 0.2f) return 2f;
        if (levelBefore < 0.4f) return 1f;
        if (levelBefore < 1f) return 0.3f;
        return 0f;
    }

    /// <summary>Sets a score (console, load). No news.</summary>
    public static void Set(string hamletId, float score, ReputationReason reason = ReputationReason.Console)
    {
        if (string.IsNullOrEmpty(hamletId) || IsMarket(hamletId)) return;
        float old = scores.TryGetValue(hamletId, out float s) ? s : 0f;
        Apply(hamletId, Mathf.Clamp(score, MinScore, MaxScore) - old, reason, null);
    }

    static bool IsDeedReason(ReputationReason r) => r != ReputationReason.Gossip && r != ReputationReason.Decay;

    static float Apply(string hamletId, float amount, ReputationReason reason, string sourceFact)
    {
        float old = scores.TryGetValue(hamletId, out float s) ? s : 0f;
        float now = Mathf.Clamp(old + amount, MinScore, MaxScore);
        if (reason != ReputationReason.Decay && reason != ReputationReason.Gossip) lastContact[hamletId] = Today;
        if (Mathf.Approximately(now, old)) return 0f;
        scores[hamletId] = now;
        if (reason != ReputationReason.Decay)
            Log($"{HamletLabel.Of(hamletId)} : {old:+0.#;-0.#;0} → {now:+0.#;-0.#;0} ({ReasonLabel(reason)}{(string.IsNullOrEmpty(sourceFact) ? "" : " : " + sourceFact)})");
        Changed?.Invoke(hamletId, old, now, reason, sourceFact);
        ReputationTier before = TierOf(old), after = TierOf(now);
        if (before != after && reason != ReputationReason.Decay) AnnounceTier(hamletId, after);
        return now - old;
    }

    static void AnnounceTier(string hamletId, ReputationTier tier)
    {
        if (NotificationManager.Instance == null) return;
        string text = $"À « {HamletLabel.Of(hamletId)} », {PlayerFacingLabel(tier)}.";
        if (tier >= ReputationTier.Liked) NotificationManager.Instance.ShowSuccess(text);
        else NotificationManager.Instance.ShowInfo(text);
    }

    // ───────────────────────── Deeds and gossip (R5) ─────────────────────────

    static void CreateDeed(string hamletId, float delta, string text, string witness)
    {
        var deed = new Deed { id = nextDeedId++, zoneId = hamletId, delta = delta, text = text, day = Today };
        deeds[deed.id] = deed;
        credited.Add(deed.id + "|" + hamletId);

        var tellers = new List<string>();
        if (!string.IsNullOrEmpty(witness)) tellers.Add(witness);
        else
            foreach (NPCRoutine r in HamletLabel.Residents(hamletId))
            {
                if (tellers.Count >= 2) break;
                tellers.Add(r.NpcName);
            }
        float now = NPCDayLogs.Now;
        foreach (string who in tellers)
        {
            NPCFactBook.Learn(who, new NPCFact
            {
                kind = NPCFactKind.Deed, zoneId = hamletId, subject = DeedSubjectPrefix + deed.id,
                text = text, gameMinute = now, origin = who, hops = 0
            });
        }
        if (!string.IsNullOrEmpty(witness) && AIDialogueManager.Instance != null && AIDialogueManager.Instance.Memory != null)
            AIDialogueManager.Instance.Memory.AddFact(witness, text);
        if (DebugOn) Debug.Log($"[Rep] Acte n°{deed.id} à {HamletLabel.Of(hamletId)} ({delta:+0.#;-0.#}) : {text}, raconté par {string.Join(", ", tellers)}");
    }

    /// <summary>An NPC of another hamlet hears of a deed: its hamlet gains a share, once per deed.</summary>
    static void OnFactLearned(string npcName, NPCFact fact)
    {
        if (fact == null || fact.kind != NPCFactKind.Deed || fact.hops <= 0) return;
        if (!TryDeedId(fact.subject, out int id) || !deeds.TryGetValue(id, out Deed deed)) return;
        if (IsMarket(deed.zoneId)) return;   // already shared by every hamlet (MarketShare)
        string home = HomeOf(npcName);
        if (string.IsNullOrEmpty(home) || home == deed.zoneId || IsMarket(home)) return;
        string key = id + "|" + home;
        if (!credited.Add(key)) return;
        float share = deed.delta * GossipShare / Mathf.Max(1, fact.hops);
        CatchUp();
        Apply(home, share, ReputationReason.Gossip, fact.text);
        if (DebugOn) Debug.Log($"[Rep] {npcName} ({HamletLabel.Of(home)}) apprend l'acte n°{id} ({fact.hops} saut(s)) : {share:+0.##;-0.##}");
    }

    public static bool TryDeedId(string subject, out int id)
    {
        id = 0;
        return subject != null && subject.StartsWith(DeedSubjectPrefix, StringComparison.Ordinal)
            && int.TryParse(subject.Substring(DeedSubjectPrefix.Length), out id);
    }

    // ───────────────────────── Decay ─────────────────────────

    /// <summary>Applies the days of decay since the last call (lazy, so a time skip needs nothing more).</summary>
    static void CatchUp()
    {
        int today = Today;
        if (lastDecayDay < 0) { lastDecayDay = today; return; }
        if (today <= lastDecayDay) return;
        int from = Mathf.Max(lastDecayDay + 1, today - MaxCatchUpDays);
        lastDecayDay = today;
        foreach (string id in new List<string>(scores.Keys))
        {
            float s = scores[id];
            int contact = lastContact.TryGetValue(id, out int c) ? c : 0;
            for (int day = from; day <= today; day++)
            {
                if (day <= contact) continue;
                s -= s * (s >= 0f ? DailyDecay : NegativeDailyDecay);
            }
            if (Mathf.Abs(s) < 0.05f) s = 0f;
            if (!Mathf.Approximately(s, scores[id])) Apply(id, s - scores[id], ReputationReason.Decay, null);
        }
        int days = today - from + 1;
        foreach (string n in new List<string>(bias.Keys))
        {
            float b = bias[n] * Mathf.Pow(1f - BiasDailyDecay, days);
            if (Mathf.Abs(b) < 0.1f) bias.Remove(n); else bias[n] = b;
        }
        var old = new List<int>();
        foreach (var kv in deeds) if (today - kv.Value.day > DeedLifeDays) old.Add(kv.Key);
        foreach (int id in old) deeds.Remove(id);
        if (old.Count > 0) credited.RemoveWhere(k => { int bar = k.IndexOf('|'); return bar > 0 && int.TryParse(k.Substring(0, bar), out int d) && !deeds.ContainsKey(d); });
    }

    // ───────────────────────── Text ─────────────────────────

    /// <summary>Short label (overlay, console, map).</summary>
    public static string Label(ReputationTier t)
    {
        switch (t)
        {
            case ReputationTier.Wary: return "Méfiant";
            case ReputationTier.Cold: return "Froid";
            case ReputationTier.Liked: return "Apprécié";
            case ReputationTier.OneOfUs: return "Des nôtres";
            default: return "Neutre";
        }
    }

    /// <summary>« on vous apprécie » (toasts).</summary>
    public static string PlayerFacingLabel(ReputationTier t)
    {
        switch (t)
        {
            case ReputationTier.Wary: return "on se méfie de vous";
            case ReputationTier.Cold: return "on vous regarde avec froideur";
            case ReputationTier.Liked: return "on vous apprécie";
            case ReputationTier.OneOfUs: return "on vous compte parmi les siens";
            default: return "on ne vous connaît pas encore vraiment";
        }
    }

    public static string ReasonLabel(ReputationReason r)
    {
        switch (r)
        {
            case ReputationReason.Quest: return "quête";
            case ReputationReason.SoldShortage: return "vente";
            case ReputationReason.Gift: return "don";
            case ReputationReason.Gossip: return "on en parle";
            case ReputationReason.RaidDefence: return "défense";
            case ReputationReason.WoundedHealed: return "soin";
            case ReputationReason.Vigil: return "veillée";
            case ReputationReason.Theft: return "vol";
            case ReputationReason.Decay: return "oubli";
            case ReputationReason.Livestock: return "bête du hameau";
            default: return "console";
        }
    }

    /// <summary>The freshest deed news <paramref name="npcName"/> knows, not one about itself (null if none).</summary>
    public static NPCFact FreshestDeed(string npcName)
    {
        List<NPCFact> list = NPCFactBook.Freshest(npcName, 1,
            f => f.kind != NPCFactKind.Deed || (!string.IsNullOrEmpty(npcName) && f.text != null && f.text.Contains(npcName)));
        return list.Count > 0 ? list[0] : null;
    }

    static void Log(string line)
    {
        log.Add($"j{Today} {line}");
        if (log.Count > MaxLog) log.RemoveAt(0);
        if (DebugOn) Debug.Log("[Rep] " + line);
    }

    /// <summary>The last changes of the session, oldest first (console).</summary>
    public static IReadOnlyList<string> RecentLog => log;

    // ───────────────────────── Save (ReputationSaveData) ─────────────────────────

    internal static IEnumerable<KeyValuePair<string, float>> AllScores => scores;
    internal static IEnumerable<KeyValuePair<string, float>> AllBias => bias;
    internal static IEnumerable<Deed> AllDeeds => deeds.Values;
    internal static IEnumerable<string> AllCredited => credited;
    internal static IEnumerable<KeyValuePair<string, DailyGain>> AllGains => gains;
    internal static int LastContact(string id) => lastContact.TryGetValue(id, out int d) ? d : 0;
    internal static int NextDeedId => nextDeedId;
    internal static int LastDecayDay => lastDecayDay;

    internal static void Restore(ReputationSaveData data)
    {
        Reset();
        if (data == null || !data.hasData) return;
        if (data.hamlets != null)
        foreach (ReputationSaveData.HamletEntry e in data.hamlets)
            if (e != null && !string.IsNullOrEmpty(e.zoneId))
            {
                scores[e.zoneId] = Mathf.Clamp(e.score, MinScore, MaxScore);
                lastContact[e.zoneId] = e.lastContactDay;
            }
        if (data.bias != null)
        foreach (ReputationSaveData.BiasEntry e in data.bias)
            if (e != null && !string.IsNullOrEmpty(e.npcName)) bias[e.npcName] = Mathf.Clamp(e.value, -BiasLimit, BiasLimit);
        if (data.deeds != null)
        foreach (ReputationSaveData.DeedEntry e in data.deeds)
            if (e != null) deeds[e.id] = new Deed { id = e.id, zoneId = e.zoneId, delta = e.delta, text = e.text, day = e.day };
        if (data.credited != null)
        foreach (string k in data.credited) if (!string.IsNullOrEmpty(k)) credited.Add(k);
        if (data.gains != null)
        foreach (ReputationSaveData.GainEntry e in data.gains)
            if (e != null && !string.IsNullOrEmpty(e.zoneId)) gains[e.zoneId] = new DailyGain { day = e.day, sold = e.sold, gift = e.gift };
        nextDeedId = Mathf.Max(1, data.nextDeedId);
        lastDecayDay = data.lastDecayDay;
    }
}
