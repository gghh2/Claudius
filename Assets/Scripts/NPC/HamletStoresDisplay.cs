using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shows the hamlet stores on the hamlet dressing (no new asset): three states, empty / medium / full.
/// Both props are one baked mesh each ("Model", LOD group), so whole props are scaled or hidden:
///   - firewood: the woodpiles (Prop_Firewood) at full size, at 65 % (about their foot), or gone;
///   - food: the barrel-and-basket corners (Hamlet_BarrelsBaskets) all there, every other one, or none;
///     around them, the extra barrels and crates of <see cref="FoodExtras"/>, each shown from its own
///     level up (some from « medium », the big ones only when the stores are full).
/// A hidden prop also loses its colliders (the renderer's "Colliders" node).
/// The props are data instances of a <see cref="PathPropRenderer"/> (the hamlet dressing set), placed
/// against the houses: each belongs to the hamlet of the nearest house (within <see cref="HouseRadius"/>),
/// else to the nearest hamlet within <see cref="HamletRadius"/>. Refreshed on store changes only.
/// </summary>
public class HamletStoresDisplay : MonoBehaviour
{
    public enum Fill { Empty, Medium, Full }

    const float HouseRadius = 25f, HamletRadius = 120f;
    const float EmptyBelow = 0.15f, MediumBelow = 0.6f;
    const string WoodpilePrefab = "Prop_Firewood", BasketsPrefab = "Hamlet_BarrelsBaskets";
    const string ModelPart = "Model", CollidersPart = "Colliders";

    /// <summary>A prop set beside the basket corners by the hamlet dressing, shown when the food stores reach <see cref="from"/>.</summary>
    public struct FoodExtra
    {
        public readonly string prefab;   // prefab name, as in the dressing set
        public readonly string part;     // node of that prefab holding its mesh (what SetPartScale hides)
        public readonly Fill from;       // lowest level at which it shows
        public readonly Vector3 half;    // footprint half-size (m), for the dressing tool
        public readonly float height, width;   // pack model fitted at dress time (0: placed as modelled, footprint = half)
        public readonly bool stretch;    // height and width fitted separately (squat pack barrels)
        public FoodExtra(string prefab, string part, Fill from, Vector3 half) { this.prefab = prefab; this.part = part; this.from = from; this.half = half; height = width = 0f; stretch = false; }
        /// <summary>A pack model fitted to <paramref name="height"/> (no wider than <paramref name="width"/>) by the dressing tool; it has
        /// no part node of its own: the whole instance shows or hides.</summary>
        public FoodExtra(string prefab, Fill from, float height, float width, bool stretch = false)
        { this.prefab = prefab; part = null; this.from = from; half = Vector3.zero; this.height = height; this.width = width; this.stretch = stretch; }
    }

    /// <summary>
    /// Ranked list, read by the dressing tool (what to place) and here (when to show). Versioned pack
    /// first (Crates And Barrels Vol. 1). Sizes read from the models. To add a prop: one line here
    /// and its path in HamletDressingPlacer.PackPrefabs.
    /// </summary>
    public static readonly FoodExtra[] FoodExtras =
    {
        new FoodExtra("Prefab_SmallBarrel_color01", "Mod_SmallBarrel", Fill.Medium, new Vector3(0.33f, 0.38f, 0.33f)),
        new FoodExtra("Prefab_SmallCrate01_color01", "Mod_SmallCrate01", Fill.Medium, new Vector3(0.39f, 0.34f, 0.39f)),
        new FoodExtra("Prefab_BigBarrel_color01", "Mod_BigBarrel", Fill.Full, new Vector3(0.45f, 0.51f, 0.45f)),
        new FoodExtra("Prefab_SmallCrate02_color01", "Mod_SmallCrate02", Fill.Full, new Vector3(0.37f, 0.32f, 0.37f)),
        // props_swap: Ata Khani crates and barrel, clay jars (grain, oil, water), wicker baskets (height, width in m)
        new FoodExtra("Box_A_01", Fill.Medium, 0.6f, 0.65f),
        new FoodExtra("Basket_01_light", Fill.Medium, 0.45f, 0.42f),
        new FoodExtra("pot1", Fill.Medium, 0.5f, 0.45f),
        new FoodExtra("Box_B_01", Fill.Full, 0.34f, 0.8f),
        new FoodExtra("Barrel_B_02", Fill.Full, 0.8f, 0.56f, true),
        new FoodExtra("pot5", Fill.Full, 0.55f, 0.45f),
        new FoodExtra("Basket_03_dark", Fill.Full, 0.36f, 0.5f),
    };
    static readonly float[] WoodpileScale = { 0f, 0.65f, 1f };   // by Fill

    struct Prop { public PathPropRenderer renderer; public int instance; public string part; public Fill from; }

    class HamletProps
    {
        public readonly List<Prop> woodpiles = new List<Prop>();
        public readonly List<Prop> baskets = new List<Prop>();
        public readonly List<Prop> extras = new List<Prop>();
        public Fill? wood, food;   // last shown
    }

