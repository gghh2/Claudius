using System.Collections.Generic;
using System.Text;

/// <summary>
/// The real needs of the NPC's hamlet for the quest analysis call (Lot 3 of the NPC plan): a store
/// running short steers the mission proposed, with the existing quest types (FETCH of firewood
/// or game meat; DELIVERY of a sack of food from a hamlet that has some to one that runs short). Empty when nothing is short.
/// </summary>
public static class HamletNeedsAnalysis
{
    /// <summary>A resource below this level is a real need (HamletStores « manque » / « bas »).</summary>
    public const float NeedLevel = 0.4f;
    /// <summary>At or above this, the hamlet can send food to a hamlet in need.</summary>
    public const float SpareLevel = 0.6f;

    /// <summary>Block appended to the analysis prompt (starts with a blank line), or "".</summary>
    public static string BuildPromptBlock(string npcName)
    {
        NPCRoutine routine = NPCRoutine.Find(npcName);
        string zoneId = routine != null && routine.IsReady ? routine.HamletZoneId : null;
        HamletStores store = HamletStores.Get(zoneId);
        if (store == null) return "";

        var hints = new List<string>();
        if (store.Level01(HamletResource.Firewood) < NeedLevel)
            hints.Add("le bois manque → [QUEST:FETCH:fagots_de_bois:wilderness:5]");
        if (store.Level01(HamletResource.Food) < NeedLevel)
            hints.Add("les vivres manquent → [QUEST:FETCH:viande_de_gibier:wilderness:3]");
        if (store.Level01(HamletResource.Hides) < NeedLevel)
            hints.Add("les peaux manquent → [QUEST:FETCH:peaux_de_bete:wilderness:2]");
        if (store.Level01(HamletResource.Herbs) < NeedLevel)
            hints.Add("les herbes manquent → [QUEST:FETCH:herbes_medicinales:wilderness:4]");
        string sharing = SharingHint(store, zoneId);
        if (hints.Count == 0 && sharing == null) return "";

        var sb = new StringBuilder();
        if (hints.Count > 0)
            sb.Append("\n\nBESOINS RÉELS du hameau de ").Append(npcName).Append(" (« ").Append(HamletLabel.Of(zoneId)).Append(" ») : ")
              .Append(string.Join(" ; ", hints)).Append('.');
        if (sharing != null)
            sb.Append(hints.Count > 0 ? "\n" : "\n\n").Append(sharing);
        sb.Append("\nSi le joueur cherche une mission, préfère une quête qui répond à ce besoin, sauf si la conversation " +
                  "porte clairement sur autre chose. Ce n'est PAS une raison d'en proposer une s'il n'en cherche pas.");
        return sb.ToString();
    }

    /// <summary>
    /// The NPC's hamlet has food to spare and another hamlet runs short: a DELIVERY of a sack of
    /// food to one of its residents (QuestStoreCredit moves the food between the two stores).
    /// </summary>
    static string SharingHint(HamletStores store, string zoneId)
    {
        if (store.Level01(HamletResource.Food) < SpareLevel) return null;
        HamletStores neediest = null;
        foreach (HamletStores other in HamletStores.All)
            if (other != store && other.Level01(HamletResource.Food) < NeedLevel
                && (neediest == null || other.Level01(HamletResource.Food) < neediest.Level01(HamletResource.Food)))
                neediest = other;
        if (neediest == null) return null;
        foreach (NPCRoutine r in HamletLabel.Residents(neediest.ZoneId))
            return $"HAMEAU VOISIN : « {HamletLabel.Of(neediest.ZoneId)} » manque de vivres, le vôtre en a assez → " +
                   $"[QUEST:DELIVERY:sac_de_vivres:{r.NpcName}:{neediest.ZoneId}].";
        return null;
    }
}
