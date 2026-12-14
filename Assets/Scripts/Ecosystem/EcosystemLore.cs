using System.Text;

/// <summary>
/// What the inhabitants know of the ecosystem, for the NPC prompts
/// (<see cref="FaunaLore"/>): recent notable kills, booms, collapses and
/// returns of species.
/// </summary>
public static class EcosystemLore
{
    const int MaxNews = 3;

    /// <summary>« Nouvelles de la faune » lines (French), empty if nothing happened.</summary>
    public static string BuildNewsLine()
    {
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || m.News.Count == 0) return "";
        var sb = new StringBuilder();
        int start = System.Math.Max(0, m.News.Count - MaxNews);
        for (int i = m.News.Count - 1; i >= start; i--)
        {
            if (sb.Length > 0) sb.Append(" ; ");
            sb.Append(m.News[i]);
        }
        return sb.ToString();
    }
}
