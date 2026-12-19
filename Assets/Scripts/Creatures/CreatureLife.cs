using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Vital state of a live animal of the ecosystem: age (growth of the young),
/// hunger, health, day / night activity, what it fears and what it wants to
/// eat, and its death (animation or fall, then <see cref="Carcass"/>).
///
/// The numbers live in the <see cref="AnimalRecord"/> shared with the abstract
/// simulation (<see cref="EcosystemModel"/>): a despawned animal keeps them.
/// Added and bound by <see cref="EcosystemManager"/> (nothing to put on the
/// prefabs). <see cref="CreatureBrain"/> asks it whether to flee, hunt, eat or
/// rest; without it the brain keeps its old decorative behaviour.
/// </summary>
[DisallowMultipleComponent]
public class CreatureLife : MonoBehaviour
{
    static readonly List<CreatureLife> active = new List<CreatureLife>();
    static readonly int SleepParam = Animator.StringToHash("Sleep");
    static readonly int EatParam = Animator.StringToHash("Eat");
    static readonly int DeadParam = Animator.StringToHash("Dead");
    static readonly int HitParam = Animator.StringToHash("Hit");
    static readonly int DisplayParam = Animator.StringToHash("Display");

    /// <summary>Live animals (iterate by index).</summary>
    public static IReadOnlyList<CreatureLife> Active => active;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { active.Clear(); }

    const float ThreatCheckInterval = 0.3f;
    const float GrowthUpdateInterval = 2f;
    const float CarcassSmellRadius = 30f;
    const float HerdAlarmRadius = 20f;
    const float PackRallyRadius = 40f;

    public AnimalRecord Record { get; private set; }
    public EcosystemSpeciesProfile Profile { get; private set; }
    public CreatureSpeciesId Species => Record != null ? Record.species : CreatureSpeciesId.Unknown;
    public bool IsDead { get; private set; }
    public bool IsBound => Record != null && Profile != null;
    public float Hunger => Record != null ? Record.hunger : 0f;
    public bool IsJuvenile => IsBound && Record.ageDays < Profile.maturityDays;
    public bool IsOld => IsBound && Record.ageDays > Record.lifespanDays * Profile.oldAgeFraction;
    /// <summary>Full, reserve included (a meal ends there).</summary>
    public bool IsSated => !IsBound || Hunger <= -Profile.satietyReserve + 0.05f;
    public EcosystemTerritory Territory { get; private set; }
    public CreatureBrain Brain { get; private set; }

    /// <summary>
    /// Copy of a host's animal on a network client (lot mp_faune, <see cref="NetCreatureSync"/>): bound for the reads
    /// (species, size, alive), no life of its own (no metabolism, growth, damage); blows go to the host.
    /// </summary>
    public bool NetPuppet { get; set; }

    /// <summary>Blows taken (counter replicated to the network clients: the Hit animation, lot mp_faune).</summary>
    public byte NetHits { get; private set; }

    /// <summary>Client copy: the host's animal died (lot mp_faune).</summary>
    internal void NetSetDead() { IsDead = true; }

    /// <summary>Active phase (day for diurnal species, night for nocturnal ones).</summary>
    public bool IsActivePhase
    {
        get
        {
            if (!IsBound) return true;
            bool day = EcosystemManager.IsDaytime;
            return Profile.nocturnal ? !day : day;
        }
    }

    /// <summary>Pauses between moves: longer in the rest phase, short when hungry (looking for food).</summary>
    public float IdleDurationMultiplier
    {
        get
        {
            if (Profile.IsPredator && Hunger >= HuntThreshold) return 0.4f;
            return IsActivePhase ? 1f : Profile.restIdleMultiplier;
        }
    }

    public bool FleesFromPlayer => IsBound && Profile.fleesFromPlayer;

    /// <summary>A hamlet beast (<see cref="DomesticAnimal"/>): outside the ecosystem, never a prey, tame.</summary>
    public bool IsDomestic => IsBound && Profile.domestic;

