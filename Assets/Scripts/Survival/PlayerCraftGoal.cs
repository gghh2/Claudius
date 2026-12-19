using System.Collections.Generic;
using UnityEngine;

/// <summary>Kind of a step of a craft goal (<see cref="PlayerCraftGoal"/>).</summary>
public enum CraftStepKind
{
    /// <summary>A material picked up from a gather node (« Ramasser des branches 0/4 »).</summary>
    Gather,
    /// <summary>Neither gathered nor made by hand: hunted, bought, traded (« Se procurer : peau de lapin 2/4 »).</summary>
    Obtain,
    /// <summary>An intermediate item made by a recipe (« Fabriquer : fagot de bois 0/1 »).</summary>
    Craft,
    /// <summary>The recipe followed itself, last step; done when it is made.</summary>
    Final,
}

/// <summary>One line of the goal's chain, in the order the player does them.</summary>
public struct CraftStep
{
    public CraftStepKind kind;
    public string itemId;
    /// <summary>French line without the count: « Ramasser des branches », « Fabriquer : fagot de bois ».</summary>
    public string text;
    public int have, need;
    public bool done;
    /// <summary>The recipe of a Craft / Final step, else null.</summary>
    public CraftRecipe recipe;

    /// <summary>« Ramasser des branches 0/4 » (no count on the final step).</summary>
    public string Line => kind == CraftStepKind.Final ? text : $"{text} {Mathf.Min(have, need)}/{need}";
}

/// <summary>
/// Personal craft goal for one recipe (F7 BUG-20261217-221815, decomposed by F7 BUG-20261218-111135): « Suivre » in
/// the detail of a recipe that misses inputs. The goal is broken down through the recipes of
/// <see cref="CraftingCatalog"/> down to what is picked up, in the order the player does it, each step checked
/// when it is met, counting what the player already carries:
/// « Ramasser des branches 0/4 » → « Fabriquer : fagot de bois 0/1 » → « Fabriquer : Feu de camp ».
/// The marker points the nearest gather node (<see cref="GatherNodes"/>) of the first gathering step not done.
/// The goal ends with a toast when the recipe followed is made (<see cref="CraftService.OnCrafted"/>).
///
/// Not a quest: no giver, no reward, never in <see cref="QuestJournal"/>, so no NPC and no AI prompt ever sees
/// it (<see cref="QuestTurnInPrompt"/>, <c>GetStatusForAI</c> only read the journal). The quest screens show it
/// beside the missions: compass, maps (<see cref="MapPointCollector"/>), the floating label within 60 m
/// (<see cref="QuestMarkerSystem"/>), the journal (<see cref="QuestJournalUI"/>) and a HUD card (<see cref="CraftGoalHUD"/>).
///
/// Character state (ADR 0003): a component on the player's GameObject, no singleton, saved with the character.
/// One goal at a time: following another recipe replaces it. Changes go through <see cref="TryFollow"/> and
/// <see cref="Abandon"/> (check, then apply).
/// </summary>
[DisallowMultipleComponent]
public class PlayerCraftGoal : MonoBehaviour
{
    /// <summary>Id of the goal's point on the maps (MapPoint.questId): never a journal quest id.</summary>
    public const string MapId = "craft_goal";

    const float CheckSeconds = 0.5f;
    const float TargetSeconds = 1f;
    /// <summary>Gather nodes are looked for within this distance (m).</summary>
    const float SearchRadius = 800f;
    /// <summary>Recipes inside recipes, at most this deep (the catalogue goes 2 deep today).</summary>
    const int MaxDepth = 4;

    CraftRecipe recipe;
    float nextCheck;
    float nextTarget;
    bool hasTarget;
    Vector3 targetPosition;
    string targetLabel;
    string targetItem;
    string progressLine;
    readonly List<CraftStep> steps = new List<CraftStep>();

    /// <summary>The goal started, ended or its counts changed (UI refresh).</summary>
    public event System.Action Changed;

    // ───────────────────────── Access ─────────────────────────

