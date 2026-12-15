using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// « Tu as à manger ? » (Lot 3 of the NPC plan, SPEC_survie §1.7): the quest analysis call may
/// answer [GIVE:item:qty]; the chat never gives anything (architecture B2). An NPC gives at most
/// one portion of trail rations a day, taken from its hamlet's food store, and only while that
/// store is above <see cref="MinFoodLevel"/>; otherwise it points to the shop (opened if it has
/// one). Whatever was asked, the gift is one <see cref="ConsumableCatalog.TrailRations"/>.
/// </summary>
public static class NPCFoodGift
{
    /// <summary>The hamlet keeps this share of its food for its own people.</summary>
    public const float MinFoodLevel = 0.3f;
    public const string Source = "don au voyageur";

    static readonly Regex GiveToken = new Regex(@"\[GIVE:([^:\]]+)(?::(\d+))?\]", RegexOptions.IgnoreCase);

    // NPC name -> game day of its last gift (session; a reload may allow one more, harmless).
    // Shared with the dialogue gifts (NPCGifts): one gift a day per NPC, whatever it is.
    static readonly Dictionary<string, int> lastGiftDay = new Dictionary<string, int>();
    static readonly Dictionary<string, float> lastGiftRealtime = new Dictionary<string, float>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Clear() { lastGiftDay.Clear(); lastGiftRealtime.Clear(); }

    static int Today => GameClock.Instance != null ? GameClock.Instance.Day : 0;

    /// <summary>True if <paramref name="npcName"/> already gave the traveller something today.</summary>
    public static bool GaveToday(string npcName) =>
        !string.IsNullOrEmpty(npcName) && lastGiftDay.TryGetValue(npcName, out int day) && day == Today;

    /// <summary>Seconds (real time) since <paramref name="npcName"/>'s last gift; +infinity if none.</summary>
    public static float SecondsSinceGift(string npcName) =>
        !string.IsNullOrEmpty(npcName) && lastGiftRealtime.TryGetValue(npcName, out float t) ? Time.realtimeSinceStartup - t : float.PositiveInfinity;

    /// <summary>Records a gift of <paramref name="npcName"/> (food here, or a dialogue gift).</summary>
    public static void NoteGift(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return;
        lastGiftDay[npcName] = Today;
        lastGiftRealtime[npcName] = Time.realtimeSinceStartup;
    }

    public enum Outcome { Given, AlreadyGiven, StoreLow, Failed }

    /// <summary>True if the analysis output holds a [GIVE:...] token.</summary>
    public static bool IsGiveToken(string analysisOutput) => !string.IsNullOrEmpty(analysisOutput) && GiveToken.IsMatch(analysisOutput);

    /// <summary>
    /// Applies a [GIVE:...] answer for <paramref name="npcName"/>. Returns the outcome and a French
    /// note for the NPC's next reply (<paramref name="npcNote"/>) and a toast for the player.
    /// </summary>
    public static Outcome TryGive(string npcName, out string npcNote, out string toast)
    {
        npcNote = null;
        toast = null;
        if (GaveToday(npcName))
        {
            npcNote = "Vous avez déjà donné une portion au voyageur aujourd'hui : vous ne pouvez pas faire plus.";
            return Outcome.AlreadyGiven;
        }

        GameObject npc = QuestManagerHelper.FindExistingNPCByName(npcName);
        HamletStores store = npc != null ? HamletStores.ForNpc(npc) : null;
        // No hamlet economy for this NPC (merchant, isolated): it shares from its own bag.
        if (store != null)
        {
            // The hamlet's regard (SPEC_reputation): a friend gets fed from a lower store, a distrusted one never.
            ReputationTier feeling = HamletReputation.TierOf(HamletReputation.Perceived(npcName));
            if (feeling == ReputationTier.Wary)
            {
                npcNote = "Vous vous méfiez du voyageur : vous ne lui donnez rien, qu'il aille acheter de quoi manger.";
                return Outcome.StoreLow;
            }
            float floor = ReputationSources.FoodGiftFloor(feeling, MinFoodLevel);
            if (store.Level01(HamletResource.Food) <= floor || !store.TryTake(HamletResource.Food, 1, Source))
            {
                npcNote = "Les vivres du hameau sont trop bas pour en donner : vous ne pouvez rien offrir au voyageur, " +
                          "conseillez-lui d'acheter de quoi manger.";
                return Outcome.StoreLow;
            }
        }
        if (PlayerInventory.Instance == null) return Outcome.Failed;

        PlayerInventory.Instance.AddItem(ConsumableCatalog.TrailRations, 1);
        NoteGift(npcName);
        npcNote = "Vous venez de donner une portion de provisions de route au voyageur (une seule par jour).";
        toast = $"{npcName} vous donne : {ConsumableCatalog.DisplayName(ConsumableCatalog.TrailRations)}";
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[AI] {npcName} donne une portion au voyageur" + (store != null ? $" ({store.DisplayName} : vivres {store.Amount(HamletResource.Food)})" : ""));
        return Outcome.Given;
    }
}