    /// <summary>Adult of a species that stands its ground (EcosystemSpeciesProfile.defence); its young flee.</summary>
    public bool Defends => IsBound && !IsDead && Profile.defence != EcosystemDefence.None && !IsJuvenile;

    /// <summary>Health below which a wounded animal stops fighting and runs home (1 = unhurt).</summary>
    public const float BadlyHurtHealth = 0.35f;

    /// <summary>Wounded enough to give up a fight (<see cref="CreatureBrain.OnAttacked"/>: it runs instead).</summary>
    public bool IsBadlyHurt => IsBound && !IsDead && Record.health < BadlyHurtHealth;

    /// <summary>Would a blow of <paramref name="amount"/> (bite units) kill it?</summary>
    public bool WouldKill(float amount) => IsBound && !IsDead && Record.health - amount / EffectiveToughness <= 0f;

    /// <summary>The blow (bite units) that leaves it at <paramref name="health"/>; 0 if it is already below.</summary>
    public float DamageLeaving(float health) => IsBound ? Mathf.Max(0f, (Record.health - health) * EffectiveToughness) : 0f;

    /// <summary>Living animals of its territory, itself included (the rule « never the last one » reads it).</summary>
    public int LivingInTerritory
    {
        get
        {
            if (Territory == null) return IsDead ? 0 : 1;
            int n = 0;
            foreach (AnimalRecord a in Territory.members) if (a != null && !a.dead) n++;
            return n;
        }
    }

    /// <summary>Size of this individual (stable: derived from its id), around 1.</summary>
    float IndividualSize
    {
        get
        {
            uint h = (uint)Record.id * 2654435761u;
            float r = (h >> 8) / 16777216f;
            return 1f + (r * 2f - 1f) * Profile.sizeVariation;
        }
    }

    float HuntThreshold => IsActivePhase ? Profile.huntHunger : Profile.restHuntHunger;

    Animator animator;
    HashSet<int> animatorParams;
    float baseScale = 1f;
    float nextThreatCheck;
    float nextGrowthUpdate;
    bool hasThreat;
    Vector3 threatPosition;

    // ===== Binding =====

    /// <summary>Links the instance to its record (called by the manager right after spawning).</summary>
    public void Bind(AnimalRecord record, EcosystemSpeciesProfile profile, EcosystemTerritory territory, float adultScale)
    {
        Record = record;
        Profile = profile;
        Territory = territory;
        record.live = this;
        baseScale = adultScale;
        Brain = GetComponent<CreatureBrain>();
        if (Brain != null) Brain.AttachLife(this);
        animator = GetComponentInChildren<Animator>();
        CacheAnimatorParams();
        ApplyGrowth();
    }

    /// <summary>Back to the abstract simulation: keeps the record, forgets the instance.</summary>
    public void Unbind()
    {
        if (Record == null) return;
        Record.position = transform.position;
        Record.hasPosition = true;
        if (Record.live == this) Record.live = null;
    }

    void CacheAnimatorParams()
    {
        animatorParams = new HashSet<int>();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (AnimatorControllerParameter p in animator.parameters) animatorParams.Add(p.nameHash);
    }

    bool HasParam(int hash) => animatorParams != null && animatorParams.Contains(hash);

    void OnEnable() { active.Add(this); }

    void OnDisable() { active.Remove(this); }

    // ===== Vitals =====

    void Update()
    {
        if (!IsBound || IsDead || NetPuppet) return;
        float dtDays = EcosystemManager.DeltaDays;
        if (dtDays > 0f)
        {
            Record.ageDays += dtDays;
            // Grazing / foraging only when calm (not while fleeing or hunting).
            float food = IsCalm ? EcosystemManager.FoodAvailability(Territory) : 0f;
            EcosystemModel.ApplyMetabolism(Record, Profile, food, dtDays);
            if (Record.health <= 0f) { Die(EcosystemDeathCause.Starvation, CreatureSpeciesId.Unknown, null); return; }
            if (Record.ageDays >= Record.lifespanDays) { Die(EcosystemDeathCause.OldAge, CreatureSpeciesId.Unknown, null); return; }
        }

        if (Time.time >= nextGrowthUpdate)
        {
            nextGrowthUpdate = Time.time + GrowthUpdateInterval;
            ApplyGrowth();
        }

        if (animator != null && HasParam(SleepParam))
            animator.SetBool(SleepParam, Brain != null && Brain.CurrentState == CreatureBrain.State.Idle && !IsActivePhase);
    }