    /// <summary>The goal of <paramref name="player"/> (the component is added on first use).</summary>
    public static PlayerCraftGoal Of(GameObject player)
    {
        if (player == null) return null;
        PlayerCraftGoal g = player.GetComponent<PlayerCraftGoal>();
        return g != null ? g : player.AddComponent<PlayerCraftGoal>();
    }

    /// <summary>
    /// The local player's goal. Single access point until the player registry (ADR 0003), like
    /// <see cref="PlayerRecipes.Local"/>: the character is the GameObject that carries its vitals.
    /// </summary>
    public static PlayerCraftGoal Local => PlayerRegistry.LocalVitals != null ? Of(PlayerRegistry.LocalVitals.gameObject) : null;

    /// <summary>The local goal when one is being followed, else null (HUD, maps: never adds the component).</summary>
    public static PlayerCraftGoal LocalActive
    {
        get
        {
            PlayerCraftGoal g = PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.GetComponent<PlayerCraftGoal>() : null;
            return g != null && g.IsActive ? g : null;
        }
    }

    public bool IsActive => recipe != null;
    public CraftRecipe Recipe => recipe;
    public bool Follows(CraftRecipe r) => r != null && recipe == r;

    /// <summary>The chain, in order (gathering, intermediate crafts, then the recipe followed). Read-only.</summary>
    public IReadOnlyList<CraftStep> Steps => steps;

    /// <summary>Index of the first step not done (the one to do now), -1 when none.</summary>
    public int CurrentStepIndex
    {
        get
        {
            for (int i = 0; i < steps.Count; i++) if (!steps[i].done) return i;
            return -1;
        }
    }

    /// <summary>One line for the journal: « Ramasser des branches 0/4 → Fabriquer : fagot de bois 0/1 → Fabriquer : Feu de camp ».</summary>
    public string ProgressLine => progressLine ?? "";

    // ───────────────────────── Requests ─────────────────────────

    /// <summary>
    /// Request: follow recipe <paramref name="recipeId"/> (replaces the current goal).
    /// Refused when the recipe is unknown or nothing is missing. <paramref name="toast"/>: the player's notification.
    /// </summary>
    public bool TryFollow(string recipeId, out string toast)
    {
        CraftRecipe r = CraftingCatalog.Get(recipeId);
        if (r == null) { toast = null; return false; }
        if (!HasMissingInputs(r) && !MissesTool(r))
        {
            toast = "Vous avez déjà tout pour : " + r.displayName;
            return false;
        }
        CraftRecipe previous = recipe;
        Set(r);
        toast = previous != null && previous != r
            ? $"Objectif : {r.displayName} (remplace {previous.displayName})"
            : "Objectif : " + r.displayName;
        return true;
    }

    /// <summary>Request: stop following the goal (nothing else changes).</summary>
    public void Abandon()
    {
        if (recipe == null) return;
        Set(null);
    }

    void Set(CraftRecipe r)
    {
        recipe = r;
        hasTarget = false;
        targetLabel = targetItem = null;
        nextCheck = nextTarget = 0f;
        steps.Clear();
        Refresh();
        Changed?.Invoke();
    }

    // ───────────────────────── Inputs ─────────────────────────

    /// <summary>Have / need of the direct inputs (the recipe's option the player is closest to; kept tools left out).</summary>
    public static List<CraftNeed> Inputs(CraftRecipe r)
    {
        var list = new List<CraftNeed>();
        if (r == null) return list;
        foreach (CraftNeed n in CraftService.Needs(r))
            if (System.Array.IndexOf(r.tools, n.id) < 0) list.Add(n);
        return list;
    }

    /// <summary>At least one input of <paramref name="r"/> is missing (tools aside).</summary>
    public static bool HasMissingInputs(CraftRecipe r)
    {
        foreach (CraftNeed n in Inputs(r)) if (n.Missing) return true;
        return false;
    }

    /// <summary>« touche P », or the pad's d-pad direction for the craft panel.</summary>
    static string CraftKey => GameInput.Label(GameAction.Craft, "touche P");

    static bool MissesTool(CraftRecipe r)
    {
        if (r == null) return false;
        foreach (string t in r.tools) if (!OwnsTool(t)) return true;
        return false;
    }

