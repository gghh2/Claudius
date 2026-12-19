using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Bruissement de feuillage au passage : à chaque pas d'un joueur (<see cref="FootstepSystem.Stepped"/>),
/// mesure la végétation basse autour du corps (détails de terrain « feuillus » : fougères, plantes,
/// buissons, bruyère ; arbres de terrain du sous-bois : gunneras, fougères, prêles, buissons, plantes
/// alien) et joue un frôlement 3D d'autant plus fort que le massif est dense et que le joueur va vite.
///
/// Sons : Resources/Audio/FoliageRustle/* (demande S44 dans SOUND_REQUESTS). En attendant, repli sur
/// les pas « herbe » de la banque par défaut, aigus et discrets. Prêt pour le multi : tous les
/// FootstepSystem de la scène sont suivis (balayage toutes les 2 s), chacun a son propre son.
/// Coût : rien hors des pas ; par pas, quelques lectures de détails (3×3 cellules par couche feuillue)
/// et une case de grille. La grille des arbres du sous-bois est construite une fois par tuile de
/// terrain, au premier pas dessus (copie de treeInstances : quelques dizaines de ms, une fois).
/// Créé automatiquement au lancement.
/// </summary>
public class FoliageRustle : MonoBehaviour
{
    const string ClipFolder = "Audio/FoliageRustle";
    const float TreeCell = 4f;

    [Tooltip("Rayon (m) autour du corps où un arbre du sous-bois compte comme frôlé.")]
    public float treeRadius = 1.1f;
    [Tooltip("Densité (0..1) en dessous de laquelle rien ne bruisse.")]
    [Range(0f, 1f)] public float threshold = 0.15f;
    [Tooltip("Volume max (densité 1, à la course).")]
    [Range(0f, 1f)] public float maxVolume = 0.5f;
    [Tooltip("Vitesse (m/s) du joueur qui donne le volume plein.")]
    public float fullSpeed = 5f;
    [Tooltip("Distance d'écoute max (m, atténuation linéaire).")]
    public float maxDistance = 14f;

    // Noms (minuscules) des prototypes qui bruissent : détails et arbres du sous-bois.
    static readonly string[] LeafyNames = { "fern", "plant", "bush", "heather", "gunnera", "horsetail", "pyrrosia", "alien_plant", "fiddlehead", "cycad" };

    sealed class PlayerSource
    {
        public Transform body;
        public System.Action handler;
        public AudioSource source;
        public Vector3 lastPosition;
        public float lastTime;
    }

    sealed class TerrainCache
    {
        public int[] leafyDetailLayers;
        public Dictionary<long, List<Vector2>> trees; // null tant que non construite
    }

    readonly Dictionary<FootstepSystem, PlayerSource> players = new Dictionary<FootstepSystem, PlayerSource>();
    readonly List<FootstepSystem> deadPlayers = new List<FootstepSystem>();
    readonly Dictionary<TerrainData, TerrainCache> caches = new Dictionary<TerrainData, TerrainCache>();
    AudioClip[] clips;
    bool fallbackClips;
    float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void EnsureInstance()
    {
        if (FindFirstObjectByType<FoliageRustle>() != null) return;
        var go = new GameObject("FoliageRustle");
        go.AddComponent<FoliageRustle>();
        DontDestroyOnLoad(go);
    }

    void Awake()
    {
        clips = Resources.LoadAll<AudioClip>(ClipFolder);
        if (clips == null || clips.Length == 0)
        {
            clips = GrassStepClips();
            fallbackClips = true;
        }
        if (clips == null || clips.Length == 0) enabled = false;
    }

    static AudioClip[] GrassStepClips()
    {
        var bank = FootstepSoundBank.LoadDefault();
        if (bank == null || bank.surfaceAudio == null) return null;
        foreach (var m in bank.surfaceAudio)
            if (m != null && m.surfaceName != null && m.surfaceName.ToLowerInvariant().Contains("grass") && m.audioClips != null && m.audioClips.Length > 0)
                return m.audioClips;
        return null;
    }

    void Update()
    {
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + 2f;
        ScanPlayers();
    }

    void OnDestroy()
    {
        foreach (var kv in players) if (kv.Key != null) kv.Key.Stepped -= kv.Value.handler;
        players.Clear();
    }

    void ScanPlayers()
    {
        deadPlayers.Clear();
        foreach (var kv in players) if (kv.Key == null || kv.Value.body == null) deadPlayers.Add(kv.Key);
        foreach (var gone in deadPlayers)
        {
            var p = players[gone];
            if (gone != null) gone.Stepped -= p.handler;
            if (p.source != null) Destroy(p.source.gameObject);
            players.Remove(gone);
        }
        foreach (var steps in FindObjectsByType<FootstepSystem>(FindObjectsSortMode.None))
        {
            if (players.ContainsKey(steps)) continue;
            var controller = steps.GetComponentInParent<CharacterController>();
            var player = new PlayerSource { body = controller != null ? controller.transform : steps.transform };
            player.lastPosition = player.body.position;
            player.lastTime = Time.time;
            player.source = CreateSource();
            player.handler = () => OnStepped(player);
            steps.Stepped += player.handler;
            players[steps] = player;
        }
    }

