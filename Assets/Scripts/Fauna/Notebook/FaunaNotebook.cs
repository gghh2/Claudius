using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Result of a completed observation (by eye or by the scanner).</summary>
public struct FaunaObservation
{
    public CreatureBrain Creature;
    public CreatureSpeciesId Species;
    public Vector3 Position;
    public float Distance;
    /// <summary>Range for this species: Distance / Range gives the closeness.</summary>
    public float Range;
    public bool Noticed;
    public List<string> Behaviours;
    /// <summary>Exact measurement (scanner): size shown with "mesuré".</summary>
    public bool Measured;
}

/// <summary>
/// Fauna notebook (« carnet de faune ») : one page per observed species with
/// a sketch drawn from the live creature (<see cref="FaunaSketchRenderer"/>)
/// and field notes (size, behaviours, places, times, sightings).
///
/// Persistent singleton, created automatically (nothing to place in a scene).
/// Observations come from <see cref="FaunaObservationTracker"/> (plain
/// observation) and optionally from the fauna scanner. Saved with the game
/// through <see cref="CaptureSaveData"/> / <see cref="ApplySaveData"/>.
/// </summary>
public class FaunaNotebook : MonoBehaviour
{
    public static FaunaNotebook Instance { get; private set; }

    /// <summary>Place id of a sighting far from any QuestZone.</summary>
    public const string WildPlaceId = "wild";

    /// <summary>Beyond this distance (m) a sighting belongs to no zone (same rule as FaunaLore).</summary>
    const float MaxZoneDistance = 150f;
    /// <summary>A new sketch replaces the stored one only if clearly better.</summary>
    const float SketchReplaceMargin = 0.15f;
    const string FallbackSketchPath = "Fauna/Sketches/";

    /// <summary>Raised after an entry changed (species, true if it is a new species).</summary>
    public static event Action<CreatureSpeciesId, bool> EntryUpdated;
    /// <summary>Raised for every recorded observation (OBSERVE quests listen to it).</summary>
    public static event Action<FaunaObservation> Observed;
    /// <summary>Raised after a save was applied (whole notebook replaced).</summary>
    public static event Action Reloaded;

    readonly List<FaunaNotebookEntry> entries = new List<FaunaNotebookEntry>();
    readonly Dictionary<CreatureSpeciesId, Texture2D> sketchCache = new Dictionary<CreatureSpeciesId, Texture2D>();
    readonly Dictionary<CreatureSpeciesId, Texture2D> fallbackCache = new Dictionary<CreatureSpeciesId, Texture2D>();

    public IReadOnlyList<FaunaNotebookEntry> Entries => entries;

    /// <summary>
    /// Credits paid by the observation being recorded (new species / new behaviours, see
    /// <see cref="QuestRewardScale"/>); valid during <see cref="EntryUpdated"/>, for the toast.
    /// </summary>
    public int LastReward { get; private set; }

