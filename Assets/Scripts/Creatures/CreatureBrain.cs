using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cerveau d'une creature (dinosaures...) : machine a etats qui decide quoi
/// faire, et delegue le reste :
///   - <see cref="CreatureLocomotion"/> : deplacement, rotation, sol, Animator ;
///   - <see cref="CreaturePerception"/> : cone de vision + ligne de vue, choix de la proie ;
///   - <see cref="CreatureVoice"/>      : cris, morsure, gueule animee ;
///   - <see cref="HuntTarget"/>         : la proie (joueur ou PNJ) et l'effet d'une morsure.
///
/// Etats : Idle / Roam (errance autour du point d'apparition), Alert (fixe la
/// proie), Chase (la poursuit), Search (va a sa derniere position connue et
/// renifle), Attack (morsure), ReturnHome (abandon, retour a la maison).
///
/// Proies : une creature chasseuse (<see cref="huntsPlayer"/>) chasse le joueur
/// ET les PNJ qu'elle voit (le joueur passe avant). Un PNJ n'est que
/// poursuivi : la morsure est jouee (animation + son) sans effet, puis la
/// creature abandonne et l'ignore un moment (<see cref="npcChaseCooldown"/>).
/// Le joueur, lui, est traque (recherche s'il se cache) et renvoye au depart
/// s'il est mordu.
///
/// <see cref="huntsPlayer"/> decoche = creature purement decorative : elle
/// remarque le joueur, le fixe, crie, sans jamais le poursuivre ; elle ignore
/// les PNJ.
///
/// Les creatures actives s'inscrivent dans <see cref="Active"/> : les PNJ y
/// cherchent les chasseuses a fuir (<see cref="NPCThreatResponse"/>).
///
/// Ecosysteme (avec <see cref="CreatureLife"/>, ajoute par
/// <see cref="EcosystemManager"/>) : la creature fuit ses predateurs (Flee, la
/// harde suit), chasse les proies de son regime quand elle a faim (une
/// morsure peut tuer : <see cref="CreatureHuntTarget"/>), mange la carcasse
/// (Eat, rejointe par la meute et les charognards), se repose plus longtemps
/// hors de sa phase active (jour / nuit) et va parfois boire.
///
/// Deplacements motives (<see cref="CreatureTrips"/>) : chaque trajet a une
/// raison (boire, brouter ailleurs, chasser, suivre / rejoindre la harde,
/// patrouiller, revenir apres une fuite, s'abriter la nuit) et une pause
/// adaptee a l'arrivee. Sans ecosysteme : errance aleatoire comme avant.
/// </summary>
[DefaultExecutionOrder(-50)] // decide avant que la locomotion n'applique
[RequireComponent(typeof(CreatureLocomotion), typeof(CreaturePerception), typeof(CreatureVoice))]
public partial class CreatureBrain : MonoBehaviour
{
    public enum State { Idle, Roam, Alert, Chase, Search, Attack, ReturnHome, Flee, Eat, Defend, Raid }

    static readonly List<CreatureBrain> active = new List<CreatureBrain>();

    /// <summary>Creatures actives (parcourir par index : pas d'allocation).</summary>
    public static IReadOnlyList<CreatureBrain> Active => active;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { active.Clear(); }

    [Header("Errance")]
    [Tooltip("Rayon (m) autour du point d'apparition dans lequel la creature se promene.")]
    [SerializeField] float roamRadius = 15f;
    [Tooltip("Probabilite qu'un deplacement se fasse en courant.")]
    [Range(0f, 1f)] [SerializeField] float runChance = 0.35f;
    [Tooltip("Duree d'une pause entre deux deplacements (min, max) en secondes.")]
    [SerializeField] Vector2 idleDuration = new Vector2(3f, 8f);

    [Header("Reaction au joueur (creature non chasseuse, ou en recuperation)")]
    [Tooltip("Distance (m) a laquelle la creature remarque le joueur (s'il est dans son champ de vision).")]
    [SerializeField] float alertRadius = 9f;
    [Tooltip("Delai (s) avant de pouvoir reagir de nouveau au joueur.")]
    [SerializeField] float alertCooldown = 12f;
    [Tooltip("Probabilite d'un claquement de machoire (animation Attack) quand le joueur approche.")]
    [Range(0f, 1f)] [SerializeField] float snapChance = 0.4f;
    [Tooltip("Probabilite d'un cri quand le joueur approche (sinon la creature le fixe en silence).")]
    [Range(0f, 1f)] [SerializeField] float alertSoundChance = 0.6f;
    [Tooltip("Duree (s) pendant laquelle la creature fixe le joueur avant de reprendre sa promenade.")]
    [SerializeField] float alertDuration = 4f;

    [Header("Chasse")]
    [Tooltip("Chasse le joueur et poursuit les PNJ qu'elle voit. Decoche : creature purement decorative.")]
    [SerializeField] bool huntsPlayer;
    [Tooltip("Temps (s) pendant lequel la creature fixe sa proie en rugissant avant de charger : laisse le temps de reagir.")]
    [SerializeField] float reactionTime = 0.8f;
    [Tooltip("Vitesse de poursuite, en vitesse de clip a l'echelle 1 (Walk 1.1 / Run 3.94) ; multipliee par l'echelle.")]
    [SerializeField] float chaseSpeed = 3.9f;
    [Tooltip("Multiplicateur de la vitesse de rotation pendant la chasse.")]
    [SerializeField] float chaseTurnMultiplier = 2f;
    [Tooltip("Duree max (s) d'une poursuite du joueur avant que la creature se lasse.")]
    [SerializeField] float maxChaseDuration = 15f;
    [Tooltip("Distance max (m) au point d'apparition : au-dela, la creature abandonne et rentre.")]
    [SerializeField] float leashRadius = 45f;
    [Tooltip("Temps (s) apres un abandon ou une morsure pendant lequel la creature ne rechasse pas.")]
    [SerializeField] float huntCooldown = 10f;

