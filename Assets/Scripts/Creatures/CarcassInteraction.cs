using UnityEngine;

/// <summary>
/// Butchering a carcass (SPEC_survie §1.4), driven by the player's <see cref="HuntInteraction"/>:
/// hold E for <see cref="ButcherSeconds"/> next to a carcass worth it (<see cref="Carcass.CanButcher"/>);
/// raw meat (viande_crue_*) and, for an animal killed by a human, a trophy go to the inventory.
/// </summary>
public static class CarcassInteraction
{
    public const float ButcherSeconds = 3f;
    /// <summary>Reach beyond the body's collider (m).</summary>
    const float Reach = 1.6f;

    /// <summary>Nearest carcass within reach of <paramref name="position"/> that can be butchered, or null.</summary>
    public static Carcass FindButcherable(Vector3 position)
    {
        Carcass best = null;
        float bestDist = float.MaxValue;
        var all = Carcass.Active;
        for (int i = 0; i < all.Count; i++)
        {
            Carcass c = all[i];
            if (c == null || !c.CanButcher) continue;
            float d = DistanceToBody(c, position);
            if (d <= Reach && d < bestDist) { bestDist = d; best = c; }
        }
        return best;
    }

    /// <summary>Distance to the body (its renderers' bounds: dead bodies have no collider left).</summary>
    static float DistanceToBody(Carcass c, Vector3 position)
    {
        Renderer r = c.GetComponentInChildren<Renderer>();
        if (r == null) return Vector3.Distance(c.Position, position);
        Bounds b = r.bounds;
        Vector3 p = position;
        p.y = Mathf.Clamp(p.y, b.min.y, b.max.y);
        return Mathf.Sqrt(b.SqrDistance(p));
    }

    public static string Prompt(Carcass c)
    {
        return "Dépecer " + CreatureSpecies.WithArticle(c.Species) + " (maintenir E)";
    }

    /// <summary>Butchers <paramref name="c"/> and puts the yield in the inventory, with a toast.</summary>
    public static void Butcher(Carcass c)
    {
        if (c == null || PlayerInventory.Instance == null) return;
        ButcherYield y = c.Butcher();
        if (y.IsEmpty) return;
        var parts = new System.Collections.Generic.List<string>();
        foreach (var it in y.items)
        {
            PlayerInventory.Instance.AddItem(it.Key, it.Value, "");
            parts.Add(it.Value + " × " + ConsumableCatalog.DisplayName(it.Key));
        }
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess("Dépecé : " + string.Join(", ", parts.ToArray()) + ".");
    }
}
