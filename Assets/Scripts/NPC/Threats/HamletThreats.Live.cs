using System.Collections.Generic;
using UnityEngine;

/// <summary>How a live raid ended (<see cref="RaidEvents.RaidEnded"/>).</summary>
public enum RaidResult
{
    /// <summary>The predators took something from the stores (maybe less than they wanted).</summary>
    Plundered,
    /// <summary>They were driven off (shot, torch, blow, a raider killed) before taking anything.</summary>
    Repelled,
    /// <summary>The guard kept them out (fire, hunters, palisade): they prowled at the edge and left.</summary>
    Prowled
}

/// <summary>Tuning of the live raids (lot M3) and of the hunters' riposte (lot M4).</summary>
public static class HamletRaidConfig
{
    /// <summary>The predators appear this far from the hamlet centre, on the side of their territory.</summary>
    public const float SpawnMinMeters = 40f, SpawnMaxMeters = 60f;
    /// <summary>Where they stop when the guard keeps them out (edge of the firelight).</summary>
    public const float ProwlMeters = 22f;
    /// <summary>The stores point: this far from the fire, on the side the predators come from.</summary>
    public const float StoresOffsetMeters = 4f;
    /// <summary>Rummaging time at the stores, and prowling time at the edge (seconds).</summary>
    public static readonly Vector2 SearchSeconds = new Vector2(20f, 40f), ProwlSeconds = new Vector2(20f, 40f);
    /// <summary>Shortest time between two portions taken while they rummage.</summary>
    public const float MinTheftIntervalSeconds = 4f;
    /// <summary>A lit torch this close to a raider scares the pack.</summary>
    public const float TorchScareMeters = 8f;
    /// <summary>An alarm (shot) this loud scares the pack if the hamlet is within its radius...</summary>
    public const float MinScaringAlarmRadius = 100f;
    /// <summary>...and counts as the player's if he stands this close to where it rang.</summary>
    public const float AlarmByPlayerMeters = 20f;
    /// <summary>Awake villagers this close to the predators shout and run indoors.</summary>
    public const float ShoutMeters = 45f;
    /// <summary>Safety: a live raid never lasts longer (seconds).</summary>
    public const float MaxRaidSeconds = 240f;

    // ───────── Riposte (M4) ─────────

    /// <summary>The hunters track the raid's pack this far (farther than an ordinary hunt).</summary>
    public const float RiposteRadius = 1000f;
    /// <summary>The order holds for the day of the raid and the next one (hunters may already be out).</summary>
    public const int RiposteValidDays = 2;
    /// <summary>Extra quiet nights for the hamlet once its hunters went after the pack (kill or not).</summary>
    public const int RiposteRespiteNights = 2;
    /// <summary>Bear riposte: chance that one hunter drives the bear off (several hunters add up).</summary>
    public const float BearDriveOffChancePerHunter = 0.5f;
    /// <summary>How far the driven-off bear's den moves away from the hamlet (m).</summary>
    public const float BearDriveMeters = 250f;
    /// <summary>Quiet nights for the hamlet once its bear is driven off (instead of <see cref="RiposteRespiteNights"/>).</summary>
    public const int BearDriveRespiteNights = 4;
}

/// <summary>
/// One live raid (SPEC_menace_hameaux §2.5): real predators of the nearest territory walk from the edge
/// of the hamlet to its stores and take food little by little (<see cref="CreatureBrain.BeginRaid"/>),
/// or only prowl at the edge when the guard keeps them out. The player can scare them off (shot,
/// lit torch within <see cref="HamletRaidConfig.TorchScareMeters"/>, any blow) or kill them.
/// </summary>
public class LiveRaid
{
    public string ZoneId;
    public NPCHamlet Hamlet;
    public ThreatKind Kind;
    public CreatureSpeciesId Species;
    /// <summary>The guard failed: they go for the stores (else they only prowl).</summary>
    public bool Success;
    public int Night;
    public int FoodQuota, HidesQuota, FoodTaken, HidesTaken;
    public bool Injury;
    public bool Scared, ScaredByPlayer, KilledByPlayer;
    public bool Ended;
    public float StartTime;
    public float SearchSeconds;
    public Vector3 Center, StoresPoint;
    public EcosystemTerritory Territory;
    public readonly List<CreatureBrain> Raiders = new List<CreatureBrain>();
    internal float theftInterval, theftTimer;
    internal bool shouted;

