using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>
/// Itinerant merchant: walks the <see cref="WorldPathNetwork"/> from village
/// to village along its circuit, stops in each village for a while (game time,
/// <see cref="GameClock"/>) and wanders there (<see cref="NPCMovement"/>), then
/// leaves for the next one.
///
/// On the road it drives the Rigidbody itself (FixedUpdate, snapped to the
/// terrain); fleeing a creature (<see cref="NPCThreatResponse"/>) and dialogue
/// stay with <see cref="NPCMovement"/>: the merchant waits, then rejoins the
/// path. Stuck too long: skips a waypoint, or teleports further along if
/// nobody can see it. Faces the player during a dialogue.
///
/// Gives the AI its route, its travel news (creatures seen on the road) and
/// the villagers it knows (<see cref="INPCDialogueContext"/>), so it can
/// propose DELIVERY quests to the villages of its circuit.
///
/// Added at runtime by <see cref="TravellingMerchantManager"/> (spawn or load).
/// </summary>
[RequireComponent(typeof(NPC))]
public class TravellingMerchant : MonoBehaviour, INPCDialogueContext, ITimeSkipListener
{
    const float SightingCheckInterval = 2f;

    readonly List<string> route = new List<string>();
    readonly List<TravellingMerchantNews> news = new List<TravellingMerchantNews>();

    int currentIndex;          // village where it rests, or its destination on the road
    string fromVillage;        // last village left (on the road)
    bool resting = true;
    float restUntilMinutes;    // game minutes
    float departedAtMinutes;

    List<Vector3> leg;         // polyline of the current trip
    int legIndex;              // next point to reach
    bool legDirty = true;      // leg to (re)build from the state

    NPC npc;
    NPCMovement movement;
    Rigidbody body;
    Transform player;
    float groundOffset = 1f;
    bool wasHeldUp;            // fleeing or in dialogue at the previous frame

    float lastProgressTime;
    float bestWaypointDistance;
    float nextSightingCheck;

    public IReadOnlyList<string> Route => route;
    public bool IsResting => resting;
    /// <summary>Walking a trip between two villages (drives its own body: lantern at night).</summary>
    public bool IsOnRoad => route.Count > 0 && !resting;
    public string CurrentVillage => route.Count > 0 ? route[currentIndex] : null;
    public string Name => npc != null ? npc.npcName : name;

    static float NowMinutes => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : Time.time;

    static bool DebugOn => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    void Awake()
    {
        npc = GetComponent<NPC>();
        movement = GetComponent<NPCMovement>();
    }

    void OnEnable() { CreatureEvents.IncidentOccurred += OnCreatureIncident; TimeSkipBus.Register(this); }
    void OnDisable() { CreatureEvents.IncidentOccurred -= OnCreatureIncident; TimeSkipBus.Unregister(this); }

    // ───────────────────────── Time skip ─────────────────────────

    public int SkipOrder { get { return 190; } }

    /// <summary>
    /// Time skip (SPEC_survie §1.1): a merchant on the road has reached the next village
    /// (placed there, its halt starts now); a resting one stays, its halt timer being in
    /// game minutes it may leave right after the jump.
    /// </summary>
    public void OnTimeSkipped(TimeSkip skip)
    {
        if (route.Count == 0 || resting || movement == null) return;
        QuestZone zone = WorldRouteGraph.Current != null ? WorldRouteGraph.Current.GetVillageZone(CurrentVillage) : null;
        if (zone != null)
        {
            // Feet on the ground in a free, dry spot near the village spawn point (never buried or floating).
            Collider solid = GetComponents<Collider>().FirstOrDefault(c => c != null && !c.isTrigger);
            float radius, bodyHeight;
            GroundSnap.BodySize(solid, out radius, out bodyHeight);
            Vector3 feet;
            GroundSnap.FindSpot(zone.GetRandomSpawnPoint(), radius, bodyHeight, transform, GroundSnap.DefaultSearchRadius, NPCMovement.IsDryPoint, out feet);
            Vector3 p = feet + Vector3.up * groundOffset;
            Rigidbody rb = body != null ? body : GetComponent<Rigidbody>();
            if (rb != null) { if (!rb.isKinematic) rb.linearVelocity = Vector3.zero; rb.position = p; }
            transform.position = p;
        }
        Arrive();
    }

