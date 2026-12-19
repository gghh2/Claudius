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
        foreach (HamletResource r in HamletStores.Resources)
            if (store.Level01(r) < NeedLevel && TryNeed(r, out string itemId, out int quantity, out string shortage))
                hints.Add($"{shortage} → {FetchToken(itemId, quantity)}");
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
    /// The mission that answers a shortage of <paramref name="r"/>: the item and quantity of its FETCH, and the
    /// shortage in French (« le bois manque »). False for a resource no mission brings (fodder).
    /// Shared with the NPCs who hail the player about a real need (<see cref="NPCErrandBoard"/>).
    /// </summary>
    public static bool TryNeed(HamletResource r, out string itemId, out int quantity, out string shortage)
    {
        switch (r)
        {
            case HamletResource.Firewood: itemId = "fagots_de_bois"; quantity = 5; shortage = "le bois manque"; return true;
            case HamletResource.Food: itemId = "viande_de_gibier"; quantity = 3; shortage = "les vivres manquent"; return true;
            case HamletResource.Hides: itemId = "peaux_de_bete"; quantity = 2; shortage = "les peaux manquent"; return true;
            case HamletResource.Herbs: itemId = "herbes_medicinales"; quantity = 4; shortage = "les herbes manquent"; return true;
            default: itemId = null; quantity = 0; shortage = null; return false;
        }
    }

    /// <summary>« [QUEST:FETCH:fagots_de_bois:wilderness:5] ».</summary>
    public static string FetchToken(string itemId, int quantity) => $"[QUEST:FETCH:{itemId}:wilderness:{quantity}]";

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
