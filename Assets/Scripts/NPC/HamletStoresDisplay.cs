using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shows the hamlet stores on the hamlet dressing (no new asset): three states, empty / medium / full.
/// Both props are one baked mesh each ("Model", LOD group), so whole props are scaled or hidden:
///   - firewood: the woodpiles (Prop_Firewood) at full size, at 65 % (about their foot), or gone;
///   - food: the barrel-and-basket corners (Hamlet_BarrelsBaskets) all there, every other one, or none.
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
    static readonly float[] WoodpileScale = { 0f, 0.65f, 1f };   // by Fill

    struct Prop { public PathPropRenderer renderer; public int instance; }

    class HamletProps
    {
        public readonly List<Prop> woodpiles = new List<Prop>();
        public readonly List<Prop> baskets = new List<Prop>();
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
            for (int i = 0; i < r.set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = r.set.Get(i);
                if (inst.prefab != baskets && inst.prefab != wood) continue;
                HamletProps props = PropsNear(inst.position);
                if (props == null) continue;
                (inst.prefab == wood ? props.woodpiles : props.baskets).Add(new Prop { renderer = r, instance = i });
            }
        }
        foreach (string zone in byZone.Keys) dirty.Add(zone);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
        {
            int w = 0, b = 0;
            foreach (HamletProps p in byZone.Values) { w += p.woodpiles.Count; b += p.baskets.Count; }
            Debug.Log($"[Hamlet] affichage des réserves : {w} tas de bois, {b} coins à paniers");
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
    }
}
