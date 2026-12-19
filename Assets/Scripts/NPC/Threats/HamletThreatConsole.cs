using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// F11 console command « menace » (DevConsole) on the night raids (SPEC_menace_hameaux §5):
///   menace                          per hamlet: threats in reach, guard, weight, respite; tonight's world chance
///   menace simule &lt;hameau&gt; [force]  a simulated try on that hamlet now (force: no guard, it gets in)
///   menace bilan                    what happened since the world was loaded (tries, raids, losses, wounded)
///   menace bilan simule [jours]     dry run of the rules over N nights on the live hamlets (nothing changes)
///   menace blesses                  the wounded villagers; menace soigne &lt;nom&gt; heals one
///   menace expo                     hamlets ranked by exposure (palisade candidates)
///   menace cible &lt;hameau&gt;           the next night's try falls on that hamlet (test of the wake, F7 raid)
///   menace off | on                 stops / restarts the raids
/// </summary>
public static class HamletThreatConsole
{
    const string Usage = "Usage : menace | menace simule <hameau> [force] | menace raid <hameau> [ours] [pille] | menace cible <hameau> | menace bilan [simule [jours]] | menace blesses | menace soigne <nom> | menace expo | menace off|on";

    public static string Run(string[] args)
    {
        if (HamletThreatsRunner.Instance == null) return "Pas de hameaux dans cette scène";
        if (args.Length == 0) return List();
        switch (args[0].ToLowerInvariant())
        {
            case "off": HamletThreats.Enabled = false; return "Raids coupés";
            case "on": HamletThreats.Enabled = true; return "Raids rallumés";
            case "simule":
            {
                if (args.Length < 2) return Usage;
                NPCHamlet h = FindHamlet(args[1]);
                if (h == null) return $"Hameau inconnu : {args[1]}";
                return HamletThreats.ForceTry(h, args.Length >= 3 && args[2].StartsWith("f", StringComparison.OrdinalIgnoreCase));
            }
            case "bilan":
                if (args.Length >= 2 && args[1].StartsWith("sim", StringComparison.OrdinalIgnoreCase))
                    return DryRun(args.Length >= 3 && int.TryParse(args[2], out int d) ? Mathf.Clamp(d, 1, 60) : 10);
                return Report();
            case "blesses":
            case "blessés":
                return Wounded();
            case "soigne":
                if (args.Length < 2) return Usage;
                string name = string.Join(" ", args, 1, args.Length - 1);
                foreach (NPCInjury i in new List<NPCInjury>(NPCInjuries.All))
                    if (i.npcName.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) { NPCInjuries.Heal(i.npcName); return $"{i.npcName} est guéri"; }
                return $"Personne de blessé ne s'appelle {name}";
            case "expo":
                return Exposure();
            case "cible":
            {
                if (args.Length < 2) return Usage;
                NPCHamlet h = FindHamlet(args[1]);
                if (h == null) return $"Hameau inconnu : {args[1]}";
                return HamletThreats.ForceNextNight(h);
            }
            case "raid":
            {
                if (args.Length < 2) return Usage;
                NPCHamlet h = FindHamlet(args[1]);
                if (h == null) return $"Hameau inconnu : {args[1]}";
                ThreatKind kind = ThreatKind.Raptor;
                bool plunder = false;
                for (int i = 2; i < args.Length; i++)
                {
                    if (args[i].StartsWith("o", StringComparison.OrdinalIgnoreCase) || args[i].StartsWith("b", StringComparison.OrdinalIgnoreCase)) kind = ThreatKind.Bear;
                    else if (args[i].StartsWith("p", StringComparison.OrdinalIgnoreCase) || args[i].StartsWith("f", StringComparison.OrdinalIgnoreCase)) plunder = true;
                }
                if (!HamletThreats.StartLiveRaid(h, kind, plunder, out string why)) return "Pas de raid : " + why;
                LiveRaid r = HamletThreats.ActiveRaid;
                return $"Raid vivant sur {HamletLabel.Of(r.ZoneId)} : {r.Raiders.Count} {r.Species}, " +
                       (r.Success ? $"vers les réserves ({r.FoodQuota} vivres, {r.HidesQuota} peaux au plus)" : "tenus à distance par la garde");
            }
            default:
                return Usage;
        }
    }

