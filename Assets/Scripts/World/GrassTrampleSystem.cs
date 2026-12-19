using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Herbe piétinée : une texture globale (128 m autour de la caméra, 0,25 m/texel) mémorise où
/// l'herbe est couchée et dans quel sens ; le shader « Claudius/FoliageURP » la lit au vertex.
/// Chaque pas (événements <see cref="CharacterFootsteps.Stepped"/> : PNJ, compagnon, créatures, et
/// <see cref="FootstepSystem.Stepped"/> : le joueur, qui n'a pas de CharacterFootsteps)
/// pose un tampon dont la taille dépend du gabarit du personnage (pied + corps), puis l'herbe
/// se relève en <see cref="recoverySeconds"/>. Tout se fait sur GPU en une passe plein écran
/// de 512², ~10 fois par seconde au plus : aucun parcours d'instances côté CPU.
///
/// En plus des pas, des « interacteurs » couchent l'herbe sous leur corps en continu (y compris
/// à l'arrêt : un ours couché aplatit son lit d'herbe). La faune dont l'emprise au sol dépasse
/// <see cref="minCreatureFootprint"/> s'inscrit d'elle-même (ours, dinosaures ; pas les lapins) ;
/// tout autre objet peut s'inscrire via <see cref="RegisterInteractor"/>. À chaque mise à jour,
/// seuls les <see cref="MaxInteractors"/> plus proches de la caméra posent un tampon, et seulement
/// s'ils ont bougé (ou pour entretenir l'empreinte) : coût GPU borné, quel que soit leur nombre.
///
/// Frôlement (canal alpha) : les <see cref="MaxBrushers"/> personnages à pas les plus proches de la
/// caméra (joueur, PNJ, bêtes) posent à chaque mise à jour un tampon « frôlement seul » qui n'écrase
/// pas l'herbe ; tout tampon l'alimente aussi. Il retombe en <see cref="brushRecoverySeconds"/> :
/// fougères, buissons et feuillages bas (propriété _Brush de FoliageURP) s'écartent au passage puis
/// reviennent en oscillant.
/// Créé automatiquement au lancement.
/// </summary>
public class GrassTrampleSystem : MonoBehaviour
{
    static readonly int ParamsId = Shader.PropertyToID("_ClaudiusTrampleParams");
    static readonly int TexId = Shader.PropertyToID("_ClaudiusTrampleTex");
    static readonly int ScrollId = Shader.PropertyToID("_Scroll");
    static readonly int DecayId = Shader.PropertyToID("_Decay");
    static readonly int BrushDecayId = Shader.PropertyToID("_BrushDecay");
    static readonly int StampCountId = Shader.PropertyToID("_StampCount");
    static readonly int StampsId = Shader.PropertyToID("_Stamps");
    static readonly int StampDirsId = Shader.PropertyToID("_StampDirs");
    const int MaxStamps = 32;              // = taille du tableau _Stamps du shader
    /// <summary>Interacteurs (corps) tamponnés au plus par mise à jour : les plus proches de la caméra.</summary>
    public const int MaxInteractors = 8;
    /// <summary>Personnages qui frôlent le feuillage, au plus, par mise à jour : les plus proches de la caméra.</summary>
    public const int MaxBrushers = 6;
    const int FootstepStampBudget = MaxStamps - MaxInteractors - MaxBrushers; // place réservée aux corps
    const int InteractorStampBudget = MaxStamps - MaxBrushers;

    public static GrassTrampleSystem Instance { get; private set; }

    [Tooltip("Côté de la zone couverte autour de la caméra (m).")]
    [Min(16f)] public float areaSize = 128f;
    [Tooltip("Résolution de la texture (texels de côté).")]
    public int resolution = 512;
    [Tooltip("Temps pour qu'une herbe complètement couchée se relève (s).")]
    [Min(1f)] public float recoverySeconds = 45f;
    [Tooltip("Intervalle minimal entre deux mises à jour GPU (s).")]
    [Min(0f)] public float updateInterval = 0.1f;
    [Tooltip("Distance max (m) entre la caméra et un pas pris en compte.")]
    [Min(1f)] public float maxStampDistance = 60f;