    static bool OwnsTool(string id) => PlayerRegistry.LocalEquipment != null && PlayerRegistry.LocalEquipment.Has(id);

    public List<CraftNeed> Inputs() => Inputs(recipe);

    // ───────────────────────── Decomposition ─────────────────────────

    /// <summary>
    /// The chain of <paramref name="r"/> for what the player carries now. Counts are shared along the chain
    /// (branches held count once, for the first step that uses them). Under a step already met, the steps
    /// are shown met too (after the faggot is made, « Ramasser des branches 4/4 » stays checked).
    /// </summary>
    public static List<CraftStep> Decompose(CraftRecipe r)
    {
        var result = new List<CraftStep>();
        if (r == null) return result;
        var available = new Dictionary<string, int>();
        var chain = new HashSet<string> { r.id };
        CraftInput[] option = ChooseOption(r, available, 1);
        if (option != null)
            foreach (CraftInput input in option) AddNeed(result, input, input.quantity, false, 1, chain, available);
        foreach (string tool in r.tools) AddTool(result, tool, 1, chain, available);
        result.Add(new CraftStep
        {
            kind = CraftStepKind.Final, recipe = r, itemId = r.outputId, need = 1,
            text = "Fabriquer : " + r.displayName + StationSuffix(r),
        });
        return result;
    }

    static void AddNeed(List<CraftStep> into, CraftInput input, int need, bool parentDone, int depth,
                        HashSet<string> chain, Dictionary<string, int> available)
    {
        int have;
        if (parentDone) have = need;
        else
        {
            have = Mathf.Min(Available(input, available), need);
            Consume(input, have, available);
        }
        int missing = need - have;

        // Picked up from the ground first: a material that is both gathered and made stays a gathering step.
        CraftRecipe sub = !input.prefix && GatherOf(input.id) == null ? RecipeFor(input.id) : null;
        if (sub != null && depth <= MaxDepth && !chain.Contains(sub.id))
        {
            bool childrenDone = parentDone || missing <= 0;
            int crafts = Mathf.CeilToInt((float)(missing > 0 ? missing : need) / Mathf.Max(1, sub.outputQuantity));
            chain.Add(sub.id);
            CraftInput[] option = ChooseOption(sub, available, crafts);
            if (option != null)
                foreach (CraftInput child in option)
                    AddNeed(into, child, child.quantity * crafts, childrenDone, depth + 1, chain, available);
            if (!childrenDone)   // a kept tool of a step already met: nothing to show
                foreach (string tool in sub.tools) AddTool(into, tool, depth + 1, chain, available);
            chain.Remove(sub.id);
            into.Add(new CraftStep
            {
                kind = CraftStepKind.Craft, recipe = sub, itemId = input.id, have = have, need = need, done = missing <= 0,
                text = "Fabriquer : " + Lower(CraftService.InputLabel(input)) + StationSuffix(sub),
            });
            return;
        }

        GatherDefinition gather = input.prefix ? null : GatherOf(input.id);
        into.Add(new CraftStep
        {
            kind = gather != null ? CraftStepKind.Gather : CraftStepKind.Obtain,
            itemId = input.id, have = have, need = need, done = missing <= 0,
            text = gather != null ? gather.verb : "Se procurer : " + Lower(CraftService.InputLabel(input)),
        });
    }

    /// <summary>A kept tool: nothing when owned; else made by its recipe (the strong line needs the line) or to obtain.</summary>
    static void AddTool(List<CraftStep> into, string tool, int depth, HashSet<string> chain, Dictionary<string, int> available)
    {
        if (string.IsNullOrEmpty(tool) || OwnsTool(tool)) return;
        CraftRecipe sub = RecipeFor(tool);
        if (sub != null && depth <= MaxDepth && !chain.Contains(sub.id))
        {
            chain.Add(sub.id);
            CraftInput[] option = ChooseOption(sub, available, 1);
            if (option != null)
                foreach (CraftInput child in option) AddNeed(into, child, child.quantity, false, depth + 1, chain, available);
            chain.Remove(sub.id);
            into.Add(new CraftStep
            {
                kind = CraftStepKind.Craft, recipe = sub, itemId = tool, need = 1,
                text = "Fabriquer : " + Lower(ConsumableCatalog.DisplayName(tool)) + StationSuffix(sub),
            });
            return;
        }
        into.Add(new CraftStep
        {
            kind = CraftStepKind.Obtain, itemId = tool, need = 1,
            text = "Se procurer : " + Lower(ConsumableCatalog.DisplayName(tool)),
        });
    }