    bool IsCalm => Brain == null
        || Brain.CurrentState == CreatureBrain.State.Idle
        || Brain.CurrentState == CreatureBrain.State.Roam
        || Brain.CurrentState == CreatureBrain.State.ReturnHome;

    /// <summary>The young grow linearly to the adult size at maturity.</summary>
    void ApplyGrowth()
    {
        float t = Mathf.Clamp01(Record.ageDays / Profile.maturityDays);
        float s = baseScale * IndividualSize * Mathf.Lerp(Profile.juvenileScale, 1f, t);
        Vector3 proportions = Profile.bodyProportions == Vector3.zero ? Vector3.one : Profile.bodyProportions;
        Vector3 scale = proportions * s;
        if ((transform.localScale - scale).sqrMagnitude > 0.000001f) transform.localScale = scale;
    }

    public void Feed(float amount)
    {
        if (Record == null || amount <= 0f) return;
        Record.hunger = Mathf.Clamp(Record.hunger - amount, -Profile.satietyReserve, 1f);
    }

    public void SetEating(bool eating)
    {
        if (animator != null && HasParam(EatParam)) animator.SetBool(EatParam, eating);
    }

    /// <summary>Threat display (BattleIdle) while the animal stands its ground, if the animator has it.</summary>
    public void SetDisplay(bool on)
    {
        if (animator != null && HasParam(DisplayParam)) animator.SetBool(DisplayParam, on);
    }

    /// <summary>The animator has an Eat animation (otherwise the brain mimes it with Attack).</summary>
    public bool HasEatAnimation => HasParam(EatParam);

    // ===== Food =====

    /// <summary>Is <paramref name="target"/> a prey this animal wants to hunt now?</summary>
    public bool WantsToHunt(HuntTarget target)
    {
        if (!IsBound || IsDead || IsJuvenile) return false;
        var prey = target as CreatureHuntTarget;
        if (prey == null || prey.Life == null || prey.Life == this || !prey.Life.IsBound || prey.Life.IsDead) return false;
        if (Hunger < HuntThreshold) return false;
        return CanEat(prey.Life);
    }

    public bool CanEat(CreatureLife prey)
    {
        if (prey == null || !prey.IsBound || prey.Profile.invulnerable || prey.Profile.domestic) return false;
        EcosystemDietEntry e = Profile.DietEntry(prey.Species);
        if (e == null || e.weight <= 0f) return false;
        return e.adultsVulnerable || prey.IsJuvenile || prey.IsOld || prey.Record.health < 0.5f;
    }

    /// <summary>
    /// A carcass worth walking to: hungry meat eater, carcass within smell
    /// range with meat left, killed by itself or a mate (same territory), or
    /// any carcass for a scavenger.
    /// </summary>
    public bool TryFindCarcass(out Carcass found)
    {
        found = null;
        if (!IsBound || IsDead || !Profile.EatsMeat || Hunger < HuntThreshold * 0.8f) return false;
        float bestSq = CarcassSmellRadius * CarcassSmellRadius;
        IReadOnlyList<Carcass> carcasses = Carcass.Active;
        for (int i = 0; i < carcasses.Count; i++)
        {
            Carcass c = carcasses[i];
            if (c == null || c.Meat <= 0.01f) continue;
            bool allowed = Profile.scavenger || (c.KillerTerritoryId == Territory.id && c.KillerSpecies == Species);
            if (!allowed) continue;
            float d = (c.transform.position - transform.position).sqrMagnitude;
            if (d >= bestSq) continue;
            bestSq = d;
            found = c;
        }
        return found != null;
    }

