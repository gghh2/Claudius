using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Player-side observation of the fauna: picks the creature the player is
/// looking at (close enough, in view, not hidden), fills an observation gauge
/// over a few seconds, then records it in the <see cref="FaunaNotebook"/>.
/// A creature that noticed the player is slower to observe; one that hunts
/// the player cannot be observed. Lives on the FaunaNotebook object.
///
/// Only an observation that teaches something runs the gauge: a new species,
/// a behaviour or a place not yet noted, a first / clearly better sketch, or
/// an active OBSERVE quest it would fulfil (<see cref="Novelty"/>). Otherwise
/// the HUD briefly says « déjà noté dans le carnet » (<see cref="Status.Known"/>)
/// and nothing is recorded: no observing the same herd in a loop.
///
/// Never automatic (BUG-20261215-143815, user decision A + B):
///   - the gauge runs only while the player HOLDS <see cref="ObserveKey"/>, with the animal in the central
///     third of the screen, big enough (<see cref="MinApparentSize"/> of the screen height) and in clear sight;
///     binoculars (held on the same key) narrow the view, so farther / smaller animals pass;
///   - otherwise a hint only: « Quelque chose bouge » for a visible animal with something new to note
///     (<see cref="Status.Spotted"/>), « Vous entendez quelque chose… » (<see cref="Cue"/>) for an unnoted
///     species close by but out of sight. Nothing is recorded.
/// OBSERVE quests go through the same rule (<see cref="MatchingQuest"/>).
/// </summary>
public class FaunaObservationTracker : MonoBehaviour
{

    /// <summary>Held to observe (and to look through the binoculars when owned). Free in gameplay (pause menu only).</summary>
    public const KeyCode ObserveKey = KeyCode.O;
    /// <summary>Dev / tests only: behaves as if the observe key were held (tracker and binoculars).</summary>
    public static bool SimulatedHold;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSimulatedHold() => SimulatedHold = false;
    /// <summary>Visible centre of the animal within this central part of the screen (viewport units).</summary>
    const float CentralMin = 1f / 3f, CentralMax = 2f / 3f;
    /// <summary>Apparent size (largest of height / width, in screen heights) needed to observe.</summary>
    const float MinApparentSize = 0.03f;
    /// <summary>An unnoted species this close but unseen is heard (m).</summary>
    const float HearRadius = 30f;
    /// <summary>Same species heard again only after this delay (s).</summary>
    const float HearCooldown = 180f;
    const float CueDuration = 4f;

    const float EvaluateInterval = 0.2f;
    const float NewSpeciesDuration = 4f;
    const float KnownSpeciesDuration = 3f;
    const float NoticedSpeedFactor = 0.4f;
    const float DecayPerSecond = 0.35f;
    /// <summary>Time (s) the gauge keeps its target after losing sight of it.</summary>
    const float LostTargetGrace = 1.5f;
    /// <summary>The same individual counts as a new sighting only after this delay (s).</summary>
    const float IndividualCooldown = 120f;
    /// <summary>Range (m) = clamp(Base + body size * PerMeter).</summary>
    const float RangeBase = 12f;
    const float RangePerMeter = 6f;
    const float RangeMin = 15f;
    const float RangeMax = 50f;
    /// <summary>Viewport margin: the creature must be well inside the screen.</summary>
    const float ViewportMargin = 0.1f;
    /// <summary>« Déjà noté » shown this long (s) for a species, then silent for <see cref="KnownMessageCooldown"/>.</summary>
    const float KnownMessageDuration = 3f;
    const float KnownMessageCooldown = 45f;
    /// <summary>Score bonus (viewport units) for a creature with something new to show.</summary>
    const float NoveltyPreference = 0.25f;

    /// <summary>Known: in view but nothing new to note (no gauge). Spotted: something new in view, the key is not
    /// held (« Quelque chose bouge »). Unclear: key held but too small or off-centre.</summary>
    public enum Status { Idle, Observing, Noticed, Danger, Known, Spotted, Unclear }