    public bool IsPlunder => Success && !Scared;

    internal void NoteArrived(CreatureBrain raider) { }

    internal void NoteLeft(CreatureBrain raider) { Raiders.Remove(raider); }

    internal void NoteHit(CreatureBrain raider, HuntTarget attacker, Vector3 origin)
    {
        HamletThreats.ScareLiveRaid(origin, attacker != null && attacker.IsPlayer);
    }
}

public static partial class HamletThreats
{
    static LiveRaid liveRaid;

    /// <summary>The live raid in progress (at most one in the world), or null.</summary>
    public static LiveRaid ActiveRaid => liveRaid;

    // ───────────────────────── Start ─────────────────────────

    /// <summary>
    /// Starts a live raid on <paramref name="hamlet"/> now (console « menace raid », scripted events such
    /// as the start-of-game defence): <paramref name="kind"/> predators from their nearest territory;
    /// <paramref name="forceSuccess"/> ignores the guard (they go for the stores). False (and
    /// <paramref name="why"/>) if impossible: another raid is on, no territory of that kind with animals.
    /// </summary>
    public static bool StartLiveRaid(NPCHamlet hamlet, ThreatKind kind, bool forceSuccess, out string why)
    {
        why = null;
        if (liveRaid != null) { why = "un raid est déjà en cours à " + HamletLabel.Of(liveRaid.ZoneId); return false; }
        int night = lastNight == NoNight ? NightIndex(NPCDayLogs.Now) : lastNight;
        List<ThreatSite> sites = BuildSites(night, false, out List<NPCHamlet> hamlets);
        int i = hamlets.IndexOf(hamlet);
        if (i < 0) { why = "ce hameau n'a pas de réserves"; return false; }
        ThreatSite s = sites[i];
        if (forceSuccess) { s.fire = false; s.vigil = false; s.hunters = 0; s.palisade = false; }
        NightOutcome o = HamletThreatRules.ResolveTry(s, i, rng);
        o.kind = kind;
        if (kind == ThreatKind.Bear && o.success)
        {
            o.food = HamletThreatRules.Theft(rng.Next(HamletThreatConfig.BearFoodMin, HamletThreatConfig.BearFoodMax + 1), s.food, s.foodFloor, HamletThreatConfig.MaxFoodShare);
            o.hides = HamletThreatRules.Theft(rng.Next(HamletThreatConfig.BearHidesMin, HamletThreatConfig.BearHidesMax + 1), s.hides, s.hidesFloor, HamletThreatConfig.MaxHidesShare);
        }
        else if (kind == ThreatKind.Raptor) o.hides = 0;
        if (StartLive(hamlet, s, o, night)) return true;
        why = kind == ThreatKind.Bear ? "aucun ours dans les environs" : "aucune meute de raptors dans les environs";
        return false;
    }

    /// <summary>The nightly draw picked the hamlet the awake player stands in: the raid is played live.</summary>
    static bool StartLive(NPCHamlet hamlet, ThreatSite site, NightOutcome o, int night)
    {
        string key = site.zoneId;
        Dictionary<string, Threat> of = o.kind == ThreatKind.Bear ? bearOf : raptorOf;
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || !m.Initialized || m.World == null || !of.TryGetValue(key, out Threat threat) || threat.territory == null) return false;
        EcosystemTerritory territory = threat.territory;

        // The pack: adults of the territory, alive (a bear comes alone).
        int wanted = o.kind == ThreatKind.Bear ? 1 : rng.Next(HamletThreatConfig.RaptorPackMin, HamletThreatConfig.RaptorPackMax + 1);
        EcosystemSpeciesProfile profile = m.Config.Profile(territory.species);
        var records = new List<AnimalRecord>();
        foreach (AnimalRecord a in territory.members)
            if (!a.dead && (profile == null || a.ageDays >= profile.maturityDays) && records.Count < wanted) records.Add(a);
        if (records.Count == 0) return false;

        Vector3 c = Center(hamlet);
        Vector3 side = territory.center - c;
        side.y = 0f;
        side = side.sqrMagnitude > 1f ? side.normalized : Vector3.forward;
        if (!TryEdgePoint(m.World, c, side, out Vector3 edge, out Vector3 dir)) return false;

