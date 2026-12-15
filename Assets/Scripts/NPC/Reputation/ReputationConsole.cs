using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// F11 console command « reputation » (DevConsole, SPEC_reputation):
///   reputation                          every hamlet: score, tier (the market: average)
///   reputation &lt;hameau&gt; &lt;valeur&gt;          sets a score (-100..100), no news
///   reputation +n|-n &lt;hameau&gt;            a real act: news, gossip, toasts (test of the spread)
///   reputation pnj &lt;nom&gt;                  bias and perceived score of an NPC
///   reputation log                      last changes of the session
///   reputation reset                    everything back to 0
/// Hamlet: zone id or part of its name.
/// </summary>
public static class ReputationConsole
{
    const string Usage = "Usage : reputation | reputation <hameau> <valeur> | reputation +n|-n <hameau> | reputation pnj <nom> | reputation log | reputation reset";

    public static string Run(string[] args)
    {
        if (args.Length == 0) return List();
        string verb = args[0].ToLowerInvariant();
        switch (verb)
        {
            case "reset":
                HamletReputation.Reset();
                return "Réputation remise à zéro partout.\n" + List();
            case "log":
                return HamletReputation.RecentLog.Count > 0 ? string.Join("\n", HamletReputation.RecentLog) : "(aucun changement cette session)";
            case "pnj":
            {
                if (args.Length < 2) return Usage;
                string name = string.Join(" ", args, 1, args.Length - 1);
                NPCRoutine r = NPCRoutine.Find(name);
                string npc = r != null ? r.NpcName : name;
                string home = HamletReputation.HomeOf(npc);
                float perceived = HamletReputation.Perceived(npc);
                return $"{npc} ({(home != null ? HamletLabel.Of(home) : "sans hameau")}) : hameau {Fmt(HamletReputation.Get(home))}, " +
                       $"biais {Fmt(HamletReputation.Bias(npc))}, perçu {Fmt(perceived)} ({HamletReputation.Label(HamletReputation.TierOf(perceived))})";
            }
        }

        if ((verb.StartsWith("+") || verb.StartsWith("-")) && args.Length >= 2
            && float.TryParse(verb, NumberStyles.Float, CultureInfo.InvariantCulture, out float delta))
        {
            List<string> ids = Find(string.Join(" ", args, 1, args.Length - 1));
            if (ids.Count == 0) return "Hameau inconnu : " + args[1];
            foreach (string id in ids)
                if (ids.Count == 1 || !HamletReputation.IsMarket(id))
                    HamletReputation.Add(id, delta, ReputationReason.Console,
                    delta >= 0f ? $"le voyageur a rendu service à « {HamletLabel.Of(id)} »" : $"le voyageur a fait du tort à « {HamletLabel.Of(id)} »");
            return List();
        }

        if (args.Length >= 2 && float.TryParse(args[args.Length - 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
        {
            List<string> ids = Find(string.Join(" ", args, 0, args.Length - 1));
            if (ids.Count == 0) return "Hameau inconnu : " + args[0];
            foreach (string id in ids)
            {
                if (HamletReputation.IsMarket(id))
                {
                    if (ids.Count == 1) return $"« {HamletLabel.Of(id)} » n'a pas de score propre : c'est la moyenne des autres hameaux.";
                    continue;
                }
                HamletReputation.Set(id, value);
            }
            return List();
        }
        return Usage;
    }

    static string List()
    {
        var ids = new List<string>();
        foreach (HamletStores s in HamletStores.All) if (s != null) ids.Add(s.ZoneId);
        if (ids.Count == 0) return "(aucun hameau dans cette scène)";
        ids.Sort((a, b) => string.Compare(HamletLabel.Of(a), HamletLabel.Of(b), StringComparison.Ordinal));
        var sb = new StringBuilder();
        foreach (string id in ids)
        {
            float score = HamletReputation.Get(id);
            sb.Append(HamletLabel.Of(id)).Append(" : ").Append(Fmt(score)).Append(' ')
              .Append(HamletReputation.Label(HamletReputation.TierOf(score)));
            if (HamletReputation.IsMarket(id)) sb.Append(" (moyenne)");
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    static List<string> Find(string key)
    {
        var result = new List<string>();
        string k = key.Trim().ToLowerInvariant();
        foreach (HamletStores s in HamletStores.All)
        {
            if (s == null) continue;
            string label = (HamletLabel.Of(s.ZoneId) ?? "").ToLowerInvariant();
            if (k == "tous" || s.ZoneId.ToLowerInvariant() == k || label.Contains(k)) result.Add(s.ZoneId);
        }
        return result;
    }

    static string Fmt(float v) => v.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture);
}
