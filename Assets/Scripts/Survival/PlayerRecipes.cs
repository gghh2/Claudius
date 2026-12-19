using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The recipes a character knows (BACKLOG 1044, user decision: option b). Hand recipes are known from the
/// start; the station recipes (fire, hide rack, forge: <see cref="CraftingCatalog.NeedsLearning"/>) are
/// learnt from the hamlet artisan who makes them (<see cref="CraftRecipe.artisans"/>), in dialogue
/// (<see cref="NPCDialogueActions"/>, ENSEIGNER), for a few credits that follow the artisan's regard for
/// the traveller (<see cref="TeachPrice"/>: a wary artisan does not teach, one of the hamlet teaches free).
/// Character state (ADR 0003): a component on the player's GameObject, no singleton, saved with the
/// character (<see cref="GetSaveData"/>). Learning goes through one request method, <see cref="TryLearnFrom"/>,
/// that checks then applies (the host will call it for a client).
/// </summary>
[DisallowMultipleComponent]
public class PlayerRecipes : MonoBehaviour
{
    readonly HashSet<string> known = new HashSet<string>();

    /// <summary>A recipe was learnt (recipe id).</summary>
    public event System.Action<string> Learnt;

    /// <summary>The recipes of <paramref name="player"/> (the component is added on first use).</summary>
    public static PlayerRecipes Of(GameObject player)
    {
        if (player == null) return null;
        PlayerRecipes r = player.GetComponent<PlayerRecipes>();
        return r != null ? r : player.AddComponent<PlayerRecipes>();
    }

    /// <summary>
    /// The local player's recipes. Single access point until the player registry (ADR 0003): the
    /// character is the GameObject that carries its vitals (PlayerControllerCC adds them).
    /// </summary>
    public static PlayerRecipes Local => PlayerRegistry.LocalVitals != null ? Of(PlayerRegistry.LocalVitals.gameObject) : null;

    /// <summary>True if <paramref name="who"/> may make <paramref name="r"/> (hand recipes always; no character: all, e.g. tools).</summary>
    public static bool Knows(PlayerRecipes who, CraftRecipe r)
    {
        if (r == null) return false;
        if (!CraftingCatalog.NeedsLearning(r)) return true;
        return who == null || who.known.Contains(r.id);
    }

    public bool Knows(CraftRecipe r) => Knows(this, r);

    public int KnownCount => known.Count;

    // ───────────────────────── Teaching ─────────────────────────

    /// <summary>
    /// What <paramref name="npc"/> asks to teach <paramref name="r"/>: -1 if it does not (not its trade, or it
    /// distrusts the traveller), 0 when free (the traveller is one of the hamlet), else the recipe's price ×
    /// the artisan's craft fee factor (SPEC_reputation).
    /// </summary>
    public static int TeachPrice(NPC npc, CraftRecipe r)
    {
        if (npc == null || r == null || !CraftingCatalog.Teaches(npc.npcRole, r)) return -1;
        ReputationTier tier = HamletReputation.TierOf(HamletReputation.Perceived(npc.npcName));
        if (tier == ReputationTier.Wary) return -1;
        if (tier == ReputationTier.OneOfUs) return 0;
        int basePrice = CraftingCatalog.TeachCost(r);
        return Mathf.Max(1, Mathf.CeilToInt(basePrice * ReputationSources.CraftFeeFactor(tier) - 0.001f));
    }

    /// <summary>Recipes <paramref name="npc"/> can teach and this character does not know yet.</summary>
    public List<CraftRecipe> Teachable(NPC npc)
    {
        var list = new List<CraftRecipe>();
        foreach (CraftRecipe r in CraftingCatalog.All)
            if (!Knows(r) && TeachPrice(npc, r) >= 0) list.Add(r);
        return list;
    }

    /// <summary>
    /// Request: <paramref name="npc"/> teaches <paramref name="recipeId"/>. Checks (its trade, its regard, not
    /// known, the credits) then applies (credits paid, recipe known). <paramref name="npcNote"/>: French note for
    /// the NPC's next reply; <paramref name="toast"/>: the player's notification (null when nothing happened).
    /// </summary>
    public bool TryLearnFrom(NPC npc, string recipeId, out string npcNote, out string toast)
    {
        npcNote = toast = null;
        CraftRecipe r = CraftingCatalog.Get(recipeId);
        if (r == null || npc == null) return false;
        if (Knows(r)) { npcNote = $"Le voyageur sait déjà faire : {r.displayName.ToLowerInvariant()}."; return false; }
        int price = TeachPrice(npc, r);
        if (price < 0) return false;
        PlayerWallet wallet = PlayerRegistry.LocalWallet;
        if (price > 0 && (wallet == null || wallet.Credits < price))
        {
            npcNote = $"Le voyageur n'a pas les {price} crédits que vous demandez pour lui apprendre {r.displayName.ToLowerInvariant()} : " +
                      "vous ne la lui apprenez pas encore, dites-le-lui simplement.";
            return false;
        }
        if (price > 0) wallet.SpendCredits(price);
        Learn(r.id);
        npcNote = $"Vous venez d'apprendre au voyageur à faire : {r.displayName.ToLowerInvariant()} ({CraftingCatalog.StationLabel(r)})" +
                  (price > 0 ? $", contre {price} crédits." : ", sans rien lui demander.") + " Ne la lui proposez plus.";
        toast = $"Recette apprise : {r.displayName} ({CraftingCatalog.StationLabel(r)})" + (price > 0 ? $", −{price} crédits." : ".");
        return true;
    }

    /// <summary>Adds a recipe (teaching, console). False if unknown id or already known.</summary>
    public bool Learn(string recipeId)
    {
        CraftRecipe r = CraftingCatalog.Get(recipeId);
        if (r == null || !CraftingCatalog.NeedsLearning(r) || !known.Add(r.id)) return false;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest)) Debug.Log("[Craft] Recette apprise : " + r.id);
        Learnt?.Invoke(r.id);
        return true;
    }

    // ───────────────────────── Save (character side) ─────────────────────────

    public KnownRecipesSaveData GetSaveData() => new KnownRecipesSaveData { recipes = new List<string>(known) };

    /// <summary>Null (a save older than the learning): every station recipe is known, as it was then.</summary>
    public void LoadSaveData(KnownRecipesSaveData data)
    {
        known.Clear();
        if (data == null || data.recipes == null)
        {
            foreach (CraftRecipe r in CraftingCatalog.All) if (CraftingCatalog.NeedsLearning(r)) known.Add(r.id);
            return;
        }
        foreach (string id in data.recipes)
        {
            CraftRecipe r = CraftingCatalog.Get(id);
            if (r != null) known.Add(r.id);
        }
    }
}

/// <summary>The station recipes a character has learnt (character side of the save, ADR 0003).</summary>
[System.Serializable]
public class KnownRecipesSaveData
{
    public List<string> recipes = new List<string>();
}
