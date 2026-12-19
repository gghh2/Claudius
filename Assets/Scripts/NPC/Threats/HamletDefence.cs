using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The hamlet stands up to a beast (F7 « pas de PNJ en aide »): when a raptor or a bear chases or
/// bites the player or a villager near a hamlet, or a live raid comes to its edge
/// (<see cref="HamletThreats"/> TryShout), the villagers react:
///   - the awake, fit hunters (<see cref="HunterRoster"/>) and guards (« Garde », « Soldat »: a
///     SecurityArea trade) within <see cref="RecruitMeters"/> run at it with their spear,
///     <see cref="MaxDefenders"/> at most (<see cref="NPCDefender"/>);
///   - the others nearby shout a warning and run (<see cref="NPCThreatResponse.Scare"/>).
/// A T-rex is too much for spears: everybody runs.
/// Measured: the NPCs never die (a bite only makes them step back), and they kill at most one beast
/// per hamlet and per day, never the last animal of its territory: a blow that would break either
/// rule leaves the beast badly hurt instead, and it runs home.
/// </summary>
public static class HamletDefence
{
    /// <summary>The incident counts for a hamlet this close to its centre (m).</summary>
    public const float HamletRadius = 80f;
    /// <summary>Hunters and guards this close to the beast answer (m).</summary>
    public const float RecruitMeters = 60f;
    /// <summary>Defenders on one beast at most.</summary>
    public const int MaxDefenders = 2;
    /// <summary>Villagers this close to the beast are warned and run (m).</summary>
    public const float WarnMeters = 30f;
    /// <summary>Shortest time between two warnings shouted in the same hamlet (s).</summary>
    public const float ShoutCooldownSeconds = 20f;

