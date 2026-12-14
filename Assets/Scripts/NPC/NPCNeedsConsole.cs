using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// F11 console command « besoins » (DevConsole) on the NPC needs:
///   besoins                                   every NPC: satiety / hydration / energy, weakened, house
///   besoins &lt;pnj&gt;                              one NPC in detail (meals of the day, activity)
///   besoins set &lt;pnj|tous&gt; &lt;besoin&gt; &lt;0-100&gt;   sets a need (faim/satiete, soif/hydratation, fatigue/energie)
/// NPC: part of its name. The values are « full » gauges: faim 10 = very hungry.
/// </summary>
public static class NPCNeedsConsole
{
    const string Usage = "Usage : besoins | besoins <pnj> | besoins set <pnj|tous> <faim|soif|fatigue> <0-100>";

    public static string Run(string[] args)
    {
        if (args.Length == 0) return List(FindAll(null));
        if (args[0].Equals("set", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length < 4 || !TryParseNeed(args[2], out NeedKind kind) || !float.TryParse(args[3], out float value)) return Usage;
            List<NPCNeeds> targets = FindAll(args[1]);
            if (targets.Count == 0) return $"PNJ inconnu : {args[1]}";
            foreach (NPCNeeds n in targets) n.SetNeed(kind, value);
            return List(targets);
        }
        List<NPCNeeds> found = FindAll(args[0]);
        if (found.Count == 0) return $"PNJ inconnu : {args[0]}";
        return found.Count == 1 ? Detail(found[0]) : List(found);
    }

    static List<NPCNeeds> FindAll(string key)
    {
        bool all = string.IsNullOrEmpty(key) || key.Equals("tous", StringComparison.OrdinalIgnoreCase) || key.Equals("all", StringComparison.OrdinalIgnoreCase);
        var found = new List<NPCNeeds>();
        foreach (NPCNeeds n in UnityEngine.Object.FindObjectsByType<NPCNeeds>(FindObjectsSortMode.None))
            if (all || NameOf(n).IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) found.Add(n);
        found.Sort((a, b) => string.Compare(NameOf(a), NameOf(b), StringComparison.Ordinal));
        return found;
    }

    static string List(List<NPCNeeds> list)
    {
        var sb = new StringBuilder();
        foreach (NPCNeeds n in list)
        {
            NPCRoutine r = n.GetComponent<NPCRoutine>();
            sb.Append(NameOf(n)).Append(" : ").Append(n.Summary());
            if (r != null) sb.Append(r.HasHouse ? " (maison)" : " (sans maison)");
            sb.Append('\n');
        }
        return sb.Length > 0 ? sb.ToString().TrimEnd('\n') : "(aucun PNJ)";
    }

    static string Detail(NPCNeeds n)
    {
        NPCRoutine r = n.GetComponent<NPCRoutine>();
        var sb = new StringBuilder();
        sb.Append(NameOf(n)).Append(" : ").Append(n.Summary()).Append('\n');
        sb.Append($"faim {n.Hunger}, soif {n.Thirst}, fatigue {n.Fatigue}\n");
        sb.Append("repas du jour :");
        for (MealKind k = MealKind.Breakfast; k <= MealKind.Supper; k++) sb.Append(' ').Append(k).Append(n.Taken(k) ? " oui" : " non");
        sb.Append('\n');
        HamletStores store = HamletStores.ForNpc(n.gameObject);
        sb.Append("hameau : ").Append(store != null ? $"{store.DisplayName}, vivres {store.Amount(HamletResource.Food)}/{store.Capacity(HamletResource.Food)}" : "aucun").Append('\n');
        if (r != null) sb.Append($"routine : {r.Current} / {r.CurrentErrand}, maison : {(r.HasHouse ? "oui" : "non")}\n");
        if (n.LastInterruption != null) sb.Append("dernière interruption : ").Append(n.LastInterruption).Append('\n');
        string prompt = n.DescribeForPrompt();
        sb.Append("prompt : ").Append(prompt ?? "(rien de notable)");
        return sb.ToString();
    }

    static string NameOf(NPCNeeds n)
    {
        NPC npc = n.GetComponent<NPC>();
        return npc != null && !string.IsNullOrEmpty(npc.npcName) ? npc.npcName : n.name;
    }

    static bool TryParseNeed(string word, out NeedKind kind)
    {
        switch (word.ToLowerInvariant())
        {
            case "faim": case "satiete": case "satiété": case "satiety": kind = NeedKind.Satiety; return true;
            case "soif": case "hydratation": case "hydration": kind = NeedKind.Hydration; return true;
            case "fatigue": case "energie": case "énergie": case "energy": kind = NeedKind.Energy; return true;
            default: kind = NeedKind.Satiety; return false;
        }
    }
}