    [Header("Interacteurs (corps)")]
    [Tooltip("Emprise au sol minimale (m, plus grand côté horizontal des bounds) pour qu'une créature " +
             "couche l'herbe sous son corps. Ours ~3 m, raptor ~3 m, lapin ~0,5 m.")]
    [Min(0f)] public float minCreatureFootprint = 1.2f;
    [Tooltip("Force du tampon de corps (0..1).")]
    [Range(0f, 1f)] public float interactorStrength = 0.7f;
    [Tooltip("Déplacement (m) au-delà duquel un interacteur repose son tampon.")]
    [Min(0.05f)] public float restampDistance = 0.3f;
    [Tooltip("Un interacteur immobile repose son tampon à cet intervalle (s) pour que l'herbe reste couchée.")]
    [Min(0.5f)] public float restampSeconds = 3f;

    [Header("Frôlement (feuillage qui s'écarte au passage)")]
    [Tooltip("Temps pour qu'un feuillage écarté revienne en place (s).")]
    [Min(0.2f)] public float brushRecoverySeconds = 1.2f;
    [Tooltip("Rayon du frôlement = rayon du corps × ce facteur (pleine force sur ~45 % du rayon).")]
    [Min(0.5f)] public float brushRadiusScale = 1.3f;
    [Tooltip("Rayon minimal du frôlement (m).")]
    [Min(0.1f)] public float minBrushRadius = 0.5f;
    [Tooltip("Vitesse (m/s) à partir de laquelle le frôlement est à pleine force.")]
    [Min(0.1f)] public float brushFullSpeed = 2f;
    [Tooltip("Force du frôlement à l'arrêt (0..1) : la végétation se relève presque autour d'un corps immobile.")]
    [Range(0f, 1f)] public float brushRestStrength = 0.2f;
    [Tooltip("Distance max (m) entre la caméra et un personnage qui frôle le feuillage.")]
    [Min(1f)] public float maxBrushDistance = 35f;

    RenderTexture front, back;
    Material material;
    Vector2 origin;
    bool hasOrigin;
    float pendingDecayTime;
    float lastUpdate;
    float lastStampTime = float.NegativeInfinity;
    readonly List<Vector4> stamps = new List<Vector4>(MaxStamps);
    readonly Vector4[] stampArray = new Vector4[MaxStamps];
    // Sens du mouvement de chaque tampon (frôlement seul ; zéro pour les pas et les corps).
    readonly List<Vector2> stampMoves = new List<Vector2>(MaxStamps);
    readonly Vector4[] stampDirArray = new Vector4[MaxStamps];
    readonly Dictionary<CharacterFootsteps, Vector2> sources = new Dictionary<CharacterFootsteps, Vector2>();
    float nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void EnsureInstance()
    {
        if (FindFirstObjectByType<GrassTrampleSystem>() != null) return;
        var go = new GameObject("GrassTrampleSystem");
        go.AddComponent<GrassTrampleSystem>();
        DontDestroyOnLoad(go);
    }

    /// <summary>Couche l'herbe autour d'un point. radius en m, strength 0..1.</summary>
    public static void Stamp(Vector3 position, float radius, float strength)
    {
        if (Instance != null) Instance.Enqueue(position, radius, strength);
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        var shader = Resources.Load<Shader>("GrassTrampleUpdate");
        if (shader == null || !shader.isSupported)
        {
            Debug.LogWarning("[GrassTrample] Shader GrassTrampleUpdate introuvable : piétinement désactivé.");
            enabled = false;
            return;
        }
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        front = CreateTexture();
        back = CreateTexture();
        Clear(front);
        Clear(back);
    }

    RenderTexture CreateTexture()
    {
        var rt = new RenderTexture(resolution, resolution, 0, RenderTextureFormat.ARGBHalf)
        {
            name = "GrassTrample",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            useMipMap = false
        };
        rt.Create();
        return rt;
    }