    /// <summary>Creature being observed (null if none).</summary>
    public CreatureBrain Target { get; private set; }
    public CreatureSpeciesId TargetSpecies { get; private set; }
    /// <summary>Gauge 0-1.</summary>
    public float Progress { get; private set; }
    public Status CurrentStatus { get; private set; }
    /// <summary>What the observation in progress will add (« nouveau comportement : boit »...), null if nothing.</summary>
    public string Novelty { get; private set; }
    /// <summary>Novelty of the last completed observation (toast), with its species.</summary>
    public string LastNovelty { get; private set; }
    public CreatureSpeciesId LastNoveltySpecies { get; private set; }
    /// <summary>Hint line (« Vous entendez quelque chose dans les fourrés, au nord… ») shown until <see cref="CueUntil"/>.</summary>
    public string Cue { get; private set; }
    public float CueUntil { get; private set; }
    /// <summary>The observe key is held (and nobody is typing).</summary>
    public bool Holding { get; private set; }

    readonly Dictionary<int, Renderer[]> renderersCache = new Dictionary<int, Renderer[]>();
    readonly Dictionary<int, Transform[]> bonesCache = new Dictionary<int, Transform[]>();
    readonly Dictionary<int, float> lastSightingTime = new Dictionary<int, float>();
    readonly HashSet<string> behaviours = new HashSet<string>();
    readonly List<string> candidateBehaviours = new List<string>();
    readonly Dictionary<CreatureSpeciesId, float> knownShownSince = new Dictionary<CreatureSpeciesId, float>();
    readonly RaycastHit[] hits = new RaycastHit[16];
    readonly Dictionary<CreatureSpeciesId, float> lastHeard = new Dictionary<CreatureSpeciesId, float>();
    readonly Vector3[] corners = new Vector3[8];
    /// <summary>The current target is centred, big enough and in sight (last evaluation).</summary>
    bool framed;

    Transform player;
    Binoculars binoculars;
    /// <summary>Range factor: binoculars magnification while zooming, else 1.</summary>
    float RangeMultiplier => binoculars != null && binoculars.IsZooming ? Mathf.Max(1f, binoculars.magnification) : 1f;
    float nextEvaluateTime;
    float lastValidTime;
    bool everNoticed;
    float lastDistance;
    float lastRange;

    void Update()
    {
        if (!CanObserveNow())
        {
            ResetObservation();
            Holding = false;
            return;
        }

        Holding = (GameInput.Held(GameAction.Observe, ObserveKey) || SimulatedHold) && !UIInputUtils.IsTypingInInputField();

        if (Time.time >= nextEvaluateTime)
        {
            nextEvaluateTime = Time.time + EvaluateInterval;
            Evaluate();
        }

        if (Target == null) return;

        bool valid = Time.time - lastValidTime < EvaluateInterval * 1.5f;
        if (CurrentStatus == Status.Known || CurrentStatus == Status.Idle
            || CurrentStatus == Status.Spotted || CurrentStatus == Status.Unclear)
        {
            Progress = Mathf.Max(0f, Progress - DecayPerSecond * Time.deltaTime);
            if (!valid && Time.time - lastValidTime > LostTargetGrace) ResetObservation();
            return;
        }
        // Released, or no longer framed: the gauge drains, nothing is noted.
        if (valid && Holding && framed && CurrentStatus != Status.Danger)
        {
            float duration = FaunaNotebook.Instance != null && FaunaNotebook.Instance.Knows(TargetSpecies)
                ? KnownSpeciesDuration : NewSpeciesDuration;
            float speed = CurrentStatus == Status.Noticed ? NoticedSpeedFactor : 1f;
            Progress += Time.deltaTime / duration * speed;
            if (Progress >= 1f) Complete();
        }
        else
        {
            Progress = Mathf.Max(0f, Progress - DecayPerSecond * Time.deltaTime);
            if (Time.time - lastValidTime > LostTargetGrace) ResetObservation();
        }
    }