    /// <summary>The option of <paramref name="r"/> with the smallest share missing, for what is still available.</summary>
    static CraftInput[] ChooseOption(CraftRecipe r, Dictionary<string, int> available, int crafts)
    {
        CraftInput[] best = null;
        float bestShare = float.MaxValue;
        foreach (CraftInput[] option in r.options)
        {
            float missing = 0f, total = 0f;
            foreach (CraftInput input in option)
            {
                int need = input.quantity * crafts;
                total += need;
                missing += Mathf.Max(0, need - Available(input, available));
            }
            float share = total > 0f ? missing / total : 0f;
            if (share < bestShare) { bestShare = share; best = option; }
        }
        return best;
    }

    static string Key(CraftInput input) => input.prefix ? "*" + input.id : input.id;

    static int Available(CraftInput input, Dictionary<string, int> available)
    {
        string key = Key(input);
        if (!available.TryGetValue(key, out int n))
        {
            n = CraftService.Count(input);
            available[key] = n;
        }
        return n;
    }

    static void Consume(CraftInput input, int n, Dictionary<string, int> available)
    {
        if (n <= 0) return;
        available[Key(input)] = Mathf.Max(0, Available(input, available) - n);
    }

    /// <summary>The recipe whose output is <paramref name="itemId"/> (fagots_de_bois → « Fagot »), else null.</summary>
    static CraftRecipe RecipeFor(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return null;
        foreach (CraftRecipe r in CraftingCatalog.All)
            if (r.outputId == itemId) return r;
        return null;
    }

    /// <summary>A gather node kind that gives <paramref name="itemId"/>, the one the player can gather first; null if none.</summary>
    static GatherDefinition GatherOf(string itemId)
    {
        GatherDefinition any = null;
        for (int k = 0; k < MaterialCatalog.GatherKindCount; k++)
        {
            GatherDefinition def = MaterialCatalog.Gather((GatherKind)k);
            if (def == null || def.itemId != itemId) continue;
            if (def.HasTool) return def;
            if (any == null) any = def;
        }
        return any;
    }

    static string StationSuffix(CraftRecipe r) =>
        r == null || r.station == CraftStation.Hand ? "" : " (" + CraftingCatalog.StationLabel(r) + ")";

    // ───────────────────────── Live ─────────────────────────

    void OnEnable()
    {
        if (PlayerRegistry.LocalInventory != null) PlayerRegistry.LocalInventory.OnItemsChanged += OnItems;
        CraftService.OnCrafted += OnCrafted;
    }

    void OnDisable()
    {
        if (PlayerRegistry.LocalInventory != null) PlayerRegistry.LocalInventory.OnItemsChanged -= OnItems;
        CraftService.OnCrafted -= OnCrafted;
    }

    void OnItems() { nextCheck = 0f; nextTarget = 0f; }

    /// <summary>The recipe followed is made: the goal is reached. An intermediate one: recount now.</summary>
    void OnCrafted(CraftRecipe r)
    {
        if (recipe == null || r == null) return;
        if (r != recipe) { OnItems(); return; }
        string name = recipe.displayName;
        Set(null);
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess("Objectif atteint : " + name);
    }

    void Update()
    {
        if (recipe == null) return;
        // Real time: the counts follow the bag even while a panel holds the game.
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + CheckSeconds;
        bool changed = Refresh();
        if (changed) Changed?.Invoke();
    }