    [Header("Chasse aux PNJ (poursuite seulement, morsure sans effet)")]
    [Tooltip("Duree max (s) de la poursuite d'un PNJ.")]
    [SerializeField] float npcChaseDuration = 8f;
    [Tooltip("Temps (s) pendant lequel un PNJ deja poursuivi est ignore par cette creature.")]
    [SerializeField] float npcChaseCooldown = 30f;

    [Header("Recherche (joueur cache)")]
    [Tooltip("Vitesse (clip, echelle 1) pour rejoindre la derniere position connue.")]
    [SerializeField] float searchSpeed = 2.5f;
    [Tooltip("Temps max (s) pour atteindre la derniere position connue.")]
    [SerializeField] float searchMoveTimeout = 8f;
    [Tooltip("Duree (s) a regarder autour / renifler avant d'abandonner.")]
    [SerializeField] float searchDuration = 6f;
    [Tooltip("Intervalle (s) entre deux changements de direction du regard (min, max).")]
    [SerializeField] Vector2 lookAroundInterval = new Vector2(1f, 2f);

    [Header("Morsure")]
    [Tooltip("Portee de la morsure (m a l'echelle 1) devant et sur les cotes de la tete.")]
    [SerializeField] float biteReach = 1f;
    [Tooltip("Moment de la morsure dans le clip Attack (0-1).")]
    [Range(0f, 1f)] [SerializeField] float biteMoment = 0.42f;
    [Tooltip("Tremblement de camera (0-1) au claquement de machoire.")]
    [Range(0f, 1f)] [SerializeField] float biteShakeStrength = 0.5f;

    [Header("Ecosysteme (avec CreatureLife)")]
    [Tooltip("Vitesse de fuite (clip, echelle 1). 0 = vitesse de course de la locomotion.")]
    [SerializeField] float fleeSpeed = 0f;
    [Tooltip("Distance (m) parcourue a chaque elan de fuite.")]
    [SerializeField] float fleeDistance = 25f;
    [Tooltip("Duree (s) de la fuite une fois la menace hors de vue.")]
    [SerializeField] float fleeDuration = 5f;
    [Tooltip("Duree max (s) d'un repas sur une carcasse.")]
    [SerializeField] float maxEatDuration = 45f;
    [Tooltip("Sans animation Eat : intervalle (s) entre deux coups de machoire sur la carcasse (min, max).")]
    [SerializeField] Vector2 tearInterval = new Vector2(1.2f, 2.5f);

    CreatureLocomotion locomotion;
    CreaturePerception perception;
    CreatureVoice voice;
    CreatureLife life;

    // Ecosysteme
    Carcass meal;
    bool eatingStarted;
    float nextTearTime;
    Vector3 fleeFrom;
    float nextFleeRepath;
    Vector3 preFleePosition;
    float nextWaterCheck;

    // Deplacements motives (plain class : recree a la demande apres un rechargement a chaud)
    CreatureTrips trips;
    CreatureTrips.Plan trip;
    bool headDown;

    State state;
    Vector3 home;
    Vector3 destination;
    float stateTimer;
    float roamSpeed;
    float nextAlertAllowedTime;
    float nextHuntAllowedTime;
    bool alertIsHunt;
    float chaseStartTime;

    /// <summary>Proie verrouillee (Alert de chasse, Chase, Search, Attack). Null sinon.</summary>
    HuntTarget prey;

    // Recherche
    bool searchLooking;
    float nextLookTime;
    Vector3 lookPoint;

    // Attaque
    bool biteResolved;
    bool caughtPrey;

    public State CurrentState => state;
    /// <summary>Raison du trajet en cours ou du dernier trajet (debug, carnet).</summary>
    public TripMotive CurrentMotive => trip.Motive;

    CreatureTrips Trips => trips ?? (trips = new CreatureTrips());
    /// <summary>Bound to the ecosystem (a hamlet beast is bound but lives outside it: plain wander, CreatureBrain.Domestic.cs).</summary>
    bool HasEcosystemLife => life != null && life.IsBound && !life.IsDomestic;
    public bool HuntsPlayer => huntsPlayer;
    /// <summary>Etat vital (ecosysteme). Null : creature decorative de l'ancien systeme.</summary>
    public CreatureLife Life => life;
    /// <summary>Alerte de chasse, poursuite ou morsure en cours (quelle que soit la proie).</summary>
    public bool IsHunting => state == State.Chase || state == State.Attack || (state == State.Alert && alertIsHunt);
    /// <summary>Chasseuse active : les PNJ doivent la fuir.</summary>
    public bool IsThreat => huntsPlayer && isActiveAndEnabled;
    public HuntTarget Prey => prey;
    /// <summary>Position des yeux (os de la tete) : cible des lignes de vue des PNJ.</summary>
    public Vector3 EyePosition => perception != null ? perception.EyePosition : transform.position;

    float BodyScale => locomotion.BodyScale;

