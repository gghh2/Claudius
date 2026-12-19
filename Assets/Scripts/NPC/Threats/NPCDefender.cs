using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A hunter or a guard fighting a beast for its hamlet (<see cref="HamletDefence"/>): it runs at it,
/// stands at spear's reach and thrusts every 1.4-2.2 s (60 % hit, the damage of the player's spear,
/// <see cref="DamageSourceKind.NPCHunter"/>), steps back when bitten (bites do nothing to NPCs), and
/// lets the beast go once it is dead, badly hurt and running, gone from the hamlet, or after
/// <see cref="GiveUpSeconds"/>. A blow that would kill against the rules of
/// <see cref="HamletDefence.MayKill"/> only leaves the beast badly hurt.
/// The body is driven through <see cref="NPCMovement.Flee"/> (its routine waits meanwhile) and
/// <see cref="NPCThreatResponse.Defending"/> keeps it from running away. Added on demand.
/// The spear is in hand during the fight and each thrust plays the player's spear clip
/// (<see cref="NPCStrikePose"/>, <see cref="NPCChoreLibrary.SpearThrust"/>); the blow lands
/// <see cref="ImpactDelay"/> after the start of the gesture. A guard seated at the vigil stands up
/// first and goes back to the fire afterwards (<see cref="NPCRoutine.RiseForDefence"/>).
/// </summary>
[DisallowMultipleComponent]
public class NPCDefender : MonoBehaviour
{
    const float RunSpeedFactor = 2.2f;
    /// <summary>« Speed » while it stands at reach: it only faces the beast.</summary>
    const float HoldSpeed = 0.05f;
    /// <summary>Spear's reach beyond the beast's body (m).</summary>
    const float StrikeReach = 1.6f;
    static readonly Vector2 StrikeInterval = new Vector2(1.4f, 2.2f);
    const float HitChance = 0.6f;
    const float FallbackSpearDamage = 0.7f;
    /// <summary>The thrust gesture (cut like the player's) and when its blow lands (s).</summary>
    const float ThrustSeconds = 0.9f;
    const float ImpactDelay = 0.37f;
    const float BackOffSeconds = 1f;
    const float GiveUpSeconds = 45f;
    /// <summary>The beast is let go when it is this far from the hamlet centre (m).</summary>
    const float LeaveHamletMeters = 100f;
    /// <summary>Health a non-lethal blow leaves (below <see cref="CreatureLife.BadlyHurtHealth"/>: it runs).</summary>
    const float SparedHealth = 0.15f;

    static readonly List<NPCDefender> engaged = new List<NPCDefender>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { engaged.Clear(); }

    /// <summary>Defenders fighting <paramref name="beast"/> now.</summary>
    public static int CountOn(CreatureBrain beast)
    {
        int n = 0;
        foreach (NPCDefender d in engaged) if (d != null && d.beast == beast) n++;
        return n;
    }

    CreatureBrain beast;
    HuntTarget beastTarget;
    NPCHamlet hamlet;
    NPCMovement movement;
    NPCThreatResponse response;
    NPCRoutine routine;
    HuntTarget self;
    float until, nextStrike, backOffUntil;
    Vector3 backOffFrom;
    int hits;
    bool killed;
    NPCStrikePose pose;
    float blowAt;

    public bool IsEngaged => enabled && beast != null;

    void Awake()
    {
        movement = GetComponent<NPCMovement>();
        response = GetComponent<NPCThreatResponse>();
        routine = GetComponent<NPCRoutine>();
        self = GetComponent<HuntTarget>();
        enabled = false;
    }

    /// <summary>Goes for <paramref name="target"/>. False if this NPC cannot (no movement).</summary>
    public bool Engage(CreatureBrain target, NPCHamlet home)
    {
        if (target == null || movement == null) return false;
        if (IsEngaged && beast != target) Disengage();
        beast = target;
        beastTarget = target.GetComponent<HuntTarget>();
        hamlet = home;
        until = Time.time + GiveUpSeconds;
        nextStrike = Time.time + Random.Range(0.3f, 0.8f);
        backOffUntil = 0f;
        blowAt = 0f;
        hits = 0;
        killed = false;
        if (response != null) response.Defending = true;
        Pose()?.HoldSpear(true);
        if (!engaged.Contains(this)) engaged.Add(this);
        enabled = true;
        return true;
    }

    /// <summary>Bitten (no harm): steps back from the jaws for a second, then comes again.</summary>
    public void OnBitten(Vector3 from)
    {
        backOffFrom = from;
        backOffUntil = Time.time + BackOffSeconds;
    }

