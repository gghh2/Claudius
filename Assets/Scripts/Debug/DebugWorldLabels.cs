using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Debug labels over the world, driven by the options « Afficher la faune » /
/// « Afficher la flore » (<see cref="GameSettings"/>), to identify things in a
/// bug report (F7):
/// - fauna: every ecosystem animal (<see cref="CreatureBrain"/>) within
///   <see cref="FaunaLabelRadius"/>: species, state / trip motive, distance;
/// - flora: the nearest terrain trees and plants (Terrain tree instances, not
///   the scene props such as PathDressing) within <see cref="FloraLabelRadius"/>,
///   at most <see cref="MaxFloraLabels"/>: prototype name and distance.
///
/// Screen-space labels on a low dedicated canvas (under the HUD and the panels),
/// hidden while a panel or the dialogue is open. Self-bootstrapped in Game.
/// </summary>
public class DebugWorldLabels : MonoBehaviour
{
    public const float FaunaLabelRadius = 80f;
    public const int MaxFaunaLabels = 40;
    public const float FloraLabelRadius = 25f;
    public const int MaxFloraLabels = 40;

    const float RefreshInterval = 0.25f;
    const float FloraCellSize = 16f;
    const float FloraLabelHeight = 1.8f;

    static DebugWorldLabels instance;

    struct Label
    {
        public RectTransform rect;
        public TextMeshProUGUI text;
    }

    struct Target
    {
        public Transform follow;   // animals move: followed every frame
        public Vector3 position;   // trees: fixed position
        public float height;
        public string text;
    }

    struct TreeRef
    {
        public Vector3 position;
        public string name;
    }

    Canvas canvas;
    CanvasGroup group;
    readonly List<Label> pool = new List<Label>();
    readonly List<Target> targets = new List<Target>();
    readonly Dictionary<CreatureBrain, float> heights = new Dictionary<CreatureBrain, float>();
    float nextRefresh;

