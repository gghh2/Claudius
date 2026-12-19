using System.Globalization;
using UnityEngine;

/// <summary>
/// F11 console commands of the woodcutting (DevConsole, SPEC_bucheronnage §8), around the player who typed them:
///   abattre [rayon] [tout]   fells the nearest suitable tree (default 30 m), falling away from the player;
///                            « tout »: any fellable tree, keep-outs ignored (houses, paths)
///   debiter [rayon]          bucks the nearest lying trunk at once (billets on the ground)
///   repousse [jours]         ages every felled tree by N game days (default 3: the stump goes, a young tree comes)
///   bucheron                 the state (trees cut, lying, stumps, young trees, billets)
/// Logs « [LUMBER] » need GlobalDebugManager's NPC flag.
/// </summary>
public static class LumberConsole
{
    static Vector3? Here()
    {
        // The console's own user (single player debug tool): the local player's body.
        return PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.transform.position : (Vector3?)null;
    }

    static float Arg(string[] a, int i, float fallback)
    {
        return a != null && a.Length > i && float.TryParse(a[i].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
    }

    static bool Has(string[] a, string word)
    {
        if (a == null) return false;
        foreach (string s in a) if (s.Equals(word, System.StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static string Fell(string[] a)
    {
        if (LumberWorld.Instance == null) return "Pas de bûcheronnage dans cette scène";
        Vector3? p = Here();
        if (p == null) return "Joueur introuvable";
        return LumberWorld.Instance.ConsoleFell(p.Value, Mathf.Clamp(Arg(a, 0, 30f), 3f, 200f), Has(a, "tout"));
    }

    public static string Buck(string[] a)
    {
        if (LumberWorld.Instance == null) return "Pas de bûcheronnage dans cette scène";
        Vector3? p = Here();
        if (p == null) return "Joueur introuvable";
        return LumberWorld.Instance.ConsoleBuck(p.Value, Mathf.Clamp(Arg(a, 0, 40f), 3f, 300f));
    }

    public static string Regrow(string[] a)
    {
        if (LumberWorld.Instance == null) return "Pas de bûcheronnage dans cette scène";
        return LumberWorld.Instance.ConsoleRegrow(Mathf.Clamp(Arg(a, 0, LumberConfig.StumpDays), 0f, 100f));
    }

    public static string Status()
    {
        return LumberWorld.Instance != null ? LumberWorld.Instance.Report() : "Pas de bûcheronnage dans cette scène";
    }
}
