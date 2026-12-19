using System.Collections.Generic;
using UnityEngine;

/// <summary>Where a hunting party is in its outing.</summary>
public enum HuntPhase { Departing, Resolved }

/// <summary>One outing of a hamlet's hunters (live: they walk out, vanish, come back).</summary>
public class HuntParty
{
    public string ZoneId;
    public int TerritoryId;
    public CreatureSpeciesId Species;
    public Vector3 ExitPoint;
    public float FormedMinute, ReturnMinute;
    public HuntPhase Phase = HuntPhase.Departing;
    public readonly List<NPCRoutine> Members = new List<NPCRoutine>();
    /// <summary>Members out of sight (State.Away): they hunt.</summary>
    public readonly HashSet<NPCRoutine> Away = new HashSet<NPCRoutine>();
    /// <summary>Haul not handed to a member yet (members carry their share home).</summary>
    public float FoodLeft, HidesLeft;
    public int Kills;
    public int SharesLeft;
    /// <summary>After a raid: the hunters go after the raid's pack (HamletThreats.RiposteTerritory).</summary>
    public bool Riposte;
}

/// <summary>
/// The hamlets' hunts (Lot 5 of the NPC plan, SPEC_survie §1.6, simulated version):
///   - at dawn, a hamlet whose food is below <see cref="NPCHuntConfig.HuntBelowFoodLevel"/> sends its
///     hunters (<see cref="HunterRoster"/>) to the best game territory within <see cref="NPCHuntConfig.HuntRadius"/>;
///   - they walk out along the path (<see cref="HuntParty.ExitPoint"/>) and vanish for 2 to 4 game
///     hours (NPCRoutine.Hunt.cs); the outcome comes from <see cref="EcosystemModel.ResolveHumanHunt"/>
///     (the territory really loses its animals, within the colony's daily quotas);
///   - they come back along the path and put meat (Food) and hides in the stores, source « chasse »;
///   - the hunt goes into each hunter's day log, and a successful one becomes a news (fact Event)
///     of the hamlet.
/// Time skip: a party out is resolved at once, a skipped dawn is hunted abstractly
/// (<see cref="CatchUpLive"/>, <see cref="AbstractStep"/>, from the needs catch-up, order 180).
/// Save: parties out and shares carried home are saved, and resolved / delivered on load.
/// </summary>
public static class HamletHunts
{
    static readonly List<HuntParty> active = new List<HuntParty>();
    static readonly Dictionary<string, int> consideredDay = new Dictionary<string, int>();
    static readonly Dictionary<CreatureSpeciesId, float> quota = new Dictionary<CreatureSpeciesId, float>();
    static int quotaDay = -1;
    static List<SavedHunt> pendingLoad;
    static int polledFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        active.Clear();
        consideredDay.Clear();
        quota.Clear();
        quotaDay = -1;
        pendingLoad = null;
        polledFrame = -1;
    }

    public static IReadOnlyList<HuntParty> Active => active;

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;
    static int DayOf(float minute) => 1 + Mathf.FloorToInt(minute / 1440f);

    // ───────────────────────── Live ─────────────────────────

    /// <summary>
    /// Today's party of <paramref name="hunter"/>'s hamlet: joins the one forming, else forms it
    /// (once a day, food low, a game territory in reach). Null: no hunt today.
    /// </summary>
    public static HuntParty JoinOrForm(NPCRoutine hunter)
    {
        string zone = hunter != null ? hunter.HamletZoneId : null;
        if (zone == null) return null;
        float now = Now;
        foreach (HuntParty p in active)
        {
            if (p.ZoneId != zone || p.Phase != HuntPhase.Departing || now - p.FormedMinute > NPCHuntConfig.JoinWindowMinutes) continue;
            if (!p.Members.Contains(hunter)) p.Members.Add(hunter);
            return p;
        }
        // Storm or downpour (SPEC_meteo §4.4): nobody sets off; the day is not used up, they may go once it eases.
        if (WeatherSystem.HuntsHeldBack) return null;
        int day = DayOf(now);
        if (consideredDay.TryGetValue(zone, out int d) && d == day) return null;
        consideredDay[zone] = day;
        HamletStores store = HamletStores.Get(zone);
        // After a raid the hunters go after the pack, even with full stores (lot M4).
        if (store == null || (store.Level01(HamletResource.Food) >= NPCHuntConfig.HuntBelowFoodLevel && !RiposteDue(zone, now))) return null;

        int expected = 0;
        foreach (NPCRoutine r in HunterRoster.Of(zone)) if (r == hunter || r.AvailableForHunt) expected++;
        HuntParty party = Form(zone, Mathf.Max(1, expected), now);
        if (party == null) return null;
        party.Members.Add(hunter);
        active.Add(party);
        Log($"{HamletLabel.Of(zone)} : départ à la chasse ({party.Species}, territoire #{party.TerritoryId}, retour vers {FormatHour(party.ReturnMinute)})");
        return party;
    }

    /// <summary>Console: sends the hamlet's hunters now, whatever its food and the hour. Null if impossible.</summary>
    public static HuntParty Force(NPCHamlet hamlet, out string why)
    {
        why = null;
        string zone = HamletStores.KeyOf(hamlet);
        HunterRoster.Invalidate();
        // A wounded hunter stays home, as in the live and abstract hunts.
        var hunters = new List<NPCRoutine>();
        foreach (NPCRoutine r in HunterRoster.Of(zone))
            if (r != null && !NPCInjuries.IsInjured(r.NpcName)) hunters.Add(r);
        if (hunters.Count == 0) { why = HunterRoster.Of(zone).Count > 0 ? "les chasseurs de ce hameau sont blessés" : "aucun chasseur dans ce hameau"; return null; }
        foreach (HuntParty p in active) if (p.ZoneId == zone) { why = "une chasse est déjà en cours"; return null; }
        float now = Now;
        consideredDay[zone] = DayOf(now);
        HuntParty party = Form(zone, hunters.Count, now);
        if (party == null) { why = "aucun gibier chassable à portée"; return null; }
        active.Add(party);
        party.Members.AddRange(hunters);
        foreach (NPCRoutine r in hunters)
            if (!r.SetOffHunting(party)) party.Members.Remove(r);
        if (party.Members.Count == 0) { active.Remove(party); why = "les chasseurs ne peuvent pas partir (nuit, quête, chemin bloqué)"; return null; }
        return party;
    }

    static HuntParty Form(string zone, int hunters, float now)
    {
        NPCHamlet hamlet = HamletOf(zone);
        EcosystemManager m = EcosystemManager.Instance;
        if (hamlet == null || m == null || !m.Initialized || m.Model == null) return null;
        EcosystemTerritory target = RiposteTarget(m.Model, zone, hamlet.GatheringPoint, now);
        bool riposte = target != null;
        if (target == null) target = PickTarget(m.Model, hamlet.GatheringPoint, hunters);
        if (target == null) return null;
        return new HuntParty
        {
            ZoneId = zone, TerritoryId = target.id, Species = target.species, Riposte = riposte,
            ExitPoint = ExitPointToward(hamlet.GatheringPoint, target.center),
            FormedMinute = now,
            ReturnMinute = now + 60f * Random.Range(NPCHuntConfig.AbsenceHours.x, NPCHuntConfig.AbsenceHours.y)
        };
    }

    /// <summary>
    /// The raid's pack the hamlet's hunters must go after today (HamletThreats, lot M4): still alive, within
    /// <see cref="HamletRaidConfig.RiposteRadius"/>. Else null. The refuge and the quota do not stop it: they
    /// only limit the kill (one animal at most, see <see cref="Resolve"/>); a bear is driven off, not killed.
    /// </summary>
    static EcosystemTerritory RiposteTarget(EcosystemModel model, string zone, Vector3 from, float now)
    {
        int id = HamletThreats.RiposteTerritory(zone, DayOf(now));
        if (id < 0 || model == null) return null;
        EcosystemTerritory t = model.Territory(id);
        if (t == null || !NPCHuntConfig.TryGet(t.species, out NPCHuntConfig.Game game)) return null;
        if (!HasLiving(t)) return null;
        return WorldRouteGraph.FlatDistance(t.center, from) <= HamletRaidConfig.RiposteRadius ? t : null;
    }

    static bool HasLiving(EcosystemTerritory t)
    {
        foreach (AnimalRecord a in t.members) if (!a.dead) return true;
        return false;
    }

    static bool RiposteDue(string zone, float now)
    {
        EcosystemManager m = EcosystemManager.Instance;
        NPCHamlet hamlet = HamletOf(zone);
        return m != null && m.Initialized && hamlet != null && RiposteTarget(m.Model, zone, hamlet.GatheringPoint, now) != null;
    }

    /// <summary>The territory a party of <paramref name="hunters"/> should try: most expected meat, nearest first.</summary>
    static EcosystemTerritory PickTarget(EcosystemModel model, Vector3 from, int hunters)
    {
        EcosystemTerritory best = null;
        float bestScore = 0f;
        foreach (EcosystemTerritory t in model.Territories)
        {
            if (!NPCHuntConfig.TryGet(t.species, out NPCHuntConfig.Game game) || hunters < game.minParty) continue;
            if (QuotaLeft(t.species) < 1f) continue;
            float distance = WorldRouteGraph.FlatDistance(t.center, from);
            if (distance > NPCHuntConfig.HuntRadius) continue;
            int huntable = model.HuntableCount(t);
            if (huntable <= 0) continue;
            float expectedKills = Mathf.Min(huntable, (game.catches.x + game.catches.y) * 0.5f);
            float score = game.success * expectedKills * game.Portions / (1f + distance / 250f);
            if (score > bestScore) { bestScore = score; best = t; }
        }
        return best;
    }

    /// <summary>A point <see cref="NPCHuntConfig.OutOfSightDistance"/> along the way from the fire to the territory.</summary>
    static Vector3 ExitPointToward(Vector3 fire, Vector3 territory)
    {
        List<Vector3> route = NPCTravel.Plan(fire, territory, true);
        if (route != null)
        {
            float walked = 0f;
            Vector3 prev = fire;
            foreach (Vector3 p in route)
            {
                float step = WorldRouteGraph.FlatDistance(prev, p);
                if (walked + step >= NPCHuntConfig.OutOfSightDistance)
                    return Vector3.Lerp(prev, p, (NPCHuntConfig.OutOfSightDistance - walked) / Mathf.Max(0.01f, step));
                walked += step;
                prev = p;
            }
        }
        Vector3 dir = territory - fire;
        dir.y = 0f;
        dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
        return NPCTravel.DryPointNear(fire + dir * NPCHuntConfig.OutOfSightDistance, 5f);
    }

    /// <summary>The hunters out of sight are due back: the hunt is resolved (once).</summary>
    public static void ResolveIfDue(HuntParty p)
    {
        if (p == null || p.Phase == HuntPhase.Resolved || Now < p.ReturnMinute) return;
        var hunters = new List<NPCRoutine>(p.Away);
        Resolve(p, hunters, (p.ReturnMinute - p.FormedMinute) / 60f);
    }

    /// <summary>A member takes its share of the haul home (the last one takes the rest).</summary>
    public static void TakeShare(HuntParty p, out float food, out float hides)
    {
        food = hides = 0f;
        if (p == null || p.Phase != HuntPhase.Resolved || p.SharesLeft <= 0) return;
        food = p.FoodLeft / p.SharesLeft;
        hides = p.HidesLeft / p.SharesLeft;
        p.FoodLeft -= food;
        p.HidesLeft -= hides;
        p.SharesLeft--;
    }

    /// <summary>A member left the party (back out of sight, dropped out): the party ends when nobody is out.</summary>
    public static void Leave(HuntParty p, NPCRoutine member)
    {
        if (p == null) return;
        p.Away.Remove(member);
        p.Members.Remove(member);
        if (p.Phase == HuntPhase.Resolved && p.Away.Count == 0)
        {
            if (p.FoodLeft > 0.01f || p.HidesLeft > 0.01f) Deliver(p.ZoneId, p.FoodLeft, p.HidesLeft);
            active.Remove(p);
        }
        else if (p.Phase == HuntPhase.Departing && p.Members.Count == 0) active.Remove(p);
    }

    /// <summary>Food and hides brought home to the hamlet <paramref name="zoneId"/>.</summary>
    public static void Deliver(string zoneId, float food, float hides)
    {
        HamletStores store = HamletStores.Get(zoneId);
        if (store == null) return;
        if (food > 0f) store.Add(HamletResource.Food, food, NPCHuntConfig.Source);
        if (hides > 0f) store.Add(HamletResource.Hides, hides, NPCHuntConfig.Source);
    }

    /// <summary>Per frame (from the routines): saved hunts to resolve once the world is back.</summary>
    public static void Poll()
    {
        if (Time.frameCount == polledFrame) return;
        polledFrame = Time.frameCount;
        Tidy();
        if (pendingLoad == null) return;
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || !m.Initialized || NPCRoutine.Active.Count == 0) return;
        List<SavedHunt> hunts = pendingLoad;
        pendingLoad = null;
        foreach (SavedHunt h in hunts) ResolveSaved(h);
    }

    /// <summary>A party due back with nobody out of sight (every walk out was cut) ends empty-handed.</summary>
    static void Tidy()
    {
        float now = Now;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            HuntParty p = active[i];
            if (p.Away.Count > 0 || now < p.ReturnMinute) continue;
            p.Phase = HuntPhase.Resolved;
            p.Members.RemoveAll(r => r == null || !r.IsHunting);
            if (p.Members.Count == 0) active.RemoveAt(i);   // walkers still out turn home on arrival (ArriveForHunt)
        }
    }

    // ───────────────────────── Outcome ─────────────────────────

    /// <summary>
    /// The hunt of <paramref name="hunters"/> on the party's territory: animals killed in the
    /// ecosystem, haul computed (kept on the party for the members to carry), day logs and news.
    /// </summary>
    static void Resolve(HuntParty p, List<NPCRoutine> hunters, float hours)
    {
        p.Phase = HuntPhase.Resolved;
        p.SharesLeft = hunters.Count;
        EcosystemManager m = EcosystemManager.Instance;
        EcosystemTerritory t = m != null && m.Model != null ? m.Model.Territory(p.TerritoryId) : null;
        HumanHuntResult result = default;
        bool drivenOff = false;
        if (t != null && hunters.Count > 0 && NPCHuntConfig.TryGet(t.species, out NPCHuntConfig.Game game))
        {
            RefreshQuota();
            int maxKills = Mathf.FloorToInt(QuotaLeft(t.species));
            HumanHuntOdds odds = game.Odds;
            if (p.Riposte)
            {
                // Tracking a pack with fewer hunters than a real hunt needs: it may fail, never refused.
                odds.success *= Mathf.Clamp01((float)hunters.Count / Mathf.Max(1, odds.minParty));
                odds.minParty = 1;
                if (t.species == CreatureSpeciesId.Bear)
                {
                    // A bear is not killed but pushed away from the hamlet, whatever the quota.
                    maxKills = 0;
                    float chance = 1f - Mathf.Pow(1f - HamletRaidConfig.BearDriveOffChancePerHunter, hunters.Count);
                    if (hours > 0f && Random.value < chance) drivenOff = HamletThreats.DriveOff(p.ZoneId, t);
                }
                else maxKills = Mathf.Min(1, maxKills);   // one animal of the guilty pack at most
            }
            result = m.Model.ResolveHumanHunt(t, hunters.Count, hours, odds, maxKills, p.Riposte);
            quota[t.species] = QuotaLeft(t.species) - result.kills;
            p.FoodLeft = game.Portions * result.adultEquivalents;
            p.HidesLeft = game.hides * result.kills;
        }
        p.Kills = result.kills;
        Tell(p.ZoneId, hunters, p.Species, result.kills, drivenOff);
        if (p.Riposte) HamletThreats.RiposteDone(p.ZoneId, p.Species, result.kills, drivenOff, hunters);
        Log($"{HamletLabel.Of(p.ZoneId)} : {hunters.Count} chasseur(s), {result.kills} {p.Species} abattu(s), " +
            $"{p.FoodLeft:F1} vivres et {p.HidesLeft:F1} peaux rapportés (territoire #{p.TerritoryId} : {(t != null ? t.members.Count : 0)} restants)");
    }

    /// <summary>Day log of each hunter (notable when it killed) and, on a kill, a news of the hamlet.</summary>
    static void Tell(string zoneId, List<NPCRoutine> hunters, CreatureSpeciesId species, int kills, bool drivenOff = false)
    {
        string game = CountText(species, kills);
        foreach (NPCRoutine r in hunters)
        {
            string with = WithOthers(hunters, r);
            r.PublishHunt(kills > 0
                ? $"a chassé{with} : {game} abattu{(kills > 1 ? "s" : "")}"
                : drivenOff ? $"a repoussé {CreatureSpecies.WithArticle(species)}{with} loin du hameau"
                : $"a chassé{with}, sans rien rapporter", kills);
        }
        if (kills <= 0) return;
        string story = $"{Names(hunters)} {(hunters.Count > 1 ? "ont" : "a")} abattu {game}";
        float now = Now;
        string subject = "chasse:" + DayOf(now);
        foreach (NPCRoutine r in HamletLabel.Residents(zoneId))
            NPCFactBook.Learn(r.NpcName, new NPCFact
            {
                kind = NPCFactKind.Event, zoneId = zoneId, subject = subject, text = story,
                gameMinute = now, origin = r.NpcName, hops = 0
            });
    }

    // ───────────────────────── Time skip ─────────────────────────

    /// <summary>Skip begins (needs catch-up, before the meals): every party out is back with its haul.</summary>
    public static void CatchUpLive()
    {
        foreach (HuntParty p in active.ToArray())
        {
            if (p.Phase == HuntPhase.Departing)
            {
                var hunters = new List<NPCRoutine>(p.Away);
                if (hunters.Count == 0) hunters.AddRange(p.Members);   // they had not vanished yet: they go anyway
                Resolve(p, hunters, (p.ReturnMinute - p.FormedMinute) / 60f);
            }
            Deliver(p.ZoneId, p.FoodLeft, p.HidesLeft);
            p.FoodLeft = p.HidesLeft = 0f;
            foreach (NPCRoutine r in p.Members.ToArray()) r.EndHuntForSkip();
            active.Remove(p);
        }
    }

    /// <summary>Hour step [fromMin, toMin) of the needs catch-up: a skipped dawn is hunted abstractly.</summary>
    public static void AbstractStep(float fromMin, float toMin)
    {
        float at = Mathf.Floor(fromMin / 1440f) * 1440f + NPCHuntConfig.AbstractHuntHour * 60f;
        if (at <= fromMin) at += 1440f;
        if (at > toMin) return;
        int day = DayOf(at);
        foreach (NPCHamlet hamlet in NPCHamlet.All)
        {
            string zone = HamletStores.KeyOf(hamlet);
            if (zone == null || (consideredDay.TryGetValue(zone, out int d) && d == day)) continue;
            consideredDay[zone] = day;
            HamletStores store = HamletStores.Get(zone);
            if (store == null || (store.Level01(HamletResource.Food) >= NPCHuntConfig.HuntBelowFoodLevel && !RiposteDue(zone, at - 180f))) continue;
            // Same rule as the live hunt (NPCRoutine.AvailableForHunt): a wounded hunter stays home.
            var hunters = new List<NPCRoutine>();
            foreach (NPCRoutine r in HunterRoster.Of(zone))
                if (r != null && !NPCInjuries.IsInjured(r.NpcName)) hunters.Add(r);
            if (hunters.Count == 0) continue;
            HuntParty p = Form(zone, hunters.Count, at - 180f);
            if (p == null) continue;
            Resolve(p, hunters, (p.ReturnMinute - p.FormedMinute) / 60f);
            Deliver(zone, p.FoodLeft, p.HidesLeft);
        }
    }

    // ───────────────────────── Save ─────────────────────────

    public static HuntSaveData CaptureSaveData()
    {
        var data = new HuntSaveData();
        foreach (HuntParty p in active)
        {
            var h = new SavedHunt
            {
                zoneId = p.ZoneId, territoryId = p.TerritoryId, riposte = p.Riposte, resolved = p.Phase == HuntPhase.Resolved,
                food = p.FoodLeft, hides = p.HidesLeft, hours = (p.ReturnMinute - p.FormedMinute) / 60f
            };
            foreach (NPCRoutine r in p.Phase == HuntPhase.Resolved ? (IEnumerable<NPCRoutine>)p.Away : p.Members)
                if (r != null) h.members.Add(r.NpcName);
            data.hunts.Add(h);
        }
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null || !r.CarriesGame(out float food, out float hides)) continue;
            data.hunts.Add(new SavedHunt { zoneId = r.HamletZoneId, resolved = true, food = food, hides = hides });
        }
        return data;
    }

    /// <summary>Load: the parties of this session end (hunters visible again); the saved ones are resolved soon.</summary>
    public static void ApplySaveData(HuntSaveData data)
    {
        foreach (HuntParty p in active.ToArray())
            foreach (NPCRoutine r in p.Members.ToArray()) r.EndHuntForSkip(false);
        foreach (NPCRoutine r in NPCRoutine.Active) if (r != null) r.DropCarriedGame();
        active.Clear();
        consideredDay.Clear();
        HunterRoster.Invalidate();
        pendingLoad = data != null && data.hunts != null && data.hunts.Count > 0 ? new List<SavedHunt>(data.hunts) : null;
    }

    static void ResolveSaved(SavedHunt h)
    {
        if (!h.resolved)
        {
            var hunters = new List<NPCRoutine>();
            foreach (string name in h.members)
            {
                NPCRoutine r = NPCRoutine.Find(name);
                if (r != null) hunters.Add(r);
            }
            var p = new HuntParty { ZoneId = h.zoneId, TerritoryId = h.territoryId, Riposte = h.riposte };
            EcosystemManager m = EcosystemManager.Instance;
            EcosystemTerritory t = m != null && m.Model != null ? m.Model.Territory(h.territoryId) : null;
            if (t != null) p.Species = t.species;
            Resolve(p, hunters, Mathf.Max(1f, h.hours));
            h.food = p.FoodLeft;
            h.hides = p.HidesLeft;
        }
        Deliver(h.zoneId, h.food, h.hides);
    }

    // ───────────────────────── Quotas ─────────────────────────

    /// <summary>A new day adds each species' daily quota (fractions add up, at most one day's worth or 1).</summary>
    static void RefreshQuota()
    {
        int day = GameClock.Instance != null ? GameClock.Instance.Day : 0;
        if (day == quotaDay) return;
        int days = quotaDay < 0 ? 1 : Mathf.Max(1, day - quotaDay);
        quotaDay = day;
        foreach (NPCHuntConfig.Game g in NPCHuntConfig.All)
        {
            float cap = Mathf.Max(1f, g.dailyQuota);
            quota[g.species] = Mathf.Min(cap, (quota.TryGetValue(g.species, out float left) ? left : 0f) + g.dailyQuota * days);
        }
    }

    public static float QuotaLeft(CreatureSpeciesId species)
    {
        RefreshQuota();
        return quota.TryGetValue(species, out float left) ? left : 0f;
    }

    // ───────────────────────── Helpers ─────────────────────────

    public static NPCHamlet HamletOf(string zoneId)
    {
        if (string.IsNullOrEmpty(zoneId)) return null;
        foreach (NPCHamlet h in NPCHamlet.All)
            if (h != null && HamletStores.KeyOf(h) == zoneId) return h;
        return null;
    }

    public static HuntParty PartyOf(string zoneId)
    {
        foreach (HuntParty p in active) if (p.ZoneId == zoneId) return p;
        return null;
    }

    static readonly string[] Numbers = { "zéro", "un", "deux", "trois", "quatre", "cinq", "six", "sept", "huit", "neuf", "dix" };

    /// <summary>« un lapin », « deux lapins ».</summary>
    public static string CountText(CreatureSpeciesId species, int count)
    {
        if (count <= 1) return CreatureSpecies.WithArticle(species);
        string n = count < Numbers.Length ? Numbers[count] : count.ToString();
        return n + " " + CreatureSpecies.PluralName(species);
    }

    static string Names(List<NPCRoutine> hunters)
    {
        var names = new List<string>();
        foreach (NPCRoutine r in hunters) names.Add(r.NpcName);
        if (names.Count <= 1) return names.Count == 1 ? names[0] : "les chasseurs";
        return string.Join(", ", names.GetRange(0, names.Count - 1)) + " et " + names[names.Count - 1];
    }

    static string WithOthers(List<NPCRoutine> hunters, NPCRoutine self)
    {
        var others = new List<NPCRoutine>(hunters);
        others.Remove(self);
        return others.Count == 0 ? "" : " avec " + Names(others);
    }

    static string FormatHour(float minute)
    {
        float h = (minute % 1440f) / 60f;
        int hh = Mathf.FloorToInt(h);
        return $"{hh:00}h{Mathf.FloorToInt((h - hh) * 60f):00}";
    }

    static void Log(string line)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log("[Hunt] " + line);
    }
}

/// <summary>Hunts in progress at save time (Lot 5): resolved and delivered on load.</summary>
[System.Serializable]
public class HuntSaveData
{
    public List<SavedHunt> hunts = new List<SavedHunt>();
}

[System.Serializable]
public class SavedHunt
{
    public string zoneId;
    /// <summary>Hunters out (unresolved hunt): their number sets the odds.</summary>
    public List<string> members = new List<string>();
    public int territoryId;
    /// <summary>The hunt was a riposte after a raid (lot M4).</summary>
    public bool riposte;
    public float hours;
    /// <summary>True: only the haul below is left to deliver.</summary>
    public bool resolved;
    public float food, hides;
}
