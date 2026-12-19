using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The hamlet wakes up when a beast gets in at night (F7 « un raid doit réveiller les PNJ et le joueur »).
/// Raised by a live raid reaching the hamlet (<see cref="HamletThreats"/> TryShout) and by a predator chasing or
/// biting someone near it (<see cref="HamletDefence"/>). The sleepers wake in waves, as people would:
///   1. the noise: the sleepers close to the beast (<see cref="NoiseWakeMeters"/>, farther for those lying outside)
///      wake after a second or two; an awake villager who already saw it (the vigil, a guard) shouts straight away;
///   2. the shout: the first one up shouts (bubble, sound), which wakes the rest of the hamlet within
///      <see cref="HamletWakeMeters"/>, a little later the farther they sleep;
///   3. each one reacts by its role, with the existing behaviours: a fit hunter or guard comes out at its door and
///      <see cref="HamletDefence.Alarm"/> sends the nearest ones at the beast (its rules: two at most on a beast, one
///      kill per hamlet and per day, never the last of a territory; a T-rex: nobody comes out); the others stay in
///      behind their door, and those sleeping outside stand up and run if the beast is close
///      (<see cref="NPCThreatResponse.Scare"/>), else watch.
/// Who sleeps there: the residents, and the others asleep within <see cref="HamletWakeMeters"/> of its centre (passers in
/// the tent, guests by the fire, a halted merchant: user decision of 2026-12-17). The hamlet's night watcher
/// (<see cref="HamletNightWatch"/>) sees farther than a villager: when it sees the beast, the whole hamlet hears its shout.
/// When the raid is over or the beast gone, the alarm calms down after <see cref="CalmSeconds"/> and everybody goes
/// back to bed (<see cref="NPCRoutine.WakeForAlarm"/>). Nothing here is saved.
/// Sounds (optional, <c>Resources/Sounds/HamletAlarm/</c>): <c>Shout_M*</c>, <c>Shout_F*</c> (the first shout),
/// <c>Pot*</c> (a fighter bangs a pot as he comes out). Missing clips: silence.
/// </summary>
public static class HamletAlarm
{
    /// <summary>Indoor sleepers this close to the beast wake from its noise (m).</summary>
    public const float NoiseWakeMeters = 25f;
    /// <summary>Sleepers lying outside hear farther (× this).</summary>
    public const float OutdoorNoiseFactor = 1.6f;
    /// <summary>Once someone shouts, the sleepers of the hamlet this close to its centre wake (m).</summary>
    public const float HamletWakeMeters = 80f;
    /// <summary>Delay of a wake by the noise, and of a wake by the shout (s, before the distance term).</summary>
    public static readonly Vector2 NoiseDelay = new Vector2(0.5f, 2f), ShoutDelay = new Vector2(1.5f, 4f);
    /// <summary>Nobody close enough to hear: the nearest sleeper wakes after this long anyway (s).</summary>
    public static readonly Vector2 LateNoiseDelay = new Vector2(6f, 10f);
    /// <summary>The shout spreads at this pace (m/s) on top of the delay.</summary>
    public const float ShoutSpreadMetersPerSecond = 15f;
    /// <summary>The alarm lasts this long after the last sign of the beast (s), then calms down.</summary>
    public const float AlarmSeconds = 60f;
    /// <summary>Back to bed this long after the raid ended or the beast left (s).</summary>
    public const float CalmSeconds = 20f;
    /// <summary>A beast this far from the hamlet centre is gone (m).</summary>
    public const float LeftHamletMeters = 100f;
    /// <summary>Awake villagers this close to the beast already saw it and shout (m).</summary>
    public const float WitnessMeters = 45f;
    const float TrackInterval = 0.5f;
    const int MaxExtraBubbles = 2;

    static readonly string[] FrightLines = { "Qu'est-ce qui se passe ?", "Restez à l'intérieur !", "Fermez les portes !", "Où sont les chasseurs ?" };
    static readonly string[] CalmLines = { "Ils sont partis...", "C'est fini, recouchez-vous.", "Plus rien. On verra au jour." };

