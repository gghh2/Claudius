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
/// World request (ADR 0003, <see cref="RequestFeedback"/>): <see cref="TryCraft"/> checks then applies for the player who
/// crafts; the queries without a player (<see cref="CanCraft(CraftRecipe, out string)"/>, <see cref="Needs"/>...) are the
/// local player's, for the panel.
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
            PlayerControllerCC p = PlayerRegistry.Local;
            return p != null ? p.transform : null;
        }
    }

    // ───────────────────────── Queries ─────────────────────────

    /// <summary>The player knows <paramref name="r"/> (hand recipes always; station recipes once learnt, <see cref="PlayerRecipes"/>).</summary>
    public static bool IsKnown(CraftRecipe r)
    {
        Transform p = Player;
        return PlayerRecipes.Knows(p != null ? PlayerRecipes.Of(p.gameObject) : null, r);
    }

    static bool IsKnown(PlayerIdentity who, CraftRecipe r) => PlayerRecipes.Knows(who != null ? PlayerRecipes.Of(who.gameObject) : null, r);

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

    /// <summary>Where the station of <paramref name="r"/> is and how to reach it, from the player (<see cref="CraftStationHints"/>).</summary>
    public static List<string> StationHints(CraftRecipe r)
    {
        Transform p = Player;
        return p != null ? CraftStationHints.Describe(r, p.position) : new List<string>();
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
        CraftInput[] option = BestOption(PlayerRegistry.LocalInventory, r);
        if (option != null)
            foreach (CraftInput input in option)
                list.Add(new CraftNeed { id = input.id, label = InputLabel(input), have = Count(input), need = input.quantity });
        foreach (string tool in r.tools)
        {
            bool owned = PlayerRegistry.LocalEquipment != null && PlayerRegistry.LocalEquipment.Has(tool);
            list.Add(new CraftNeed { id = tool, label = ConsumableCatalog.DisplayName(tool) + " (gardé)", have = owned ? 1 : 0, need = 1 });
        }
        return list;
    }

    /// <summary>Can the player make <paramref name="r"/> here and now? <paramref name="reason"/>: why not, in French.</summary>
    public static bool CanCraft(CraftRecipe r, out string reason) => Check(PlayerRegistry.LocalIdentity, r, false, out reason, out _, out _);

    /// <summary>Same, the station ignored (console).</summary>
    public static bool CanCraftAnywhere(CraftRecipe r, out string reason) => Check(PlayerRegistry.LocalIdentity, r, true, out reason, out _, out _);

    /// <summary>Can <paramref name="who"/> make <paramref name="r"/> here and now (the checks of <see cref="TryCraft"/>)?</summary>
    static bool Check(PlayerIdentity who, CraftRecipe r, bool ignoreStation, out string reason, out CraftInput[] option, out CraftStationInfo station) =>
        Check(who, r, ignoreStation, false, out reason, out option, out station);

    /// <summary><paramref name="feePaid"/>: the host already took the hamlet's fee (network client, lot mp_requetes_1).</summary>
    static bool Check(PlayerIdentity who, CraftRecipe r, bool ignoreStation, bool feePaid, out string reason, out CraftInput[] option, out CraftStationInfo station)
    {
        option = null;
        station = default(CraftStationInfo);
        if (r == null) { reason = "Recette inconnue."; return false; }
        PlayerInventory inv = who != null ? who.Inventory : null;
        PlayerVitals vitals = who != null ? who.Vitals : null;
        PlayerEquipment gear = who != null ? who.Equipment : null;
        PlayerWallet wallet = who != null ? who.Wallet : null;
        if (inv == null) { reason = "Pas d'inventaire."; return false; }
        if (vitals != null && vitals.IsDead) { reason = "Impossible maintenant."; return false; }
        if (CraftDriver.IsRunningOn(who)) { reason = "Une fabrication est déjà en cours."; return false; }
        // Station recipes are learnt from their artisan (BACKLOG 1044); the console (station ignored) skips it.
        if (!ignoreStation && !IsKnown(who, r)) { reason = "À apprendre auprès de : " + CraftingCatalog.TeacherLabel(r) + "."; return false; }

        if (r.OutputIsEquipment && gear != null && gear.Has(r.outputId))
        { reason = "Vous l'avez déjà."; return false; }

        Transform p = who.transform;
        if (!ignoreStation && r.station != CraftStation.Hand)
        {
            if (p == null || !CraftStations.TryFind(r, p.position, out station))
            { reason = MissingStationReason(r); return false; }
        }
        else if (p != null && CraftStations.TryFind(r, p.position, out CraftStationInfo found)) station = found;

        foreach (string tool in r.tools)
            if (gear == null || !gear.Has(tool))
            { reason = "Il faut : " + ConsumableCatalog.DisplayName(tool).ToLowerInvariant() + "."; return false; }

        option = FirstSatisfied(inv, r);
        if (option == null) { reason = "Il manque : " + MissingList(inv, r) + "."; return false; }

        if (r.needsFlaskCharge && (vitals == null || !vitals.HasFlask || vitals.FlaskCharges <= 0))
        { reason = "Il faut de l'eau dans la gourde."; return false; }
        int credits = CreditCostAt(r, station);
        if (credits > 0 && (wallet == null || wallet.Credits < credits))
        { reason = $"Il faut {credits} crédits pour {(r.creditCost > 0 ? "l'artisan" : "le hameau")}."; return false; }
        if (!feePaid && r.storeFeeUnits > 0 && station.stores != null && station.stores.Amount(r.storeFee) < r.storeFeeUnits)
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

    /// <summary>Makes <paramref name="r"/> at once for the local player (console « craft id »).</summary>
    public static bool CraftNow(CraftRecipe r, bool ignoreStation, out string reason) =>
        TryCraft(PlayerRegistry.LocalIdentity, r, ignoreStation, out reason);

    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): <paramref name="who"/> makes <paramref name="r"/> at once
    /// (the end of his timed work, or the console). Every check again (station near him, inputs, tools, credits, flask,
    /// the hamlet's fee), then all or nothing. World: the hamlet's stores (the workshop fee), a campfire placed.
    /// Character: inputs out of the bag, a flask charge, credits, the output into the bag or the equipment.
    /// The toast goes to <paramref name="who"/>; <paramref name="reason"/>: why not, in French.
    /// </summary>
    public static bool TryCraft(PlayerIdentity who, CraftRecipe r, bool ignoreStation, out string reason)
    {
        if (!Check(who, r, ignoreStation, out reason, out CraftInput[] option, out CraftStationInfo station)) return false;
        // Network client: the workshop's fee is the host's hamlet stores; it takes it first, the rest follows its answer.
        if (r.storeFeeUnits > 0 && station.stores != null && WorldRequests.Routes(who)) { SendFee(who, r, ignoreStation); return true; }
        Complete(who, r, option, station);
        return true;
    }

    internal static bool FinishTimed(PlayerIdentity who, CraftRecipe r, out string reason)
    {
        // Same checks as at the start (things may have changed), but the work itself is not « in progress » any more.
        return TryCraft(who, r, false, out reason);
    }

    static void Complete(PlayerIdentity who, CraftRecipe r, CraftInput[] option, CraftStationInfo station) =>
        Complete(who, r, option, station, false);

    static void Complete(PlayerIdentity who, CraftRecipe r, CraftInput[] option, CraftStationInfo station, bool feePaid)
    {
        PlayerInventory inv = who.Inventory;
        PlayerVitals vitals = who.Vitals;
        PlayerWallet wallet = who.Wallet;
        PlayerEquipment gear = who.Equipment;
        // All or nothing: every input was counted just before (same frame), take them now.
        foreach (CraftInput input in option) Take(inv, input);
        if (r.needsFlaskCharge && vitals != null) vitals.UseFlaskCharge();
        int credits = CreditCostAt(r, station);
        if (credits > 0 && wallet != null) wallet.SpendCredits(credits);
        if (!feePaid && r.storeFeeUnits > 0 && station.stores != null) station.stores.TryTake(r.storeFee, r.storeFeeUnits, "atelier du voyageur");

        string toast;
        if (r.effect == CraftEffect.PlaceCampfire)
        {
            PlayerCampfires.PlaceInFront(who.transform);
            toast = "Feu de camp allumé : il brûlera quelques heures.";
        }
        else if (r.OutputIsEquipment)
        {
            if (gear != null) gear.Grant(r.outputId);
            EquipmentDefinition def = EquipmentCatalog.Get(r.outputId);
            toast = (def != null ? def.displayName : ConsumableCatalog.DisplayName(r.outputId)) + " : fabriqué.";
        }
        else
        {
            inv.AddItem(r.outputId, r.outputQuantity, "");
            toast = (r.outputQuantity > 1 ? r.outputQuantity + " × " : "") + ConsumableCatalog.DisplayName(r.outputId) + " : fabriqué.";
        }
        RequestFeedback.Success(who, toast);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Craft] {r.id} ({CraftingCatalog.StationLabel(r)}{(station.label != null ? ", " + station.label : "")})");
        OnCrafted?.Invoke(r);
    }

    // ───────────────────────── Network (lot mp_requetes_1) ─────────────────────────

    public const string FeeKind = "craft.fee";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests() => WorldRequests.Register(FeeKind, HostFee);

    /// <summary>
    /// Network client: asks the host's hamlet for the workshop fee (its wood); on its yes the craft completes here (inputs,
    /// credits, output: the character), checked again; on its no the work is cancelled with the reason, nothing taken.
    /// </summary>
    static void SendFee(PlayerIdentity who, CraftRecipe r, bool ignoreStation)
    {
        WorldRequests.Send(FeeKind, new RequestArgs().S(r.id), reply =>
        {
            if (who == null) return;
            if (!reply.Ok)
            {
                string why = !string.IsNullOrEmpty(reply.Message) ? reply.Message : "Fabrication impossible.";
                RaiseCancelled(r, why);
                RequestFeedback.Warning(who, why);
                return;
            }
            if (!Check(who, r, ignoreStation, true, out string reason, out CraftInput[] option, out CraftStationInfo station))
            {
                RaiseCancelled(r, reason);   // changed meanwhile (the bag): the fee stays with the hamlet
                RequestFeedback.Warning(who, reason);
                return;
            }
            Complete(who, r, option, station, true);
        });
    }

    /// <summary>Host: args (recipe id). The client's avatar must stand at that recipe's workbench; its hamlet pays the fee.</summary>
    static void HostFee(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        CraftRecipe r = CraftingCatalog.Get(args.Str(0));
        if (r == null || r.storeFeeUnits <= 0) { reply.Refuse("Recette inconnue de l'hôte."); return; }
        if (!actor.TryGetPosition(out Vector3 p) || !CraftStations.TryFind(r, p, out CraftStationInfo station) || station.stores == null)
        { reply.Refuse(MissingStationReason(r) ?? "Il faut être à l'atelier."); return; }
        if (!station.stores.TryTake(r.storeFee, r.storeFeeUnits, "atelier du voyageur"))
        { reply.Refuse($"Le hameau n'a plus de {HamletStores.Label(r.storeFee)} pour l'atelier."); return; }
        reply.Done();
    }

    internal static void RaiseProgress(CraftRecipe r, float t) => OnProgress?.Invoke(r, t);
    internal static void RaiseCancelled(CraftRecipe r, string why) => OnCancelled?.Invoke(r, why);

    // ───────────────────────── Inventory (questId "" only) ─────────────────────────

    /// <summary>How many of <paramref name="input"/> the player owns (never quest items).</summary>
    public static int Count(CraftInput input) => Count(PlayerRegistry.LocalInventory, input);

    /// <summary>How many of <paramref name="input"/> the bag <paramref name="inv"/> holds (never quest items).</summary>
    static int Count(PlayerInventory inv, CraftInput input)
    {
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

    static bool Satisfied(PlayerInventory inv, CraftInput[] option)
    {
        foreach (CraftInput input in option) if (Count(inv, input) < input.quantity) return false;
        return true;
    }

    static CraftInput[] FirstSatisfied(PlayerInventory inv, CraftRecipe r)
    {
        foreach (CraftInput[] option in r.options) if (Satisfied(inv, option)) return option;
        return null;
    }

    /// <summary>The option the player can make, else the one with the smallest share missing.</summary>
    static CraftInput[] BestOption(PlayerInventory inv, CraftRecipe r)
    {
        CraftInput[] ok = FirstSatisfied(inv, r);
        if (ok != null) return ok;
        CraftInput[] best = null;
        float bestShare = float.MaxValue;
        foreach (CraftInput[] option in r.options)
        {
            float missing = 0f, total = 0f;
            foreach (CraftInput input in option)
            {
                total += input.quantity;
                missing += Mathf.Max(0, input.quantity - Count(inv, input));
            }
            float share = total > 0f ? missing / total : 0f;
            if (share < bestShare) { bestShare = share; best = option; }
        }
        return best;
    }

    static string MissingList(PlayerInventory inv, CraftRecipe r)
    {
        CraftInput[] option = BestOption(inv, r);
        var parts = new List<string>();
        if (option != null)
            foreach (CraftInput input in option)
            {
                int missing = input.quantity - Count(inv, input);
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

    /// <summary>A timed work runs on <paramref name="who"/> (null: none).</summary>
    internal static bool IsRunningOn(PlayerIdentity who)
    {
        if (who == null) return false;
        CraftDriver d = who.GetComponent<CraftDriver>();
        return d != null && d.recipe != null;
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

        timer += !GamePause.IsPaused ? Time.deltaTime : Time.unscaledDeltaTime;
        CraftRecipe r = recipe;
        CraftService.RaiseProgress(r, Mathf.Clamp01(timer / total));
        if (timer < total) return;

        EndWork();
        PlayerIdentity who = PlayerIdentity.Of(this);
        if (!CraftService.FinishTimed(who, r, out string reason))
        {
            CraftService.RaiseCancelled(r, reason);
            RequestFeedback.Warning(who, reason);
        }
    }
}