    /// <summary>La creature fond-elle sur <paramref name="target"/> (alerte de chasse, poursuite, morsure) ?</summary>
    public bool IsPursuing(HuntTarget target)
    {
        if (target == null || prey != target) return false;
        return state == State.Chase || state == State.Attack || (state == State.Alert && alertIsHunt);
    }

    void Awake()
    {
        locomotion = GetComponent<CreatureLocomotion>();
        perception = GetComponent<CreaturePerception>();
        voice = GetComponent<CreatureVoice>();
        life = GetComponent<CreatureLife>();
        home = transform.position;
        perception.TargetFilter = IsInteresting;
    }

    // ===== Ecosysteme : API =====

    /// <summary>Lie l'etat vital (appele par <see cref="CreatureLife.Bind"/>).</summary>
    public void AttachLife(CreatureLife creatureLife) { life = creatureLife; }

    /// <summary>
    /// Nouveau territoire : centre et rayon d'errance. La laisse (distance max
    /// de poursuite) suit, au moins <paramref name="minLeash"/> (terrain de chasse).
    /// </summary>
    public void SetHome(Vector3 newHome, float newRoamRadius, float minLeash = 0f)
    {
        home = newHome;
        roamRadius = newRoamRadius;
        leashRadius = Mathf.Max(leashRadius, newRoamRadius * 2.5f, minLeash);
        Trips.Reset();
    }

    /// <summary>Un congenere de la harde fuit, ou la creature est mordue : elle fuit aussi.</summary>
    public void OnHerdAlarm(Vector3 threat)
    {
        if (!isActiveAndEnabled) return;
        // Raiding a hamlet (CreatureBrain.Raid.cs): the pack runs instead.
        if (state == State.Raid) { ScareRaid(threat); return; }
        // Big herbivores: the adults face the danger with the herd (CreatureBrain.Defend.cs).
        if (Defends) { if (state != State.Defend) EnterDefend(null, threat, false); return; }
        if (state == State.Flee) return;
        if (life == null || !life.IsBound || life.Profile.fleeRadius <= 0f) return;
        EnterFlee(threat, false);
    }

    // ===== Blessure par une arme (SPEC_survie §1.4) =====

    /// <summary>Duree (s) pendant laquelle un animal blesse sait ou est son agresseur, et a quelle distance.</summary>
    const float ProvokeSeconds = 12f;
    const float ProvokeRange = 90f;

    /// <summary>Predateur adulte : charge celui qui l'a blesse au lieu de fuir.</summary>
    bool Retaliates => life != null && life.IsBound && life.Profile.IsPredator && !life.IsJuvenile;

    /// <summary>
    /// A fight lasts this long after the last blow taken (s). Meanwhile the chase is not held by the
    /// leash around its home (a raider is far from it), only by <see cref="RetaliateLeash"/> around
    /// where the fight began, and a bite does not end it.
    /// </summary>
    const float RetaliateSeconds = 20f;
    const float RetaliateLeash = 60f;
    /// <summary>A badly wounded animal leaves the fight and does not hunt for this long (s).</summary>
    const float WoundedHuntPause = 90f;

    HuntTarget retaliateTarget;
    float retaliateUntil;
    Vector3 retaliateAnchor;
    bool woundedRetreat;

    /// <summary>Fighting back against its current prey (hit by it, or called by the pack).</summary>
    bool IsRetaliating => prey != null && prey == retaliateTarget && Time.time < retaliateUntil;

    /// <summary>
    /// Blessee par un humain (tir, fleche, lame) sans en mourir : l'herbivore fuit et alerte
    /// sa harde ; le raptor, l'ours et le T-rex chargent l'agresseur (toute la meute pour les raptors),
    /// sauf s'ils sont trop blesses : ils rentrent alors chez eux en courant.
    /// </summary>
    public void OnAttacked(HuntTarget attacker, Vector3 origin)
    {
        if (!isActiveAndEnabled || life == null || !life.IsBound || life.IsDead) return;
        // Hit while raiding a hamlet (CreatureBrain.Raid.cs): fights back, or runs if badly hurt.
        if (state == State.Raid) { OnRaidAttacked(attacker, origin); return; }
        if (Retaliates && attacker != null && attacker.IsHuntable)
        {
            if (life.IsBadlyHurt) { RetreatWounded(origin); return; }
            Retaliate(attacker, origin);
            life.RallyPack(attacker, origin);
            return;
        }
        if (Defends) { EnterDefend(attacker != null && attacker.IsHuntable ? attacker : null, origin, true); return; }
        EnterFlee(origin, true);
    }

    /// <summary>Charge <paramref name="attacker"/> (blessee, ou appelee par la meute).</summary>
    public void Retaliate(HuntTarget attacker, Vector3 origin)
    {
        if (!isActiveAndEnabled || attacker == null || life == null || life.IsDead || life.IsBadlyHurt) return;
        // A raider called by its pack leaves the raid (the hit one already left it).
        if (state == State.Raid) LeaveRaid();
        if (!IsRetaliating) retaliateAnchor = transform.position;
        retaliateTarget = attacker;
        retaliateUntil = Time.time + RetaliateSeconds;
        woundedRetreat = false;
        perception.Provoke(attacker, ProvokeSeconds, ProvokeRange);
        nextHuntAllowedTime = 0f;
        chaseStartTime = Time.time; // la poursuite repart de zero : elle ne se lasse pas de son tireur
        if (prey == attacker && (state == State.Chase || state == State.Attack || (state == State.Alert && alertIsHunt))) return;
        StopMeal();
        EnterAlert(true, attacker);
    }

