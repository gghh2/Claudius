using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A place where NPCs drink (SPEC_survie §1.5): the shore near a hamlet, or the hamlet's water
/// barrel (an open barrel and a bucket by the fire; no well asset exists). Placed in the scene
/// by the editor tool « Tools/Claudius/World/Hamlet water - Place »; static registry of the
/// enabled ones.
/// </summary>
public class WaterSource : MonoBehaviour
{
    public enum Kind { Shore, WaterBarrel }

    [SerializeField] Kind kind = Kind.WaterBarrel;
    [Tooltip("Where the drinker stands (default: this transform)")]
    [SerializeField] Transform drinkPoint;

    static readonly List<WaterSource> all = new List<WaterSource>();
    public static IReadOnlyList<WaterSource> All => all;

    public Kind SourceKind => kind;
    public Vector3 DrinkPoint => drinkPoint != null ? drinkPoint.position : transform.position;
    /// <summary>What the drinker faces (the barrel, the water).</summary>
    public Vector3 Focus => transform.position;

    /// <summary>French place for the day log: « au bord de l'eau », « au tonneau d'eau du hameau ».</summary>
    public string Label => kind == Kind.Shore ? "au bord de l'eau" : "au tonneau d'eau du hameau";

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() => all.Remove(this);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => all.Clear();

    /// <summary>Nearest source within <paramref name="maxDistance"/> (flat), or null.</summary>
    public static WaterSource Nearest(Vector3 from, float maxDistance = float.MaxValue)
    {
        WaterSource best = null;
        float bestSq = maxDistance * maxDistance;
        for (int i = 0; i < all.Count; i++)
        {
            WaterSource s = all[i];
            if (s == null) continue;
            Vector3 d = s.DrinkPoint - from;
            d.y = 0f;
            float sq = d.sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = s; }
        }
        return best;
    }

    /// <summary>Editor placer only.</summary>
    public void Setup(Kind sourceKind, Transform point)
    {
        kind = sourceKind;
        drinkPoint = point;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.6f, 1f);
        Gizmos.DrawWireSphere(DrinkPoint, 0.4f);
        Gizmos.DrawLine(DrinkPoint, Focus);
    }
}