    AudioSource CreateSource()
    {
        var go = new GameObject("RustleSource");
        go.transform.SetParent(transform, false);
        var s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.spatialBlend = 1f;
        s.rolloffMode = AudioRolloffMode.Linear;
        s.minDistance = 1.5f;
        s.maxDistance = maxDistance;
        s.dopplerLevel = 0f;
        s.priority = 200;
        return s;
    }

    void OnStepped(PlayerSource player)
    {
        if (player.body == null || player.source == null) return;
        Vector3 p = player.body.position;
        float dt = Mathf.Max(Time.time - player.lastTime, 0.05f);
        float speed = new Vector2(p.x - player.lastPosition.x, p.z - player.lastPosition.z).magnitude / dt;
        player.lastPosition = p;
        player.lastTime = Time.time;

        float density = Density(p);
        if (density < threshold) return;
        float pace = Mathf.Clamp01(speed / fullSpeed);
        float volume = maxVolume * Mathf.Clamp01(density) * Mathf.Lerp(0.45f, 1f, pace);
        if (fallbackClips) volume *= 0.5f;
        if (AudioDistanceManager.Instance != null) volume *= AudioDistanceManager.Instance.GetCurrentMultiplier();

        var src = player.source;
        src.transform.position = p + Vector3.up * 0.6f;
        src.pitch = fallbackClips ? Random.Range(1.5f, 1.9f) : Random.Range(0.9f, 1.1f);
        src.PlayOneShot(clips[Random.Range(0, clips.Length)], volume);
    }

    /// <summary>Densité de feuillage bas (0..1+) autour d'un point.</summary>
    float Density(Vector3 p)
    {
        Terrain terrain = TerrainAt(p);
        if (terrain == null || terrain.terrainData == null) return 0f;
        TerrainData data = terrain.terrainData;
        TerrainCache cache = CacheFor(data);
        Vector3 local = p - terrain.transform.position;
        float density = 0f;

        // Détails feuillus : 3×3 cellules autour du joueur.
        if (cache.leafyDetailLayers.Length > 0 && data.detailResolution > 0)
        {
            int res = data.detailResolution;
            int cx = Mathf.FloorToInt(local.x / data.size.x * res);
            int cz = Mathf.FloorToInt(local.z / data.size.z * res);
            int x0 = Mathf.Clamp(cx - 1, 0, res - 3), z0 = Mathf.Clamp(cz - 1, 0, res - 3);
            int sum = 0;
            foreach (int layer in cache.leafyDetailLayers)
            {
                int[,] cells = data.GetDetailLayer(x0, z0, 3, 3, layer);
                foreach (int c in cells) sum += c;
            }
            density += sum / 18f; // ~2 touffes par cellule sur 9 cellules = 1
        }

        // Arbres du sous-bois à portée du corps.
        if (cache.trees == null) cache.trees = BuildTreeGrid(terrain);
        Vector2 q = new Vector2(p.x, p.z);
        int gx = Mathf.FloorToInt(q.x / TreeCell), gz = Mathf.FloorToInt(q.y / TreeCell);
        float r2 = treeRadius * treeRadius;
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!cache.trees.TryGetValue(Key(gx + dx, gz + dz), out var list)) continue;
                foreach (var t in list) if ((t - q).sqrMagnitude < r2) density += 0.6f;
            }
        return density;
    }

    static Terrain TerrainAt(Vector3 p)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.transform.position, s = t.terrainData.size;
            if (p.x >= o.x && p.x < o.x + s.x && p.z >= o.z && p.z < o.z + s.z) return t;
        }
        return null;
    }

    TerrainCache CacheFor(TerrainData data)
    {
        if (caches.TryGetValue(data, out var cache)) return cache;
        var layers = new List<int>();
        DetailPrototype[] details = data.detailPrototypes;
        for (int i = 0; i < details.Length; i++)
        {
            var d = details[i];
            string n = d.prototype != null ? d.prototype.name : d.prototypeTexture != null ? d.prototypeTexture.name : null;
            if (IsLeafy(n)) layers.Add(i);
        }
        cache = new TerrainCache { leafyDetailLayers = layers.ToArray() };
        caches[data] = cache;
        return cache;
    }

    static Dictionary<long, List<Vector2>> BuildTreeGrid(Terrain terrain)
    {
        var grid = new Dictionary<long, List<Vector2>>();
        TerrainData data = terrain.terrainData;
        TreePrototype[] protos = data.treePrototypes;
        var leafy = new bool[protos.Length];
        bool any = false;
        for (int i = 0; i < protos.Length; i++)
        {
            leafy[i] = protos[i].prefab != null && IsLeafy(protos[i].prefab.name);
            any |= leafy[i];
        }
        if (!any) return grid;
        Vector3 origin = terrain.transform.position, size = data.size;
        foreach (TreeInstance t in data.treeInstances)
        {
            if (t.prototypeIndex < 0 || t.prototypeIndex >= leafy.Length || !leafy[t.prototypeIndex]) continue;
            var w = new Vector2(origin.x + t.position.x * size.x, origin.z + t.position.z * size.z);
            long k = Key(Mathf.FloorToInt(w.x / TreeCell), Mathf.FloorToInt(w.y / TreeCell));
            if (!grid.TryGetValue(k, out var list)) { list = new List<Vector2>(4); grid[k] = list; }
            list.Add(w);
        }
        return grid;
    }

    static bool IsLeafy(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        string n = name.ToLowerInvariant();
        foreach (var k in LeafyNames) if (n.Contains(k)) return true;
        return false;
    }

    static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
}
