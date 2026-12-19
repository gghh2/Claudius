using UnityEngine;

/// <summary>Families of goods shown in the baskets of a pack beast (DomesticAnimal.PackLoad.cs).</summary>
public enum PackLoadKind { Sacks = 0, Wood = 1, Hides = 2 }

/// <summary>
/// The visible load of a pack beast (user decision of 2026-12-16 « bât chargé visible »): its baskets fill up, by
/// steps, with what they really hold (DomesticAnimal.Pack.cs, user decision « inventaire propre de la bête »):
///   - three steps per basket (a third, two thirds, full) of <see cref="PackCapacityKg"/>, of the families made by the
///     prefab menu Tools/Claudius/Fauna/Domestic Protoceratops - Pack Load Props: « PackLoad/Sacks|Wood|Hides/T1..T3 »
///     under Basket_L and Basket_R. The left basket shows the heaviest family (<see cref="FamilyOf"/>), the right one the
///     second when it weighs a quarter of the load or more (else the same);
///   - shown wherever it is (at its owner's side or at the pen), refreshed when the baskets change;
///   - without those objects (prefab not dressed yet), nothing shows: no error.
/// Visual only (the baskets themselves are saved).
/// </summary>
public partial class DomesticAnimal
{
    public const string PackLoadName = "PackLoad";
    const int LoadSteps = 3;
    /// <summary>A second family shows in the other basket from this share of the load.</summary>
    const float SecondFamilyShare = 0.25f;
    static readonly string[] LoadKindNames = { "Sacks", "Wood", "Hides" };
    static readonly string[] BasketNames = { "Basket_L", "Basket_R" };

    /// <summary>[basket, kind, step] -> the step's object (null: missing).</summary>
    GameObject[,,] loadSteps;
    bool loadResolved;
    bool packLoadDirty = true;
    readonly float[] familyKg = new float[3];

    /// <summary>What an item looks like in a basket: wood (branches, faggots), hides (skins, leather) or sacks (the rest).</summary>
    public static PackLoadKind FamilyOf(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return PackLoadKind.Sacks;
        if (itemId == MaterialCatalog.Branch || itemId == MaterialCatalog.Faggot
            || itemId.Contains("bois") || itemId.Contains("buche") || itemId.Contains("bûche"))
            return PackLoadKind.Wood;
        if (itemId == MaterialCatalog.Leather || itemId.StartsWith("peau_", System.StringComparison.Ordinal)
            || itemId.StartsWith("fourrure", System.StringComparison.Ordinal))
            return PackLoadKind.Hides;
        return PackLoadKind.Sacks;
    }

    void UpdatePackLoad()
    {
        if (!packLoadDirty) return;
        if (!loadResolved) ResolveLoadSteps();
        packLoadDirty = false;
        if (loadSteps == null) return;

        for (int i = 0; i < familyKg.Length; i++) familyKg[i] = 0f;
        foreach (InventoryItem it in pack)
            if (it != null && it.quantity > 0) familyKg[(int)FamilyOf(it.itemName)] += InventoryWeight.WeightOf(it) * it.quantity;
        int first = 0, second = -1;
        for (int i = 1; i < familyKg.Length; i++) if (familyKg[i] > familyKg[first]) first = i;
        for (int i = 0; i < familyKg.Length; i++)
            if (i != first && (second < 0 || familyKg[i] > familyKg[second])) second = i;
        float total = familyKg[0] + familyKg[1] + familyKg[2];
        if (second < 0 || total <= 0f || familyKg[second] < total * SecondFamilyShare) second = first;

        float kg = PackKg;
        int steps = kg <= 0.5f ? 0 : Mathf.Clamp(Mathf.CeilToInt(kg / PackCapacityKg * LoadSteps - 0.01f), 1, LoadSteps);
        for (int b = 0; b < BasketNames.Length; b++)
        {
            int kind = b == 0 ? first : second;
            for (int k = 0; k < LoadKindNames.Length; k++)
                for (int s = 0; s < LoadSteps; s++)
                {
                    GameObject go = loadSteps[b, k, s];
                    if (go == null) continue;
                    bool on = k == kind && s < steps;
                    if (go.activeSelf != on) go.SetActive(on);
                }
        }
    }

    void ResolveLoadSteps()
    {
        loadResolved = true;
        if (packGear == null) return;
        var found = new GameObject[BasketNames.Length, LoadKindNames.Length, LoadSteps];
        int count = 0;
        for (int b = 0; b < BasketNames.Length; b++)
        {
            Transform basket = FindDeep(packGear, BasketNames[b]);
            Transform load = basket != null ? basket.Find(PackLoadName) : null;
            if (load == null) continue;
            for (int k = 0; k < LoadKindNames.Length; k++)
            {
                Transform family = load.Find(LoadKindNames[k]);
                if (family == null) continue;
                for (int s = 0; s < LoadSteps; s++)
                {
                    Transform step = family.Find("T" + (s + 1));
                    if (step == null) continue;
                    found[b, k, s] = step.gameObject;
                    step.gameObject.SetActive(false);
                    count++;
                }
            }
        }
        loadSteps = count > 0 ? found : null;
    }
}