    /// <summary>Rebuilds the chain; moves the target every second. True when a line changed.</summary>
    bool Refresh()
    {
        if (recipe == null)
        {
            steps.Clear();
            progressLine = null;
            hasTarget = false;
            return false;
        }
        List<CraftStep> chain = Decompose(recipe);
        var parts = new List<string>(chain.Count);
        string nextId = null;
        foreach (CraftStep s in chain)
        {
            parts.Add(s.done ? s.Line + " (fait)" : s.Line);
            if (!s.done && nextId == null && s.kind == CraftStepKind.Gather && GatherMask(s.itemId) != 0) nextId = s.itemId;
        }
        string line = string.Join(" → ", parts);
        steps.Clear();
        steps.AddRange(chain);

        bool changed = line != progressLine || nextId != targetItem;
        progressLine = line;
        if (nextId != targetItem) { targetItem = nextId; nextTarget = 0f; }
        if (Time.unscaledTime >= nextTarget)
        {
            nextTarget = Time.unscaledTime + TargetSeconds;
            FindTarget();
        }
        return changed;
    }

    void FindTarget()
    {
        hasTarget = false;
        targetLabel = null;
        GatherNodes nodes = GatherNodes.Instance;
        if (targetItem == null || nodes == null) return;
        int index = nodes.FindNearestOfKinds(transform.position, GatherMask(targetItem), SearchRadius, out Vector3 at);
        if (index < 0) return;
        GatherDefinition def = nodes.DefinitionOf(index);
        hasTarget = true;
        targetPosition = at;
        targetLabel = def != null ? def.verb + (def.nightOnly && !MaterialCatalog.IsNight ? " (la nuit)" : "") : "Ramasser";
    }

    /// <summary>Gather kinds that give <paramref name="itemId"/> and that the player can gather (bit 1 &lt;&lt; kind); 0: none.</summary>
    static int GatherMask(string itemId)
    {
        int mask = 0;
        for (int k = 0; k < MaterialCatalog.GatherKindCount; k++)
        {
            GatherDefinition def = MaterialCatalog.Gather((GatherKind)k);
            if (def != null && def.itemId == itemId && def.HasTool) mask |= 1 << k;
        }
        return mask;
    }

    /// <summary>Where the marker points: the nearest gather node for the next gathering step. False when none.</summary>
    public bool TryGetTarget(out Vector3 position, out string label)
    {
        position = targetPosition;
        label = targetLabel;
        return recipe != null && hasTarget;
    }

    /// <summary>Second line of the journal card: what is to do now, and where.</summary>
    public string NextLine
    {
        get
        {
            if (recipe == null) return "";
            int i = CurrentStepIndex;
            if (i < 0) return "";
            CraftStep s = steps[i];
            switch (s.kind)
            {
                case CraftStepKind.Gather:
                    if (hasTarget)
                    {
                        float d = Vector3.Distance(transform.position, targetPosition);
                        return $"{targetLabel} · point de récolte à {Mathf.RoundToInt(d)} m";
                    }
                    return GatherMask(s.itemId) != 0
                        ? "Aucun point de récolte connu à moins de " + Mathf.RoundToInt(SearchRadius) + " m"
                        : "Il faut d'abord l'outil pour le récolter";
                case CraftStepKind.Obtain:
                    return "À chasser, acheter ou troquer : cela ne se ramasse pas";
                default:
                    return s.recipe != null && s.recipe.station != CraftStation.Hand
                        ? "À fabriquer " + CraftingCatalog.StationLabel(s.recipe) + " (fabrication, " + CraftKey + ")"
                        : "À fabriquer : fabrication, " + CraftKey;
            }
        }
    }

    static string Lower(string s) => string.IsNullOrEmpty(s) ? s : s.ToLowerInvariant();

    // ───────────────────────── Save (character side) ─────────────────────────

    /// <summary>The goal followed, or null when none.</summary>
    public CraftGoalSaveData GetSaveData() => recipe != null ? new CraftGoalSaveData { recipeId = recipe.id } : null;

    /// <summary>Restores the goal (null: none, older saves too).</summary>
    public void LoadSaveData(CraftGoalSaveData data)
    {
        CraftRecipe r = data != null ? CraftingCatalog.Get(data.recipeId) : null;
        if (r == recipe) return;
        Set(r);
    }
}

[System.Serializable]
public class CraftGoalSaveData
{
    public string recipeId;
}