    /// <summary>Too badly hurt to fight: runs from the blow, then goes home, and leaves the hunting for a while.</summary>
    void RetreatWounded(Vector3 origin)
    {
        retaliateUntil = 0f;
        retaliateTarget = null;
        nextHuntAllowedTime = Time.time + WoundedHuntPause;
        woundedRetreat = true;
        EnterFlee(origin, false);
    }

    /// <summary>Out of its range: around its home, or around where the fight began when it fights back.</summary>
    bool BeyondLeash()
    {
        if (!IsRetaliating) return DistanceFromHome() > leashRadius;
        Vector3 d = transform.position - retaliateAnchor;
        d.y = 0f;
        return d.magnitude > RetaliateLeash;
    }

    /// <summary>
    /// Cibles qui interessent la perception : le joueur toujours (chasse ou
    /// curiosite), les PNJ si chasseuse, les animaux de son regime si affamee.
    /// </summary>
    bool IsInteresting(HuntTarget target)
    {
        if (target.IsFood) return life != null && life.WantsToHunt(target);
        if (target.IsPlayer) return true;
        return huntsPlayer;
    }

    void OnEnable() { active.Add(this); }

    void OnDisable() { active.Remove(this); }

    void Start()
    {
        // Sent on a raid before its first frame (CreatureBrain.Raid.cs): keep the order.
        if (state == State.Raid) return;
        // Decalage aleatoire : plusieurs creatures ne bougent pas en rythme.
        EnterIdle(Random.Range(0f, idleDuration.y));
    }

    void Update()
    {
        if (Time.deltaTime <= 0f) return;
        if (TimeSkipDirector.IsLapsing) return; // time-lapse: no decision, no hunt (locomotion frozen too)
        if (UpdateLed()) return;                // hamlet beast following its keeper (CreatureBrain.Domestic.cs)

        switch (state)
        {
            case State.Idle:       UpdateIdle();       break;
            case State.Roam:       UpdateRoam();       break;
            case State.Alert:      UpdateAlert();      break;
            case State.Chase:      UpdateChase();      break;
            case State.Search:     UpdateSearch();     break;
            case State.Attack:     UpdateAttack();     break;
            case State.ReturnHome: UpdateReturnHome(); break;
            case State.Flee:       UpdateFlee();       break;
            case State.Eat:        UpdateEat();        break;
            case State.Defend:     UpdateDefend();     break;
            case State.Raid:       UpdateRaid();       break;
        }
        voice.AmbientEnabled = state == State.Idle || state == State.Roam || state == State.ReturnHome;
    }