    class Alert
    {
        public NPCHamlet hamlet;
        public string zoneId;
        public CreatureBrain beast;
        public CreatureSpeciesId species;
        public bool raid;
        public Vector3 at;
        public float until, nextTrack;
        public bool shouted, calming, potBanged;
        public int extraBubbles;
        public readonly Dictionary<NPCRoutine, float> pending = new Dictionary<NPCRoutine, float>();
        public readonly List<NPCRoutine> woken = new List<NPCRoutine>();
    }

    static readonly Dictionary<string, Alert> alerts = new Dictionary<string, Alert>();
    static readonly List<string> over = new List<string>();
    static readonly List<NPCRoutine> due = new List<NPCRoutine>();
    static readonly List<NPCRoutine> sleepers = new List<NPCRoutine>();
    static AudioClip[] clips;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        alerts.Clear();
        clips = null;
    }

    // After RaidEvents cleared its listeners (SubsystemRegistration).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Subscribe()
    {
        RaidEvents.RaidEnded -= OnRaidEnded;
        RaidEvents.RaidEnded += OnRaidEnded;
    }

    /// <summary>The alarm of the hamlet is on (someone was woken or is about to be).</summary>
    public static bool IsOn(string zoneId) => zoneId != null && alerts.ContainsKey(zoneId);

    /// <summary>
    /// A beast is in or at <paramref name="hamlet"/> (at <paramref name="at"/>): the sleepers who can hear it are
    /// woken (see the class). Called again while it lasts: keeps the alarm up and wakes the new ones in reach.
    /// </summary>
    public static void Raise(NPCHamlet hamlet, Vector3 at, CreatureBrain beast)
    {
        string key = HamletStores.KeyOf(hamlet);
        if (key == null) return;
        if (!alerts.TryGetValue(key, out Alert a))
        {
            if (!AnyAsleep(key)) return;   // daytime, or everybody up already: the existing reactions are enough
            a = new Alert { hamlet = hamlet, zoneId = key };
            alerts[key] = a;
            Log($"alerte de nuit à {HamletLabel.Of(key)}");
        }
        a.at = at;
        if (beast != null && beast.Life != null)
        {
            a.beast = beast;
            a.species = beast.Life.Species;
        }
        LiveRaid live = HamletThreats.ActiveRaid;
        a.raid |= live != null && !live.Ended && live.ZoneId == key;
        Refresh(a, Time.time + AlarmSeconds);

        if (!a.shouted && HamletNightWatch.TrySpot(key, at, out NPCRoutine watcher))
        {
            // The night watcher saw it (HamletNightWatch): its shout wakes the hamlet at once.
            a.shouted = true;
            PlayShout(watcher);
            ScheduleHamlet(a, at, 0f);
        }
        else if (!a.shouted && AwakeWitness(key, at))
        {
            // The vigil or a guard saw it and shouted already (HamletDefence / TryShout): the whole hamlet hears it.
            a.shouted = true;
            ScheduleHamlet(a, at, 0f);
        }
        else ScheduleNoise(a, at);
    }

    /// <summary>Every frame (<see cref="HamletThreatsRunner"/>): follows the beast, wakes who is due, calms down.</summary>
    public static void Tick()
    {
        HamletNightWatch.Tick();   // the night watchers look out for beasts coming near
        if (alerts.Count == 0) return;
        float now = Time.time;
        over.Clear();
        foreach (KeyValuePair<string, Alert> kv in alerts)
        {
            Alert a = kv.Value;
            if (a.hamlet == null) { over.Add(kv.Key); continue; }
            if (now >= a.nextTrack)
            {
                a.nextTrack = now + TrackInterval;
                Track(a);
            }
            due.Clear();
            foreach (KeyValuePair<NPCRoutine, float> p in a.pending) if (now >= p.Value) due.Add(p.Key);
            foreach (NPCRoutine r in due)
            {
                a.pending.Remove(r);
                if (!a.calming) Wake(a, r);
            }
            if (now >= a.until && (a.calming || a.pending.Count == 0)) over.Add(kv.Key);
        }
        foreach (string key in over)
        {
            alerts.Remove(key);
            Log($"fin de l'alerte à {HamletLabel.Of(key)}");
        }
    }

    // ───────────────────────── By day ─────────────────────────

    /// <summary>
    /// By day, the day watch up the tower calls out <paramref name="beast"/> coming near (<see cref="HamletNightWatch"/>,
    /// user decision of 2026-12-17 « aussi cri et fuite »): the same reactions as a woken hamlet, without the waking:
    /// the watcher's shout (sound), the fit hunters and guards near the beast go at it (<see cref="HamletDefence.Alarm"/>,
    /// nobody for a T-rex), the others in the hamlet run home and stay in for <see cref="AlarmSeconds"/>
    /// (<see cref="NPCRoutine.HideFromBeast"/>; renewed by the next call-out while the beast lingers), or, with no house
    /// to run to and the beast close, run away from it (<see cref="NPCThreatResponse.Scare"/>). A couple of fright lines.
    /// </summary>
    public static void RaiseByDay(NPCHamlet hamlet, NPCRoutine watcher, CreatureBrain beast)
    {
        string key = HamletStores.KeyOf(hamlet);
        if (key == null || beast == null || beast.Life == null) return;
        Vector3 at = beast.transform.position;
        bool fightable = HamletDefence.Fightable(beast.Life.Species);
        if (watcher != null) PlayShout(watcher);
        HamletDefence.Alarm(beast, hamlet);

        Vector3 center = HamletThreats.Center(hamlet);
        int bubbles = 0, hid = 0, fled = 0;
        foreach (NPCRoutine r in HamletLabel.Residents(key))
        {
            if (r == null || r == watcher || !r.isActiveAndEnabled || r.IsAsleep) continue;
            if (r.HidingFromBeast) { r.HideFromBeast(at, AlarmSeconds); continue; }   // still in (or on its way): longer
            if (r.Current == NPCRoutine.State.Sheltered || r.Current == NPCRoutine.State.Away) continue;
            if (Flat(r.transform.position - center) > HamletWakeMeters) continue;
            NPCDefender defender = r.GetComponent<NPCDefender>();
            if (defender != null && defender.IsEngaged) continue;
            bool fighter = fightable && HamletDefence.IsFighterRole(r) && !NPCInjuries.IsInjured(r.NpcName);
            if (fighter) continue;   // stays out, spear at hand: the nearest go (HamletDefence.Alarm)
            bool scared = false;
            if (r.HideFromBeast(at, AlarmSeconds)) hid++;
            else if (Flat(r.transform.position - at) <= HamletDefence.WarnMeters)
            {
                NPCThreatResponse response = r.GetComponent<NPCThreatResponse>();
                if (response != null) { response.Scare(at); scared = true; fled++; }
            }
            else continue;
            if (bubbles < MaxExtraBubbles && Random.value < 0.5f)
            {
                bubbles++;
                SpeechBubbles.Show(r.transform, scared ? FrightLines[0] : FrightLines[Random.Range(1, FrightLines.Length)], 3f);
            }
        }
        Log($"alerte de jour à {HamletLabel.Of(key)} : {hid} rentrent se cacher, {fled} fuient");
    }

    // ───────────────────────── The beast ─────────────────────────

    /// <summary>Where the danger is now: the nearest raider of the live raid, or the beast; gone: calm down.</summary>
    static void Track(Alert a)
    {
        if (a.calming) return;
        Vector3 center = HamletThreats.Center(a.hamlet);
        LiveRaid live = HamletThreats.ActiveRaid;
        if (live != null && !live.Ended && live.ZoneId == a.zoneId)
        {
            CreatureBrain nearest = null;
            float best = float.MaxValue;
            foreach (CreatureBrain b in live.Raiders)
            {
                if (b == null) continue;
                float d = Flat(b.transform.position - center);
                if (d < best) { best = d; nearest = b; }
            }
            if (nearest != null)
            {
                a.raid = true;
                a.beast = nearest;
                if (nearest.Life != null) a.species = nearest.Life.Species;
                a.at = nearest.transform.position;
                Refresh(a, Time.time + AlarmSeconds);
                if (best <= HamletRaidConfig.ShoutMeters) ScheduleNoise(a, a.at);
                return;
            }
        }
        if (a.raid) return;   // the raid's own end (OnRaidEnded) calms it down
        CreatureBrain beast = a.beast;
        bool here = beast != null && beast.isActiveAndEnabled && beast.Life != null && !beast.Life.IsDead
                    && Flat(beast.transform.position - center) <= LeftHamletMeters;
        if (here)
        {
            a.at = beast.transform.position;
            Refresh(a, Mathf.Max(a.until, Time.time + CalmSeconds));
            ScheduleNoise(a, a.at);
        }
        else Calm(a);
    }

    static void OnRaidEnded(string zoneId, CreatureSpeciesId species, RaidResult result, bool byPlayer, int food)
    {
        if (zoneId != null && alerts.TryGetValue(zoneId, out Alert a)) Calm(a);
    }

    /// <summary>The danger is over: everybody back to bed in <see cref="CalmSeconds"/>; one of them says so.</summary>
    static void Calm(Alert a)
    {
        if (a.calming) return;
        a.calming = true;
        a.pending.Clear();
        Refresh(a, Mathf.Min(a.until, Time.time + CalmSeconds));
        foreach (NPCRoutine r in a.woken)
            if (r != null && r.IsAlarmed)
            {
                SpeechBubbles.Show(r.transform, CalmLines[Random.Range(0, CalmLines.Length)], 3.5f);
                break;
            }
        Log($"{HamletLabel.Of(a.zoneId)} : la bête est partie, on se recouche");
    }

    static void Refresh(Alert a, float until)
    {
        a.until = until;
        foreach (NPCRoutine r in a.woken) if (r != null) r.SetAlarmEnd(until, a.at);
    }

    // ───────────────────────── Who hears it ─────────────────────────

    static bool AnyAsleep(string key)
    {
        NPCHamlet hamlet = HamletHunts.HamletOf(key);
        foreach (NPCRoutine r in Sleepers(key, hamlet)) if (r.IsAsleep) return true;
        return false;
    }

    /// <summary>
    /// Who may be asleep at the hamlet: its residents, and anybody else lying or sheltered within <see cref="HamletWakeMeters"/>
    /// of its centre (passers under the tent, guests by the fire, a merchant halted there). Shared list, rebuilt per call.
    /// </summary>
    static List<NPCRoutine> Sleepers(string key, NPCHamlet hamlet)
    {
        sleepers.Clear();
        sleepers.AddRange(HamletLabel.Residents(key));
        if (hamlet == null) return sleepers;
        Vector3 center = HamletThreats.Center(hamlet);
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null || !r.IsReady || r.HamletZoneId == key) continue;
            if (Flat(r.transform.position - center) <= HamletWakeMeters) sleepers.Add(r);
        }
        return sleepers;
    }

    /// <summary>An awake villager (not indoors) close to the beast: it saw it and shouted.</summary>
    static bool AwakeWitness(string key, Vector3 at)
    {
        foreach (NPCRoutine r in HamletLabel.Residents(key))
        {
            if (!r.isActiveAndEnabled || r.IsAsleep || r.Current == NPCRoutine.State.Sheltered || r.Current == NPCRoutine.State.Away) continue;
            if (Flat(r.transform.position - at) <= WitnessMeters) return true;
        }
        return false;
    }

    /// <summary>The sleepers close enough to the beast to hear it; nobody: the nearest one, a little later.</summary>
    static void ScheduleNoise(Alert a, Vector3 at)
    {
        if (a.shouted || a.calming) return;
        float now = Time.time;
        NPCRoutine nearest = null;
        float best = float.MaxValue;
        bool any = a.pending.Count > 0;
        foreach (NPCRoutine r in Sleepers(a.zoneId, a.hamlet))
        {
            if (!r.IsAsleep || a.pending.ContainsKey(r)) continue;
            float d = Flat(r.transform.position - at);
            float reach = NoiseWakeMeters * (r.Current == NPCRoutine.State.Sheltered ? 1f : OutdoorNoiseFactor);
            if (d <= reach)
            {
                a.pending[r] = now + Random.Range(NoiseDelay.x, NoiseDelay.y);
                any = true;
            }
            else if (d < best && d <= HamletWakeMeters) { best = d; nearest = r; }
        }
        if (!any && nearest != null) a.pending[nearest] = now + Random.Range(LateNoiseDelay.x, LateNoiseDelay.y);
    }

    /// <summary>Someone shouted at <paramref name="from"/>: the sleepers of the hamlet wake, the nearest first.</summary>
    static void ScheduleHamlet(Alert a, Vector3 from, float extraDelay)
    {
        float now = Time.time;
        Vector3 center = HamletThreats.Center(a.hamlet);
        foreach (NPCRoutine r in Sleepers(a.zoneId, a.hamlet))
        {
            if (!r.IsAsleep) continue;
            Vector3 p = r.transform.position;
            if (Flat(p - center) > HamletWakeMeters) continue;
            float t = now + extraDelay + Random.Range(ShoutDelay.x, ShoutDelay.y) + Flat(p - from) / ShoutSpreadMetersPerSecond;
            if (a.pending.TryGetValue(r, out float already) && already <= t) continue;
            a.pending[r] = t;
        }
    }

    // ───────────────────────── Waking ─────────────────────────

    static void Wake(Alert a, NPCRoutine r)
    {
        if (r == null) return;
        bool fighter = HamletDefence.Fightable(a.species) && HamletDefence.IsFighterRole(r) && !NPCInjuries.IsInjured(r.NpcName);
        if (!r.WakeForAlarm(a.at, fighter, a.until)) return;
        a.woken.Add(r);
        HamletThreats.LogDay(r.NpcName, "alarm", $"a dû se lever en pleine nuit : {Who(a)} {(Plural(a) ? "rôdaient" : "rôdait")} dans le hameau", false);

        if (!a.shouted)
        {
            a.shouted = true;
            SpeechBubbles.Show(r.transform, FirstShout(a), 4f);
            PlayShout(r);
            ScheduleHamlet(a, r.transform.position, 0f);
        }
        else if (!fighter && a.extraBubbles < MaxExtraBubbles && Random.value < 0.5f)
        {
            a.extraBubbles++;
            SpeechBubbles.Show(r.transform, FrightLines[Random.Range(0, FrightLines.Length)], 3f);
        }

        if (!r.IsAlarmed) return;   // stayed in, awake behind its door
        if (fighter)
        {
            if (!a.potBanged) { a.potBanged = true; Play("Pot", r.transform.position, 0.9f, 120f); }
            if (a.beast != null && a.beast.isActiveAndEnabled) HamletDefence.Alarm(a.beast, a.hamlet);
        }
        else if (Flat(r.transform.position - a.at) <= HamletDefence.WarnMeters)
        {
            NPCThreatResponse response = r.GetComponent<NPCThreatResponse>();
            if (response != null) response.Scare(a.at);
        }
    }

    static string FirstShout(Alert a)
    {
        if (a.raid) return a.species == CreatureSpeciesId.Bear ? "Debout ! Un ours aux réserves !" : "Debout ! Des raptors aux réserves !";
        string noun = HamletDefence.Noun(a.species);
        return $"Debout ! Il y a {noun} dans le hameau !";
    }

    static string Who(Alert a)
    {
        if (a.raid) return a.species == CreatureSpeciesId.Bear ? "un ours" : "des raptors";
        return HamletDefence.Noun(a.species);
    }

    static bool Plural(Alert a) => a.raid && a.species != CreatureSpeciesId.Bear;

    // ───────────────────────── Sounds ─────────────────────────

    static void PlayShout(NPCRoutine r)
    {
        char g = NPCInjuries.GenderOf(r.NpcName);
        if (!Play(g == 'f' ? "Shout_F" : "Shout_M", r.transform.position, 1f, 90f)) Play("Shout_", r.transform.position, 1f, 90f);
    }

    /// <summary>A random clip of <c>Resources/Sounds/HamletAlarm/</c> whose name starts with <paramref name="prefix"/>.</summary>
    static bool Play(string prefix, Vector3 at, float volume, float maxDistance)
    {
        if (clips == null) clips = Resources.LoadAll<AudioClip>("Sounds/HamletAlarm");
        var match = new List<AudioClip>();
        foreach (AudioClip c in clips) if (c != null && c.name.StartsWith(prefix)) match.Add(c);
        if (match.Count == 0) return false;
        AudioClip clip = match[Random.Range(0, match.Count)];
        WeaponFx.Play(clip, at + Vector3.up * 1.6f, volume, maxDistance);
        NetVisualFx.ShareSound(NetVisualFx.AlarmSoundFolder, clip.name, at + Vector3.up * 1.6f, volume, maxDistance);   // heard by the clients too (mp_visuel)
        return true;
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    static void Log(string line)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log("[Threat] " + line);
    }
}