    void Start()
    {
        Collider solid = GetComponents<Collider>().FirstOrDefault(c => c != null && !c.isTrigger);
        if (solid != null) groundOffset = Mathf.Max(0.05f, transform.position.y - solid.bounds.min.y) + 0.02f;
        PlayerControllerCC pc = PlayerRegistry.Local;
        if (pc != null) player = pc.transform;
        EnterState();
    }

    // ───────────────────────── State ─────────────────────────

    /// <summary>New merchant: rests first in route[startIndex].</summary>
    public void Initialize(IList<string> villages, int startIndex, float firstRestMinutes)
    {
        route.Clear();
        route.AddRange(villages);
        currentIndex = Mathf.Clamp(startIndex, 0, Mathf.Max(0, route.Count - 1));
        fromVillage = null;
        resting = true;
        restUntilMinutes = NowMinutes + firstRestMinutes;
        news.Clear();
        EnterState();
    }

    public TravellingMerchantState CaptureState()
    {
        return new TravellingMerchantState
        {
            npcName = Name,
            route = new List<string>(route),
            currentIndex = currentIndex,
            fromVillage = fromVillage,
            resting = resting,
            restRemainingMinutes = Mathf.Max(0f, restUntilMinutes - NowMinutes),
            departedAtMinutes = departedAtMinutes,
            news = news.Select(n => n.Clone()).ToList()
        };
    }

    public void ApplyState(TravellingMerchantState s)
    {
        route.Clear();
        if (s.route != null) route.AddRange(s.route);
        currentIndex = route.Count > 0 ? Mathf.Clamp(s.currentIndex, 0, route.Count - 1) : 0;
        fromVillage = s.fromVillage;
        resting = s.resting || string.IsNullOrEmpty(fromVillage);
        restUntilMinutes = NowMinutes + s.restRemainingMinutes;
        departedAtMinutes = s.departedAtMinutes;
        news.Clear();
        if (s.news != null) news.AddRange(s.news.Where(n => n != null).Select(n => n.Clone()));
        EnterState();
    }

    /// <summary>Applies the state to the movement (rest = wander in the village, road = path following).</summary>
    void EnterState()
    {
        if (movement == null) movement = GetComponent<NPCMovement>();
        if (route.Count == 0) { if (movement != null) movement.RoutineSuspended = false; return; }

        if (resting)
        {
            leg = null;
            if (movement != null)
            {
                movement.RoutineSuspended = false;
                QuestZone zone = WorldRouteGraph.Current != null ? WorldRouteGraph.Current.GetVillageZone(CurrentVillage) : null;
                movement.SetWanderCenter(zone != null ? zone.GetRandomSpawnPoint() : transform.position);
            }
        }
        else
        {
            if (movement != null) movement.RoutineSuspended = true;
            legDirty = true;
        }
    }

    // ───────────────────────── Update ─────────────────────────

    void Update()
    {
        if (route.Count == 0 || movement == null) return;
        if (TimeSkipDirector.IsLapsing) return; // time-lapse: frozen, placed by OnTimeSkipped

        if (movement.IsInDialogue)
        {
            FacePlayer();
            wasHeldUp = true;
            return;
        }
        if (movement.IsFleeing) { wasHeldUp = true; return; }

        if (resting)
        {
            wasHeldUp = false;
            // Asleep in the passers' tent: it leaves in the morning, when the tent is emptied.
            if (NowMinutes >= restUntilMinutes && !PassersTent.Holds(gameObject)) Depart();
            return;
        }

        if (wasHeldUp)
        {
            // Fin de fuite / de dialogue : on rejoint le sentier au plus proche.
            wasHeldUp = false;
            movement.RoutineSuspended = true;
            if (leg != null) Reacquire(false);
        }

        if (Time.time >= nextSightingCheck)
        {
            nextSightingCheck = Time.time + SightingCheckInterval;
            CheckSightings();
        }
    }