    void SetState(State next, string reason = null)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature) && next != state)
            Debug.Log($"[Creature] {name} : {state} -> {next}" + (reason != null ? $" ({reason})" : ""));
        if (state == State.Defend && next != State.Defend && life != null) life.SetDisplay(false);
        state = next;
        locomotion.ResetStuck();
        if (next != State.Idle) SetHeadDown(false);
        // La proie poursuivie n'est pas un obstacle a contourner.
        bool closingIn = (next == State.Chase || next == State.Attack) && prey != null;
        locomotion.IgnoredObstacle = closingIn ? prey.transform : null;
    }

    // ===== Calme : Idle / Roam / ReturnHome =====

    void EnterIdle(float duration, bool lowerHead = false)
    {
        prey = null;
        SetState(State.Idle);
        // Hors de sa phase active (jour / nuit), la creature se repose plus longtemps.
        stateTimer = duration * (HasEcosystemLife ? life.IdleDurationMultiplier : 1f) * WeatherSystem.FaunaIdleMultiplier; // rain, storm: they move less (SPEC_meteo §4.5)
        locomotion.Stop();
        // Broute / boit : tete baissee pendant la pause (si l'espece a une animation Eat).
        SetHeadDown(lowerHead);
    }

    void SetHeadDown(bool down)
    {
        if (life == null) { headDown = false; return; }
        if (down && !life.HasEatAnimation) down = false;
        if (down == headDown) return;
        headDown = down;
        life.SetEating(down);
    }

    void UpdateIdle()
    {
        if (TryNoticePrey()) return;
        if (TryLeaveWater()) return;
        locomotion.Stop();
        stateTimer -= Time.deltaTime;
        if (stateTimer <= 0f) EnterRoam();
    }

    void EnterRoam()
    {
        if (!HasEcosystemLife) { EnterWander(); return; }

        trip = Trips.Next(life, transform.position, home, roamRadius, idleDuration);
        if (trip.StayPut)
        {
            EnterIdle(trip.Idle);
            return;
        }
        destination = trip.Destination;
        // Au repos (hors phase active), jamais de course.
        roamSpeed = trip.Run && life.IsActivePhase ? locomotion.RunSpeed : locomotion.WalkSpeed;
        // Garde-fou : jamais plus que le double du temps de trajet theorique.
        float travel = Vector3.Distance(transform.position, destination) / (roamSpeed * BodyScale);
        stateTimer = travel * 2f + 3f;
        SetState(State.Roam, trip.Motive.ToString());
    }

    /// <summary>Creature hors ecosysteme : promenade aleatoire autour de la maison.</summary>
    void EnterWander()
    {
        trip = default(CreatureTrips.Plan);
        trip.Idle = Random.Range(idleDuration.x, idleDuration.y);
        Vector2 offset = Random.insideUnitCircle * roamRadius;
        destination = home + new Vector3(offset.x, 0f, offset.y);
        Vector3 drink, hunt;
        bool rested = life == null || !life.IsBound || life.IsActivePhase;
        roamSpeed = rested && !IsDomestic && Random.value < runChance ? locomotion.RunSpeed : locomotion.WalkSpeed;
        if (life != null && life.TryPickHuntingDestination(out hunt))
        {
            // Affamee : part a pas de loup vers un terrain de chasse (garenne, harde...).
            destination = hunt;
            roamSpeed = locomotion.WalkSpeed;
        }
        else if (life != null && life.TryPickDrinkDestination(out drink))
        {
            destination = drink;
        }
        // Garde-fou : jamais plus que le double du temps de trajet theorique.
        float travel = Vector3.Distance(transform.position, destination) / (roamSpeed * BodyScale);
        stateTimer = travel * 2f + 3f;
        SetState(State.Roam);
    }

    void UpdateRoam()
    {
        if (TryNoticePrey()) return;
        if (TryLeaveWater()) return;
        stateTimer -= Time.deltaTime;
        bool arrived = locomotion.MoveTo(destination, roamSpeed, 0.8f * BodyScale);
        if (arrived)
            EnterIdle(trip.Idle, trip.HeadDown);
        else if (locomotion.IsStuck || stateTimer <= 0f)
            EnterIdle(Random.Range(idleDuration.x, idleDuration.y));
    }

    void EnterReturnHome(string reason)
    {
        prey = null;
        SetState(State.ReturnHome, reason);
        perception.Forget();
    }

    void UpdateReturnHome()
    {
        if (TryNoticePrey()) return;
        bool arrived = locomotion.MoveTo(home, locomotion.WalkSpeed, Mathf.Max(roamRadius * 0.3f, BodyScale));
        if (arrived || locomotion.IsStuck)
            EnterIdle(Random.Range(idleDuration.x, idleDuration.y));
    }

    /// <summary>
    /// Une cible est en vue : chasse (si chasseuse et reposee) ou, pour le
    /// joueur seulement, simple alerte de curiosite.
    /// </summary>
    bool TryNoticePrey()
    {
        // Ecosysteme : la fuite passe avant tout (predateur, ou joueur pour les especes craintives).
        Vector3 threat;
        if (Defends)
        {
            if (TryDefend()) return true;
        }
        else if (life != null && life.TryGetThreat(out threat))
        {
            EnterFlee(threat, true);
            return true;
        }

        if (perception.CanSeeTarget)
        {
            HuntTarget seen = perception.Target;
            // Une proie de l'ecosysteme n'est percue que si la creature a faim (filtre).
            if ((huntsPlayer || seen.IsFood) && Time.time >= nextHuntAllowedTime)
            {
                EnterAlert(true, seen);
                return true;
            }
            if (seen.IsPlayer && Time.time >= nextAlertAllowedTime && DistanceTo(seen) <= alertRadius * seen.DetectionScale)
            {
                EnterAlert(false, seen);
                return true;
            }
        }

        // Une carcasse a portee de flair : la sienne, celle de la meute, ou n'importe laquelle (charognard).
        Carcass carcass;
        if (life != null && life.TryFindCarcass(out carcass))
        {
            EnterEat(carcass);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Pendant une chasse, la perception a repere une autre proie (le joueur
    /// passe avant un PNJ ; une proie perdue de vue est remplacee par une
    /// visible) : on change de cible, avec un nouveau rugissement.
    /// </summary>
    bool TrySwitchPrey()
    {
        if (!perception.CanSeeTarget || perception.Target == prey) return false;
        EnterAlert(true, perception.Target);
        return true;
    }

    bool PreyVisible => prey != null && perception.CanSeeTarget && perception.Target == prey;

    string PreyLabel => prey == null ? "?" : prey.IsPlayer ? "joueur" : prey.name;

    // ===== Alert =====

    void EnterAlert(bool hunting, HuntTarget target)
    {
        prey = hunting ? target : null;
        SetState(State.Alert, hunting ? $"proie reperee : {PreyLabel}" : "curiosite");
        alertIsHunt = hunting;
        stateTimer = hunting ? reactionTime : alertDuration;
        nextAlertAllowedTime = Time.time + alertCooldown;
        locomotion.Stop();

        if (hunting)
        {
            // Toujours un cri avant de charger : la proie est prevenue.
            voice.Roar();
        }
        else if (!IsDomestic && Random.value < snapChance)   // a hamlet beast only looks
        {
            locomotion.PlayAttack();
            voice.PlayAttack();
        }
        else if (Random.value < alertSoundChance)
        {
            voice.Roar();
        }
    }

    void UpdateAlert()
    {
        if (alertIsHunt && TrySwitchPrey()) return;

        if (perception.HasLastKnownPosition)
            locomotion.Face(perception.LastKnownPosition, alertIsHunt ? chaseTurnMultiplier : 1f);

        stateTimer -= Time.deltaTime;
        if (stateTimer > 0f) return;

        if (!alertIsHunt)
            EnterIdle(Random.Range(idleDuration.x, idleDuration.y) * 0.5f);
        else if (PreyVisible)
            EnterChase(true);
        else
            OnPreyLost();
    }

    // ===== Chase =====

    void EnterChase(bool newChase)
    {
        if (newChase) chaseStartTime = Time.time;
        SetState(State.Chase, newChase ? $"poursuite : {PreyLabel}" : null);
        if (newChase && prey != null)
            CreatureEvents.Raise(this, prey.transform, prey.IsPlayer, CreatureIncidentKind.Chased);
    }

    void UpdateChase()
    {
        if (TrySwitchPrey()) return;
        if (prey == null || !prey.IsHuntable) { GiveUp("proie hors d'atteinte"); return; }
        if (!PreyVisible) { OnPreyLost(); return; }
        float maxDuration = prey.IsPlayer || prey.IsFood || IsRetaliating ? maxChaseDuration : npcChaseDuration;
        if (Time.time - chaseStartTime > maxDuration) { GiveUp("lassitude"); return; }
        if (BeyondLeash()) { GiveUp("trop loin de chez elle"); return; }
        if (locomotion.IsStuck) { GiveUp("bloquee"); return; }

        // Un peu plus court que la vraie portee : la proie aura bouge au moment de la morsure.
        if (IsInBiteZone(prey, biteReach * 0.8f)) { EnterAttack(); return; }

        locomotion.MoveTo(prey.Position, chaseSpeed, 0.1f, chaseTurnMultiplier);
    }

    /// <summary>Proie perdue de vue : le joueur est recherche, un PNJ est abandonne.</summary>
    void OnPreyLost()
    {
        if (prey != null && prey.IsPlayer) EnterSearch();
        else GiveUp("proie perdue de vue");
    }

    void GiveUp(string reason)
    {
        retaliateUntil = 0f;
        retaliateTarget = null;
        // Un PNJ deja poursuivi est laisse tranquille un moment (pas de poursuite en boucle).
        if (prey != null && !prey.IsPlayer) perception.IgnoreTarget(prey, npcChaseCooldown);
        nextHuntAllowedTime = Time.time + huntCooldown;
        nextAlertAllowedTime = Time.time + alertCooldown;
        EnterReturnHome(reason);
    }

    // ===== Search (joueur seulement) =====

    void EnterSearch()
    {
        SetState(State.Search, "joueur perdu de vue");
        searchLooking = false;
        stateTimer = searchMoveTimeout;
    }

    void UpdateSearch()
    {
        if (TrySwitchPrey()) return;
        if (PreyVisible && Time.time >= nextHuntAllowedTime) { EnterChase(false); return; }

        stateTimer -= Time.deltaTime;
        if (!searchLooking)
        {
            bool arrived = locomotion.MoveTo(perception.LastKnownPosition, searchSpeed, BodyScale);
            if (arrived || locomotion.IsStuck || stateTimer <= 0f || BeyondLeash())
                StartLookingAround();
            return;
        }

        // Regarde a droite, a gauche, renifle...
        if (Time.time >= nextLookTime)
        {
            float angle = Random.Range(60f, 150f) * (Random.value < 0.5f ? -1f : 1f);
            lookPoint = transform.position + Quaternion.AngleAxis(angle, Vector3.up) * transform.forward * 5f;
            nextLookTime = Time.time + Random.Range(lookAroundInterval.x, lookAroundInterval.y);
        }
        locomotion.Face(lookPoint);

        if (stateTimer <= 0f) GiveUp("recherche infructueuse");
    }

    void StartLookingAround()
    {
        searchLooking = true;
        stateTimer = searchDuration;
        nextLookTime = Time.time + 0.5f;
        lookPoint = transform.position + transform.forward;
        locomotion.Stop();
        voice.Sniff();
    }

    // ===== Attack =====

    void EnterAttack()
    {
        SetState(State.Attack, "a portee de machoire");
        stateTimer = 0f;
        biteResolved = false;
        caughtPrey = false;
        locomotion.Face(prey.Position, chaseTurnMultiplier);
        locomotion.PlayAttack();
        voice.PlayAttack();
    }

    void UpdateAttack()
    {
        stateTimer += Time.deltaTime;
        float clipLength = locomotion.AttackClipLength;

        // Suit la proie du regard jusqu'a la morsure, puis la pose est figee.
        if (!biteResolved)
        {
            if (prey != null)
                locomotion.Face(prey.Position, chaseTurnMultiplier);
            else
                locomotion.Stop();

            if (stateTimer >= clipLength * biteMoment) ResolveBite();
            return;
        }

        locomotion.Stop();
        if (stateTimer < clipLength) return;

        if (prey == null) GiveUp("proie disparue");
        else if (caughtPrey && prey.IsFood) EatKill();
        // Fighting back: a bite does not settle it, it presses on while the attacker is in sight.
        else if (IsRetaliating && PreyVisible && prey.IsHuntable) EnterChase(false);
        else if (caughtPrey) GiveUp("proie attrapee");
        else if (prey.IsFood)
        {
            if (PreyVisible && prey.IsHuntable) EnterChase(false);
            else GiveUp("proie echappee");
        }
        else if (!prey.IsPlayer) GiveUp("PNJ : simple poursuite");
        else if (PreyVisible) EnterChase(false);
        else EnterSearch();
    }

    void ResolveBite()
    {
        biteResolved = true;
        CameraShake.GroundImpulse(perception.EyePosition, biteShakeStrength, 6f * BodyScale);
        if (prey == null || !prey.IsHuntable || !IsInBiteZone(prey, biteReach)) return;

        caughtPrey = prey.OnBitten(this);
        // Joueur : seulement s'il est vraiment croque (pas pendant son invulnerabilite).
        if (!prey.IsFood && (caughtPrey || !prey.IsPlayer))
            CreatureEvents.Raise(this, prey.transform, prey.IsPlayer, CreatureIncidentKind.Bitten);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log($"[Creature] {name} mord {PreyLabel}" + (caughtPrey ? " : attrape !" : " (sans effet)"));
    }

    /// <summary>
    /// Zone de morsure : devant le corps, de la poitrine jusqu'a
    /// <paramref name="reach"/> (echelle 1) au-dela de la tete, et autant sur
    /// les cotes. Calculee depuis la position reelle de la tete (s'adapte a
    /// l'echelle et a la morphologie).
    /// </summary>
    bool IsInBiteZone(HuntTarget target, float reach)
    {
        if (target == null) return false;

        float reachWorld = reach * BodyScale;
        float targetRadius = target.BodyRadius;
        Vector3 forward = transform.forward;
        forward.y = 0f;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        Vector3 toHead = perception.EyePosition - transform.position;
        float headAhead = Mathf.Max(0f, Vector3.Dot(toHead, forward));
        float headHeight = Mathf.Max(0f, toHead.y);

        Vector3 toTarget = target.Position - transform.position;
        float ahead = Vector3.Dot(toTarget, forward);
        float lateral = Mathf.Abs(Vector3.Dot(toTarget, right));
        float vertical = toTarget.y;

        return ahead >= -reachWorld * 0.25f
            && ahead <= headAhead + reachWorld + targetRadius
            && lateral <= reachWorld + targetRadius
            && vertical <= headHeight + reachWorld
            && vertical >= -reachWorld;
    }

    // ===== Flee (ecosysteme) =====

    void EnterFlee(Vector3 threat, bool alertHerd)
    {
        // Point de depart memorise : une fois le danger passe, la creature y revient.
        if (state != State.Flee) preFleePosition = transform.position;
        StopMeal();
        prey = null;
        fleeFrom = threat;
        SetState(State.Flee, "menace");
        stateTimer = fleeDuration;
        PickFleeDestination();
        if (alertHerd && life != null) life.AlertHerd(threat);
    }

    /// <summary>Fuite sur la terre ferme : directions de plus en plus ecartees de l'opposee a la menace.</summary>
    static readonly float[] FleeAngles = { 0f, 35f, -35f, 70f, -70f, 105f, -105f, 140f, -140f };

    void PickFleeDestination()
    {
        Vector3 away = transform.position - fleeFrom;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = -transform.forward;
        away.Normalize();
        float length = fleeDistance * Mathf.Max(1f, BodyScale);
        nextFleeRepath = Time.time + 0.6f;
        // Un peu de zigzag : la fuite n'est pas une ligne droite parfaite.
        float jitter = Random.Range(-35f, 35f);
        bool checkWater = EcosystemManager.Instance != null && EcosystemManager.Instance.World != null && !MayWade;
        for (int i = 0; i < FleeAngles.Length; i++)
        {
            Vector3 dir = Quaternion.AngleAxis(FleeAngles[i] + (i == 0 ? jitter : 0f), Vector3.up) * away;
            Vector3 candidate = transform.position + dir * length;
            if (!checkWater) { destination = candidate; return; }
            // Jamais vers l'eau : point sec, trajet sans traversee (un lapin ne nage pas).
            Vector3 dry;
            if (!CreatureTrips.Walkable(candidate.x, candidate.z, out dry)) continue;
            if (CreatureTrips.CrossesWater(transform.position, dry)) continue;
            destination = dry;
            return;
        }
        // Acculee contre l'eau : longe la rive (perpendiculaire), plutot que d'y entrer.
        destination = transform.position + Quaternion.AngleAxis(90f * (Random.value < 0.5f ? 1f : -1f), Vector3.up) * away * length * 0.5f;
    }

    // ===== Eau =====

    /// <summary>Grand corps (sauropode) : il peut patauger, la profondeur toleree suit sa taille.</summary>
    bool MayWade => AllowedWaterDepth >= 1.5f;

    /// <summary>Profondeur d'eau toleree : ~40 % de la hauteur des yeux (lapin ~0,25 m, brachiosaure plusieurs metres).</summary>
    float AllowedWaterDepth => Mathf.Max(0.25f, (EyePosition.y - transform.position.y) * 0.4f);

    /// <summary>
    /// Filet de securite (toutes les secondes, au calme) : une creature qui se retrouve dans l'eau
    /// plus profonde que sa taille ne le permet repart vers la rive la plus proche, en courant.
    /// </summary>
    bool TryLeaveWater()
    {
        if (Time.time < nextWaterCheck) return false;
        nextWaterCheck = Time.time + 1f;
        if (state == State.Roam && trip.Motive == TripMotive.LeaveWater) return false;
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || m.World == null) return false;
        Vector3 ground, normal;
        if (!m.World.TryGround(transform.position.x, transform.position.z, out ground, out normal)) return false;
        if (m.World.WaterDepth(ground) <= AllowedWaterDepth) return false;

        Vector3 shore;
        if (!m.World.TryFindDryLand(transform.position, 80f, out shore)) return false;
        SetHeadDown(false);
        trip = default(CreatureTrips.Plan);
        trip.Motive = TripMotive.LeaveWater;
        trip.Idle = Random.Range(idleDuration.x, idleDuration.y);
        // Un peu au-dela de la derniere rive seche : bien hors de l'eau.
        Vector3 inland = shore + (shore - transform.position).normalized * 2f;
        destination = CreatureTrips.Walkable(inland.x, inland.z, out Vector3 dry) ? dry : shore;
        roamSpeed = locomotion.RunSpeed;
        stateTimer = Vector3.Distance(transform.position, destination) / (roamSpeed * BodyScale) * 2f + 3f;
        SetState(State.Roam, "sort de l'eau");
        return true;
    }

    void UpdateFlee()
    {
        Vector3 threat;
        if (life != null && life.TryGetThreat(out threat))
        {
            fleeFrom = threat;
            stateTimer = Mathf.Max(stateTimer, fleeDuration * 0.5f);
        }
        stateTimer -= Time.deltaTime;

        float speed = fleeSpeed > 0f ? fleeSpeed : locomotion.RunSpeed;
        bool arrived = locomotion.MoveTo(destination, speed, 0.8f * BodyScale);
        if (arrived || locomotion.IsStuck || Time.time >= nextFleeRepath)
        {
            if (locomotion.IsStuck) locomotion.ResetStuck();
            PickFleeDestination();
        }
        if (stateTimer <= 0f)
        {
            // Badly wounded: back home, not where it was hit.
            if (woundedRetreat) { woundedRetreat = false; EnterReturnHome("blessee"); return; }
            // Reprend son souffle, puis revient prudemment la ou elle etait.
            if (HasEcosystemLife) Trips.RequestReturn(preFleePosition);
            EnterIdle(Random.Range(idleDuration.x, idleDuration.y) * 0.5f);
        }
    }

    // ===== Eat (ecosysteme) =====

    /// <summary>La proie vient de mourir sous la morsure : place au repas.</summary>
    void EatKill()
    {
        Carcass carcass = prey != null ? prey.GetComponent<Carcass>() : null;
        prey = null;
        perception.Forget();
        if (carcass != null) EnterEat(carcass);
        else GiveUp("proie tuee");
    }

    void EnterEat(Carcass carcass)
    {
        prey = null;
        meal = carcass;
        eatingStarted = false;
        SetState(State.Eat, "repas");
        stateTimer = maxEatDuration;
        locomotion.IgnoredObstacle = carcass.transform;
    }

    void UpdateEat()
    {
        Vector3 threat;
        if (life != null && life.TryGetThreat(out threat)) { EnterFlee(threat, true); return; }

        stateTimer -= Time.deltaTime;
        if (meal == null || meal.Meat <= 0.01f || life == null || life.IsSated || stateTimer <= 0f)
        {
            FinishMeal();
            return;
        }

        if (!eatingStarted)
        {
            bool arrived = locomotion.MoveTo(meal.Position, locomotion.WalkSpeed, EatDistance);
            if (locomotion.IsStuck) { FinishMeal(); return; }
            if (!arrived) return;
            eatingStarted = true;
            life.SetEating(true);
            nextTearTime = Time.time + 0.3f;
        }

        locomotion.Face(meal.Position);
        life.Feed(meal.TakeMeat(life.Profile.eatRatePerSecond * Time.deltaTime));
        // Pas d'animation de repas (dinosaures) : la gueule arrache des morceaux.
        if (!life.HasEatAnimation && Time.time >= nextTearTime)
        {
            locomotion.PlayAttack();
            nextTearTime = Time.time + Random.Range(tearInterval.x, tearInterval.y);
        }
    }

    /// <summary>Distance du centre a la carcasse pour que la tete l'atteigne.</summary>
    float EatDistance
    {
        get
        {
            Vector3 toHead = perception.EyePosition - transform.position;
            toHead.y = 0f;
            return toHead.magnitude + 0.4f * BodyScale + 0.3f;
        }
    }

    void FinishMeal()
    {
        StopMeal();
        EnterIdle(Random.Range(idleDuration.x, idleDuration.y));
    }

    void StopMeal()
    {
        if (meal != null || eatingStarted) life?.SetEating(false);
        meal = null;
        eatingStarted = false;
    }

    // ===== Utilitaires =====

    float DistanceTo(HuntTarget target)
    {
        return target != null ? Vector3.Distance(transform.position, target.Position) : float.MaxValue;
    }

    float DistanceFromHome()
    {
        Vector3 d = transform.position - home;
        d.y = 0f;
        return d.magnitude;
    }

    void OnDrawGizmos()
    {
        // Ligne vers la proie (debug Creature actif), visible sans selectionner la creature.
        if (!Application.isPlaying || prey == null) return;
        if (!GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature)) return;
        Gizmos.color = state == State.Attack ? Color.red : new Color(1f, 0.3f, 0.1f);
        Vector3 from = perception != null ? perception.EyePosition : transform.position;
        Gizmos.DrawLine(from, prey.AimPoint);
    }

    void OnDrawGizmosSelected()
    {
        Vector3 center = Application.isPlaying ? home : transform.position;
        Gizmos.color = new Color(0.3f, 0.8f, 0.3f, 0.6f);
        Gizmos.DrawWireSphere(center, roamRadius);
        if (huntsPlayer)
        {
            Gizmos.color = new Color(0.8f, 0.2f, 0.2f, 0.5f);
            Gizmos.DrawWireSphere(center, leashRadius);
        }
        if (!huntsPlayer || alertRadius > 0f)
        {
            Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.4f);
            Gizmos.DrawWireSphere(transform.position, alertRadius);
        }
        if (Application.isPlaying && state == State.Roam)
        {
            Gizmos.color = Color.white;
            Gizmos.DrawLine(transform.position, destination);
        }
    }
}
