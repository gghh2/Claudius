using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One stack in the baskets of a pack beast, in the save (world side, with its pen: DomesticBeastState.pack).</summary>
[Serializable]
public class PackItemState
{
    public string itemId;
    public int quantity;
    /// <summary>Text of a note (empty: an ordinary item).</summary>
    public string readableContent;
}

/// <summary>
/// The baskets of an owned pack beast (user decision of 2026-12-16 « inventaire propre de la bête »), in place of the
/// +40 kg its owner's bag used to gain at its side:
///   - its own load, up to <see cref="PackCapacityKg"/>, weighed as the player's bag (<see cref="InventoryWeight"/>);
///   - one world request moves goods between a character's bag and the baskets, <see cref="TryTransferPack"/>: it checks
///     (its owner, within <see cref="PackReach"/>, a grown and living beast, no mission item, the weight on each side)
///     then applies. The host will call it for a client (ADR 0003). The screen is the inventory's « Bête » tab
///     (<see cref="InventoryUI"/>), open by its side;
///   - what is left in its baskets stays there, at the pen too, and is saved with the beast (world side, with its owner:
///     DomesticBeastState.pack);
///   - the baskets show their real content (DomesticAnimal.PackLoad.cs);
///   - dead (killed, any cause): the whole load falls in ONE big sack by its body (<see cref="GroundItem.DropBag"/>: the
///     look of the player's death bag, saved with the world, permanent, walked onto to take back what fits). User
///     decision of 2026-12-17 (was: one sack per stack, gone after 7 days).
/// A hamlet beast (not owned) carries nothing.
/// </summary>
public partial class DomesticAnimal
{
    /// <summary>What its baskets hold at most (kg): saddle bags and two baskets.</summary>
    public const float PackCapacityKg = 40f;
    /// <summary>Reach (m, flat, at scale 1) from its centre to load or unload its baskets.</summary>
    public const float PackReach = 4f;

    /// <summary>The baskets: never serialized on the component (a born copy starts empty).</summary>
    [NonSerialized] readonly List<InventoryItem> pack = new List<InventoryItem>();
    float packKgCache = -1f;

    /// <summary>Its baskets changed (a transfer, a load, a spill).</summary>
    public event Action PackChanged;

    /// <summary>What its baskets hold (read only: <see cref="TryTransferPack"/> changes it).</summary>
    public IReadOnlyList<InventoryItem> PackItems => pack;

    /// <summary>Weight of what its baskets hold (kg).</summary>
    public float PackKg
    {
        get
        {
            if (packKgCache < 0f)
            {
                float kg = 0f;
                foreach (InventoryItem it in pack) kg += InventoryWeight.WeightOf(it) * it.quantity;
                packKgCache = kg;
            }
            return packKgCache;
        }
    }

    /// <summary>A beast that can carry goods: grown, alive, with its pack gear.</summary>
    public bool CanCarry => life != null && life.IsBound && !life.IsDead && !life.IsJuvenile;