    static readonly Dictionary<string, float> lastShout = new Dictionary<string, float>();
    static readonly Dictionary<string, int> killDay = new Dictionary<string, int>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        lastShout.Clear();
        killDay.Clear();
    }

    // After CreatureEvents cleared its listeners (SubsystemRegistration).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Subscribe()
    {
        CreatureEvents.IncidentOccurred -= OnIncident;
        CreatureEvents.IncidentOccurred += OnIncident;
    }

    /// <summary>A beast chased or bit someone: near a hamlet, the villagers warn each other and the fighters come.</summary>
    static void OnIncident(CreatureIncident incident)
    {
        if (incident.Kind < CreatureIncidentKind.Chased) return;
        CreatureBrain beast = incident.Creature;
        if (!IsPredator(beast)) return;
        NPCHamlet hamlet = HamletNear(beast.transform.position);
        if (hamlet == null) return;
        Warn(beast, hamlet);
        Alarm(beast, hamlet);
        HamletAlarm.Raise(hamlet, beast.transform.position, beast);   // at night, the sleepers wake
    }

    /// <summary>
    /// Sends the awake, fit hunters and guards of <paramref name="hamlet"/> near <paramref name="beast"/>
    /// against it (up to <see cref="MaxDefenders"/> on that beast). Nothing for a T-rex.
    /// </summary>
    public static void Alarm(CreatureBrain beast, NPCHamlet hamlet)
    {
        if (!IsPredator(beast) || hamlet == null || !Fightable(beast.Life.Species)) return;
        int need = MaxDefenders - NPCDefender.CountOn(beast);
        if (need <= 0) return;

        Vector3 at = beast.transform.position;
        var candidates = new List<NPCRoutine>();
        foreach (NPCRoutine r in HamletLabel.Residents(HamletStores.KeyOf(hamlet)))
            if (IsFitFighter(r) && Flat(r.transform.position - at) <= RecruitMeters) candidates.Add(r);
        candidates.Sort((a, b) => Flat(a.transform.position - at).CompareTo(Flat(b.transform.position - at)));

        bool spoke = false;
        for (int i = 0; i < candidates.Count && need > 0; i++)
        {
            NPCRoutine r = candidates[i];
            NPCDefender d = r.GetComponent<NPCDefender>();
            if (d == null) d = r.gameObject.AddComponent<NPCDefender>();
            if (r.CanRiseForDefence) r.RiseForDefence();   // a guard seated at the vigil stands up first
            if (!d.Engage(beast, hamlet)) continue;
            need--;
            if (!spoke)
            {
                spoke = true;
                SpeechBubbles.Show(r.transform, Random.value < 0.5f ? "J'arrive !" : $"Aux armes, {Noun(beast.Life.Species)} !", 3f);
            }
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
                Debug.Log($"[Threat] {r.NpcName} vient défendre {HamletLabel.Of(HamletStores.KeyOf(hamlet))} contre {beast.name}");
        }
    }

    /// <summary>The villagers near the beast who will not fight run, and the nearest shouts a warning.</summary>
    static void Warn(CreatureBrain beast, NPCHamlet hamlet)
    {
        string key = HamletStores.KeyOf(hamlet);
        Vector3 at = beast.transform.position;
        bool fightable = Fightable(beast.Life.Species);
        NPCRoutine shouter = null;
        float best = float.MaxValue;
        foreach (NPCRoutine r in HamletLabel.Residents(key))
        {
            if (r == null || !r.isActiveAndEnabled || r.Current == NPCRoutine.State.Sheltered || r.Current == NPCRoutine.State.Away) continue;
            float d = Flat(r.transform.position - at);
            if (d > WarnMeters) continue;
            if (fightable && IsFitFighter(r)) continue;   // it comes instead (Alarm)
            NPCDefender defender = r.GetComponent<NPCDefender>();
            if (defender != null && defender.IsEngaged) continue;
            NPCThreatResponse response = r.GetComponent<NPCThreatResponse>();
            if (response != null) response.Scare(at);
            if (d < best) { best = d; shouter = r; }
        }
        if (shouter == null) return;
        if (lastShout.TryGetValue(key, out float last) && Time.time - last < ShoutCooldownSeconds) return;
        lastShout[key] = Time.time;
        string noun = Noun(beast.Life.Species);
        SpeechBubbles.Show(shouter.transform, $"Attention, {noun} ! " + (fightable ? "Aux armes !" : "Cachez-vous !"), 3.5f);
    }

    /// <summary>
    /// May the defenders of <paramref name="hamlet"/> kill <paramref name="life"/>? Not the last animal
    /// of its territory, and one beast per hamlet and per day at most.
    /// </summary>
    public static bool MayKill(NPCHamlet hamlet, CreatureLife life)
    {
        if (hamlet == null || life == null || life.LivingInTerritory <= 1) return false;
        return !killDay.TryGetValue(HamletStores.KeyOf(hamlet), out int day) || day != Today;
    }

    public static void NoteKill(NPCHamlet hamlet)
    {
        if (hamlet != null) killDay[HamletStores.KeyOf(hamlet)] = Today;
    }

    /// <summary>« un raptor », « un ours »... (bubbles and the defenders' day log).</summary>
    public static string Noun(CreatureSpeciesId species)
    {
        switch (species)
        {
            case CreatureSpeciesId.Velociraptor: return "un raptor";
            case CreatureSpeciesId.Bear: return "un ours";
            case CreatureSpeciesId.TRex: return "un T-rex";
            default: return "une bête";
        }
    }

    static int Today => GameClock.Instance != null ? GameClock.Instance.Day : 0;

    /// <summary>Spears against a raptor or a bear; a T-rex (or anything else) is left alone.</summary>
    public static bool Fightable(CreatureSpeciesId species) =>
        species == CreatureSpeciesId.Velociraptor || species == CreatureSpeciesId.Bear;

    /// <summary>A hunter or a guard by trade (fit or not, awake or not): the ones who come out against a beast.</summary>
    public static bool IsFighterRole(NPCRoutine r) => r != null && (HunterRoster.IsHunter(r.gameObject) || IsGuard(r));

    static bool IsPredator(CreatureBrain beast)
    {
        if (beast == null || !beast.isActiveAndEnabled) return false;
        CreatureLife life = beast.Life;
        return life != null && life.IsBound && !life.IsDead && life.Profile.IsPredator && !life.Profile.invulnerable;
    }

    /// <summary>
    /// A hunter or a guard, awake, up (not lying, not seated - except at the vigil: it stands up), not hurt,
    /// not out hunting, not talking.
    /// </summary>
    static bool IsFitFighter(NPCRoutine r)
    {
        if (r == null || !r.isActiveAndEnabled || !r.IsReady || r.IsHunting) return false;
        bool atVigil = r.CanRiseForDefence;
        if (r.Current == NPCRoutine.State.Sheltered || r.Current == NPCRoutine.State.Away
            || (r.Current == NPCRoutine.State.Rest && !atVigil)) return false;
        if (NPCInjuries.IsInjured(r.NpcName)) return false;
        NPCMovement movement = r.GetComponent<NPCMovement>();
        if (movement == null || !movement.isActiveAndEnabled || movement.IsInDialogue) return false;
        Rigidbody body = r.GetComponent<Rigidbody>();
        if (body != null && body.isKinematic && !atVigil) return false;   // seated, lying, sheltered: held by its routine
        NPCDefender defender = r.GetComponent<NPCDefender>();
        if (defender != null && defender.IsEngaged) return false;
        return HunterRoster.IsHunter(r.gameObject) || IsGuard(r);
    }

    /// <summary>A guard by trade (a SecurityArea role: garde, soldat, guetteur...).</summary>
    public static bool IsGuard(NPCRoutine r)
    {
        NPC npc = r.GetComponent<NPC>();
        return npc != null && NPCWorkplaces.TryGetWorkType(npc.npcRole, out QuestZoneType type) && type == QuestZoneType.SecurityArea;
    }

    static NPCHamlet HamletNear(Vector3 p)
    {
        NPCHamlet hamlet = NPCHamlet.Nearest(p);
        if (hamlet == null || Flat(HamletThreats.Center(hamlet) - p) > HamletRadius) return null;
        return hamlet;
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
}
