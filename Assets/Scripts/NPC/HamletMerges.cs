using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Hamlets merged into a village (village_fusion, user decision of 2026-12-18: Le Perche and the Ancien Obélisque
/// join La Grange). The scene says which: the village's <see cref="NPCHamlet.MergedZoneIds"/>, written by
/// Tools/Claudius/World/Hameaux/Village - fusionner. Nothing here is hard-coded.
///
/// <see cref="MigrateSave"/> rewrites an older save before it is applied (<see cref="SaveGameManager"/>): every
/// hamlet key of a merged hamlet becomes the village's key, and what was kept per hamlet is merged:
///   - stores (<see cref="HamletStoresSaveData"/>): summed per resource (the village capacity clamps them on load);
///   - reputation: the village's score is the mean of the scores saved for its parts (a part never met has no
///     entry and does not dilute it), its last contact the latest; deeds, gossip credits and daily gains follow;
///   - cash boxes (<see cref="HamletPurse"/>): summed, at most twice <see cref="HamletPurse.MaxCredits"/>;
///   - threats: the longest respite, the injuries, the live raid and the ripostes follow the village;
///   - hunts, lost-item errands, woodcutting claims, the guided start and the NPCs' hamlet news (shortage, surplus,
///     deed; a sighting keeps its place) follow the village.
/// NPCs need nothing: their hamlet comes from their house (its <see cref="NPCHome.Hamlet"/> is the village now).
/// A save written after the fusion has no old key: nothing changes (idempotent). World side only (the host
/// loads the world): no player state is touched.
/// </summary>
public static class HamletMerges
{
    /// <summary>Old hamlet key -> village key, from the scene: only keys no live hamlet still uses.</summary>
    public static Dictionary<string, string> BuildMap()
    {
        var map = new Dictionary<string, string>();
        IEnumerable<NPCHamlet> hamlets = NPCHamlet.All.Count > 0
            ? (IEnumerable<NPCHamlet>)NPCHamlet.All
            : Object.FindObjectsByType<NPCHamlet>(FindObjectsSortMode.None);
        var live = new HashSet<string>();
        foreach (NPCHamlet h in hamlets)
        {
            string key = HamletStores.KeyOf(h);
            if (!string.IsNullOrEmpty(key)) live.Add(key);
        }
        foreach (NPCHamlet h in hamlets)
        {
            if (h == null || h.MergedZoneIds == null) continue;
            string key = HamletStores.KeyOf(h);
            foreach (string old in h.MergedZoneIds)
                if (!string.IsNullOrEmpty(old) && !live.Contains(old) && !map.ContainsKey(old)) map[old] = key;
        }
        return map;
    }

    /// <summary>The village key of <paramref name="zoneId"/> when it names a merged hamlet, else the id itself.</summary>
    public static string Resolve(string zoneId, Dictionary<string, string> map)
    {
        if (string.IsNullOrEmpty(zoneId) || map == null || map.Count == 0) return zoneId;
        if (map.TryGetValue(zoneId, out string to)) return to;
        foreach (var kv in map)
            if (ZoneIdAliases.Same(kv.Key, zoneId)) return kv.Value;
        return zoneId;
    }

    /// <summary>Rewrites the hamlet keys of <paramref name="data"/> with the scene's merges (load; see the class summary).</summary>
    public static void MigrateSave(SaveData data)
    {
        if (data == null) return;
        Dictionary<string, string> map = BuildMap();
        if (map.Count == 0) return;
        int changes = MigrateSave(data, map);
        if (changes > 0)
            Debug.Log($"[SaveGame] Hameaux fusionnés : {changes} donnée(s) de la sauvegarde rattachée(s) au village " +
                      $"({string.Join(", ", Describe(map))}).");
    }

    static IEnumerable<string> Describe(Dictionary<string, string> map)
    {
        foreach (var kv in map) yield return kv.Key + " -> " + kv.Value;
    }

    /// <summary>Same, with an explicit map (tests, console). Returns the number of values changed.</summary>
    public static int MigrateSave(SaveData data, Dictionary<string, string> map)
    {
        if (data == null || map == null || map.Count == 0) return 0;
        int n = 0;
        n += Stores(data.hamletStoresData, map);
        n += Reputation(data.reputationData, map);
        n += Purses(data.shopStockData, map);
        n += Threats(data.threatsData, map);
        n += Hunts(data.huntsData, map);
        n += Errands(data.errandsData, map);
        n += Lumber(data.lumberData, map);
        if (data.guidedStartData != null) n += Rewrite(ref data.guidedStartData.hamletZoneId, map);
        if (data.npcData != null)
            foreach (NPCSaveData npc in data.npcData)
                if (npc != null && npc.life != null && npc.life.facts != null)
                    foreach (NPCFact f in npc.life.facts)
                        if (f != null && IsHamletNews(f.kind)) n += Rewrite(ref f.zoneId, map);
        return n;
    }

    /// <summary>News keyed by a hamlet (its stores, a deed for it); a sighting or an event names a place: left alone.</summary>
    static bool IsHamletNews(NPCFactKind kind) => kind == NPCFactKind.Shortage || kind == NPCFactKind.Surplus || kind == NPCFactKind.Deed;

    static int Rewrite(ref string zoneId, Dictionary<string, string> map)
    {
        string to = Resolve(zoneId, map);
        if (to == zoneId) return 0;
        zoneId = to;
        return 1;
    }

    // ───────────────────────── Stores ─────────────────────────

    static int Stores(HamletStoresSaveData d, Dictionary<string, string> map)
    {
        if (d == null || d.entries == null) return 0;
        int n = 0;
        var merged = new List<HamletStoresSaveData.Entry>();
        var byKey = new Dictionary<string, HamletStoresSaveData.Entry>();
        foreach (HamletStoresSaveData.Entry e in d.entries)
        {
            if (e == null) continue;
            n += Rewrite(ref e.zoneId, map);
            string key = e.zoneId + "|" + e.resource;
            if (byKey.TryGetValue(key, out HamletStoresSaveData.Entry first)) { first.amount += e.amount; n++; continue; }
            byKey[key] = e;
            merged.Add(e);
        }
        d.entries = merged;
        return n;
    }

    // ───────────────────────── Reputation ─────────────────────────

    static int Reputation(ReputationSaveData d, Dictionary<string, string> map)
    {
        if (d == null || !d.hasData) return 0;
        int n = 0;
        if (d.hamlets != null)
        {
            var merged = new List<ReputationSaveData.HamletEntry>();
            var byKey = new Dictionary<string, (ReputationSaveData.HamletEntry entry, float sum, int count)>();
            foreach (ReputationSaveData.HamletEntry e in d.hamlets)
            {
                if (e == null) continue;
                n += Rewrite(ref e.zoneId, map);
                if (e.zoneId == null) { merged.Add(e); continue; }
                if (byKey.TryGetValue(e.zoneId, out var acc))
                {
                    acc.entry.lastContactDay = Mathf.Max(acc.entry.lastContactDay, e.lastContactDay);
                    byKey[e.zoneId] = (acc.entry, acc.sum + e.score, acc.count + 1);
                    n++;
                    continue;
                }
                byKey[e.zoneId] = (e, e.score, 1);
                merged.Add(e);
            }
            foreach (var acc in byKey.Values) acc.entry.score = acc.sum / acc.count;
            d.hamlets = merged;
        }
        if (d.deeds != null)
            foreach (ReputationSaveData.DeedEntry e in d.deeds)
                if (e != null) n += Rewrite(ref e.zoneId, map);
        if (d.credited != null)
        {
            var seen = new HashSet<string>();
            var kept = new List<string>();
            foreach (string k in d.credited)
            {
                if (string.IsNullOrEmpty(k)) continue;
                string v = k;
                int bar = k.IndexOf('|');
                if (bar >= 0)
                {
                    string zone = k.Substring(bar + 1);
                    if (Rewrite(ref zone, map) > 0) { v = k.Substring(0, bar + 1) + zone; n++; }
                }
                if (seen.Add(v)) kept.Add(v);
            }
            d.credited = kept;
        }
        if (d.gains != null)
        {
            var merged = new List<ReputationSaveData.GainEntry>();
            var byKey = new Dictionary<string, ReputationSaveData.GainEntry>();
            foreach (ReputationSaveData.GainEntry e in d.gains)
            {
                if (e == null) continue;
                n += Rewrite(ref e.zoneId, map);
                if (e.zoneId != null && byKey.TryGetValue(e.zoneId, out ReputationSaveData.GainEntry first))
                {
                    if (e.day == first.day) { first.sold += e.sold; first.gift += e.gift; }
                    else if (e.day > first.day) { first.day = e.day; first.sold = e.sold; first.gift = e.gift; }
                    n++;
                    continue;
                }
                if (e.zoneId != null) byKey[e.zoneId] = e;
                merged.Add(e);
            }
            d.gains = merged;
        }
        return n;
    }

    // ───────────────────────── Cash boxes ─────────────────────────

    static int Purses(ShopStockSaveData d, Dictionary<string, string> map)
    {
        if (d == null || d.purses == null) return 0;
        int n = 0;
        var merged = new List<HamletPurse.Purse>();
        var byKey = new Dictionary<string, HamletPurse.Purse>();
        foreach (HamletPurse.Purse p in d.purses)
        {
            if (p == null) continue;
            n += Rewrite(ref p.zoneId, map);
            if (p.zoneId != null && byKey.TryGetValue(p.zoneId, out HamletPurse.Purse first))
            {
                first.credits = Mathf.Min(first.credits + p.credits, 2 * HamletPurse.MaxCredits);
                first.day = Mathf.Max(first.day, p.day);
                n++;
                continue;
            }
            if (p.zoneId != null) byKey[p.zoneId] = p;
            merged.Add(p);
        }
        d.purses = merged;
        return n;
    }

    // ───────────────────────── Threats, hunts, errands, woodcutting ─────────────────────────

    static int Threats(HamletThreatSaveData d, Dictionary<string, string> map)
    {
        if (d == null) return 0;
        int n = Rewrite(ref d.liveRaidZone, map);
        if (d.respite != null)
        {
            var merged = new List<HamletRespite>();
            var byKey = new Dictionary<string, HamletRespite>();
            foreach (HamletRespite r in d.respite)
            {
                if (r == null) continue;
                n += Rewrite(ref r.zoneId, map);
                if (r.zoneId != null && byKey.TryGetValue(r.zoneId, out HamletRespite first))
                {
                    first.untilNight = Mathf.Max(first.untilNight, r.untilNight);
                    n++;
                    continue;
                }
                if (r.zoneId != null) byKey[r.zoneId] = r;
                merged.Add(r);
            }
            d.respite = merged;
        }
        if (d.injuries != null)
            foreach (NPCInjury i in d.injuries)
                if (i != null) n += Rewrite(ref i.zoneId, map);
        if (d.ripostes != null)
        {
            var merged = new List<SavedRiposte>();
            var seen = new Dictionary<string, SavedRiposte>();
            foreach (SavedRiposte r in d.ripostes)
            {
                if (r == null) continue;
                n += Rewrite(ref r.zoneId, map);
                string key = r.zoneId + "|" + r.territoryId;
                if (seen.TryGetValue(key, out SavedRiposte first))
                {
                    first.firstDay = Mathf.Min(first.firstDay, r.firstDay);
                    n++;
                    continue;
                }
                seen[key] = r;
                merged.Add(r);
            }
            d.ripostes = merged;
        }
        return n;
    }

    static int Hunts(HuntSaveData d, Dictionary<string, string> map)
    {
        if (d == null || d.hunts == null) return 0;
        int n = 0;
        foreach (SavedHunt h in d.hunts)
            if (h != null) n += Rewrite(ref h.zoneId, map);
        return n;
    }

    static int Errands(NPCErrandSaveData d, Dictionary<string, string> map)
    {
        if (d == null) return 0;
        int n = 0;
        if (d.lostItems != null)
            foreach (NPCErrandLostItem i in d.lostItems)
                if (i != null) n += Rewrite(ref i.zoneId, map);
        if (d.lostRolls != null)
        {
            var merged = new List<NPCErrandLostRoll>();
            var byKey = new Dictionary<string, NPCErrandLostRoll>();
            foreach (NPCErrandLostRoll r in d.lostRolls)
            {
                if (r == null) continue;
                n += Rewrite(ref r.zoneId, map);
                if (r.zoneId != null && byKey.TryGetValue(r.zoneId, out NPCErrandLostRoll first))
                {
                    first.day = Mathf.Max(first.day, r.day);
                    n++;
                    continue;
                }
                if (r.zoneId != null) byKey[r.zoneId] = r;
                merged.Add(r);
            }
            d.lostRolls = merged;
        }
        return n;
    }

    static int Lumber(LumberSaveData d, Dictionary<string, string> map)
    {
        if (d == null) return 0;
        int n = 0;
        if (d.trees != null)
            foreach (LumberSaveData.TreeState t in d.trees)
                if (t != null) n += Rewrite(ref t.hamlet, map);
        if (d.billets != null)
            foreach (LumberSaveData.BilletState b in d.billets)
                if (b != null) n += Rewrite(ref b.hamlet, map);
        return n;
    }
}