    static void Clear(RenderTexture rt)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        GL.Clear(false, true, new Color(0f, 0.5f, 0.5f, 0f));
        RenderTexture.active = previous;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        foreach (var kv in sources) if (kv.Key != null) kv.Key.Stepped -= GetHandler(kv.Key);
        foreach (var kv in players) if (kv.Key != null) kv.Key.Stepped -= kv.Value.handler;
        players.Clear();
        handlers.Clear();
        Shader.SetGlobalVector(ParamsId, Vector4.zero);
        if (front != null) front.Release();
        if (back != null) back.Release();
        if (material != null) Destroy(material);
    }

    void Update()
    {
        if (Time.unscaledTime >= nextScan) { ScanSources(); ScanCreatures(); nextScan = Time.unscaledTime + 2f; }

        var cam = Camera.main;
        if (cam == null) return;
        pendingDecayTime += Time.deltaTime;

        float texel = areaSize / resolution;
        Vector3 c = cam.transform.position;
        // Origine alignée sur les texels : pas de « nage » de la texture quand la caméra bouge.
        var newOrigin = new Vector2(Mathf.Floor(c.x / texel) * texel - areaSize * 0.5f,
                                    Mathf.Floor(c.z / texel) * texel - areaSize * 0.5f);
        if (!hasOrigin) { origin = newOrigin; hasOrigin = true; }

        bool moved = (newOrigin - origin).sqrMagnitude > 0.0001f;
        bool due = Time.time - lastUpdate >= updateInterval;
        if (due) { CollectInteractorStamps(c); CollectBrushStamps(c); }
        if (stamps.Count > 0) lastStampTime = Time.time;
        bool brushLive = Time.time - lastStampTime < brushRecoverySeconds + updateInterval * 2f;
        if (!due || (stamps.Count == 0 && !moved && !brushLive && pendingDecayTime < 1f)) { Publish(); return; }

        material.SetVector(ScrollId, (newOrigin - origin) / areaSize);
        material.SetFloat(DecayId, pendingDecayTime / recoverySeconds);
        // Plafonné à 1 : après une longue pause sans mise à jour, le frôlement est simplement effacé.
        material.SetFloat(BrushDecayId, Mathf.Min(pendingDecayTime / brushRecoverySeconds, 1f));
        int count = Mathf.Min(stamps.Count, MaxStamps);
        for (int i = 0; i < count; i++)
        {
            var s = stamps[i];
            stampArray[i] = new Vector4((s.x - newOrigin.x) / areaSize, (s.y - newOrigin.y) / areaSize, s.z / areaSize, s.w);
            Vector2 m = i < stampMoves.Count ? stampMoves[i] : Vector2.zero;
            stampDirArray[i] = new Vector4(m.x, m.y, 0f, 0f);
        }
        material.SetInt(StampCountId, count);
        if (count > 0) { material.SetVectorArray(StampsId, stampArray); material.SetVectorArray(StampDirsId, stampDirArray); }
        Graphics.Blit(front, back, material, 0);
        var tmp = front; front = back; back = tmp;

        stamps.Clear();
        stampMoves.Clear();
        origin = newOrigin;
        pendingDecayTime = 0f;
        lastUpdate = Time.time;
        Publish();
    }

    void Publish()
    {
        Shader.SetGlobalTexture(TexId, front);
        Shader.SetGlobalVector(ParamsId, new Vector4(origin.x, origin.y, areaSize, hasOrigin ? 1f : 0f));
    }

    /// <summary>Tampon de pas (le budget laisse <see cref="MaxInteractors"/> places aux corps).</summary>
    void Enqueue(Vector3 position, float radius, float strength) => Enqueue(position, radius, strength, FootstepStampBudget);

    void Enqueue(Vector3 position, float radius, float strength, int limit)
    {
        if (stamps.Count >= limit) return;
        var cam = Camera.main;
        if (cam != null && (cam.transform.position - position).sqrMagnitude > maxStampDistance * maxStampDistance) return;
        stamps.Add(new Vector4(position.x, position.z, Mathf.Max(radius, 0.1f), Mathf.Clamp01(strength)));
        stampMoves.Add(Vector2.zero);
    }

    // ---- Interacteurs : corps qui couchent l'herbe en continu ----

    sealed class Interactor
    {
        public Transform transform;
        public float radius;
        public float strength;
        public Vector3 lastStamp;
        public float lastStampTime = float.NegativeInfinity;
    }

    // Statique : un script peut s'inscrire avant que le système ne soit créé.
    static readonly Dictionary<Transform, Interactor> interactors = new Dictionary<Transform, Interactor>();

    // Vidé à chaque entrée en Play (utile si le rechargement de domaine est désactivé).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => interactors.Clear();
    readonly HashSet<CreatureBrain> measuredCreatures = new HashSet<CreatureBrain>();
    readonly List<Transform> deadInteractors = new List<Transform>();
    readonly Interactor[] nearest = new Interactor[MaxInteractors];
    readonly float[] nearestSqr = new float[MaxInteractors];

    /// <summary>
    /// Inscrit un objet qui couche l'herbe sous lui en continu (rayon en m, force 0..1).
    /// Réinscrire le même transform met à jour rayon et force. Désinscription automatique à sa destruction.
    /// </summary>
    public static void RegisterInteractor(Transform target, float radius, float strength = 0.7f)
    {
        if (target == null) return;
        if (!interactors.TryGetValue(target, out var it))
        {
            it = new Interactor { transform = target };
            interactors[target] = it;
        }
        it.radius = Mathf.Max(radius, 0.1f);
        it.strength = Mathf.Clamp01(strength);
    }

    public static void UnregisterInteractor(Transform target)
    {
        if (target != null) interactors.Remove(target);
    }

    /// <summary>
    /// Ajoute aux tampons de cette mise à jour les <see cref="MaxInteractors"/> interacteurs actifs les
    /// plus proches de la caméra, s'ils ont bougé depuis leur dernier tampon ou pour l'entretenir.
    /// </summary>
    void CollectInteractorStamps(Vector3 cameraPosition)
    {
        if (interactors.Count == 0) return;
        int found = 0;
        float maxSqr = maxStampDistance * maxStampDistance;
        deadInteractors.Clear();
        foreach (var kv in interactors)
        {
            if (kv.Key == null) { deadInteractors.Add(kv.Key); continue; }
            if (!kv.Key.gameObject.activeInHierarchy) continue;
            float d = (kv.Key.position - cameraPosition).sqrMagnitude;
            if (d > maxSqr) continue;
            // Insertion dans le top N trié (N = 8 : plus simple et plus rapide qu'un tri).
            int i = found < MaxInteractors ? found++ : MaxInteractors;
            while (i > 0 && nearestSqr[i - 1] > d)
            {
                if (i < MaxInteractors) { nearest[i] = nearest[i - 1]; nearestSqr[i] = nearestSqr[i - 1]; }
                i--;
            }
            if (i < MaxInteractors) { nearest[i] = kv.Value; nearestSqr[i] = d; }
        }
        foreach (var t in deadInteractors) interactors.Remove(t);

        float restampSqr = restampDistance * restampDistance;
        for (int i = 0; i < found; i++)
        {
            Interactor it = nearest[i];
            nearest[i] = null;
            Vector3 p = it.transform.position;
            if ((p - it.lastStamp).sqrMagnitude < restampSqr && Time.time - it.lastStampTime < restampSeconds) continue;
            it.lastStamp = p;
            it.lastStampTime = Time.time;
            Enqueue(p, it.radius, it.strength, InteractorStampBudget);
        }
    }

    // ---- Frôlement : personnages à pas proches de la caméra ----

    readonly CharacterFootsteps[] nearestBrushers = new CharacterFootsteps[MaxBrushers];
    readonly float[] nearestBrushersSqr = new float[MaxBrushers];

    // Dernière position vue de chaque corps qui frôle (vitesse et sens du mouvement).
    readonly Dictionary<Transform, Vector3> lastBrushPositions = new Dictionary<Transform, Vector3>();
    readonly List<Transform> staleBrushers = new List<Transform>();
    float lastBrushCollect = float.NegativeInfinity;
    float brushDt = 0.1f;

    /// <summary>
    /// Tampon « frôlement seul » (force négative : n'écrase pas l'herbe) sous un corps : force selon
    /// sa vitesse (faible à l'arrêt), sens = son mouvement, pour que la végétation plie vers l'avant
    /// et vers l'extérieur du passage puis se relève derrière lui.
    /// </summary>
    void AddBrushStamp(Transform body, float bodyRadius)
    {
        if (stamps.Count >= MaxStamps) return;
        Vector3 p = body.position;
        Vector2 velocity = Vector2.zero;
        if (lastBrushPositions.TryGetValue(body, out Vector3 last))
            velocity = new Vector2(p.x - last.x, p.z - last.z) / brushDt;
        lastBrushPositions[body] = p;
        float speed = velocity.magnitude;
        float pace = Mathf.Clamp01(speed / brushFullSpeed);
        Vector2 move = speed > 0.05f ? velocity / speed * pace : Vector2.zero;
        float strength = Mathf.Lerp(brushRestStrength, 1f, pace);
        if (strength <= 0.01f) return;
        stamps.Add(new Vector4(p.x, p.z, Mathf.Max(bodyRadius * brushRadiusScale, minBrushRadius), -strength));
        stampMoves.Add(move);
    }

    /// <summary>
    /// Frôlement sous les joueurs puis sous les personnages à pas les plus proches de la caméra
    /// (<see cref="MaxBrushers"/> en tout), à chaque mise à jour.
    /// </summary>
    void CollectBrushStamps(Vector3 cameraPosition)
    {
        brushDt = Mathf.Clamp(Time.time - lastBrushCollect, 0.02f, 1f);
        lastBrushCollect = Time.time;
        staleBrushers.Clear();
        foreach (var kv in lastBrushPositions) if (kv.Key == null) staleBrushers.Add(kv.Key);
        foreach (var t in staleBrushers) lastBrushPositions.Remove(t);

        // Les joueurs d'abord, toujours (prioritaires sur PNJ et bêtes).
        int budget = MaxBrushers;
        foreach (var kv in players)
        {
            Transform body = kv.Value.body;
            if (kv.Key == null || body == null || !body.gameObject.activeInHierarchy) continue;
            if (stamps.Count >= MaxStamps || budget <= 1) break; // garde au moins une place aux PNJ
            AddBrushStamp(body, kv.Value.radii.y);
            budget--;
        }
        if (sources.Count == 0) return;
        int found = 0;
        float maxSqr = maxBrushDistance * maxBrushDistance;
        foreach (var kv in sources)
        {
            CharacterFootsteps f = kv.Key;
            if (f == null || !f.isActiveAndEnabled) continue;
            float d = (f.transform.position - cameraPosition).sqrMagnitude;
            if (d > maxSqr) continue;
            int i = found < budget ? found++ : budget;
            while (i > 0 && nearestBrushersSqr[i - 1] > d)
            {
                if (i < budget) { nearestBrushers[i] = nearestBrushers[i - 1]; nearestBrushersSqr[i] = nearestBrushersSqr[i - 1]; }
                i--;
            }
            if (i < budget) { nearestBrushers[i] = f; nearestBrushersSqr[i] = d; }
        }
        for (int i = 0; i < found; i++)
        {
            CharacterFootsteps f = nearestBrushers[i];
            nearestBrushers[i] = null;
            if (stamps.Count >= MaxStamps) break;
            AddBrushStamp(f.transform, sources[f].y);
        }
    }

    /// <summary>Inscrit d'office la faune assez grosse (mesurée une fois, à sa première apparition).</summary>
    void ScanCreatures()
    {
        measuredCreatures.RemoveWhere(gone => gone == null);
        foreach (CreatureBrain brain in CreatureBrain.Active)
        {
            if (brain == null || measuredCreatures.Contains(brain)) continue;
            if (!TryGetBounds(brain.transform, out Bounds b)) continue; // pas encore de modèle : réessayer
            measuredCreatures.Add(brain);
            if (Mathf.Max(b.size.x, b.size.z) < minCreatureFootprint) continue;
            RegisterInteractor(brain.transform, InteractorRadius(b), interactorStrength);
        }
    }

    // ---- Sources : tout personnage qui a des bruits de pas ----

    readonly Dictionary<CharacterFootsteps, System.Action<Transform, Vector3>> handlers = new Dictionary<CharacterFootsteps, System.Action<Transform, Vector3>>();

    System.Action<Transform, Vector3> GetHandler(CharacterFootsteps f)
    {
        handlers.TryGetValue(f, out var h);
        return h;
    }

    // Joueurs : FootstepSystem (pas de CharacterFootsteps), corps = transform du CharacterController.
    // Tous les FootstepSystem de la scène (un seul en solo), retrouvés au balayage des 2 s.
    sealed class PlayerSource
    {
        public Transform body;
        public Vector2 radii;
        public System.Action handler;
        public bool leftFoot;
    }

    readonly Dictionary<FootstepSystem, PlayerSource> players = new Dictionary<FootstepSystem, PlayerSource>();
    readonly List<FootstepSystem> deadPlayers = new List<FootstepSystem>();

    void ScanPlayers()
    {
        deadPlayers.Clear();
        foreach (var kv in players) if (kv.Key == null || kv.Value.body == null) deadPlayers.Add(kv.Key);
        foreach (var gone in deadPlayers)
        {
            if (gone != null) gone.Stepped -= players[gone].handler;
            players.Remove(gone);
        }
        foreach (var steps in FindObjectsByType<FootstepSystem>(FindObjectsSortMode.None))
        {
            if (players.ContainsKey(steps)) continue;
            var controller = steps.GetComponentInParent<CharacterController>();
            var source = new PlayerSource { body = controller != null ? controller.transform : steps.transform };
            source.radii = MeasureRadii(source.body);
            source.handler = () => OnPlayerStepped(source);
            steps.Stepped += source.handler;
            players[steps] = source;
        }
    }

    void OnPlayerStepped(PlayerSource source)
    {
        if (source.body == null) return;
        // Le pas ne dit pas quel pied : on alterne de part et d'autre du corps. Plus léger que les PNJ
        // (le joueur est toujours sous la caméra : un sillage trop couché se voit comme un disque).
        Vector3 p = source.body.position;
        source.leftFoot = !source.leftFoot;
        Vector3 side = source.body.right * (source.leftFoot ? -0.13f : 0.13f);
        Enqueue(p + side, source.radii.x, 0.85f);    // pied
        Enqueue(p, source.radii.y, 0.4f);            // corps
    }

    void ScanSources()
    {
        ScanPlayers();
        foreach (var f in FindObjectsByType<CharacterFootsteps>(FindObjectsSortMode.None))
        {
            if (sources.ContainsKey(f)) continue;
            var radii = MeasureRadii(f.transform);
            sources[f] = radii;
            var owner = f;
            System.Action<Transform, Vector3> handler = (foot, at) => OnStepped(owner, at);
            handlers[f] = handler;
            f.Stepped += handler;
        }
    }

    void OnStepped(CharacterFootsteps owner, Vector3 at)
    {
        if (owner == null || !sources.TryGetValue(owner, out var radii)) return;
        Enqueue(at, radii.x, 1f);                               // pied
        Enqueue(owner.transform.position, radii.y, 0.75f);       // corps
    }

    /// <summary>x = rayon d'un pied, y = rayon du corps, d'après le gabarit visuel du personnage.</summary>
    static Vector2 MeasureRadii(Transform root)
    {
        if (!TryGetBounds(root, out Bounds b)) return new Vector2(0.3f, 0.4f);
        float foot = Mathf.Clamp(b.size.y * 0.12f, 0.25f, 2.5f);
        return new Vector2(foot, BodyRadius(b));
    }

    /// <summary>Rayon du tampon de corps : 70 % de la plus petite demi-largeur horizontale.</summary>
    static float BodyRadius(Bounds b) => Mathf.Clamp(Mathf.Min(b.extents.x, b.extents.z) * 0.7f, 0.35f, 4f);

    /// <summary>
    /// Rayon du tampon d'un interacteur : 80 % de la plus grande demi-largeur horizontale (le tampon
    /// n'est à pleine force que sur ~45 % de son rayon : il doit couvrir tout le corps, pas sa largeur).
    /// </summary>
    static float InteractorRadius(Bounds b) => Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z) * 0.8f, 0.8f, 4f);

    /// <summary>Bounds visuels (hors particules) de l'objet et de ses enfants.</summary>
    static bool TryGetBounds(Transform root, out Bounds bounds)
    {
        bounds = default(Bounds);
        bool any = false;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer) continue;
            if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return any;
    }
}