    void FixedUpdate()
    {
        if (resting || route.Count == 0 || movement == null) return;
        if (movement.IsInDialogue || movement.IsFleeing) return;
        if (body == null) { body = GetComponent<Rigidbody>(); if (body == null) return; } // cree par NPCMovement.Start
        if (TimeSkipDirector.IsLapsing) { if (!body.isKinematic) body.linearVelocity = Vector3.zero; return; } // time-lapse: no walking

        if (legDirty) { BuildLeg(); if (leg == null) return; }

        Vector3 pos = body.position;
        while (legIndex < leg.Count - 1
               && WorldRouteGraph.FlatDistance(pos, leg[legIndex]) < TravellingMerchantConfig.WaypointReachedDistance)
            AdvanceWaypoint();

        Vector3 target = leg[legIndex];
        float remaining = WorldRouteGraph.FlatDistance(pos, target);
        if (legIndex >= leg.Count - 1 && remaining < TravellingMerchantConfig.WaypointReachedDistance * 2f)
        {
            Arrive();
            return;
        }

        Vector3 dir = target - pos;
        dir.y = 0f;
        dir.Normalize();
        float step = Mathf.Min(TravellingMerchantConfig.WalkSpeed * Time.fixedDeltaTime, remaining);
        Vector3 next = pos + dir * step;
        next.y = WorldRouteGraph.GroundHeight(next, pos.y - groundOffset) + groundOffset;
        body.MovePosition(next);
        body.linearVelocity = Vector3.zero; // colle au sol : pas d'accumulation de gravite
        if (dir.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 8f * Time.fixedDeltaTime);

        TrackProgress(remaining);
    }

    void AdvanceWaypoint()
    {
        legIndex++;
        bestWaypointDistance = float.MaxValue;
        lastProgressTime = Time.time;
    }

    void TrackProgress(float distanceToWaypoint)
    {
        if (distanceToWaypoint < bestWaypointDistance - 0.3f)
        {
            bestWaypointDistance = distanceToWaypoint;
            lastProgressTime = Time.time;
            return;
        }
        if (Time.time - lastProgressTime < TravellingMerchantConfig.StuckSeconds) return;

        // Bloque : saute le point (visible) ou se teleporte plus loin (hors de vue).
        if (CanTeleportUnseen())
        {
            int to = Mathf.Min(legIndex + 3, leg.Count - 1);
            Vector3 p = leg[to];
            p.y = WorldRouteGraph.GroundHeight(p, p.y) + groundOffset;
            body.position = p;
            transform.position = p;
            body.linearVelocity = Vector3.zero;
            legIndex = to;
            if (DebugOn) Debug.Log($"[Merchant] {Name} bloque : teleporte au point {to}/{leg.Count}.");
        }
        else if (TryDetour(body.position, leg[legIndex], out Vector3 aside, out Vector3 past))
        {
            // Seen by the player: walk around the obstacle (a giant tree's buttresses on the
            // path, BUG-20261214-121642). Skipping waypoints alone kept it pressed against the
            // trunk, the next points of the path being behind the same tree.
            leg.Insert(legIndex, past);
            leg.Insert(legIndex, aside);
            if (DebugOn) Debug.Log($"[Merchant] {Name} bloque (visible) : detour par {aside} puis {past}.");
        }
        else if (legIndex < leg.Count - 1)
        {
            legIndex++;
            if (DebugOn) Debug.Log($"[Merchant] {Name} bloque (visible) : point suivant {legIndex}/{leg.Count}.");
        }
        bestWaypointDistance = float.MaxValue;
        lastProgressTime = Time.time;
    }

    static readonly float[] DetourOffsets = { 2f, 3.5f, 5f, 7f };   // sideways, nearest first
    static readonly float[] DetourLengths = { 4f, 7f, 10f };      // then alongside, past the obstacle
    static readonly float[] DetourBacks = { 0f, 2f, 4f };         // first a step back when wedged in
    const float DetourProbeRadius = 0.4f;
    const float DetourProbeHeight = 0.9f;
    const float DetourRejoinReach = 6f;   // the last probe checks this far toward the waypoint
    static readonly RaycastHit[] detourHits = new RaycastHit[16];