    // Flora spatial grid (built once per terrain set).
    Dictionary<Vector2Int, List<TreeRef>> floraGrid;
    int floraTerrainCount = -1;
    readonly List<KeyValuePair<float, TreeRef>> floraCandidates = new List<KeyValuePair<float, TreeRef>>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (instance != null || scene.name != SceneNames.Game) return;
        new GameObject("DebugWorldLabels").AddComponent<DebugWorldLabels>();
    }

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        BuildCanvas();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void LateUpdate()
    {
        bool fauna = GameSettings.DebugShowFauna;
        bool flora = GameSettings.DebugShowFlora;
        Camera cam = Camera.main;
        bool visible = (fauna || flora) && cam != null && !UnifiedUIManager.HudShouldHide(keepDuringDialogue: false);
        group.alpha = visible ? 1f : 0f;
        if (!visible)
        {
            targets.Clear();
            return;
        }

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + RefreshInterval;
            Vector3 center = cam.transform.position;
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player != null) center = player.transform.position;
            targets.Clear();
            if (fauna) CollectFauna(center);
            if (flora) CollectFlora(center);
        }

        Place(cam);
    }

    // ---------- Targets ----------

    void CollectFauna(Vector3 center)
    {
        float sqr = FaunaLabelRadius * FaunaLabelRadius;
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        int count = 0;
        for (int i = 0; i < creatures.Count && count < MaxFaunaLabels; i++)
        {
            CreatureBrain brain = creatures[i];
            if (brain == null || !brain.isActiveAndEnabled) continue;
            CreatureLife life = brain.Life;
            if (life != null && life.IsDead) continue;
            Vector3 pos = brain.transform.position;
            float d2 = (pos - center).sqrMagnitude;
            if (d2 > sqr) continue;

            string species = life != null && life.Species != CreatureSpeciesId.Unknown
                ? FaunaSpeciesRegistry.DisplayName(life.Species)
                : TextFormatter.FormatName(brain.gameObject.name);
            string state = StateText(brain);
            targets.Add(new Target
            {
                follow = brain.transform,
                height = HeightOf(brain),
                text = $"<b>{species}</b>\n<size=80%>{state}   ·   {Mathf.RoundToInt(Mathf.Sqrt(d2))} m</size>",
            });
            count++;
        }
    }

    static string StateText(CreatureBrain brain)
    {
        string state;
        switch (brain.CurrentState)
        {
            case CreatureBrain.State.Idle: state = "Repos"; break;
            case CreatureBrain.State.Roam: state = "Déplacement"; break;
            case CreatureBrain.State.Alert: state = "Alerte"; break;
            case CreatureBrain.State.Chase: state = "Poursuite"; break;
            case CreatureBrain.State.Search: state = "Recherche"; break;
            case CreatureBrain.State.Attack: state = "Attaque"; break;
            case CreatureBrain.State.ReturnHome: state = "Retour au territoire"; break;
            case CreatureBrain.State.Flee: state = "Fuite"; break;
            case CreatureBrain.State.Eat: state = "Mange"; break;
            case CreatureBrain.State.Defend: state = "Fait front"; break;
            case CreatureBrain.State.Raid: state = brain.IsRaidScared ? "Raid : fuite" : brain.IsRummaging ? "Raid : fouille les réserves" : "Raid sur un hameau"; break;
            default: state = brain.CurrentState.ToString(); break;
        }
        // The trip motive only matters while wandering / resting.
        if (brain.CurrentState == CreatureBrain.State.Roam || brain.CurrentState == CreatureBrain.State.Idle)
            state += " (trajet : " + MotiveText(brain.CurrentMotive) + ")";
        return state;
    }

    static string MotiveText(TripMotive motive)
    {
        switch (motive)
        {
            case TripMotive.Wander: return "balade";
            case TripMotive.Graze: return "broute";
            case TripMotive.Drink: return "va boire";
            case TripMotive.Hunt: return "chasse";
            case TripMotive.Herd: return "rejoint le groupe";
            case TripMotive.Patrol: return "patrouille";
            case TripMotive.Cover: return "à l'abri";
            case TripMotive.Rest: return "repos";
            case TripMotive.ReturnAfterFlee: return "retour après fuite";
            case TripMotive.LeaveWater: return "sort de l'eau";
            default: return motive.ToString();
        }
    }

    float HeightOf(CreatureBrain brain)
    {
        if (heights.TryGetValue(brain, out float h)) return h;
        h = 1.5f;
        Renderer r = brain.GetComponentInChildren<Renderer>();
        if (r != null) h = Mathf.Max(0.5f, r.bounds.max.y - brain.transform.position.y) + 0.3f;
        if (heights.Count > 512) heights.Clear(); // animals come and go: keep the cache small
        heights[brain] = h;
        return h;
    }

    void CollectFlora(Vector3 center)
    {
        EnsureFloraGrid();
        if (floraGrid == null) return;

        floraCandidates.Clear();
        float sqr = FloraLabelRadius * FloraLabelRadius;
        int r = Mathf.CeilToInt(FloraLabelRadius / FloraCellSize);
        Vector2Int c = Cell(center);
        for (int x = c.x - r; x <= c.x + r; x++)
            for (int y = c.y - r; y <= c.y + r; y++)
            {
                if (!floraGrid.TryGetValue(new Vector2Int(x, y), out List<TreeRef> cell)) continue;
                foreach (TreeRef t in cell)
                {
                    float dx = t.position.x - center.x, dz = t.position.z - center.z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 <= sqr) floraCandidates.Add(new KeyValuePair<float, TreeRef>(d2, t));
                }
            }

        floraCandidates.Sort((a, b) => a.Key.CompareTo(b.Key));
        int n = Mathf.Min(MaxFloraLabels, floraCandidates.Count);
        for (int i = 0; i < n; i++)
        {
            TreeRef t = floraCandidates[i].Value;
            targets.Add(new Target
            {
                position = t.position,
                height = FloraLabelHeight,
                text = $"{t.name}   <size=80%>{Mathf.RoundToInt(Mathf.Sqrt(floraCandidates[i].Key))} m</size>",
            });
        }
    }

    static Vector2Int Cell(Vector3 p) =>
        new Vector2Int(Mathf.FloorToInt(p.x / FloraCellSize), Mathf.FloorToInt(p.z / FloraCellSize));

    /// <summary>Terrain tree instances indexed by cell (the terrains of the scene, built once).</summary>
    void EnsureFloraGrid()
    {
        Terrain[] terrains = Terrain.activeTerrains;
        if (floraGrid != null && terrains.Length == floraTerrainCount) return;
        floraTerrainCount = terrains.Length;
        floraGrid = new Dictionary<Vector2Int, List<TreeRef>>();

        foreach (Terrain terrain in terrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            TerrainData data = terrain.terrainData;
            TreePrototype[] prototypes = data.treePrototypes;
            var names = new string[prototypes.Length];
            for (int i = 0; i < prototypes.Length; i++)
                names[i] = prototypes[i].prefab != null ? prototypes[i].prefab.name : $"Prototype {i}";

            Vector3 origin = terrain.GetPosition();
            Vector3 size = data.size;
            foreach (TreeInstance tree in data.treeInstances)
            {
                if (tree.prototypeIndex < 0 || tree.prototypeIndex >= names.Length) continue;
                Vector3 pos = origin + Vector3.Scale(tree.position, size);
                Vector2Int key = Cell(pos);
                if (!floraGrid.TryGetValue(key, out List<TreeRef> list))
                {
                    list = new List<TreeRef>();
                    floraGrid[key] = list;
                }
                list.Add(new TreeRef { position = pos, name = names[tree.prototypeIndex] });
            }
        }
    }

    // ---------- Drawing ----------

    void Place(Camera cam)
    {
        int used = 0;
        for (int i = 0; i < targets.Count; i++)
        {
            Target t = targets[i];
            if (t.follow == null && t.position == Vector3.zero) continue;
            Vector3 basePos = t.follow != null ? t.follow.position : t.position;
            Vector3 screen = cam.WorldToScreenPoint(basePos + Vector3.up * t.height);
            if (!OnScreen(screen))
            {
                // The camera is low and close: the point above the head can
                // leave the screen while the animal / plant itself is visible.
                // Fall back to its foot, label kept inside the screen.
                Vector3 foot = cam.WorldToScreenPoint(basePos);
                if (!OnScreen(foot)) continue;
                screen = new Vector3(foot.x, Mathf.Min(foot.y + 30f, Screen.height - LabelHeight), foot.z);
            }

            Label label = LabelAt(used++);
            label.rect.position = new Vector3(screen.x, screen.y, 0f);
            label.text.text = t.text;
            label.text.color = t.follow != null ? UITheme.Current.accentFauna : UITheme.Current.textPrimary;
            label.rect.gameObject.SetActive(true);
        }
        for (int i = used; i < pool.Count; i++) pool[i].rect.gameObject.SetActive(false);
    }

    const float LabelHeight = 40f;

    static bool OnScreen(Vector3 p) =>
        p.z > 0.1f && p.x >= 0f && p.x <= Screen.width && p.y >= 0f && p.y <= Screen.height;

    Label LabelAt(int index)
    {
        while (pool.Count <= index)
        {
            TextMeshProUGUI text = UITheme.Current.CreateText(canvas.transform, "Label", UITextRole.Small);
            text.alignment = TextAlignmentOptions.Bottom;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            text.outlineWidth = 0.2f;
            text.outlineColor = new Color32(0, 0, 0, 220);
            RectTransform rt = text.rectTransform;
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(320f, LabelHeight);
            pool.Add(new Label { rect = rt, text = text });
        }
        return pool[index];
    }

    void BuildCanvas()
    {
        var cgo = new GameObject("DebugWorldLabelsCanvas");
        cgo.transform.SetParent(transform, false);
        canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5; // world level: under the HUD (90) and every panel
        cgo.AddComponent<CanvasScaler>(); // constant pixel size: positions are screen pixels
        cgo.AddComponent<DedicatedCanvas>();
        group = cgo.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        group.alpha = 0f;
    }
}