    readonly Dictionary<string, HamletProps> byZone = new Dictionary<string, HamletProps>();
    readonly HashSet<string> dirty = new HashSet<string>();

    public static Fill FillOf(float level01) => level01 < EmptyBelow ? Fill.Empty : level01 < MediumBelow ? Fill.Medium : Fill.Full;

    void OnEnable() => HamletStores.Changed += OnChanged;
    void OnDisable() => HamletStores.Changed -= OnChanged;

    void Start()
    {
        foreach (PathPropRenderer r in FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
        {
            // Only the hamlet dressing set (the one holding the basket corners): path vignettes keep their wood.
            int baskets = r.PrefabIndex(BasketsPrefab);
            if (baskets < 0) continue;
            int wood = r.PrefabIndex(WoodpilePrefab);
            var extraIndex = new int[FoodExtras.Length];   // -1: not in this set (pack absent when the dressing was placed)
            for (int e = 0; e < FoodExtras.Length; e++) extraIndex[e] = r.PrefabIndex(FoodExtras[e].prefab);
            for (int i = 0; i < r.set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = r.set.Get(i);
                int extra = System.Array.IndexOf(extraIndex, inst.prefab);
                if (inst.prefab != baskets && inst.prefab != wood && extra < 0) continue;
                HamletProps props = PropsNear(inst.position);
                if (props == null) continue;
                if (extra >= 0) props.extras.Add(new Prop { renderer = r, instance = i, part = FoodExtras[extra].part, from = FoodExtras[extra].from });
                else (inst.prefab == wood ? props.woodpiles : props.baskets).Add(new Prop { renderer = r, instance = i });
            }
        }
        foreach (string zone in byZone.Keys) dirty.Add(zone);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
        {
            int w = 0, b = 0, x = 0;
            foreach (HamletProps p in byZone.Values) { w += p.woodpiles.Count; b += p.baskets.Count; x += p.extras.Count; }
            Debug.Log($"[Hamlet] affichage des réserves : {w} tas de bois, {b} coins à paniers, {x} barils et caisses en plus");
        }
    }

    HamletProps PropsNear(Vector3 p)
    {
        NPCHamlet h = null;
        float best = HouseRadius;
        foreach (NPCHome home in NPCHome.All)
        {
            if (home == null || home.Hamlet == null) continue;
            float d = WorldRouteGraph.FlatDistance(home.transform.position, p);
            if (d < best) { best = d; h = home.Hamlet; }
        }
        if (h == null)
        {
            h = NPCHamlet.Nearest(p);
            if (h == null || WorldRouteGraph.FlatDistance(h.GatheringPoint, p) > HamletRadius) return null;
        }
        string zone = HamletStores.KeyOf(h);
        if (!byZone.TryGetValue(zone, out HamletProps props)) byZone[zone] = props = new HamletProps();
        return props;
    }

    void OnChanged(HamletStores store, HamletResource res, int delta, string source)
    {
        if (res == HamletResource.Firewood || res == HamletResource.Food) dirty.Add(store.ZoneId);
    }

    void LateUpdate()
    {
        if (dirty.Count == 0) return;
        foreach (string zone in dirty)
        {
            HamletStores store = HamletStores.Get(zone);
            if (store == null || !byZone.TryGetValue(zone, out HamletProps props)) continue;
            ShowWood(props, FillOf(store.Level01(HamletResource.Firewood)));
            ShowFood(props, FillOf(store.Level01(HamletResource.Food)));
        }
        dirty.Clear();
    }

    static void ShowWood(HamletProps props, Fill fill)
    {
        if (props.wood == fill) return;
        props.wood = fill;
        float scale = WoodpileScale[(int)fill];
        foreach (Prop p in props.woodpiles) Show(p, scale);
    }

    /// <summary>Scales the whole prop about its foot; 0 hides it and switches its colliders off.</summary>
    static void Show(Prop p, float scale)
    {
        p.renderer.SetPartScale(p.instance, ModelPart, Vector3.one * scale);
        p.renderer.SetPartScale(p.instance, CollidersPart, scale > 0f ? Vector3.one : Vector3.zero);
    }

    static void ShowFood(HamletProps props, Fill fill)
    {
        if (props.food == fill) return;
        props.food = fill;
        for (int i = 0; i < props.baskets.Count; i++)
        {
            bool shown = fill == Fill.Full || (fill == Fill.Medium && i % 2 == 0);
            Show(props.baskets[i], shown ? 1f : 0f);
        }
        // Extras have no collider of their own (non-solid data): only their mesh node is scaled, or the whole
        // instance hidden (pack models fitted at dress time: their mesh is on the prefab root).
        foreach (Prop p in props.extras)
        {
            if (string.IsNullOrEmpty(p.part)) p.renderer.SetInstanceHidden(p.instance, fill < p.from);
            else p.renderer.SetPartScale(p.instance, p.part, fill >= p.from ? Vector3.one : Vector3.zero);
        }
    }
}
