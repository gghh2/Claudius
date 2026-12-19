using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Item ids renamed after they were saved (BACKLOG 2026-12-15: <c>baume_de_healing</c>, half English, made up by a
/// shop catalogue). Old saves, saved shop catalogues and shelves, and a catalogue the AI writes again with the old id,
/// all go through <see cref="Resolve"/>: the item takes its new id. Equipment renames are in <see cref="EquipmentCatalog"/>,
/// which asks here first.
/// Items taken out of the game (<see cref="IsRetired"/>, user decision 2026-12-16: the colony has no firearm, the hunt
/// is bow, spear and knife): a saved rifle or cartridges are taken out after a load, without compensation (user decision
/// of 2026-12-16, <see cref="SettleRetired"/>), and they leave the shelves, the ground and the death bag.
/// </summary>
public static class ItemIdMigration
{
    static readonly Dictionary<string, string> Renamed = new Dictionary<string, string>
    {
        { "baume_de_healing", "baume_de_soin" },
    };

    /// <summary>Retired ids (no compensation, user decision 2026-12-16).</summary>
    static readonly HashSet<string> Retired = new HashSet<string> { "fusil_de_chasse", "cartouche" };

    /// <summary>Words of a firearm or its ammunition: an AI catalogue line with one of them is not an item of this world.</summary>
    static readonly string[] FirearmWords = { "fusil", "carabine", "pistolet", "mousquet", "cartouche", "poudre_noire", "poudre_a_canon" };

    /// <summary>Current id of <paramref name="id"/>: its new id if it was renamed, else itself.</summary>
    public static string Resolve(string id)
    {
        return !string.IsNullOrEmpty(id) && Renamed.TryGetValue(id, out string current) ? current : id;
    }

    /// <summary>An item that no longer exists: the rifle, its cartridges, or any firearm a shop catalogue makes up.</summary>
    public static bool IsRetired(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        if (Retired.Contains(id)) return true;
        string s = id.ToLowerInvariant();
        foreach (string w in FirearmWords) if (s.Contains(w)) return true;
        return false;
    }

    /// <summary>
    /// After a load (inventory, wallet and equipment restored): the retired items of the bag are taken out, the retired
    /// equipment of the save (already left out by <see cref="PlayerEquipment.LoadSaveData"/>) is counted. No credits
    /// back (user decision 2026-12-16), one neutral notice. The next save holds none of them: once only.
    /// Returns how many items were taken out.
    /// </summary>
    public static int SettleRetired(EquipmentSaveData equipment)
    {
        int removed = 0;
        var names = new List<string>();
        PlayerInventory inv = PlayerRegistry.LocalInventory;
        if (inv != null)
            foreach (string id in Retired)
            {
                int n = inv.GetItemQuantity(id, "");
                if (n <= 0 || !inv.RemoveItem(id, n, "")) continue;
                removed += n;
                names.Add(n + " × " + id);
            }
        if (equipment != null && equipment.owned != null)
            foreach (string id in equipment.owned)
                if (id != null && Retired.Contains(id)) { removed++; names.Add(id); }
        if (removed <= 0) return 0;

        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo("Le fusil et ses cartouches ont été retirés du jeu.");
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[SaveGame] Objets retirés du jeu, sans compensation : {string.Join(", ", names)}.");
        return removed;
    }
}