    /// <summary>
    /// A way around an obstacle in two straight legs: <paramref name="aside"/> to the left or
    /// right (nearest first), then <paramref name="past"/> alongside it, from where the way toward
    /// <paramref name="target"/> is clear. Measured on the JungleGiant of BUG-20261214-121642:
    /// its buttresses reach ~5 m from the trunk and the merchant ends up wedged between two of
    /// them: no side point is reachable without first stepping back ~2 m.
    /// </summary>
    bool TryDetour(Vector3 from, Vector3 target, out Vector3 aside, out Vector3 past)
    {
        aside = past = from;
        Vector3 fwd = target - from;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.01f) return false;
        fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        foreach (float back in DetourBacks)
        foreach (float d in DetourOffsets)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 a = Grounded(from + right * (side * d) - fwd * back, from);
                if (!ClearPath(from, a)) continue;
                foreach (float len in DetourLengths)
                {
                    Vector3 b = Grounded(a + fwd * (len + back), from);
                    if (!ClearPath(a, b)) break; // longer is blocked too
                    Vector3 onward = b + Vector3.ClampMagnitude(target - b, DetourRejoinReach);
                    if (!ClearPath(b, onward)) continue;
                    aside = a;
                    past = b;
                    return true;
                }
            }
        }
        return false;
    }

    Vector3 Grounded(Vector3 p, Vector3 near)
    {
        p.y = WorldRouteGraph.GroundHeight(p, near.y - groundOffset) + groundOffset;
        return p;
    }

    /// <summary>No static obstacle (terrain, triggers, characters and bodies ignored) along the segment.</summary>
    bool ClearPath(Vector3 a, Vector3 b)
    {
        Vector3 start = a + Vector3.up * (DetourProbeHeight - groundOffset);
        Vector3 dir = b - a;
        dir.y = 0f;
        float len = dir.magnitude;
        if (len < 0.01f) return true;
        int n = Physics.SphereCastNonAlloc(start, DetourProbeRadius, dir / len, detourHits, len, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = detourHits[i].collider;
            if (c == null || c is TerrainCollider || c.transform.IsChildOf(transform)) continue;
            if (c.attachedRigidbody != null) continue; // NPCs, creatures, the player's own body
            if (c.GetComponentInParent<CharacterController>() != null) continue;
            // Already touching it at the start (wedged against a buttress): stepping away is allowed.
            if (detourHits[i].distance <= 0f && detourHits[i].point == Vector3.zero) continue;
            return false;
        }
        return true;
    }

    bool CanTeleportUnseen()
    {
        Transform player = PlayerRegistry.NearestTransform(transform.position);   // world: every player far (ADR 0003)
        if (player != null && (player.position - transform.position).sqrMagnitude
            > TravellingMerchantConfig.TeleportMinPlayerDistance * TravellingMerchantConfig.TeleportMinPlayerDistance)
            return true;
        Camera cam = Camera.main;
        if (cam == null) return true;
        Vector3 vp = cam.WorldToViewportPoint(transform.position);
        return vp.z <= 0f || vp.x < -0.1f || vp.x > 1.1f || vp.y < -0.1f || vp.y > 1.1f;
    }

    void FacePlayer()
    {
        if (player == null) return;
        Vector3 to = player.position - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(to);
    }

    // ───────────────────────── Trips ─────────────────────────

    void Depart()
    {
        if (route.Count < 2) { restUntilMinutes = NowMinutes + 60f; return; }

        string from = route[currentIndex];
        // Prochain village joignable du circuit (saute ceux coupes du reseau).
        for (int k = 1; k < route.Count; k++)
        {
            int next = (currentIndex + k) % route.Count;
            WorldRouteGraph graph = WorldRouteGraph.Current;
            if (graph == null || float.IsPositiveInfinity(graph.Distance(from, route[next]))) continue;

            fromVillage = from;
            currentIndex = next;
            resting = false;
            departedAtMinutes = NowMinutes;
            EnterState();
            if (DebugOn) Debug.Log($"[Merchant] {Name} quitte {from} pour {route[next]}.");
            return;
        }
        restUntilMinutes = NowMinutes + 60f; // personne de joignable : on reessaie plus tard
    }

    void BuildLeg()
    {
        legDirty = false;
        WorldRouteGraph graph = WorldRouteGraph.Current;
        leg = graph != null ? graph.BuildLeg(fromVillage, CurrentVillage) : null;
        if (leg == null)
        {
            // Reseau change ou absent : on considere le village atteint.
            if (DebugOn) Debug.LogWarning($"[Merchant] {Name} : pas de sentier {fromVillage} -> {CurrentVillage}, halte sur place.");
            Arrive();
            return;
        }
        Reacquire(true);
    }

    /// <summary>Next point = the closest one of the trip (only near the start when just leaving).</summary>
    void Reacquire(bool justBuilt)
    {
        Vector3 pos = body != null ? body.position : transform.position;
        int count = justBuilt && departedAtMinutes >= NowMinutes - 1f ? Mathf.Min(leg.Count, 40) : leg.Count;
        int best = 0;
        float bestDist = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            float d = WorldRouteGraph.FlatDistance(pos, leg[i]);
            if (d < bestDist) { bestDist = d; best = i; }
        }
        legIndex = Mathf.Min(best + 1, leg.Count - 1);
        bestWaypointDistance = float.MaxValue;
        lastProgressTime = Time.time;
    }

    void Arrive()
    {
        resting = true;
        leg = null;
        restUntilMinutes = NowMinutes + Random.Range(TravellingMerchantConfig.RestHoursMin, TravellingMerchantConfig.RestHoursMax) * 60f;
        if (body != null) body.linearVelocity = Vector3.zero;
        EnterState();
        SpreadRoadNews();
        MerchantTrade.OnHalt(Name, CurrentVillage);   // sells what the village lacks, buys its surplus, swaps news
        if (DebugOn) Debug.Log($"[Merchant] {Name} fait halte a {CurrentVillage} ({(restUntilMinutes - NowMinutes) / 60f:N1} h).");
    }

    // ───────────────────────── Road news ─────────────────────────

    string Where()
    {
        if (resting || string.IsNullOrEmpty(fromVillage))
            return $"aux abords de {VillageLabel(CurrentVillage)}";
        return $"sur le sentier entre {VillageLabel(fromVillage)} et {VillageLabel(CurrentVillage)}";
    }

    string TripKey => resting ? "halt_" + CurrentVillage + "_" + Mathf.FloorToInt(restUntilMinutes)
                              : fromVillage + ">" + CurrentVillage + "@" + Mathf.FloorToInt(departedAtMinutes);

    void CheckSightings()
    {
        float radiusSq = TravellingMerchantConfig.SightingRadius * TravellingMerchantConfig.SightingRadius;
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null || (c.transform.position - transform.position).sqrMagnitude > radiusSq) continue;
            CreatureSpeciesId species = CreatureSpecies.Identify(c);
            if (species == CreatureSpeciesId.Unknown) continue;
            RecordNews(species, CreatureIncidentKind.Spotted);
        }
    }

    void OnCreatureIncident(CreatureIncident incident)
    {
        if (incident.VictimIsPlayer || incident.Victim == null) return;
        if (incident.Victim != transform && !incident.Victim.IsChildOf(transform)) return;
        CreatureSpeciesId species = CreatureSpecies.Identify(incident.Creature);
        if (species == CreatureSpeciesId.Unknown) return;
        RecordNews(species, incident.Kind);
    }

    void RecordNews(CreatureSpeciesId species, CreatureIncidentKind kind)
    {
        string key = TripKey + "|" + species;
        TravellingMerchantNews entry = news.FirstOrDefault(n => n.key == key);
        if (entry != null && (int)kind <= entry.kind) return;

        string creature = CreatureSpecies.WithArticle(species);
        string where = Where();
        string text;
        switch (kind)
        {
            case CreatureIncidentKind.Bitten:
                text = $"{creature} a failli vous croquer {where}"; break;
            case CreatureIncidentKind.Chased:
                text = $"{creature} vous a pris en chasse {where}, vous avez couru pour sauver votre peau"; break;
            default:
                text = $"vous avez aperçu {creature} {where}"; break;
        }

        if (entry == null)
        {
            entry = new TravellingMerchantNews { key = key };
            news.Add(entry);
            while (news.Count > TravellingMerchantConfig.MaxRoadNews) news.RemoveAt(0);
        }
        entry.kind = (int)kind;
        entry.text = text;
        entry.gameMinutes = NowMinutes;
        entry.creatureLabel = creature;
        entry.where = where;
        if (DebugOn) Debug.Log($"[Merchant] Nouvelle de la route ({Name}) : {text}");
    }

    /// <summary>A l'arrivee, les observations du trajet deviennent des rumeurs que d'autres PNJ pourront colporter.</summary>
    void SpreadRoadNews()
    {
        if (RumorPool.Instance == null) return;
        float since = departedAtMinutes;
        foreach (TravellingMerchantNews n in news)
        {
            if (n.gameMinutes < since || string.IsNullOrEmpty(n.creatureLabel)) continue;
            RumorPool.Instance.AddRumor("merchant_" + n.key,
                $"{TextFormatter.FormatName(Name)}, le marchand itinérant, raconte avoir croisé {n.creatureLabel} {n.where}.");
        }
    }

    // ───────────────────────── AI context ─────────────────────────

    public static string VillageLabel(string zoneName) => TextFormatter.FormatName(zoneName);

    public string BuildChatContext()
    {
        if (route.Count == 0) return null;
        var sb = new StringBuilder();
        sb.AppendLine("VOTRE VIE DE MARCHAND ITINÉRANT :");
        sb.AppendLine("- Vous parcourez à pied les sentiers de la planète avec vos marchandises, de village en village, " +
                      "toujours le même circuit : " + string.Join(" → ", route.Select(VillageLabel).ToArray()) + ", puis vous recommencez.");
        if (resting)
        {
            string next = route.Count > 1 ? VillageLabel(route[(currentIndex + 1) % route.Count]) : null;
            float hours = Mathf.Max(0f, (restUntilMinutes - NowMinutes) / 60f);
            sb.Append($"- En ce moment, vous faites halte à {VillageLabel(CurrentVillage)}");
            if (!string.IsNullOrEmpty(fromVillage)) sb.Append($" (vous arrivez de {VillageLabel(fromVillage)})");
            if (next != null) sb.Append($" ; vous repartirez vers {next} {FormatIn(hours)}");
            sb.AppendLine(".");
        }
        else
        {
            sb.AppendLine($"- En ce moment, vous êtes en route de {VillageLabel(fromVillage)} vers {VillageLabel(CurrentVillage)}, " +
                          "en pleine nature : le voyageur vous a croisé sur le sentier.");
        }

        string villagers = BuildVillagersLine();
        if (!string.IsNullOrEmpty(villagers))
            sb.AppendLine("- Habitants que vous connaissez dans les villages de votre circuit : " + villagers + ".");

        if (news.Count > 0)
        {
            float now = NowMinutes;
            sb.AppendLine("- NOUVELLES DE LA ROUTE (ce que vous avez vu, avec le moment) :");
            for (int i = news.Count - 1; i >= 0; i--)
                sb.AppendLine($"  • {FormatAgo(now - news[i].gameMinutes)}, {news[i].text}.");
        }
        string trade = MerchantTrade.RoadNewsLines(Name);
        if (!string.IsNullOrEmpty(trade)) sb.AppendLine(trade);
        sb.Append("Vous aimez partager ces nouvelles et parler des villages quand on vous interroge sur la route. " +
                  "Vous pouvez vendre vos marchandises au voyageur. N'inventez pas d'autres villages que ceux de votre circuit.");
        return sb.ToString();
    }

    public string BuildQuestAnalysisContext()
    {
        if (route.Count < 2) return null;
        var others = route.Where(v => v != CurrentVillage || !resting).Distinct().ToList();
        if (others.Count == 0) return null;

        var sb = new StringBuilder();
        sb.AppendLine("CE PNJ EST UN MARCHAND ITINÉRANT. Ses quêtes typiques : faire livrer un colis, une commande ou une lettre dans un village de son circuit.");
        sb.AppendLine("- Pour une DELIVERY (ou un TALK), la zone PEUT être un de ces identifiants EXACTS (recopie-le tel quel) : " +
                      string.Join(", ", others.ToArray()) + ".");
        string villagers = BuildVillagersLine(true);
        if (!string.IsNullOrEmpty(villagers))
            sb.AppendLine("- Destinataire de préférence : un habitant réel de ce village — " + villagers + ". Sinon, invente un nom propre.");
        sb.Append("- Exemple : [QUEST:DELIVERY:caisse_d_epices:Nom_Habitant:" + others[0] + "]");
        return sb.ToString();
    }

    /// <summary>« Village X : A, B ; Village Y : C » (rawIds : identifiants de zone bruts).</summary>
    string BuildVillagersLine(bool rawIds = false)
    {
        WorldRouteGraph graph = WorldRouteGraph.Current;
        if (graph == null) return null;
        NPC[] all = FindObjectsByType<NPC>(FindObjectsSortMode.None);
        float radiusSq = TravellingMerchantConfig.VillagerRadius * TravellingMerchantConfig.VillagerRadius;
        var parts = new List<string>();
        foreach (string village in route.Distinct())
        {
            QuestZone zone = graph.GetVillageZone(village);
            if (zone == null) continue;
            Vector3 c = zone.transform.position;
            List<string> names = all
                .Where(n => n != null && n != npc && n.GetComponent<TravellingMerchant>() == null
                            && (n.transform.position - c).sqrMagnitude <= radiusSq)
                .OrderBy(n => (n.transform.position - c).sqrMagnitude)
                .Take(TravellingMerchantConfig.KnownVillagersPerVillage)
                .Select(n => n.npcName)
                .ToList();
            if (names.Count == 0) continue;
            parts.Add((rawIds ? village : VillageLabel(village)) + " : " + string.Join(", ", names.ToArray()));
        }
        return string.Join(" ; ", parts.ToArray());
    }

    static string FormatIn(float hours)
    {
        if (hours < 0.5f) return "très bientôt";
        if (hours < 1.5f) return "dans une heure environ";
        return $"dans {Mathf.RoundToInt(hours)} heures environ";
    }

    static string FormatAgo(float minutes)
    {
        if (minutes < 2f) return "À l'instant";
        if (minutes < 60f) return $"Il y a {Mathf.FloorToInt(minutes)} minutes";
        int hours = Mathf.FloorToInt(minutes / 60f);
        if (hours < 24) return hours <= 1 ? "Il y a une heure" : $"Il y a {hours} heures";
        int days = hours / 24;
        return days <= 1 ? "Hier" : $"Il y a {days} jours";
    }

    void OnDrawGizmosSelected()
    {
        if (leg == null) return;
        Gizmos.color = new Color(1f, 0.5f, 0.1f);
        for (int i = Mathf.Max(1, legIndex); i < leg.Count; i++)
            Gizmos.DrawLine(leg[i - 1] + Vector3.up * 1.5f, leg[i] + Vector3.up * 1.5f);
    }
}

// ───────────────────────── Save data ─────────────────────────

[System.Serializable]
public class TravellingMerchantNews
{
    public string key;
    public string text;
    public float gameMinutes;
    public int kind;
    public string creatureLabel;
    public string where;

    public TravellingMerchantNews Clone() => (TravellingMerchantNews)MemberwiseClone();
}

[System.Serializable]
public class TravellingMerchantState
{
    public string npcName;
    public List<string> route;
    public int currentIndex;
    public string fromVillage;
    public bool resting;
    public float restRemainingMinutes;
    public float departedAtMinutes;
    public List<TravellingMerchantNews> news;
}

[System.Serializable]
public class TravellingMerchantSaveData
{
    public List<TravellingMerchantState> merchants = new List<TravellingMerchantState>();
}