    static NPCHamlet FindHamlet(string key)
    {
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            string k = HamletStores.KeyOf(h);
            if (k == null) continue;
            if (k.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 || h.name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0
                || (HamletLabel.Of(k) ?? "").IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) return h;
        }
        return null;
    }

    static string List()
    {
        List<ThreatSite> sites = HamletThreats.BuildSites(HamletThreats.NightIndex(NPCDayLogs.Now) + 1, false, out List<NPCHamlet> hamlets);
        float total = 0f;
        foreach (ThreatSite s in sites) total += HamletThreatRules.Weight(s);
        var sb = new StringBuilder();
        LiveRaid live = HamletThreats.ActiveRaid;
        if (live != null)
            sb.AppendLine($"RAID EN COURS à {HamletLabel.Of(live.ZoneId)} : {live.Raiders.Count} {live.Species}, " +
                          $"{(live.Scared ? "en fuite" : live.Success ? "aux réserves" : "rôdent")}, pris {live.FoodTaken}/{live.FoodQuota} vivres {live.HidesTaken}/{live.HidesQuota} peaux");
        sb.AppendLine($"Raids {(HamletThreats.Enabled ? "actifs" : "COUPÉS")} ; cette nuit : {HamletThreats.Pct(HamletThreats.WorldChanceTonight(sites))} qu'un prédateur tente un hameau (à {HamletThreatConfig.RaidHour:F1} h)");
        for (int i = 0; i < sites.Count; i++)
        {
            ThreatSite s = sites[i];
            float w = HamletThreatRules.Weight(s);
            int respite = HamletThreats.RespiteNightsLeft(s.zoneId);
            sb.AppendLine($"  {HamletLabel.Of(s.zoneId)} : raptors {Dist(s.raptorDistance)} (faim {s.raptorHunger:F2}), ours {Dist(s.bearDistance)} (faim {s.bearHunger:F2})"
                          + $" | choix {HamletThreats.Pct((total > 0f ? w / total : 0f))}, réussite {HamletThreats.Pct(HamletThreatRules.Guard(s))}"
                          + $" (feu {(s.fire ? "oui" : "non")}, chasseurs {s.hunters}{(s.palisade ? ", palissade" : "")})"
                          + $" | vivres {s.food}/{s.foodCapacity} plancher {s.foodFloor}"
                          + (respite > 0 ? $" | répit {respite} nuit(s)" : ""));
        }
        return sb.ToString().TrimEnd();
    }

    static string Dist(float d) => d == float.MaxValue ? "aucun" : $"{d:F0} m";

    static string Report()
    {
        float days = Mathf.Max(0.01f, (NPCDayLogs.Now - HamletThreats.StatsSinceMinute) / 1440f);
        var sb = new StringBuilder();
        sb.AppendLine($"Depuis {days:F1} jour(s) : {HamletThreats.Nights} nuit(s), {HamletThreats.Tries} tentative(s), {HamletThreats.Raids} raid(s) réussi(s)"
                      + $" (un tous les {(HamletThreats.Raids > 0 ? days / HamletThreats.Raids : 0f):F1} j), {HamletThreats.FoodStolen} vivres et {HamletThreats.HidesStolen} peaux volés,"
                      + $" {HamletThreats.Injuries} blessé(s), {HamletThreats.DefenceKills} prédateur(s) tué(s) par le joueur près d'un hameau la nuit");
        foreach (string h in HamletThreats.History) sb.AppendLine("  " + h);
        foreach (HamletStores s in HamletStores.All)
            sb.AppendLine($"  {HamletLabel.Of(s.ZoneId)} : vivres {s.Amount(HamletResource.Food)}/{s.Capacity(HamletResource.Food)} (plancher {ShopStock.Floor(s, HamletResource.Food)})");
        return sb.ToString().TrimEnd();
    }

    /// <summary>The rules over N nights on copies of the live hamlets (stores frozen but for the thefts): nothing in the world changes.</summary>
    static string DryRun(int nights)
    {
        int first = HamletThreats.NightIndex(NPCDayLogs.Now) + 1;
        List<ThreatSite> sites = HamletThreats.BuildSites(first, false, out List<NPCHamlet> _);
        var rng = new System.Random(12345);
        int tries = 0, raids = 0, food = 0, hides = 0, injuries = 0;
        var perHamlet = new Dictionary<string, int>();
        var lowest = new Dictionary<string, int>();
        var sb = new StringBuilder();
        for (int n = first; n < first + nights; n++)
        {
            NightOutcome o = HamletThreatRules.ResolveNight(sites, n, rng);
            if (!o.attempted) { sb.AppendLine($"  nuit {n + 1} : calme"); continue; }
            tries++;
            ThreatSite s = sites[o.site];
            s.respiteUntilNight = HamletThreatRules.RespiteUntil(o, n);
            if (o.success)
            {
                raids++; food += o.food; hides += o.hides; if (o.injury) injuries++;
                s.food -= o.food; s.hides -= o.hides;
                perHamlet.TryGetValue(s.zoneId, out int c); perHamlet[s.zoneId] = c + 1;
            }
            lowest[s.zoneId] = s.food - s.foodFloor;
            sites[o.site] = s;
            sb.AppendLine($"  nuit {n + 1} : {HamletLabel.Of(s.zoneId)}, {(o.kind == ThreatKind.Bear ? "ours" : "raptors")} {HamletThreats.Pct(o.chance)} → "
                          + (o.success ? $"raid -{o.food}v{(o.hides > 0 ? $" -{o.hides}p" : "")}{(o.injury ? ", 1 blessé" : "")} (vivres {s.food}, plancher {s.foodFloor})" : "repoussé"));
        }
        var head = new StringBuilder();
        head.AppendLine($"Simulation à blanc sur {nights} nuits (réserves figées sauf les vols, rien n'est appliqué) : {tries} tentatives, {raids} raids"
                        + $" (un tous les {(raids > 0 ? nights / (float)raids : 0f):F1} j), {food} vivres, {hides} peaux, {injuries} blessés");
        foreach (KeyValuePair<string, int> kv in lowest)
            head.AppendLine($"  {HamletLabel.Of(kv.Key)} : {(perHamlet.TryGetValue(kv.Key, out int r) ? r : 0)} raid(s), marge finale au-dessus du plancher {kv.Value}");
        return (head.ToString() + sb.ToString()).TrimEnd();
    }

    static string Wounded()
    {
        var sb = new StringBuilder();
        foreach (NPCInjury i in NPCInjuries.All)
            sb.AppendLine($"  {i.npcName} ({HamletLabel.Of(i.zoneId)}) : {(i.cause == CreatureSpeciesId.Bear ? "ours" : "raptor")}, encore {(i.untilMinute - NPCDayLogs.Now) / 60f:F1} h{(i.bandaged ? ", pansé" : "")}");
        return sb.Length > 0 ? "Blessés :\n" + sb.ToString().TrimEnd() : "Aucun blessé";
    }

    static string Exposure()
    {
        List<ThreatSite> sites = HamletThreats.BuildSites(HamletThreats.NightIndex(NPCDayLogs.Now) + 1, false, out List<NPCHamlet> hamlets);
        var order = new List<int>();
        for (int i = 0; i < sites.Count; i++) order.Add(i);
        order.Sort((a, b) => Math.Min(sites[a].raptorDistance, sites[a].bearDistance).CompareTo(Math.Min(sites[b].raptorDistance, sites[b].bearDistance)));
        var sb = new StringBuilder("Exposition (prédateur le plus proche) :\n");
        foreach (int i in order)
        {
            ThreatSite s = sites[i];
            Vector3 c = HamletThreats.Center(hamlets[i]);
            sb.AppendLine($"  {s.zoneId} ({c.x:F0}, {c.z:F0}) : raptors {Dist(s.raptorDistance)}, ours {Dist(s.bearDistance)}{(s.palisade ? " [palissade]" : "")}");
        }
        return sb.ToString().TrimEnd();
    }
}
