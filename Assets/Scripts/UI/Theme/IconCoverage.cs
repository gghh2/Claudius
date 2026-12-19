using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Every item id the game knows, to check that each one has an icon (<see cref="UIIcons.Resolve"/>):
/// - the catalogues: consumables (meat for every hunted species), equipment, weapons, hunt items;
/// - the craft: MaterialCatalog, then every CraftingCatalog recipe (inputs, tools, output);
/// - planned ids no catalogue lists yet;
/// - ids invented by the AI and already seen: shop catalogues of the dev population cache
///   (Library/ClaudiusDev/last_population.json), saves (read only) and the 3D asset cache.
/// Used by Tools/Claudius/Docs/Icônes manquantes and the dev console (« icones »).
/// </summary>
public static class IconCoverage
{
    /// <summary>Planned items no catalogue lists yet (C3 icon sheet).</summary>
    public static readonly string[] PlannedIds =
    {
        "sac_de_vivres",
    };

    /// <summary>
    /// Fishing ids planned by SPEC_peche (sheet v3), listed in the report only: « icones remplir »
    /// skips them, no catalogue knows them yet. Remove once fishing lands in the catalogues.
    /// </summary>
    public static readonly string[] PlannedFishingIds =
    {
        "ligne_de_peche", "ligne_renforcee", "foene", "hamecons",
        "poisson_cru_galet_gris", "poisson_cru_ecaille_cuivre", "poisson_cru_barbe_lune",
        "poisson_cru_anguille_roseau", "poisson_cru_grand_dos_vert",
        "poisson_grille_galet_gris", "poisson_grille_grand_dos_vert", "poisson_seche",
    };
    const string FishingSource = "plan pêche";

    static readonly Regex ItemNameField = new Regex("\"itemName\"\\s*:\\s*\"([^\"]+)\"");

    /// <summary>Known ids with where each was found (catalogue, plan, shop, save...).</summary>
    public static SortedDictionary<string, string> KnownIds()
    {
        var ids = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (ConsumableDefinition c in ConsumableCatalog.All)
        {
            if (!c.isPrefix) { Add(ids, c.id, "consommables"); continue; }
            foreach (CreatureSpeciesId species in Enum.GetValues(typeof(CreatureSpeciesId)))
            {
                HuntYield y = WeaponCatalog.YieldOf(species);
                if (y != null && !string.IsNullOrEmpty(y.word)) Add(ids, c.id + y.word, "consommables");
            }
        }
        foreach (EquipmentDefinition e in EquipmentCatalog.All) Add(ids, e.id, "équipement");
        foreach (WeaponDefinition w in WeaponCatalog.Weapons) Add(ids, w.id, "armes");
        foreach (HuntItemDefinition h in WeaponCatalog.Items) Add(ids, h.id, "chasse");
        foreach (string id in CraftingIds()) Add(ids, id, "recettes");
        foreach (string id in PlannedIds) Add(ids, id, "plan craft");
        foreach (string id in PlannedFishingIds) Add(ids, id, FishingSource);

        string project = Path.GetDirectoryName(Application.dataPath);
        AddFromJson(ids, Path.Combine(project, "Library", "ClaudiusDev", "last_population.json"), "boutiques (cache de dev)");
        AddFromJson(ids, Path.Combine(Application.dataPath, "GeneratedAssets", "Cache", "asset_cache.json"), "asset_cache");
        string saves = Path.Combine(Application.persistentDataPath, "saves");
        if (Directory.Exists(saves))
            foreach (string file in Directory.GetFiles(saves, "*.json")) AddFromJson(ids, file, "sauvegardes");
        return ids;
    }

    static void Add(SortedDictionary<string, string> ids, string id, string source)
    {
        if (string.IsNullOrEmpty(id)) return;
        id = id.Trim();
        if (id.Length == 0) return;
        if (!ids.ContainsKey(id)) ids[id] = source;
    }

    /// <summary>Every « itemName » of a JSON file (read only; a missing or unreadable file is skipped).</summary>
    static void AddFromJson(SortedDictionary<string, string> ids, string path, string source)
    {
        if (!File.Exists(path)) return;
        string text;
        try { text = File.ReadAllText(path, Encoding.UTF8); }
        catch (IOException) { return; }
        foreach (Match m in ItemNameField.Matches(text))
        {
            string id = Regex.Unescape(m.Groups[1].Value);
            Add(ids, id, source);   // snake_case ids, and lore notes kept by their title (« Ordre de mission »)
        }
    }

    /// <summary>Ids of the craft: materials, then each recipe's inputs (not the meat prefixes), tools and output.</summary>
    public static List<string> CraftingIds()
    {
        var result = new List<string>();
        foreach (MaterialDefinition m in MaterialCatalog.All) result.Add(m.id);
        foreach (CraftRecipe r in CraftingCatalog.All)
        {
            foreach (CraftInput[] option in r.options)
                foreach (CraftInput input in option)
                    if (!input.prefix) result.Add(input.id);
            result.AddRange(r.tools);
            if (!string.IsNullOrEmpty(r.outputId)) result.Add(r.outputId);
        }
        return result;
    }

    // ───────────────────────── Dev console (« icones ») ─────────────────────────

    /// <summary>
    /// « icones » : how many known ids still show a fallback icon, and which;
    /// « icones remplir » : one of every known (non-equipment) id in the inventory, to check the grid.
    /// </summary>
    public static string Console(string[] args)
    {
        SortedDictionary<string, string> ids = KnownIds();
        if (args != null && args.Length > 0 && args[0].StartsWith("rempl", StringComparison.OrdinalIgnoreCase))
        {
            if (PlayerRegistry.LocalInventory == null) return "PlayerInventory absent";
            int added = 0;
            foreach (KeyValuePair<string, string> kv in ids)
            {
                string id = kv.Key;
                if (kv.Value == FishingSource) continue;
                if (EquipmentCatalog.IsEquipment(id) || WeaponCatalog.Get(id) != null) continue;
                PlayerRegistry.LocalInventory.AddItem(id, 1, "");
                added++;
            }
            return $"{added} objet(s) ajoutés au sac (1 de chaque id connu, sauf l'équipement).";
        }

        var sb = new StringBuilder();
        int fallback = 0;
        foreach (KeyValuePair<string, string> kv in ids)
        {
            UIIcons.IconResolution r = UIIcons.Resolve(kv.Key);
            if (!r.IsFallback) continue;
            fallback++;
            sb.Append($"\n  {kv.Key} -> {r.resolved ?? "(aucune)"}" + (r.wanted != null ? $" (voulue : {r.wanted})" : " (catégorie)"));
        }
        return $"{ids.Count} id(s) connus, {fallback} avec une icône de repli :" + sb;
    }
}