    // ===== Bootstrap =====

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { EntryUpdated = null; Observed = null; Reloaded = null; Instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("FaunaNotebook");
        go.AddComponent<FaunaNotebook>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        if (transform.parent != null) transform.SetParent(null);
        DontDestroyOnLoad(gameObject);

        gameObject.AddComponent<FaunaObservationTracker>();
        gameObject.AddComponent<FaunaObservationHUD>();
        gameObject.AddComponent<FaunaNotebookUI>();
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        if (Instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        ClearSketchCache();
        Instance = null;
    }

    /// <summary>Back to the main menu: the next game (new or loaded) starts from an empty notebook.</summary>
    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == SceneNames.MainMenu) Clear();
    }

    // ===== Queries =====

    public static CreatureSpeciesId SpeciesOf(CreatureBrain creature)
    {
        if (creature == null) return CreatureSpeciesId.Unknown;
        CreatureLife life = creature.Life;
        if (life != null && life.IsBound && life.Species != CreatureSpeciesId.Unknown) return life.Species;
        return CreatureSpecies.Identify(creature);
    }

    public FaunaNotebookEntry Find(CreatureSpeciesId species)
    {
        string key = FaunaSpeciesRegistry.Id(species);
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].species == key) return entries[i];
        return null;
    }

    public bool Knows(CreatureSpeciesId species) => Find(species) != null;

    /// <summary>Shown when K is pressed without the notebook.</summary>
    public const string MissingNotebookMessage = "Il vous faut un carnet du naturaliste (chez un naturaliste, un chasseur, un explorateur...).";

    /// <summary>
    /// The player owns the « carnet du naturaliste » (EquipmentCatalog.NaturalistGuide): the notebook opens (K),
    /// observations are noted. Outside the Game scene (no PlayerEquipment): true.
    /// Saves from before the merge (2026-12-18): a notebook that already holds pages means the player had it, the
    /// object is given back (equipment is never removed, so this only ever repairs an old save).
    /// </summary>
    public static bool PlayerHasNotebook
    {
        get
        {
            PlayerEquipment equipment = PlayerRegistry.LocalEquipment;
            if (equipment == null || equipment.Has(EquipmentCatalog.NaturalistGuide)) return true;
            if (Instance != null && Instance.entries.Count > 0)
            {
                equipment.Grant(EquipmentCatalog.NaturalistGuide);
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// What an observation of <paramref name="species"/> showing <paramref name="behaviours"/>
    /// at <paramref name="position"/> would add to the notebook, as a short French phrase
    /// (« nouvelle espèce », « nouveau comportement : boit », « nouveau lieu : ... »,
    /// « meilleure esquisse »). Null: nothing new, the page already says it all.
    /// </summary>
    public string Novelty(CreatureSpeciesId species, IEnumerable<string> behaviours, Vector3 position, float sketchQuality)
    {
        FaunaNotebookEntry entry = Find(species);
        if (entry == null) return "nouvelle espèce";
        if (behaviours != null)
            foreach (string b in behaviours)
                if (!entry.behaviours.Contains(b)) return "nouveau comportement : " + FaunaBehaviourReader.Label(b);
        string place = PlaceIdAt(position);
        if (!entry.places.Contains(place)) return "nouveau lieu : " + DescribePlace(place);
        if (string.IsNullOrEmpty(entry.sketchPng)) return "première esquisse";
        if (sketchQuality > entry.sketchQuality + SketchReplaceMargin) return "meilleure esquisse";
        return null;
    }

    /// <summary>Entries in index order (the order of <see cref="FaunaSpeciesRegistry.All"/>).</summary>
    public List<FaunaNotebookEntry> OrderedEntries()
    {
        var ordered = new List<FaunaNotebookEntry>();
        foreach (CreatureSpeciesId s in FaunaSpeciesRegistry.All)
        {
            FaunaNotebookEntry e = Find(s);
            if (e != null) ordered.Add(e);
        }
        return ordered;
    }

    /// <summary>Runtime sketch of the species, else the baked fallback, else null.</summary>
    public Texture2D GetSketch(CreatureSpeciesId species)
    {
        if (sketchCache.TryGetValue(species, out Texture2D cached) && cached != null) return cached;
        FaunaNotebookEntry entry = Find(species);
        if (entry != null && !string.IsNullOrEmpty(entry.sketchPng))
        {
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { wrapMode = TextureWrapMode.Clamp };
                if (tex.LoadImage(Convert.FromBase64String(entry.sketchPng), true))
                {
                    sketchCache[species] = tex;
                    return tex;
                }
                Destroy(tex);
            }
            catch (FormatException)
            {
                Debug.LogWarning($"[FaunaNotebook] Esquisse illisible pour {species}, esquisse par defaut utilisee.");
            }
        }
        return GetFallbackSketch(species);
    }

    /// <summary>Sketch baked in the editor (Resources/Fauna/Sketches/&lt;species_id&gt;.png).</summary>
    public Texture2D GetFallbackSketch(CreatureSpeciesId species)
    {
        if (fallbackCache.TryGetValue(species, out Texture2D tex)) return tex;
        tex = Resources.Load<Texture2D>(FallbackSketchPath + FaunaSpeciesRegistry.Id(species));
        fallbackCache[species] = tex;
        return tex;
    }

    // ===== Recording =====

    /// <summary>
    /// Records a completed observation: new page or update, sketch drawn from
    /// the live creature when the page has none or this one is better.
    /// </summary>
    public void Record(FaunaObservation obs)
    {
        if (obs.Species == CreatureSpeciesId.Unknown || !PlayerHasNotebook) return;   // nothing to write in
        float now = GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

        FaunaNotebookEntry entry = Find(obs.Species);
        bool isNew = entry == null;
        if (isNew)
        {
            entry = new FaunaNotebookEntry { species = FaunaSpeciesRegistry.Id(obs.Species), firstSeenMinutes = now };
            entries.Add(entry);
        }

        entry.sightings++;
        entry.lastSeenMinutes = now;
        if (obs.Noticed) entry.noticedCount++;
        int newBehaviours = 0;
        if (obs.Behaviours != null)
            foreach (string b in obs.Behaviours)
                if (!entry.behaviours.Contains(b)) { entry.behaviours.Add(b); newBehaviours++; }

        string place = PlaceIdAt(obs.Position);
        if (!entry.places.Contains(place)) entry.places.Add(place);

        GameObject body = obs.Creature != null ? obs.Creature.gameObject : null;
        if (body != null && (obs.Measured || !entry.measured || entry.heightM <= 0f)
            && FaunaSketchRenderer.Measure(body, out float height, out float length))
        {
            if (obs.Measured || !entry.measured)
            {
                entry.heightM = height;
                entry.lengthM = length;
                entry.measured |= obs.Measured;
            }
        }

        float quality = SketchQuality(obs);
        if (body != null && (string.IsNullOrEmpty(entry.sketchPng) || quality > entry.sketchQuality + SketchReplaceMargin))
            TryDrawSketch(entry, obs.Species, body, quality, now);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna))
            Debug.Log($"[FaunaNotebook] {obs.Species} : observation {entry.sightings} ({string.Join(", ", entry.behaviours)}), {DescribePlace(place)}");
        LastReward = DiscoveryReward(isNew, newBehaviours);
        if (LastReward > 0 && PlayerRegistry.LocalWallet != null) PlayerRegistry.LocalWallet.AddCredits(LastReward, notify: false);
        EntryUpdated?.Invoke(obs.Species, isNew);
        LastReward = 0;
        Observed?.Invoke(obs);
    }

    /// <summary>
    /// Discovery bonus, paid once: the notebook (saved with the game) already knows what is
    /// noted, so a species or behaviour already on its page pays nothing. The behaviours seen
    /// on the very first sighting are part of the species discovery (no extra bonus).
    /// </summary>
    static int DiscoveryReward(bool newSpecies, int newBehaviours)
    {
        if (newSpecies) return QuestRewardScale.FAUNA_NEW_SPECIES;
        return newBehaviours * QuestRewardScale.FAUNA_NEW_BEHAVIOUR;
    }

    /// <summary>Closer and unnoticed = better sketch.</summary>
    static float SketchQuality(FaunaObservation obs) => SketchQuality(obs.Distance, obs.Range, obs.Noticed);

    public static float SketchQuality(float distance, float range, bool noticed)
    {
        float closeness = range > 0f ? 1f - Mathf.Clamp01(distance / range) : 0.5f;
        return closeness * 0.5f + (noticed ? 0f : 0.5f);
    }

    void TryDrawSketch(FaunaNotebookEntry entry, CreatureSpeciesId species, GameObject body, float quality, float now)
    {
        Texture2D sketch = null;
        try
        {
            sketch = FaunaSketchRenderer.Capture(body, body.GetInstanceID() ^ Mathf.RoundToInt(now));
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[FaunaNotebook] Esquisse impossible pour {species} : {e.Message}");
        }
        if (sketch == null) return;

        entry.sketchPng = Convert.ToBase64String(sketch.EncodeToPNG());
        entry.sketchQuality = quality;
        entry.sketchMinutes = now;
        if (sketchCache.TryGetValue(species, out Texture2D old) && old != null) Destroy(old);
        sketchCache[species] = sketch;
    }

    // ===== Places =====

    public static string PlaceIdAt(Vector3 position)
    {
        QuestZone zone = QuestManagerHelper.FindClosestZoneTo(position);
        if (zone == null || (zone.transform.position - position).sqrMagnitude > MaxZoneDistance * MaxZoneDistance)
            return WildPlaceId;
        return zone.zoneName;
    }

    public static string DescribePlace(string placeId)
    {
        if (placeId == WildPlaceId) return "en pleine nature";
        QuestZone zone = QuestZone.FindById(placeId);
        return zone != null ? zone.DisplayName : TextFormatter.FormatName(placeId);
    }

    // ===== Save / load =====

    public static FaunaNotebookSaveData CaptureSaveData()
    {
        var data = new FaunaNotebookSaveData();
        if (Instance != null) data.entries.AddRange(Instance.entries);
        return data;
    }

    /// <summary>Null (old save): empty notebook.</summary>
    public static void ApplySaveData(FaunaNotebookSaveData data)
    {
        if (Instance == null) Bootstrap();
        Instance.Clear();
        if (data != null && data.entries != null)
            foreach (FaunaNotebookEntry e in data.entries)
                if (e != null && !string.IsNullOrEmpty(e.species)) Instance.entries.Add(e);
        Reloaded?.Invoke();
    }

    public void Clear()
    {
        entries.Clear();
        ClearSketchCache();
    }

    void ClearSketchCache()
    {
        foreach (Texture2D tex in sketchCache.Values)
            if (tex != null) Destroy(tex);
        sketchCache.Clear();
    }

    // ===== Dev =====

    /// <summary>DevConsole: completes an observation of the creature nearest to the player.</summary>
    public string DevObserveNearest()
    {
        FaunaObservationTracker tracker = GetComponent<FaunaObservationTracker>();
        return tracker != null ? tracker.DevCompleteNearest() : "Tracker absent";
    }
}