        var raid = new LiveRaid
        {
            ZoneId = key, Hamlet = hamlet, Kind = o.kind, Species = territory.species, Success = o.success, Night = night,
            FoodQuota = o.success ? o.food : 0, HidesQuota = o.success ? o.hides : 0, Injury = o.injury,
            StartTime = Time.time, Center = c, Territory = territory,
            SearchSeconds = o.success ? Random.Range(HamletRaidConfig.SearchSeconds.x, HamletRaidConfig.SearchSeconds.y)
                                      : Random.Range(HamletRaidConfig.ProwlSeconds.x, HamletRaidConfig.ProwlSeconds.y),
        };
        raid.StoresPoint = Ground(m.World, c + dir * (o.success ? HamletRaidConfig.StoresOffsetMeters : HamletRaidConfig.ProwlMeters));
        int portions = raid.FoodQuota + raid.HidesQuota;
        raid.theftInterval = Mathf.Max(HamletRaidConfig.MinTheftIntervalSeconds, raid.SearchSeconds / (portions + 1));

        Vector3 across = Vector3.Cross(Vector3.up, dir);
        for (int i = 0; i < records.Count; i++)
        {
            float lateral = (i - (records.Count - 1) * 0.5f) * 2.5f;
            CreatureLife life = m.SpawnRecordAt(records[i], territory, Ground(m.World, edge + across * lateral), -dir);
            CreatureBrain brain = life != null ? life.Brain : null;
            if (brain == null) continue;
            // Around the point, not all on it: a ring of about 2.5 m.
            Vector3 spot = raid.StoresPoint + Quaternion.AngleAxis(360f * i / records.Count, Vector3.up) * dir * (records.Count > 1 ? 2.5f : 0f);
            brain.BeginRaid(raid, spot, o.success, raid.SearchSeconds);
            if (brain.IsRaiding) raid.Raiders.Add(brain);
        }
        if (raid.Raiders.Count == 0) return false;