    // ===== Fear =====

    /// <summary>A predator of this species (or the player, for shy species) is close: where?</summary>
    public bool TryGetThreat(out Vector3 position)
    {
        if (Time.time >= nextThreatCheck)
        {
            nextThreatCheck = Time.time + ThreatCheckInterval;
            hasThreat = FindThreat(out threatPosition);
        }
        position = threatPosition;
        return hasThreat;
    }

    bool FindThreat(out Vector3 position)
    {
        position = Vector3.zero;
        if (!IsBound || IsDead) return false;
        Vector3 me = transform.position;
        float bestSq = float.MaxValue;

        if (Profile.fleeRadius > 0f)
        {
            float radiusSq = Profile.fleeRadius * Profile.fleeRadius;
            IReadOnlyList<CreatureLife> lives = active;
            for (int i = 0; i < lives.Count; i++)
            {
                CreatureLife other = lives[i];
                if (other == this || other.IsDead || !other.IsBound || other.IsJuvenile) continue;
                if (!other.CanEat(this)) continue;
                float d = (other.transform.position - me).sqrMagnitude;
                // A resting predator far enough is watched, not fled: only a close one or a hunting one.
                bool hunting = other.Brain != null && other.Brain.IsHunting;
                if (d > radiusSq || (!hunting && d > radiusSq * 0.35f)) continue;
                if (d < bestSq) { bestSq = d; position = other.transform.position; }
            }
        }

        if (Profile.fleesFromPlayer && Profile.playerFleeRadius > 0f)
        {
            IReadOnlyList<HuntTarget> targets = HuntTarget.Active;
            for (int i = 0; i < targets.Count; i++)
            {
                HuntTarget t = targets[i];
                if (!t.IsPlayer || !t.IsHuntable) continue;
                float d = (t.Position - me).sqrMagnitude;
                float flee = Profile.playerFleeRadius * t.DetectionScale; // mode furtif : on approche plus pres
                if (d < flee * flee && d < bestSq) { bestSq = d; position = t.Position; }
            }
        }
        return bestSq < float.MaxValue;
    }

    float nextDefendCheck;
    HuntTarget defendTarget;

    /// <summary>
    /// For a defending adult: the nearest predator that eats its kind (within defendRadius, or within
    /// fleeRadius if it is hunting), or the player within defendRadius (stealth shortens it).
    /// </summary>
    public bool TryGetDefendTarget(out HuntTarget target)
    {
        if (Time.time >= nextDefendCheck)
        {
            nextDefendCheck = Time.time + ThreatCheckInterval;
            defendTarget = FindDefendTarget();
        }
        if (defendTarget != null && !defendTarget.IsHuntable) defendTarget = null;
        target = defendTarget;
        return target != null;
    }

    HuntTarget FindDefendTarget()
    {
        if (!Defends) return null;
        Vector3 me = transform.position;
        HuntTarget best = null;
        float bestSq = float.MaxValue;
        float defendSq = Profile.defendRadius * Profile.defendRadius;
        float huntedSq = Mathf.Max(Profile.defendRadius, Profile.fleeRadius);
        huntedSq *= huntedSq;
        for (int i = 0; i < active.Count; i++)
        {
            CreatureLife other = active[i];
            if (other == this || other.IsDead || !other.IsBound || other.IsJuvenile || !other.CanEat(this)) continue;
            float d = (other.transform.position - me).sqrMagnitude;
            bool hunting = other.Brain != null && other.Brain.IsHunting;
            if (d > (hunting ? huntedSq : defendSq) || d >= bestSq) continue;
            var t = other.GetComponent<CreatureHuntTarget>();
            if (t == null || !t.IsHuntable) continue;
            bestSq = d;
            best = t;
        }
        IReadOnlyList<HuntTarget> targets = HuntTarget.Active;
        for (int i = 0; i < targets.Count; i++)
        {
            HuntTarget t = targets[i];
            if (!t.IsPlayer || !t.IsHuntable) continue;
            float r = Profile.defendRadius * t.DetectionScale;
            float d = (t.Position - me).sqrMagnitude;
            if (d < r * r && d < bestSq) { bestSq = d; best = t; }
        }
        return best;
    }