    bool CanObserveNow()
    {
        if (!SceneNames.IsGameActive || FaunaNotebook.Instance == null) return false;
        if (!FaunaNotebook.PlayerHasNotebook) return false;   // no notebook, no notes (merge 2026-12-18)
        if (DevConsole.Instance != null && DevConsole.Instance.IsOpen) return false;
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsShowingPanel) return false;
        if (player == null)
        {
            PlayerControllerCC controller = PlayerRegistry.Local;
            if (controller == null) return false;
            player = controller.transform;
        }
        if (binoculars == null) binoculars = player.GetComponent<Binoculars>();
        return Camera.main != null;
    }

    void Evaluate()
    {
        Camera cam = Camera.main;
        CreatureBrain best = null;
        float bestScore = float.MaxValue;
        float bestDistance = 0f, bestRange = 0f;
        string bestNovelty = null;
        Vector2 bestCentre = Vector2.zero;
        Bounds bestBounds = default;

        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null || !c.isActiveAndEnabled) continue;
            if (c.Life != null && c.Life.IsDead) continue;
            if (OnCooldown(c)) continue;
            float distance = Vector3.Distance(player.position, c.transform.position);
            if (distance > RangeMax * RangeMultiplier) continue;
            if (FaunaNotebook.SpeciesOf(c) == CreatureSpeciesId.Unknown) continue;
            if (!TryGetBounds(c, out Bounds bounds)) continue;

            float range = RangeFor(bounds) * RangeMultiplier;
            if (distance > range) continue;
            // In view: enough of the body (bones) is on screen and not hidden
            // (a brachiosaurus close to the player is taller than the view).
            if (!TryGetVisibleBody(cam, c, bounds, out Vector2 visibleCentre)) continue;

            // Prefer what is centred on screen, then what is close, then what has something new to show.
            string novelty = NoveltyOf(c, distance, range, c == Target);
            float score = Vector2.Distance(visibleCentre, new Vector2(0.5f, 0.5f)) + distance / range * 0.5f
                          - (novelty != null ? NoveltyPreference : 0f);
            if (score < bestScore)
            {
                bestScore = score; best = c; bestDistance = distance; bestRange = range; bestNovelty = novelty;
                bestCentre = visibleCentre; bestBounds = bounds;
            }
        }

        if (best == null) { TryHear(); return; }
        if (best != Target)
        {
            if (Target != null && Progress > 0.15f && Time.time - lastValidTime < LostTargetGrace) return; // keep the current one
            StartObservation(best);
        }

        lastValidTime = Time.time;
        lastDistance = bestDistance;
        lastRange = bestRange;

        framed = InCentralThird(bestCentre) && ApparentSize(cam, bestBounds) >= MinApparentSize;

        CreaturePerception perception = best.GetComponent<CreaturePerception>();
        if (FaunaBehaviourReader.IsHuntingPlayer(best)) CurrentStatus = Status.Danger;
        else if (bestNovelty == null)
        {
            // « déjà noté » only when the player tries; never a message for a mere glance.
            if (Holding) ShowKnown(); else { CurrentStatus = Status.Idle; Progress = 0f; Novelty = null; }
            return;
        }
        else if (!Holding) { CurrentStatus = Status.Spotted; Novelty = bestNovelty; return; }
        else if (!framed) { CurrentStatus = Status.Unclear; Novelty = bestNovelty; return; }
        else if (FaunaBehaviourReader.HasNoticedPlayer(best, perception)) { CurrentStatus = Status.Noticed; everNoticed = true; }
        else CurrentStatus = Status.Observing;

        Novelty = bestNovelty;
        FaunaBehaviourReader.Read(best, behaviours);
    }

    /// <summary>
    /// What observing <paramref name="c"/> now would add (see <see cref="FaunaNotebook.Novelty"/>),
    /// an OBSERVE quest it would fulfil first. For the current target, the behaviours already seen
    /// during this observation count too (it may have stopped drinking since).
    /// </summary>
    string NoveltyOf(CreatureBrain c, float distance, float range, bool isTarget)
    {
        CreatureSpeciesId species = FaunaNotebook.SpeciesOf(c);
        candidateBehaviours.Clear();
        FaunaBehaviourReader.Read(c, candidateBehaviours);
        if (isTarget)
            foreach (string b in behaviours)
                if (!candidateBehaviours.Contains(b)) candidateBehaviours.Add(b);

        string quest = MatchingQuest(c, species);
        if (quest != null) return quest;
        float quality = FaunaNotebook.SketchQuality(distance, range, isTarget && everNoticed);
        return FaunaNotebook.Instance.Novelty(species, candidateBehaviours, c.transform.position, quality);
    }

    /// <summary>« mission en cours » if an unfinished OBSERVE quest would be completed by this sighting.</summary>
    string MatchingQuest(CreatureBrain c, CreatureSpeciesId species)
    {
        QuestManager qm = QuestManager.Instance;
        if (qm == null || qm.activeQuests == null) return null;
        var obs = new FaunaObservation { Creature = c, Species = species, Position = c.transform.position, Behaviours = candidateBehaviours };
        foreach (ActiveQuest q in qm.activeQuests)
        {
            if (q == null || q.isCompleted || q.questData == null || q.questData.questType != QuestType.OBSERVE) continue;
            if (q.currentProgress >= q.questData.quantity) continue;
            if (ObserveQuestRules.Matches(q.questData, obs)) return "mission en cours";
        }
        return null;
    }

    static bool InCentralThird(Vector2 viewport) =>
        viewport.x >= CentralMin && viewport.x <= CentralMax && viewport.y >= CentralMin && viewport.y <= CentralMax;

    /// <summary>Largest on-screen extent of the bounds (height, or width scaled by the aspect), in screen heights.</summary>
    float ApparentSize(Camera cam, Bounds b)
    {
        Vector3 c = b.center, e = b.extents;
        int n = 0;
        for (int i = 0; i < 8; i++)
            corners[n++] = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        int front = 0;
        for (int i = 0; i < 8; i++)
        {
            Vector3 vp = cam.WorldToViewportPoint(corners[i]);
            if (vp.z <= 0f) continue;
            front++;
            minX = Mathf.Min(minX, vp.x); maxX = Mathf.Max(maxX, vp.x);
            minY = Mathf.Min(minY, vp.y); maxY = Mathf.Max(maxY, vp.y);
        }
        if (front == 0) return 0f;
        return Mathf.Max(maxY - minY, (maxX - minX) * cam.aspect);
    }

    /// <summary>
    /// Nothing in view: an unnoted species close by is heard (rough direction), once per species per
    /// <see cref="HearCooldown"/>. Never recorded.
    /// </summary>
    void TryHear()
    {
        if (Time.time < CueUntil || FaunaNotebook.Instance == null) return;
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null || !c.isActiveAndEnabled || (c.Life != null && c.Life.IsDead)) continue;
            CreatureSpeciesId species = FaunaNotebook.SpeciesOf(c);
            if (species == CreatureSpeciesId.Unknown || FaunaNotebook.Instance.Knows(species)) continue;
            Vector3 d = c.transform.position - player.position;
            if (d.sqrMagnitude > HearRadius * HearRadius) continue;
            if (lastHeard.TryGetValue(species, out float t) && Time.time - t < HearCooldown) continue;
            lastHeard[species] = Time.time;
            Cue = $"Vous entendez quelque chose dans les fourrés, {Direction(d)}…";
            CueUntil = Time.time + CueDuration;
            return;
        }
    }

    static string Direction(Vector3 d)
    {
        float a = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        if (a < 0f) a += 360f;
        string[] names = { "au nord", "au nord-est", "à l'est", "au sud-est", "au sud", "au sud-ouest", "à l'ouest", "au nord-ouest" };
        return names[Mathf.RoundToInt(a / 45f) % 8];
    }

    /// <summary>Nothing new: no gauge, a short « déjà noté » then silence for this species.</summary>
    void ShowKnown()
    {
        Progress = 0f;
        Novelty = null;
        if (!knownShownSince.TryGetValue(TargetSpecies, out float since) || Time.time - since > KnownMessageDuration + KnownMessageCooldown)
        {
            since = Time.time;
            knownShownSince[TargetSpecies] = since;
        }
        CurrentStatus = Time.time - since <= KnownMessageDuration ? Status.Known : Status.Idle;
    }

    void StartObservation(CreatureBrain creature)
    {
        Target = creature;
        TargetSpecies = FaunaNotebook.SpeciesOf(creature);
        Progress = 0f;
        everNoticed = false;
        Novelty = null;
        behaviours.Clear();
    }

    void ResetObservation()
    {
        Target = null;
        TargetSpecies = CreatureSpeciesId.Unknown;
        Progress = 0f;
        CurrentStatus = Status.Idle;
        Novelty = null;
        framed = false;
        behaviours.Clear();
    }

    void Complete()
    {
        CreatureBrain creature = Target;
        lastSightingTime[creature.GetInstanceID()] = Time.time;
        LastNovelty = Novelty;
        LastNoveltySpecies = TargetSpecies;
        FaunaNotebook.Instance.Record(new FaunaObservation
        {
            Creature = creature,
            Species = TargetSpecies,
            Position = creature.transform.position,
            Distance = lastDistance,
            Range = lastRange,
            Noticed = everNoticed,
            Behaviours = new List<string>(behaviours),
            Measured = false
        });
        // Read by the HUD toast during Record only.
        LastNovelty = null;
        ResetObservation();
    }

    bool OnCooldown(CreatureBrain c)
    {
        return lastSightingTime.TryGetValue(c.GetInstanceID(), out float t) && Time.time - t < IndividualCooldown;
    }

    static float RangeFor(Bounds bounds)
    {
        float size = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
        return Mathf.Clamp(RangeBase + size * RangePerMeter, RangeMin, RangeMax);
    }

    bool TryGetBounds(CreatureBrain c, out Bounds bounds)
    {
        bounds = default;
        int id = c.GetInstanceID();
        if (!renderersCache.TryGetValue(id, out Renderer[] renderers) || renderers == null)
        {
            renderers = c.GetComponentsInChildren<Renderer>();
            renderersCache[id] = renderers;
        }
        bool any = false;
        foreach (Renderer r in renderers)
        {
            if (r == null || !r.enabled || !(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
            if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return any;
    }

    /// <summary>Body points sampled per creature (bones of its skinned meshes).</summary>
    const int MaxSamplePoints = 24;
    /// <summary>Visible body points needed (or all of them if fewer).</summary>
    const int MinVisiblePoints = 3;
    /// <summary>Stop testing once this many points are seen (sight lines are not free).</summary>
    const int MaxVisiblePointsTested = 8;

    /// <summary>
    /// The body is seen: enough of its sample points (bones: legs, neck, head,
    /// tail...) are inside the inner viewport with nothing solid in between.
    /// Bones rather than the bounds box, whose corners are mostly empty air.
    /// Gives the mean viewport position of the visible points.
    /// </summary>
    bool TryGetVisibleBody(Camera cam, CreatureBrain creature, Bounds bounds, out Vector2 visibleCentre)
    {
        visibleCentre = Vector2.zero;
        Transform[] points = SamplePoints(creature);
        Vector3 eye = cam.transform.position;
        if (points.Length == 0)
        {
            if (!InInnerViewport(cam, bounds.center, out Vector2 centre) || !ClearLine(eye, bounds.center, creature.transform)) return false;
            visibleCentre = centre;
            return true;
        }
        int visible = 0;
        foreach (Transform point in points)
        {
            if (visible >= MaxVisiblePointsTested) break; // enough to place the centre, saves sight tests
            if (point == null) continue;
            if (!InInnerViewport(cam, point.position, out Vector2 vp)) continue;
            if (!ClearLine(eye, point.position, creature.transform)) continue;
            visibleCentre += vp;
            visible++;
        }
        if (visible == 0 || visible < Mathf.Min(MinVisiblePoints, points.Length)) return false;
        visibleCentre /= visible;
        return true;
    }

    static bool InInnerViewport(Camera cam, Vector3 world, out Vector2 viewport)
    {
        Vector3 vp = cam.WorldToViewportPoint(world);
        viewport = vp;
        return vp.z > 0f && vp.x >= ViewportMargin && vp.x <= 1f - ViewportMargin
            && vp.y >= ViewportMargin && vp.y <= 1f - ViewportMargin;
    }

    /// <summary>Up to <see cref="MaxSamplePoints"/> bones spread over the skeleton (cached).</summary>
    Transform[] SamplePoints(CreatureBrain creature)
    {
        int id = creature.GetInstanceID();
        if (bonesCache.TryGetValue(id, out Transform[] cached)) return cached;
        var bones = new List<Transform>();
        foreach (SkinnedMeshRenderer smr in creature.GetComponentsInChildren<SkinnedMeshRenderer>())
            foreach (Transform bone in smr.bones)
                if (bone != null && !bones.Contains(bone)) bones.Add(bone);
        var sampled = new Transform[Mathf.Min(MaxSamplePoints, bones.Count)];
        for (int i = 0; i < sampled.Length; i++)
            sampled[i] = bones[i * bones.Count / sampled.Length];
        bonesCache[id] = sampled;
        return sampled;
    }

    /// <summary>
    /// Really seen: nothing solid between two points (the player and the creature itself do not
    /// block), and no dense vegetation either (<see cref="FoliageOcclusion"/>: leaves have no
    /// collider). The stealth mode silhouette shows a creature through the scenery, but that is
    /// not an observation. The scanner does not use this (it records at once).
    /// </summary>
    bool ClearLine(Vector3 from, Vector3 to, Transform creature)
    {
        Vector3 dir = to - from;
        float length = dir.magnitude;
        if (length < 0.01f) return true;
        int count = Physics.RaycastNonAlloc(from, dir / length, hits, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Transform t = hits[i].transform;
            if (t == null) continue;
            if (t.IsChildOf(creature) || t.IsChildOf(player)) continue;
            return false;
        }
        return !FoliageOcclusion.IsBlocked(from, to, player.position + Vector3.up * 1.5f);
    }

    // ===== Scanner / dev =====

    /// <summary>Records an observation immediately (scanner, dev console). False if not possible.</summary>
    public bool CompleteNow(CreatureBrain creature, bool measured, bool noticed, IEnumerable<string> extraBehaviours)
    {
        if (creature == null || FaunaNotebook.Instance == null) return false;
        CreatureSpeciesId species = FaunaNotebook.SpeciesOf(creature);
        if (species == CreatureSpeciesId.Unknown) return false;

        var seen = new List<string>();
        FaunaBehaviourReader.Read(creature, seen);
        if (extraBehaviours != null)
            foreach (string b in extraBehaviours)
                if (!seen.Contains(b)) seen.Add(b);

        float distance = player != null ? Vector3.Distance(player.position, creature.transform.position) : 0f;
        float range = TryGetBounds(creature, out Bounds bounds) ? RangeFor(bounds) : RangeMax;
        lastSightingTime[creature.GetInstanceID()] = Time.time;
        if (Target == creature) ResetObservation();
        FaunaNotebook.Instance.Record(new FaunaObservation
        {
            Creature = creature,
            Species = species,
            Position = creature.transform.position,
            Distance = distance,
            Range = range,
            Noticed = noticed,
            Behaviours = seen,
            Measured = measured
        });
        return true;
    }

    public string DevCompleteNearest()
    {
        if (player == null)
        {
            PlayerControllerCC controller = PlayerRegistry.Local;
            if (controller != null) player = controller.transform;
        }
        if (player == null) return "Joueur introuvable";

        CreatureBrain nearest = null;
        float best = float.MaxValue;
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null || FaunaNotebook.SpeciesOf(c) == CreatureSpeciesId.Unknown) continue;
            float d = (c.transform.position - player.position).sqrMagnitude;
            if (d < best) { best = d; nearest = c; }
        }
        if (nearest == null) return "Aucune créature connue à proximité";
        CompleteNow(nearest, false, false, null);
        return $"Observation enregistrée : {FaunaSpeciesRegistry.DisplayName(FaunaNotebook.SpeciesOf(nearest))} à {Mathf.Sqrt(best):0} m";
    }
}