        liveRaid = raid;
        respiteUntil[key] = HamletThreatRules.RespiteUntil(o, night);
        Tries++;
        Log($"raid vivant sur {HamletLabel.Of(key)} : {raid.Raiders.Count} {territory.species}, " +
            (o.success ? $"vers les réserves ({raid.FoodQuota} vivres, {raid.HidesQuota} peaux au plus)" : "tenus à distance par la garde"));
        RaidEvents.RaiseRaidStarted(key, raid.Species, true);
        return true;
    }

    /// <summary>A walkable point at 40-60 m on the predators' side (turning a little if it is water or cliff).</summary>
    static bool TryEdgePoint(EcosystemWorld world, Vector3 c, Vector3 side, out Vector3 point, out Vector3 dir)
    {
        float[] angles = { 0f, 25f, -25f, 50f, -50f, 75f, -75f, 110f, -110f };
        foreach (float a in angles)
        {
            dir = Quaternion.AngleAxis(a, Vector3.up) * side;
            Vector3 p = c + dir * Random.Range(HamletRaidConfig.SpawnMinMeters, HamletRaidConfig.SpawnMaxMeters);
            if (world.TryWalkable(p.x, p.z, 0.6f, out point) && !world.IsUnderWater(point)) return true;
        }
        point = c;
        dir = side;
        return false;
    }

    static Vector3 Ground(EcosystemWorld world, Vector3 p)
    {
        return world.TryGround(p.x, p.z, out Vector3 g, out Vector3 n) ? g : p;
    }

    // ───────────────────────── Tick ─────────────────────────

    static PlayerTorch torch;

    /// <summary>Every frame (runner): the pack, the scare by the torch, the theft, the villagers' shout, the end.</summary>
    internal static void TickLiveRaid()
    {
        LiveRaid r = liveRaid;
        if (r == null) return;
        for (int i = r.Raiders.Count - 1; i >= 0; i--)
        {
            CreatureBrain b = r.Raiders[i];
            if (b == null || !b.isActiveAndEnabled || !b.IsRaiding || (b.Life != null && b.Life.IsDead)) r.Raiders.RemoveAt(i);
        }

        Vector3? p = PlayerPosition();
        if (p.HasValue && !r.Scared && PlayerTorchOn())
        {
            foreach (CreatureBrain b in r.Raiders)
                if (Flat(b.transform.position - p.Value) < HamletRaidConfig.TorchScareMeters) { ScareLiveRaid(p.Value, true); break; }
        }

        if (!r.shouted) TryShout(r);

        bool rummaging = false;
        foreach (CreatureBrain b in r.Raiders) if (b.IsRummaging) { rummaging = true; break; }
        if (rummaging && !r.Scared)
        {
            r.theftTimer += Time.deltaTime;
            if (r.theftTimer >= r.theftInterval)
            {
                r.theftTimer = 0f;
                TakeOne(r);
            }
        }

        if (r.Raiders.Count == 0 || Time.time - r.StartTime > HamletRaidConfig.MaxRaidSeconds) FinishLive(false);
    }

    static bool PlayerTorchOn()
    {
        if (torch == null) torch = Object.FindFirstObjectByType<PlayerTorch>();
        return torch != null && torch.IsOn;
    }

    static void TakeOne(LiveRaid r)
    {
        HamletStores store = HamletStores.Get(r.ZoneId);
        if (store == null) return;
        if (r.FoodTaken < r.FoodQuota) { if (store.TryTake(HamletResource.Food, 1, Source(r.Kind))) r.FoodTaken++; else r.FoodQuota = r.FoodTaken; }
        else if (r.HidesTaken < r.HidesQuota) { if (store.TryTake(HamletResource.Hides, 1, Source(r.Kind))) r.HidesTaken++; else r.HidesQuota = r.HidesTaken; }
    }

    /// <summary>The first awake villager near the predators shouts; the awake ones nearby run indoors.</summary>
    static void TryShout(LiveRaid r)
    {
        Vector3 nearest = Vector3.zero;
        CreatureBrain nearestRaider = null;
        float best = float.MaxValue;
        foreach (CreatureBrain b in r.Raiders)
        {
            float d = Flat(b.transform.position - r.Center);
            if (d < best) { best = d; nearest = b.transform.position; nearestRaider = b; }
        }
        // The night watcher sees them coming from farther (HamletNightWatch: at the fire, farther up a tower).
        bool spotted = HamletNightWatch.TrySpot(r.ZoneId, nearest, out NPCRoutine watcher);
        if (best > HamletRaidConfig.ShoutMeters && !spotted) return;
        r.shouted = true;
        NPCRoutine shouter = null;
        float shouterDistance = float.MaxValue;
        foreach (NPCRoutine v in HamletLabel.Residents(r.ZoneId))
        {
            if (v == null || !v.isActiveAndEnabled || v.Current == NPCRoutine.State.Sheltered || v.Current == NPCRoutine.State.Away) continue;
            float d = Flat(v.transform.position - nearest);
            if (d > HamletRaidConfig.ShoutMeters) continue;
            NPCThreatResponse response = v.GetComponent<NPCThreatResponse>();
            if (response != null) response.Scare(nearest);
            if (d < shouterDistance) { shouterDistance = d; shouter = v; }
        }
        if (spotted && best > HamletRaidConfig.ShoutMeters)
            SpeechBubbles.Show(watcher.transform, r.Kind == ThreatKind.Bear ? "Alerte ! Un ours approche !" : "Alerte ! Des raptors approchent !", 4f);
        else if (shouter != null)
            SpeechBubbles.Show(shouter.transform, r.Kind == ThreatKind.Bear ? "Un ours ! Aux réserves !" : "Des raptors ! Ils sont aux réserves !", 4f);
        if (r.Raiders.Count > 0) FaunaAlarm.Raise(nearest, 40f);   // birds take off; below the scaring radius
        // The awake hunters and guards come out against them (after the others were sent indoors).
        HamletDefence.Alarm(nearestRaider, r.Hamlet);
        // The sleepers wake: the closest from the noise, then the hamlet from the shout (HamletAlarm).
        HamletAlarm.Raise(r.Hamlet, nearest, nearestRaider);
    }

    /// <summary>A shot, a torch or a blow: the whole pack runs away from <paramref name="from"/>.</summary>
    public static void ScareLiveRaid(Vector3 from, bool byPlayer)
    {
        LiveRaid r = liveRaid;
        if (r == null) return;
        if (byPlayer) r.ScaredByPlayer = true;
        if (r.Scared) return;
        r.Scared = true;
        foreach (CreatureBrain b in r.Raiders.ToArray()) b.ScareRaid(from);
        Log($"raid sur {HamletLabel.Of(r.ZoneId)} : les prédateurs fuient{(byPlayer ? " (le joueur)" : "")}");
    }

    static void OnAlarm(Vector3 position, float radius)
    {
        LiveRaid r = liveRaid;
        if (r == null || r.Scared || radius < HamletRaidConfig.MinScaringAlarmRadius) return;
        if (Flat(position - r.Center) > radius) return;
        Vector3? p = PlayerPosition();
        ScareLiveRaid(position, p.HasValue && Flat(p.Value - position) < HamletRaidConfig.AlarmByPlayerMeters);
    }

    /// <summary>A raider killed by the player: the rest of the pack runs.</summary>
    static void OnRaiderKilled(CreatureLife victim, DamageInfo hit)
    {
        LiveRaid r = liveRaid;
        if (r == null || victim == null || victim.Brain == null || !r.Raiders.Contains(victim.Brain)) return;
        r.Raiders.Remove(victim.Brain);
        bool byPlayer = hit.source == DamageSourceKind.Player;
        if (byPlayer) r.KilledByPlayer = true;
        ScareLiveRaid(victim.transform.position, byPlayer);
    }

    // ───────────────────────── End ─────────────────────────

    /// <summary>
    /// The raid is over: what was taken goes into the logs, facts and events like a simulated raid.
    /// <paramref name="abstractRest"/> (time skip): an undisturbed plunder takes the rest at once.
    /// </summary>
    static void FinishLive(bool abstractRest)
    {
        LiveRaid r = liveRaid;
        if (r == null) return;
        liveRaid = null;
        r.Ended = true;
        if (abstractRest && r.IsPlunder)
            while (r.FoodTaken < r.FoodQuota || r.HidesTaken < r.HidesQuota)
            {
                int before = r.FoodTaken + r.HidesTaken;
                TakeOne(r);
                if (r.FoodTaken + r.HidesTaken == before) break;
            }
        foreach (CreatureBrain b in r.Raiders.ToArray()) if (b != null) b.EndRaid();
        r.Raiders.Clear();

        string key = r.ZoneId;
        string place = HamletLabel.Of(key);
        bool bear = r.Kind == ThreatKind.Bear;
        string who = bear ? "un ours" : "des raptors";
        string verb = bear ? "a" : "ont";
        float minute = NPCDayLogs.Now;
        int food = r.FoodTaken, hides = r.HidesTaken;
        RaidResult result;
        string bitten = null;

        if (food + hides > 0)
        {
            result = RaidResult.Plundered;
            Raids++;
            FoodStolen += food;
            HidesStolen += hides;
            FeedTerritory(r.Territory, food);
            if (r.Injury && !r.Scared) bitten = BiteSomeone(key, r.Species, minute);
            string loot = $"{food} portion{(food > 1 ? "s" : "")} de vivres" + (hides > 0 ? $" et {hides} peau{(hides > 1 ? "x" : "")}" : "");
            string line = (bear ? "un ours a pillé" : "des raptors ont pillé") + $" les réserves du hameau cette nuit et emporté {loot}"
                          + (r.ScaredByPlayer ? ", avant que le voyageur les chasse" : "");
            TellResidents(key, "raid:" + r.Night, (bear ? "a appris qu'" : "a appris que ") + line, NPCFactKind.Event, r.Species,
                          $"{who} {verb} pillé les réserves de {place}", minute, bitten);
            RaidEvents.RaiseRaid(key, r.Species, food, hides);
            string news = RaidNews(who, bear, place, food, hides, bitten).Replace("Cette nuit, ", "");
            Toast(char.ToUpperInvariant(news[0]) + news.Substring(1));
            NetVisualFx.ShareToast(char.ToUpperInvariant(news[0]) + news.Substring(1), NotificationType.Warning, null, 0f);   // the clients too (mp_visuel)
        }
        else if (r.Scared && r.ScaredByPlayer)
        {
            result = RaidResult.Repelled;
            TellResidents(key, "raid:" + r.Night, $"a appris que le voyageur a chassé {who} qui {(bear ? "rôdait" : "rôdaient")} près des réserves", NPCFactKind.Event, r.Species,
                          $"le voyageur a chassé {who} qui {(bear ? "rôdait" : "rôdaient")} à {place}", minute, null);
            RaidEvents.RaiseRepelled(key, r.Species);
            Toast($"Vous avez chassé {who} de {place}.");
        }
        else
        {
            result = r.Scared ? RaidResult.Repelled : RaidResult.Prowled;
            TellResidents(key, "raid:" + r.Night, $"a vu {who} rôder autour du hameau", NPCFactKind.Sighting, r.Species,
                          $"{who} {verb} rôdé autour de {place}", minute, null);
        }

        OrderRiposte(key, r.Territory, r.Night);
        string entry = $"J{r.Night + 1} {place} : raid vivant {ResultText(result)}{(r.ScaredByPlayer ? " par le joueur" : "")} ({(bear ? "ours" : "raptors")})"
                       + (food + hides > 0 ? $" -{food}v{(hides > 0 ? $" -{hides}p" : "")}{(bitten != null ? $", {bitten} blessé" : "")}" : "");
        history.Add(entry);
        if (history.Count > HistoryLength) history.RemoveAt(0);
        Log(entry);
        RaidEvents.RaiseRaidEnded(key, r.Species, result, r.ScaredByPlayer, food);
    }

    static string ResultText(RaidResult result) =>
        result == RaidResult.Plundered ? "pillage" : result == RaidResult.Repelled ? "repoussé" : "tenu à distance";

    static void FeedTerritory(EcosystemTerritory t, int food)
    {
        if (food <= 0 || t == null || t.members.Count == 0) return;
        float each = food * HamletThreatConfig.HungerReliefPerPortion / t.members.Count;
        foreach (AnimalRecord a in t.members) EcosystemModel.Feed(a, each, 0f);
    }

    static void Log(string line)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log("[Threat] " + line);
    }

    // ───────────────────────── Riposte (M4) ─────────────────────────

    struct Riposte { public int territoryId; public int firstDay; }

    static readonly Dictionary<string, Riposte> ripostes = new Dictionary<string, Riposte>();

    static int DayOfMinute(float minute) => 1 + Mathf.FloorToInt(minute / 1440f);

    /// <summary>After a raid or a try, the hamlet's hunters go after that pack at dawn (HamletHunts).</summary>
    static void OrderRiposte(string key, EcosystemTerritory territory, int night)
    {
        if (territory == null || key == null) return;
        ripostes[key] = new Riposte { territoryId = territory.id, firstDay = DayOfMinute(RaidMinute(night)) };
    }

    /// <summary>
    /// The territory the hunters of <paramref name="zoneId"/> should go after on <paramref name="day"/>
    /// (the pack of a recent raid), or -1. Read by <see cref="HamletHunts"/>: it forms a hunt even with
    /// full stores, and prefers that territory.
    /// </summary>
    public static int RiposteTerritory(string zoneId, int day)
    {
        if (zoneId == null || !ripostes.TryGetValue(zoneId, out Riposte r)) return -1;
        if (day < r.firstDay) return -1;
        if (day >= r.firstDay + HamletRaidConfig.RiposteValidDays) { ripostes.Remove(zoneId); return -1; }
        return r.territoryId;
    }

    /// <summary>The hunters went after the pack: the order is done, the hamlet gets a few more quiet nights.</summary>
    public static void RiposteDone(string zoneId, CreatureSpeciesId species, int kills) => RiposteDone(zoneId, species, kills, false);

    /// <summary>
    /// The hunters went after the pack: the order is done, the hamlet gets a few more quiet nights
    /// (more when <paramref name="drivenOff"/>: its bear was pushed away, <see cref="DriveOff"/>).
    /// The residents hear of it, except the <paramref name="party"/> (their own hunt log already tells it).
    /// </summary>
    public static void RiposteDone(string zoneId, CreatureSpeciesId species, int kills, bool drivenOff, ICollection<NPCRoutine> party = null)
    {
        if (zoneId == null || !ripostes.Remove(zoneId)) return;
        int tonight = NightIndex(NPCDayLogs.Now) + 1;
        int until = respiteUntil.TryGetValue(zoneId, out int u) ? u : tonight;
        respiteUntil[zoneId] = Mathf.Max(until, tonight) + (drivenOff ? HamletRaidConfig.BearDriveRespiteNights : HamletRaidConfig.RiposteRespiteNights);
        string place = HamletLabel.Of(zoneId);
        string pack = species == CreatureSpeciesId.Bear ? "l'ours" : "les raptors";
        string seen = drivenOff ? $"a vu les chasseurs repousser {pack} du raid loin du hameau"
                                : $"a vu les chasseurs partir sur la piste de {pack} du raid" + (kills > 0 ? ", et en abattre un" : "");
        foreach (NPCRoutine r in HamletLabel.Residents(zoneId))
            if (r != null && (party == null || !party.Contains(r))) LogDay(r.NpcName, "riposte", seen, kills > 0 || drivenOff);
        Log($"riposte de {place} : {kills} {species} abattu(s){(drivenOff ? ", ours repoussé" : "")}, répit prolongé");
        RaidEvents.RaiseRiposte(zoneId, species, kills);
    }

    /// <summary>
    /// Bear riposte (lot M4): the hunters push the den of <paramref name="t"/> away from <paramref name="zoneId"/>,
    /// about <see cref="HamletRaidConfig.BearDriveMeters"/>, onto walkable dry ground never closer to any hamlet
    /// than before. False if there is no such place (the hamlet still gets its quiet nights).
    /// </summary>
    public static bool DriveOff(string zoneId, EcosystemTerritory t)
    {
        EcosystemManager m = EcosystemManager.Instance;
        NPCHamlet hamlet = HamletHunts.HamletOf(zoneId);
        if (t == null || hamlet == null || m == null || m.World == null) return false;
        Vector3 away = t.center - Center(hamlet);
        away.y = 0f;
        away = away.sqrMagnitude > 1f ? away.normalized : Vector3.forward;
        float nearestBefore = NearestHamletDistance(t.center);
        float[] scales = { 1f, 0.6f };
        float[] angles = { 0f, 30f, -30f, 60f, -60f };
        foreach (float s in scales)
            foreach (float a in angles)
            {
                Vector3 p = t.center + Quaternion.AngleAxis(a, Vector3.up) * away * (HamletRaidConfig.BearDriveMeters * s);
                if (!m.World.TryWalkable(p.x, p.z, 0.6f, out Vector3 ground)) continue;
                if (NearestHamletDistance(ground) < nearestBefore) continue;
                Log($"ours repoussé loin de {HamletLabel.Of(zoneId)} : tanière #{t.id} déplacée de {Flat(ground - t.center):F0} m");
                t.center = ground;
                return true;
            }
        return false;
    }

    static float NearestHamletDistance(Vector3 p)
    {
        float best = float.MaxValue;
        foreach (NPCHamlet h in NPCHamlet.All)
            if (h != null) best = Mathf.Min(best, Flat(Center(h) - p));
        return best;
    }

    // ───────────────────────── Save ─────────────────────────

    /// <summary>A live raid in progress at save time: what it would still take, applied on load.</summary>
    static void CaptureLive(HamletThreatSaveData data)
    {
        LiveRaid r = liveRaid;
        if (r == null || !r.IsPlunder) return;
        data.liveRaidZone = r.ZoneId;
        data.liveRaidBear = r.Kind == ThreatKind.Bear;
        data.liveRaidFood = Mathf.Max(0, r.FoodQuota - r.FoodTaken);
        data.liveRaidHides = Mathf.Max(0, r.HidesQuota - r.HidesTaken);
    }

    static void ApplyLive(HamletThreatSaveData data)
    {
        if (data.ripostes != null) foreach (SavedRiposte s in data.ripostes) if (s != null && s.zoneId != null) ripostes[s.zoneId] = new Riposte { territoryId = s.territoryId, firstDay = s.firstDay };
        if (string.IsNullOrEmpty(data.liveRaidZone)) return;
        HamletStores store = HamletStores.Get(data.liveRaidZone);
        if (store == null) return;
        string source = data.liveRaidBear ? "raid d'ours" : "raid de raptors";
        int food = data.liveRaidFood > 0 && store.TryTake(HamletResource.Food, data.liveRaidFood, source) ? data.liveRaidFood : 0;
        int hides = data.liveRaidHides > 0 && store.TryTake(HamletResource.Hides, data.liveRaidHides, source) ? data.liveRaidHides : 0;
        FoodStolen += food;
        HidesStolen += hides;
        Log($"raid vivant en cours à la sauvegarde, résolu au chargement : -{food}v -{hides}p à {HamletLabel.Of(data.liveRaidZone)}");
    }

    static void CaptureRipostes(HamletThreatSaveData data)
    {
        foreach (KeyValuePair<string, Riposte> kv in ripostes)
            data.ripostes.Add(new SavedRiposte { zoneId = kv.Key, territoryId = kv.Value.territoryId, firstDay = kv.Value.firstDay });
    }

    static void ResetLive()
    {
        if (liveRaid != null) liveRaid.Ended = true;   // its raiders (if any are left) go home
        liveRaid = null;
        torch = null;
        ripostes.Clear();
    }
}

[System.Serializable]
public class SavedRiposte
{
    public string zoneId;
    public int territoryId;
    public int firstDay;
}