    void Update()
    {
        if (TimeSkipDirector.IsLapsing) { Disengage(); return; }
        if (movement == null || movement.IsInDialogue) return;
        CreatureLife life = beast != null ? beast.Life : null;
        if (beast == null || !beast.isActiveAndEnabled || life == null || life.IsDead || Time.time > until) { Disengage(); return; }

        Vector3 me = transform.position;
        Vector3 to = beast.transform.position - me;
        to.y = 0f;
        float distance = to.magnitude;
        if (hamlet != null && Flat(beast.transform.position - HamletThreats.Center(hamlet)) > LeaveHamletMeters && distance > 8f) { Disengage(); return; }
        // Badly hurt and running home: the fight is won, it is let go.
        if (life.IsBadlyHurt && (beast.CurrentState == CreatureBrain.State.Flee || beast.CurrentState == CreatureBrain.State.ReturnHome))
        { Disengage(); return; }

        if (Time.time < backOffUntil)
        {
            Vector3 away = me - backOffFrom;
            movement.Flee(away.sqrMagnitude > 0.01f ? away : -transform.forward, movement.moveSpeed * RunSpeedFactor);
            return;
        }
        Vector3 dir = distance > 0.01f ? to / distance : transform.forward;
        float reach = StrikeReach + (beastTarget != null ? beastTarget.BodyRadius : 1f);
        if (distance > reach)
        {
            movement.Flee(dir, movement.moveSpeed * RunSpeedFactor);
            return;
        }
        movement.Flee(dir, HoldSpeed);
        if (blowAt > 0f)
        {
            if (Time.time >= blowAt) { blowAt = 0f; Strike(life); }
        }
        else if (Time.time >= nextStrike)
        {
            // The gesture first, the blow at its thrust (straight away without the clip).
            nextStrike = Time.time + Random.Range(StrikeInterval.x, StrikeInterval.y);
            AnimationClip thrust = NPCChoreLibrary.SpearThrust;
            NPCStrikePose p = thrust != null ? Pose() : null;
            if (p != null) { p.Strike(thrust, ThrustSeconds); blowAt = Time.time + ImpactDelay; }
            else Strike(life);
        }
    }

    /// <summary>The strike pose on the model (spear in hand, thrust clip), added on first use.</summary>
    NPCStrikePose Pose()
    {
        if (pose != null) return pose;
        NPCAnimator npcAnimator = GetComponentInChildren<NPCAnimator>();
        Animator body = npcAnimator != null ? npcAnimator.GetComponent<Animator>() : null;
        if (body == null) return null;
        pose = body.GetComponent<NPCStrikePose>();
        if (pose == null) pose = body.gameObject.AddComponent<NPCStrikePose>();
        return pose;
    }

    void Strike(CreatureLife life)
    {
        if (Random.value > HitChance) return;
        WeaponDefinition spear = WeaponCatalog.Get(WeaponCatalog.Spear);
        float amount = spear != null && spear.damage > 0f ? spear.damage : FallbackSpearDamage;
        if (life.WouldKill(amount) && !HamletDefence.MayKill(hamlet, life)) amount = life.DamageLeaving(SparedHealth);
        if (amount <= 0f) return;
        Vector3 point = beast.EyePosition;
        if (life.TakeDamage(new DamageInfo(amount, DamageSourceKind.NPCHunter, self, point, transform.position)))
        {
            killed = true;
            HamletDefence.NoteKill(hamlet);
        }
        hits++;
    }

    void Disengage()
    {
        CreatureSpeciesId species = beast != null && beast.Life != null ? beast.Life.Species : CreatureSpeciesId.Unknown;
        bool fought = hits > 0;
        beast = null;
        beastTarget = null;
        engaged.Remove(this);
        if (response != null) response.Defending = false;
        if (movement != null) movement.StopFleeing();
        if (pose != null) pose.HoldSpear(false);
        blowAt = 0f;
        enabled = false;
        if (routine != null) routine.AfterDefence();   // back to the fire if it rose from the vigil
        if (fought && routine != null && hamlet != null)
        {
            string noun = HamletDefence.Noun(species);
            string text = killed ? $"a abattu à la lance {noun} qui attaquait près de {HamletLabel.Of(HamletStores.KeyOf(hamlet))}"
                                 : $"a repoussé à la lance {noun} qui attaquait près de {HamletLabel.Of(HamletStores.KeyOf(hamlet))}";
            HamletThreats.LogDay(routine.NpcName, "defense", text, true);
        }
        hits = 0;
        killed = false;
    }

    void OnDisable()
    {
        engaged.Remove(this);
        if (beast != null) Disengage();
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
}
