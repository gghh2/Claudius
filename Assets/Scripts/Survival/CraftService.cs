using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>What one input of a recipe needs and what the player has (the panel's red « missing »).</summary>
public struct CraftNeed
{
    public string id;            // item id, or the prefix (viande_grillee_)
    public string label;         // French display name
    public int have, need;
    public bool Missing => have < need;
}

/// <summary>
/// The craft (Lot C2): checks and makes the recipes of <see cref="CraftingCatalog"/>. The API the
/// « Fabrication » panel (UI agent) uses — no UI here:
///   - <see cref="Recipes"/>; <see cref="Needs"/> (have / need per input, for the chosen option);
///   - <see cref="CanCraft(CraftRecipe, out string)"/>: station near, inputs, tools, credits, flask,
///     hamlet fee, equipment not owned yet; the reason in French when not;
///   - <see cref="NearbyStations"/>: the stations around the player (Hand, Fire, Forge, HideRack);
///   - <see cref="Craft"/>: starts the timed work (<see cref="CraftRecipe.seconds"/>, kneeling);
///     <see cref="IsCrafting"/>, <see cref="Current"/>, <see cref="Progress"/> (0..1), <see cref="Cancel"/>;
///     moving away (2.5 m), being hurt, dying or losing the station cancels, nothing is taken;
///   - events <see cref="OnProgress"/>, <see cref="OnCrafted"/>, <see cref="OnCancelled"/>.
/// The inputs are taken all at once at the end, all or nothing, and only from the player's own
/// items (questId ""): a quest item is never used. Output: <see cref="PlayerInventory.AddItem(string, int, string)"/>,
/// or <see cref="PlayerEquipment.Grant"/> for equipment; the campfire recipe places a fire instead.
/// A workbench takes its fee: the artisan's credits (the rétameur at the forge) and the hamlet's stores (the forge's wood).
/// </summary>
public static class CraftService
{
    public const float CancelDistance = 2.5f;

    public static IReadOnlyList<CraftRecipe> Recipes => CraftingCatalog.All;

    /// <summary>A recipe was made (after the inputs were taken and the output given).</summary>
    public static event Action<CraftRecipe> OnCrafted;
    /// <summary>Progress of the current work (recipe, 0..1), every frame while crafting.</summary>
    public static event Action<CraftRecipe, float> OnProgress;
    /// <summary>The current work stopped before the end (recipe, reason in French); nothing was taken.</summary>
    public static event Action<CraftRecipe, string> OnCancelled;

    public static bool IsCrafting => CraftDriver.Running != null;
    public static CraftRecipe Current => CraftDriver.Running;
    public static float Progress => CraftDriver.Progress01;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { OnCrafted = null; OnProgress = null; OnCancelled = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => CraftStations.Invalidate();

    static Transform Player
    {
        get
        {
            PlayerControllerCC p = UnityEngine.Object.FindFirstObjectByType<PlayerControllerCC>();
            return p != null ? p.transform : null;
        }
    }

    // ───────────────────────── Queries ─────────────────────────

    /// <summary>Stations usable from the player's position (Hand first), see <see cref="CraftStations"/>.</summary>
    public static IReadOnlyList<CraftStationInfo> NearbyStations()
    {
        Transform p = Player;
        return p != null ? CraftStations.Near(p.position) : (IReadOnlyList<CraftStationInfo>)new CraftStationInfo[0];
    }

    /// <summary>The station of <paramref name="r"/> is near the player.</summary>
    public static bool HasStation(CraftRecipe r)
    {
        Transform p = Player;
        return r != null && p != null && CraftStations.TryFind(r, p.position, out _);
    }

    /// <summary>
    /// Credits the artisan asks for <paramref name="r"/> here: the recipe's, × the traveller's standing in
    /// the workshop's hamlet (SPEC_reputation: dearer when disliked, cheaper among friends, never refused).
    /// </summary>
    public static int CreditCost(CraftRecipe r)
    {
        if (r == null || r.station != CraftStation.Workbench && r.creditCost <= 0) return 0;
        Transform p = Player;
        CraftStationInfo station = default(CraftStationInfo);
        if (p != null) CraftStations.TryFind(r, p.position, out station);
        return CreditCostAt(r, station);
    }

    static int CreditCostAt(CraftRecipe r, CraftStationInfo station)
    {
        ReputationTier tier = ReputationSources.TierAt(station.stores);
        // A free workbench (hide rack) asks a small fee of a traveller the hamlet dislikes.
        if (r.creditCost <= 0) return r.station == CraftStation.Workbench ? ReputationSources.StrangerWorkshopFee(tier) : 0;
        float factor = ReputationSources.CraftFeeFactor(tier);
        return Mathf.Max(1, Mathf.CeilToInt(r.creditCost * factor - 0.001f));
    }

    /// <summary>
    /// Have / need per input, for the option the player can make (else the one he is closest to).
    /// Tools (not consumed) are listed too, need 1.
    /// </summary>
    public static List<CraftNeed> Needs(CraftRecipe r)
    {
        var list = new List<CraftNeed>();
        if (r == null) return list;
        CraftInput[] option = BestOption(r);
        if (option != null)
            foreach (CraftInput input in option)
                list.Add(new CraftNeed { id = input.id, label = InputLabel(input), have = Count(input), need = input.quantity });
        foreach (string tool in r.tools)
        {
            bool owned = PlayerEquipment.Instance != null && PlayerEquipment.Instance.Has(tool);
            list.Add(new CraftNeed { id = tool, label = ConsumableCatalog.DisplayName(tool) + " (gardé)", have = owned ? 1 : 0, need = 1 });
        }
        return list;
    }

    /// <summary>Can the player make <paramref name="r"/> here and now? <paramref name="reason"/>: why not, in French.</summary>
    public static bool CanCraft(CraftRecipe r, out string reason) => Check(r, false, out reason, out _, out _);

    /// <summary>Same, the station ignored (console).</summary>
    public static bool CanCraftAnywhere(CraftRecipe r, out string reason) => Check(r, true, out reason, out _, out _);

    static bool Check(CraftRecipe r, bool ignoreStation, out string reason, out CraftInput[] option, out CraftStationInfo station)
    {
        option = null;
        station = default(CraftStationInfo);
        if (r == null) { reason = "Recette inconnue."; return false; }
        PlayerInventory inv = PlayerInventory.Instance;
        PlayerVitals vitals = PlayerVitals.Instance;
        if (inv == null) { reason = "Pas d'inventaire."; return false; }
        if (vitals != null && vitals.IsDead) { reason = "Impossible maintenant."; return false; }
        if (IsCrafting) { reason = "Une fabrication est déjà en cours."; return false; }

        if (r.OutputIsEquipment && PlayerEquipment.Instance != null && PlayerEquipment.Instance.Has(r.outputId))
        { reason = "Vous l'avez déjà."; return false; }

        Transform p = Player;
        if (!ignoreStation && r.station != CraftStation.Hand)
        {
            if (p == null || !CraftStations.TryFind(r, p.position, out station))
            { reason = MissingStationReason(r); return false; }
        }
        else if (p != null && CraftStations.TryFind(r, p.position, out CraftStationInfo found)) station = found;

        foreach (string tool in r.tools)
            if (PlayerEquipment.Instance == null || !PlayerEquipment.Instance.Has(tool))
            { reason = "Il faut : " + ConsumableCatalog.DisplayName(tool).ToLowerInvariant() + "."; return false; }

        option = FirstSatisfied(r);
        if (option == null) { reason = "Il manque : " + MissingList(r) + "."; return false; }

        if (r.needsFlaskCharge && (vitals == null || !vitals.HasFlask || vitals.FlaskCharges <= 0))
        { reason = "Il faut de l'eau dans la gourde."; return false; }
        int credits = CreditCostAt(r, station);
        if (credits > 0 && (PlayerWallet.Instance == null || PlayerWallet.Instance.Credits < credits))
        { reason = $"Il faut {credits} crédits pour {(r.creditCost > 0 ? "l'artisan" : "le hameau")}."; return false; }
        if (r.storeFeeUnits > 0 && station.stores != null && station.stores.Amount(r.storeFee) < r.storeFeeUnits)
        { reason = $"Le hameau n'a plus de {HamletStores.Label(r.storeFee)} pour l'atelier."; return false; }
        if (r.effect == CraftEffect.PlaceCampfire && !PlayerCampfires.CanPlace(p, out string where))
        { reason = where; return false; }

        reason = null;
        return true;
    }

    static string MissingStationReason(CraftRecipe r)
    {
        switch (r.station)
        {
            case CraftStation.Fire: return "Il faut un feu allumé à proximité.";
            case CraftStation.Workbench:
                return r.workbench == CraftWorkbench.Forge
                    ? "Il faut être à la forge, avec le rétameur présent."
                    : "Il faut un séchoir à peaux de hameau à proximité.";
            default: return null;
        }
    }

    // ───────────────────────── Making ─────────────────────────

    /// <summary>
    /// Starts making <paramref name="r"/> (timed, kneeling). False with the reason when it cannot
    /// start. The result comes later: <see cref="OnCrafted"/> or <see cref="OnCancelled"/>.
    /// </summary>
    public static bool Craft(CraftRecipe r, out string reason)
    {
        if (!CanCraft(r, out reason)) return false;
        Transform p = Player;
        if (p == null) { reason = "Pas de joueur."; return false; }
        CraftDriver.Begin(r, p);
        return true;
    }

    /// <summary>Stops the current work; nothing is taken.</summary>
    public static void Cancel() => CraftDriver.Stop("Fabrication interrompue.");

    /// <summary>Makes <paramref name="r"/> at once (console « craft id », or the end of the timed work).</summary>
    public static bool CraftNow(CraftRecipe r, bool ignoreStation, out string reason)
    {
        if (!Check(r, ignoreStation, out reason, out CraftInput[] option, out CraftStationInfo station)) return false;
        Complete(r, option, station);
        return true;
    }

    internal static bool FinishTimed(CraftRecipe r, out string reason)
    {
        // Same checks as at the start (things may have changed), but the work itself is not « in progress » any more.
        if (!Check(r, false, out reason, out CraftInput[] option, out CraftStationInfo station)) return false;
        Complete(r, option, station);
        return true;
    }

    static void Complete(CraftRecipe r, CraftInput[] option, CraftStationInfo station)
    {
        PlayerInventory inv = PlayerInventory.Instance;
        // All or nothing: every input was counted just before (same frame), take them now.
        foreach (CraftInput input in option) Take(inv, input);
        if (r.needsFlaskCharge && PlayerVitals.Instance != null) PlayerVitals.Instance.UseFlaskCharge();
        int credits = CreditCostAt(r, station);
        if (credits > 0 && PlayerWallet.Instance != null) PlayerWallet.Instance.SpendCredits(credits);
        if (r.storeFeeUnits > 0 && station.stores != null) station.stores.TryTake(r.storeFee, r.storeFeeUnits, "atelier du voyageur");

        string toast;
        if (r.effect == CraftEffect.PlaceCampfire)
        {
            Transform p = Player;
            PlayerCampfires.PlaceInFront(p);
            toast = "Feu de camp allumé : il brûlera quelques heures.";
        }
        else if (r.OutputIsEquipment)
        {
            if (PlayerEquipment.Instance != null) PlayerEquipment.Instance.Grant(r.outputId);
            EquipmentDefinition def = EquipmentCatalog.Get(r.outputId);
            toast = (def != null ? def.displayName : ConsumableCatalog.DisplayName(r.outputId)) + " : fabriqué.";
        }
        else
        {
            inv.AddItem(r.outputId, r.outputQuantity, "");
            toast = (r.outputQuantity > 1 ? r.outputQuantity + " × " : "") + ConsumableCatalog.DisplayName(r.outputId) + " : fabriqué.";
        }
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowSuccess(toast);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Craft] {r.id} ({CraftingCatalog.StationLabel(r)}{(station.label != null ? ", " + station.label : "")})");
        OnCrafted?.Invoke(r);
    }

    internal static void RaiseProgress(CraftRecipe r, float t) => OnProgress?.Invoke(r, t);
    internal static void RaiseCancelled(CraftRecipe r, string why) => OnCancelled?.Invoke(r, why);

    // ───────────────────────── Inventory (questId "" only) ─────────────────────────

    /// <summary>How many of <paramref name="input"/> the player owns (never quest items).</summary>
    public static int Count(CraftInput input)
    {
        PlayerInventory inv = PlayerInventory.Instance;
        if (inv == null) return 0;
        if (!input.prefix) return inv.GetItemQuantity(input.id, "");
        int n = 0;
        foreach (InventoryItem it in inv.GetAllItems())
            if (it != null && it.questId == "" && it.itemName != null && it.itemName.StartsWith(input.id, StringComparison.Ordinal))
                n += it.quantity;
        return n;
    }

    static void Take(PlayerInventory inv, CraftInput input)
    {
        if (!input.prefix) { inv.RemoveItem(input.id, input.quantity, ""); return; }
        int left = input.quantity;
        // Copy first: RemoveItem changes the list.
        var owned = new List<InventoryItem>();
        foreach (InventoryItem it in inv.GetAllItems())
            if (it != null && it.questId == "" && it.itemName != null && it.itemName.StartsWith(input.id, StringComparison.Ordinal)) owned.Add(it);
        // Raw fish: the cheapest first, the grand dos-vert (a trophy) last.
        if (input.id == FishCatalog.RawPrefix)
            owned.Sort((a, b) => FishValue(a.itemName).CompareTo(FishValue(b.itemName)));
        foreach (InventoryItem it in owned)
        {
            if (left <= 0) break;
            int n = Mathf.Min(left, it.quantity);
            if (inv.RemoveItem(it.itemName, n, "")) left -= n;
        }
    }

    static int FishValue(string itemId)
    {
        FishSpecies s = FishCatalog.OfItem(itemId);
        return s != null ? s.rawValue : 0;
    }

    static bool Satisfied(CraftInput[] option)
    {
        foreach (CraftInput input in option) if (Count(input) < input.quantity) return false;
        return true;
    }

    static CraftInput[] FirstSatisfied(CraftRecipe r)
    {
        foreach (CraftInput[] option in r.options) if (Satisfied(option)) return option;
        return null;
    }

    /// <summary>The option the player can make, else the one with the smallest share missing.</summary>
    static CraftInput[] BestOption(CraftRecipe r)
    {
        CraftInput[] ok = FirstSatisfied(r);
        if (ok != null) return ok;
        CraftInput[] best = null;
        float bestShare = float.MaxValue;
        foreach (CraftInput[] option in r.options)
        {
            float missing = 0f, total = 0f;
            foreach (CraftInput input in option)
            {
                total += input.quantity;
                missing += Mathf.Max(0, input.quantity - Count(input));
            }
            float share = total > 0f ? missing / total : 0f;
            if (share < bestShare) { bestShare = share; best = option; }
        }
        return best;
    }

    static string MissingList(CraftRecipe r)
    {
        CraftInput[] option = BestOption(r);
        var parts = new List<string>();
        if (option != null)
            foreach (CraftInput input in option)
            {
                int missing = input.quantity - Count(input);
                if (missing > 0) parts.Add(missing + " × " + InputLabel(input).ToLowerInvariant());
            }
        string list = string.Join(", ", parts);
        return r.options.Count > 1 ? list + " (ou l'autre variante)" : list;
    }

    public static string InputLabel(CraftInput input)
    {
        if (input.prefix && input.id == ConsumableCatalog.CookedMeatPrefix) return "Viande grillée";
        if (input.prefix && input.id == ConsumableCatalog.RawMeatPrefix) return "Viande crue";
        if (input.prefix && input.id == FishCatalog.RawPrefix) return "Poisson cru";
        return ConsumableCatalog.DisplayName(input.id);
    }
}

/// <summary>
/// Runs the timed work of <see cref="CraftService.Craft"/> on the player: kneeling animation, progress,
/// cancel on moving away, damage, death or losing the station. Real time (works with a paused panel).
/// </summary>
public class CraftDriver : MonoBehaviour
{
    static CraftDriver instance;

    public static CraftRecipe Running => instance != null ? instance.recipe : null;
    public static float Progress01 => instance != null && instance.recipe != null ? Mathf.Clamp01(instance.timer / instance.total) : 0f;

    CraftRecipe recipe;
    float timer, total;
    Vector3 start;
    PlayerVitals vitals;
    PlayerWeaponAnimator anim;

    internal static void Begin(CraftRecipe r, Transform player)
    {
        if (instance == null || instance.gameObject != player.gameObject)
        {
            instance = player.GetComponent<CraftDriver>();
            if (instance == null) instance = player.gameObject.AddComponent<CraftDriver>();
        }
        instance.StartWork(r);
    }

    internal static void Stop(string why)
    {
        if (instance == null || instance.recipe == null) return;
        CraftRecipe r = instance.recipe;
        instance.EndWork();
        CraftService.RaiseCancelled(r, why);
    }

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
        anim = GetComponent<PlayerWeaponAnimator>();
        if (vitals != null) vitals.Damaged += OnDamaged;
    }

    void OnDestroy()
    {
        if (vitals != null) vitals.Damaged -= OnDamaged;
        if (instance == this) instance = null;
    }

    void OnDamaged(float amount, DamageCause cause)
    {
        if (recipe != null) Stop("Blessé : fabrication interrompue.");
    }

    void StartWork(CraftRecipe r)
    {
        recipe = r;
        timer = 0f;
        total = Mathf.Max(0.1f, r.seconds);
        start = transform.position;
        if (anim != null) anim.PlayBody("Fixing_Kneeling", total + 0.3f);
        CraftService.RaiseProgress(r, 0f);
    }

    void EndWork()
    {
        recipe = null;
        if (anim != null) anim.StopBody();
    }

    void Update()
    {
        if (recipe == null) return;
        if (vitals != null && vitals.IsDead) { Stop("Fabrication interrompue."); return; }
        if ((transform.position - start).sqrMagnitude > CraftService.CancelDistance * CraftService.CancelDistance)
        { Stop("Vous vous êtes éloigné : fabrication interrompue."); return; }

        timer += Time.timeScale > 0f ? Time.deltaTime : Time.unscaledDeltaTime;
        CraftRecipe r = recipe;
        CraftService.RaiseProgress(r, Mathf.Clamp01(timer / total));
        if (timer < total) return;

        EndWork();
        if (!CraftService.FinishTimed(r, out string reason))
        {
            CraftService.RaiseCancelled(r, reason);
            if (NotificationManager.Instance != null && reason != null) NotificationManager.Instance.ShowWarning(reason);
        }
    }
}