    /// <summary>
    /// The nearest beast of <paramref name="who"/> whose baskets he can reach now (null: none). Single access point for
    /// the inventory screen; the request checks again.
    /// </summary>
    public static DomesticAnimal PackInReach(GameObject who)
    {
        if (who == null) return null;
        DomesticAnimal best = null;
        float bestSq = float.MaxValue;
        foreach (DomesticAnimal a in DomesticPen.OwnedBy(DomesticPen.OwnerIdOf(who)))
        {
            if (a == null || !a.CanCarry || !a.InPackReach(who)) continue;
            float sq = (a.transform.position - who.transform.position).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = a; }
        }
        return best;
    }

    bool InPackReach(GameObject who)
    {
        Vector3 d = who.transform.position - transform.position;
        d.y = 0f;
        float reach = PackReach * Mathf.Max(1f, CreatureRig.BodyScale(transform));
        return d.sqrMagnitude <= reach * reach;
    }

    /// <summary>
    /// Request: moves up to <paramref name="quantity"/> of <paramref name="itemId"/> between <paramref name="who"/>'s bag
    /// (<paramref name="bag"/>) and its baskets (<paramref name="toBeast"/>: into them). Checks then applies; returns
    /// how many moved (0: <paramref name="refusal"/> says why, in French). Moves what fits when not everything does.
    /// </summary>
    public int TryTransferPack(GameObject who, PlayerInventory bag, string itemId, int quantity, bool toBeast, out string refusal)
    {
        refusal = null;
        if (who == null || bag == null || string.IsNullOrEmpty(itemId) || quantity <= 0) { refusal = "Rien à déplacer."; return 0; }
        if (!OwnedBy(DomesticPen.OwnerIdOf(who))) { refusal = "Ce n'est pas votre bête."; return 0; }
        if (!CanCarry) { refusal = life != null && life.IsJuvenile ? "Elle est trop jeune pour porter un bât." : "Cette bête ne peut rien porter."; return 0; }
        if (!InPackReach(who)) { refusal = "Approchez-vous de votre bête."; return 0; }

        float unit = InventoryWeight.WeightOf(itemId);
        if (toBeast)
        {
            InventoryItem src = FindStack(bag.items, itemId);
            if (src == null || src.quantity <= 0) { refusal = "Vous n'en avez plus dans votre sac."; return 0; }
            float w = InventoryWeight.WeightOf(src);
            int fit = w <= 0f ? quantity : Mathf.FloorToInt((PackCapacityKg - PackKg) / w + 1e-4f);
            int n = Mathf.Min(quantity, src.quantity, fit);
            if (n <= 0) { refusal = $"Les paniers sont pleins ({PackCapacityKg:0} kg)."; return 0; }
            string readable = src.readableContent;
            if (!bag.RemoveItem(itemId, n, "")) { refusal = "Vous n'en avez plus dans votre sac."; return 0; }
            AddToPack(itemId, n, readable);
            Log($"{who.name} charge {n} × {itemId} ({PackKg:0.#}/{PackCapacityKg:0} kg)");
            return n;
        }
        else
        {
            InventoryItem src = FindStack(pack, itemId);
            if (src == null || src.quantity <= 0) { refusal = "Il n'y en a plus dans les paniers."; return 0; }
            // The bag takes what fits under its limit (130 %), as when picking up from the ground.
            int n = Mathf.Min(quantity, src.quantity, unit <= 0f ? quantity : InventoryWeight.Fits(itemId, quantity));
            if (n <= 0) { refusal = InventoryWeight.TooHeavyMessage; return 0; }
            string readable = src.readableContent;
            src.quantity -= n;
            if (src.quantity <= 0) pack.Remove(src);
            OnPackChanged();
            bool gate = bag.SuspendWeightGate;
            bag.SuspendWeightGate = true;   // already weighed above: nothing must fall to the ground
            bag.AddItem(itemId, n, "", readable);
            bag.SuspendWeightGate = gate;
            Log($"{who.name} reprend {n} × {itemId} ({PackKg:0.#}/{PackCapacityKg:0} kg)");
            return n;
        }
    }

    /// <summary>The stack of <paramref name="id"/> outside any mission (mission items never go in the baskets).</summary>
    static InventoryItem FindStack(List<InventoryItem> list, string id)
    {
        foreach (InventoryItem it in list)
            if (it != null && it.itemName == id && string.IsNullOrEmpty(it.questId)) return it;
        return null;
    }

    void AddToPack(string id, int n, string readable)
    {
        InventoryItem stack = FindStack(pack, id);
        if (stack != null)
        {
            stack.quantity += n;
            if (string.IsNullOrEmpty(stack.readableContent) && !string.IsNullOrEmpty(readable)) stack.readableContent = readable;
        }
        else pack.Add(new InventoryItem(id, n) { readableContent = readable });
        OnPackChanged();
    }

    void OnPackChanged()
    {
        packKgCache = -1f;
        packLoadDirty = true;
        PackChanged?.Invoke();
    }

    // ───────────────────────── Death ─────────────────────────

    /// <summary>Dead: the whole load falls in one big sack beside the body (permanent, saved with the world).</summary>
    void SpillPackIfDead()
    {
        if (pack.Count == 0 || life == null || !life.IsBound || !life.IsDead) return;
        var content = new List<GroundItemStack>();
        foreach (InventoryItem it in pack)
            if (it != null && it.quantity > 0)
                content.Add(new GroundItemStack { itemId = it.itemName, quantity = it.quantity, readableContent = it.readableContent });
        // Beside the body (its flank), not under it: the sack must stay visible and reachable.
        Vector3 side = transform.right * (0.9f * Mathf.Max(1f, CreatureRig.BodyScale(transform)));
        GroundItem.DropBag(content, transform.position + side);
        Log($"morte : {content.Count} pile(s) de ses paniers tombent dans un sac au sol");
        pack.Clear();
        OnPackChanged();
        if (IsOwned && NotificationManager.Instance != null)
            NotificationManager.Instance.ShowWarning("Votre bête de bât est morte : ses paniers sont tombés dans un sac près d'elle. Marchez dessus pour le reprendre.");
    }

    // ───────────────────────── Save (DomesticPen.Save.cs) ─────────────────────────

    List<PackItemState> CapturePack()
    {
        var list = new List<PackItemState>();
        foreach (InventoryItem it in pack)
            if (it != null && it.quantity > 0)
                list.Add(new PackItemState { itemId = it.itemName, quantity = it.quantity, readableContent = it.readableContent ?? "" });
        return list;
    }

    /// <summary>Loaded baskets (null, older save: empty).</summary>
    void ApplyPack(List<PackItemState> saved)
    {
        pack.Clear();
        if (saved != null)
            foreach (PackItemState s in saved)
                if (s != null && !string.IsNullOrEmpty(s.itemId) && s.quantity > 0 && !ItemIdMigration.IsRetired(s.itemId))
                    pack.Add(new InventoryItem(s.itemId, s.quantity) { readableContent = string.IsNullOrEmpty(s.readableContent) ? null : s.readableContent });
        OnPackChanged();
    }

    void Log(string what)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna)) Debug.Log($"[Domestic] {name} : {what}.");
    }
}
