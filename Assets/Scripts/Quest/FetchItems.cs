using System.Collections.Generic;

/// <summary>
/// What counts for a FETCH quest at turn-in. The objects the quest placed in the world carry its
/// quest id (exact match, as before); a meat quest (object id containing « viande ») also takes the
/// player's own meat, hunted and butchered (viande_crue_*, or grilled), of the species named in the
/// quest if it names one. Quest-tagged items are used first. Same for fish (SPEC_peche §4.3): an object
/// id containing « poisson » (or a species word: galet, anguille, dos_vert...) takes the player's own
/// raw or grilled fish, of the species named if it names one.
/// </summary>
public static class FetchItems
{
    static readonly string[] MeatPrefixes = { ConsumableCatalog.RawMeatPrefix, ConsumableCatalog.CookedMeatPrefix };
    static readonly string[] FishPrefixes = { FishCatalog.RawPrefix, FishCatalog.CookedPrefix };

    /// <summary>Items the player can hand in for this quest object.</summary>
    public static int Count(string objectName, string questId)
    {
        PlayerInventory inv = PlayerRegistry.LocalInventory;
        if (inv == null || string.IsNullOrEmpty(objectName)) return 0;
        int count = inv.GetItemQuantity(objectName, questId);
        foreach (InventoryItem it in Substitutes(objectName)) count += it.quantity;
        return count;
    }

    public static bool Has(string objectName, int quantity, string questId) => Count(objectName, questId) >= quantity;

    /// <summary>Removes <paramref name="quantity"/> items (quest-tagged first, then own meat). False and nothing removed if short.</summary>
    public static bool TryRemove(string objectName, int quantity, string questId)
    {
        PlayerInventory inv = PlayerRegistry.LocalInventory;
        if (inv == null || !Has(objectName, quantity, questId)) return false;
        int left = quantity;
        int tagged = System.Math.Min(left, inv.GetItemQuantity(objectName, questId));
        if (tagged > 0 && inv.RemoveItem(objectName, tagged, questId)) left -= tagged;
        // Raw meat before grilled (the better food stays with the player).
        foreach (InventoryItem it in Substitutes(objectName))
        {
            if (left <= 0) break;
            int take = System.Math.Min(left, it.quantity);
            if (inv.RemoveItem(it.itemName, take, it.questId)) left -= take;
        }
        return left <= 0;
    }

    /// <summary>The player's own meat matching a meat quest object (none for any other object).</summary>
    static List<InventoryItem> Substitutes(string objectName)
    {
        var list = new List<InventoryItem>();
        if (PlayerRegistry.LocalInventory == null) return list;
        string fishSpecies = null;
        bool fish = !IsMeatObject(objectName) && FishSpeciesOf(objectName, out fishSpecies);
        if (!IsMeatObject(objectName) && !fish) return list;
        string species = fish ? fishSpecies : SpeciesWord(objectName);
        foreach (string prefix in fish ? FishPrefixes : MeatPrefixes)
            foreach (InventoryItem it in PlayerRegistry.LocalInventory.GetAllItems())
            {
                if (it == null || it.quantity <= 0 || !string.IsNullOrEmpty(it.questId) || it.itemName == objectName) continue;
                if (!it.itemName.StartsWith(prefix, System.StringComparison.Ordinal)) continue;
                if (species != null && it.itemName.Substring(prefix.Length) != species) continue;
                list.Add(it);
            }
        return list;
    }

    static bool IsMeatObject(string objectName) => objectName.ToLowerInvariant().Contains("viande");

    /// <summary>A fish quest object (« poisson », « 3_ecailles_cuivre_grillees »): true, with the species id it names (null: any).</summary>
    static bool FishSpeciesOf(string objectName, out string speciesId)
    {
        speciesId = null;
        List<string> tokens = ItemWords.Tokens(objectName);
        foreach (FishSpecies s in FishCatalog.Species)
        {
            // Every word of the species (« ecaille » + « cuivre », « dos » + « vert »; « anguille » alone).
            string[] words = s.id == "anguille_roseau" ? new[] { "anguille" }
                           : s.id == FishCatalog.GreenBack ? new[] { "dos", "vert" } : ItemWords.Tokens(s.id).ToArray();
            if (ItemWords.ContainsAll(tokens, words)) { speciesId = s.id; return true; }
        }
        return tokens.Contains("poisson");
    }

    /// <summary>The hunted species a quest object names (« viande_de_raptor » -> « raptor »), or null for any.</summary>
    static string SpeciesWord(string objectName)
    {
        string lower = objectName.ToLowerInvariant();
        foreach (CreatureSpeciesId id in System.Enum.GetValues(typeof(CreatureSpeciesId)))
        {
            HuntYield y = WeaponCatalog.YieldOf(id);
            if (y != null && lower.Contains(y.word)) return y.word;
        }
        return null;
    }
}