    /// <summary>Herd alarm: mates of the same territory close by run away too.</summary>
    public void AlertHerd(Vector3 threat)
    {
        if (!IsBound || Profile.sociality != EcosystemSociality.Herd) return;
        for (int i = 0; i < active.Count; i++)
        {
            CreatureLife mate = active[i];
            if (mate == this || mate.IsDead || mate.Territory != Territory || mate.Brain == null) continue;
            if ((mate.transform.position - transform.position).sqrMagnitude > HerdAlarmRadius * HerdAlarmRadius) continue;
            mate.Brain.OnHerdAlarm(threat);
        }
    }

    // ===== Roaming =====

    /// <summary>
    /// Hungry predator: a roam often heads for a territory of its preys within
    /// its hunting range (live hunts happen there, where the preys live).
    /// </summary>
    public bool TryPickHuntingDestination(out Vector3 destination)
    {
        destination = Vector3.zero;
        if (!IsBound || IsDead || IsJuvenile || !Profile.IsPredator || Hunger < HuntThreshold) return false;
        if (Random.value > 0.7f) return false;
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || m.Model == null) return false;

        EcosystemTerritory best = null;
        float bestScore = 0f;
        float rangeSq = Profile.huntRange * Profile.huntRange;
        foreach (EcosystemTerritory t in m.Model.Territories)
        {
            EcosystemDietEntry diet = Profile.DietEntry(t.species);
            if (diet == null || t.members.Count == 0) continue;
            EcosystemSpeciesProfile preyProfile = m.Model.Config.Profile(t.species);
            if (preyProfile == null || preyProfile.invulnerable) continue;
            Vector3 d = t.center - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > rangeSq) continue;
            // Preference x abundance / distance, with some randomness.
            float score = diet.weight * t.members.Count / (10f + d.magnitude) * Random.Range(0.5f, 1.5f);
            if (score > bestScore) { bestScore = score; best = t; }
        }
        if (best == null) return false;
        Vector2 jitter = Random.insideUnitCircle * best.radius * 0.6f;
        destination = best.center + new Vector3(jitter.x, 0f, jitter.y);
        return true;
    }

    /// <summary>Max chase distance from home: predators range over their hunting grounds.</summary>
    public float LeashRadius => IsBound && Profile.IsPredator ? Profile.huntRange * 0.5f : 0f;

    /// <summary>Sometimes a roam goes to drink at the territory's water point.</summary>
    public bool TryPickDrinkDestination(out Vector3 destination)
    {
        destination = Vector3.zero;
        if (!IsBound || Territory == null || !Territory.hasWater) return false;
        if (Random.value >= Profile.drinkChance) return false;
        Vector2 jitter = Random.insideUnitCircle * 3f;
        destination = Territory.waterPoint + new Vector3(jitter.x, 0f, jitter.y);
        return true;
    }

    // ===== Damage / death =====

    /// <summary>Bitten by <paramref name="biter"/>: true if the bite killed it (a case of <see cref="TakeDamage"/>).</summary>
    public bool TakeBite(CreatureBrain biter)
    {
        CreatureLife killer = biter != null ? biter.Life : null;
        Vector3 from = biter != null ? biter.transform.position : transform.position;
        var hit = new DamageInfo(killer != null && killer.IsBound ? killer.Profile.biteDamage : 1f, DamageSourceKind.Creature,
                                 biter != null ? biter.GetComponent<HuntTarget>() : null, transform.position, from);
        return ApplyDamage(hit, killer);
    }

    /// <summary>
    /// A blow (SPEC_survie §1.4): health -= amount / toughness (young animals are frailer).
    /// True if it killed. A human blow kills with the cause Hunted (carcass marked
    /// <see cref="Carcass.KilledByHuman"/>) and a survivor reacts (<see cref="CreatureBrain.OnAttacked"/>):
    /// herbivores flee, predators charge. Brachiosaurs take no human damage at all.
    /// </summary>
    public bool TakeDamage(DamageInfo hit)
    {
        var biter = hit.attacker as CreatureHuntTarget;
        return ApplyDamage(hit, biter != null ? biter.Life : null);
    }

    /// <summary>An animal killed by a human blow (player or NPC hunter): the victim and the blow (HamletThreats).</summary>
    public static event System.Action<CreatureLife, DamageInfo> KilledByHuman;

    /// <summary>An animal wounded by a human blow and still alive (the hamlet beasts: <see cref="DomesticAnimal"/>).</summary>
    public static event System.Action<CreatureLife, DamageInfo> HurtByHuman;

    bool ApplyDamage(DamageInfo hit, CreatureLife killer)
    {
        if (!IsBound || IsDead || hit.amount <= 0f || NetPuppet) return false;
        if (Profile.invulnerable || (hit.ByHuman && WeaponCatalog.IsHumanProof(Species))) return false;

        Record.health -= hit.amount / EffectiveToughness;
        if (Record.health <= 0f)
        {
            if (hit.ByHuman)
            {
                // A pack mate killed under their eyes: the others turn on the killer (before the raid hears of it).
                RallyPack(hit.attacker, hit.origin);
                Die(EcosystemDeathCause.Hunted, CreatureSpeciesId.Unknown, null, true);
                KilledByHuman?.Invoke(this, hit);
            }
            else Die(EcosystemDeathCause.Predation, killer != null ? killer.Species : CreatureSpeciesId.Unknown, killer);
            return true;
        }
        if (animator != null && HasParam(HitParam)) animator.SetTrigger(HitParam);
        NetHits++;
        if (hit.ByHuman) HurtByHuman?.Invoke(this, hit);
        if (Brain != null)
        {
            if (hit.ByHuman) Brain.OnAttacked(hit.attacker, hit.origin);
            else Brain.OnHerdAlarm(hit.origin);
        }
        return false;
    }

    /// <summary>Toughness of this individual: the young are frailer.</summary>
    float EffectiveToughness =>
        Mathf.Max(0.1f, Profile.toughness * Mathf.Lerp(Profile.juvenileScale, 1f, Mathf.Clamp01(Record.ageDays / Profile.maturityDays)));

    /// <summary>
    /// A loud bang (rifle shot) at <paramref name="position"/>: every live herbivore within
    /// <paramref name="radius"/> runs away from it. Predators are not scared by noise.
    /// </summary>
    public static void Startle(Vector3 position, float radius)
    {
        float sq = radius * radius;
        for (int i = 0; i < active.Count; i++)
        {
            CreatureLife l = active[i];
            if (l == null || l.IsDead || !l.IsBound || l.Brain == null || l.Profile.IsPredator) continue;
            if ((l.transform.position - position).sqrMagnitude > sq) continue;
            l.Brain.OnHerdAlarm(position);
        }
    }

    /// <summary>Pack animals (raptors): mates of the same territory nearby join the fight against <paramref name="attacker"/>.</summary>
    public void RallyPack(HuntTarget attacker, Vector3 origin)
    {
        if (!IsBound || Profile.sociality != EcosystemSociality.Pack || attacker == null) return;
        for (int i = 0; i < active.Count; i++)
        {
            CreatureLife mate = active[i];
            if (mate == this || mate.IsDead || mate.Territory != Territory || mate.Brain == null || mate.IsJuvenile || mate.IsBadlyHurt) continue;
            if ((mate.transform.position - transform.position).sqrMagnitude > PackRallyRadius * PackRallyRadius) continue;
            mate.Brain.Retaliate(attacker, origin);
        }
    }

    /// <summary>Death: the instance becomes a carcass (eaten, then removed).</summary>
    public void Die(EcosystemDeathCause cause, CreatureSpeciesId killerSpecies, CreatureLife killer, bool killedByHuman = false)
    {
        if (IsDead) return;
        IsDead = true;
        Record.health = 0f;
        Record.position = transform.position;
        Record.hasPosition = true;

        if (Brain != null) Brain.enabled = false;
        var locomotion = GetComponent<CreatureLocomotion>();
        if (locomotion != null) { locomotion.Stop(); locomotion.enabled = false; }
        var perception = GetComponent<CreaturePerception>();
        if (perception != null) perception.enabled = false;
        var voice = GetComponent<CreatureVoice>();
        if (voice != null) voice.AmbientEnabled = false;
        var target = GetComponent<CreatureHuntTarget>();
        if (target != null) target.enabled = false;
        foreach (Collider c in GetComponents<Collider>()) c.enabled = false;

        if (animator != null && HasParam(DeadParam))
        {
            if (HasParam(SleepParam)) animator.SetBool(SleepParam, false);
            if (HasParam(EatParam)) animator.SetBool(EatParam, false);
            if (HasParam(DisplayParam)) animator.SetBool(DisplayParam, false);
            animator.SetTrigger(DeadParam);
            StartCoroutine(SettleOnGround(DeathClipLength()));
        }
        else
        {
            StartCoroutine(FallOver());
            StartCoroutine(SettleOnGround(FallOverSeconds));
        }

        var carcass = gameObject.AddComponent<Carcass>();
        carcass.Init(Species, Profile.meat * Mathf.Lerp(Profile.juvenileScale, 1f, Mathf.Clamp01(Record.ageDays / Profile.maturityDays)),
                     Profile.carcassDays, killerSpecies, killer != null && killer.Territory != null ? killer.Territory.id : -1);
        carcass.SetOrigin(Profile.meat, killedByHuman);

        // A hamlet beast has no record in the ecosystem model.
        if (!Profile.domestic) EcosystemManager.NotifyLiveDeath(this, cause, killerSpecies);
    }

    /// <summary>No death animation (dinosaurs): the body rolls on its side and the pose freezes.</summary>
    IEnumerator FallOver()
    {
        Quaternion start = transform.rotation;
        Quaternion end = Quaternion.AngleAxis(Random.value < 0.5f ? 85f : -85f, transform.forward) * start;
        float duration = FallOverSeconds;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float k = t / duration;
            transform.rotation = Quaternion.Slerp(start, end, k * k);
            yield return null;
        }
        transform.rotation = end;
        if (animator != null) animator.speed = 0f;
    }

    // ===== Body on the ground after death =====

    const float FallOverSeconds = 0.8f;
    /// <summary>Death clip length when the controller has none named Die / Dead / Death.</summary>
    const float DefaultDeathSeconds = 2.5f;
    /// <summary>How deep the lowest point of the body ends in the ground (m): resting, not hovering.</summary>
    const float SettleSink = 0.03f;
    const float SettleBakeInterval = 0.1f;
    /// <summary>At most this many vertices are tested per bake (every n-th one).</summary>
    const int SettleSampleCount = 600;

    /// <summary>Length of the death clip of the controller (Die, Dead or Death), else <see cref="DefaultDeathSeconds"/>.</summary>
    float DeathClipLength()
    {
        if (animator == null || animator.runtimeAnimatorController == null) return DefaultDeathSeconds;
        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
        {
            if (clip == null) continue;
            string n = clip.name;
            if (n.IndexOf("Die", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Dead", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Death", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return clip.length;
        }
        return DefaultDeathSeconds;
    }

    /// <summary>
    /// The death clips of the dinosaurs do not end on the ground: the raptor's body lies on its
    /// side ~0.8 m above its feet's level (it « flies »), the T-rex's sinks below. While the clip
    /// (or the fall) plays and a moment after, the root follows the lowest point of the skinned body
    /// down (or up) onto the ground under it: terrain height of the tile under each tested vertex,
    /// or the floor / rock below the lowest one.
    /// </summary>
    IEnumerator SettleOnGround(float animationSeconds)
    {
        SkinnedMeshRenderer[] skins = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (skins.Length == 0) yield break;
        // Off screen the bones would not move (CullUpdateTransforms): the bake must see the pose.
        AnimatorCullingMode culling = animator != null ? animator.cullingMode : AnimatorCullingMode.AlwaysAnimate;
        if (animator != null) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        var baked = new Mesh();
        var vertices = new List<Vector3>();
        Terrain[] terrains = Terrain.activeTerrains;
        float end = Time.time + animationSeconds + 0.4f;
        float nextBake = 0f;
        float pending = 0f;   // vertical correction still to apply (m, + = lower the body)
        bool measured = false;
        while (this != null && Time.time < end + 2f)
        {
            bool lastLook = Time.time >= end;
            if (Time.time >= nextBake)
            {
                nextBake = Time.time + SettleBakeInterval;
                if (TryMeasureGap(skins, baked, vertices, terrains, out float gap))
                {
                    pending = gap + SettleSink;
                    measured = true;
                }
                if (lastLook && measured && Mathf.Abs(pending) < 0.01f) break;
            }
            // Quick but not a jump: the body drops with the clip.
            float step = Mathf.Max(1.5f, Mathf.Abs(pending) * 5f) * Time.deltaTime;
            float move = Mathf.Clamp(pending, -step, step);
            if (Mathf.Abs(move) > 0.0001f)
            {
                transform.position -= Vector3.up * move;
                pending -= move;
            }
            yield return null;
        }
        Destroy(baked);
        if (animator != null) animator.cullingMode = culling;
    }

    /// <summary>
    /// Height of the lowest point of the body above the ground under it (m; negative: sunk in).
    /// False if no vertex lies over the ground (no terrain, nothing below).
    /// </summary>
    bool TryMeasureGap(SkinnedMeshRenderer[] skins, Mesh baked, List<Vector3> vertices, Terrain[] terrains, out float gap)
    {
        gap = float.MaxValue;
        Vector3 lowest = Vector3.zero;
        float lowestGround = 0f;
        foreach (SkinnedMeshRenderer skin in skins)
        {
            if (skin == null || !skin.enabled || skin.sharedMesh == null) continue;
            // useScale: the baked vertices carry the renderer's scale, only its position and rotation remain.
            skin.BakeMesh(baked, true);
            baked.GetVertices(vertices);
            Transform t = skin.transform;
            int stride = Mathf.Max(1, vertices.Count / SettleSampleCount);
            for (int i = 0; i < vertices.Count; i += stride)
            {
                Vector3 w = t.position + t.rotation * vertices[i];
                if (!TryTerrainHeight(terrains, w, out float ground)) continue;
                float g = w.y - ground;
                if (g < gap) { gap = g; lowest = w; lowestGround = ground; }
            }
        }
        if (gap == float.MaxValue) return false;

        // A floor, a rock or a deck above the terrain under the lowest point.
        float floor = lowestGround;
        RaycastHit[] hits = Physics.RaycastAll(lowest + Vector3.up * 1.5f, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit hit in hits)
        {
            Collider c = hit.collider;
            if (c == null || c is TerrainCollider || c is CharacterController || c.transform.IsChildOf(transform)) continue;
            if (c.attachedRigidbody != null) continue;               // arrows, NPCs, loose props
            if (c.GetComponentInParent<CreatureLife>() != null) continue;
            if (c.bounds.size.x < 0.5f && c.bounds.size.z < 0.5f) continue;   // stakes, small debris
            if (hit.point.y > floor && hit.point.y <= lowest.y + 1.5f) floor = hit.point.y;
        }
        gap = lowest.y - floor;
        return true;
    }

    /// <summary>Terrain height under <paramref name="p"/>: the tile that contains it, not just the active one.</summary>
    static bool TryTerrainHeight(Terrain[] terrains, Vector3 p, out float height)
    {
        height = 0f;
        foreach (Terrain terrain in terrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            Vector3 o = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            if (p.x < o.x || p.z < o.z || p.x > o.x + size.x || p.z > o.z + size.z) continue;
            height = terrain.SampleHeight(p) + o.y;
            return true;
        }
        return false;
    }
}
