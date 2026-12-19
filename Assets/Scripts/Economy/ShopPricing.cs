using UnityEngine;

/// <summary>
/// Prices that follow the hamlet stores (Lot 4, SPEC_survie §1.11): what runs short costs more,
/// what overflows costs less (<see cref="Scarcity"/>: ×1.6 empty, ×1.0 at half, ×0.8 full).
///   - buying: goods made of a hamlet resource keep their catalogue price, but CLAMPED per store unit
///     to <see cref="UnitBuyMin"/>..<see cref="UnitBuyMax"/> (AI catalogue prices are arbitrary), then × scarcity;
///     tools, relics and trinkets keep their catalogue price;
///   - selling: the player is paid the value of <see cref="ShopGoods.SaleOf"/> (a fixed table), × scarcity.
/// Tuning lives here and in the value table of <see cref="ShopGoods"/>.
/// </summary>
public static class ShopPricing
{
    public const float MinFactor = 0.8f, MidFactor = 1f, MaxFactor = 1.6f;

    /// <summary>Price factor for a store level (0..1): 1.6 empty, 1.0 at half, 0.8 full.</summary>
    public static float Scarcity(float level01)
    {
        level01 = Mathf.Clamp01(level01);
        return level01 < 0.5f
            ? Mathf.Lerp(MaxFactor, MidFactor, level01 / 0.5f)
            : Mathf.Lerp(MidFactor, MinFactor, (level01 - 0.5f) / 0.5f);
    }

    /// <summary>Lowest catalogue price of one store unit of <paramref name="res"/> (before scarcity).</summary>
    public static int UnitBuyMin(HamletResource res)
    {
        switch (res)
        {
            case HamletResource.Food: return 5;
            case HamletResource.Firewood: return 3;   // a fagot (2 units) costs at least 6: above its resale (5)
            case HamletResource.Hides: return 5;
            default: return 6;   // herbs
        }
    }

    /// <summary>Highest catalogue price of one store unit of <paramref name="res"/> (before scarcity).</summary>
    public static int UnitBuyMax(HamletResource res)
    {
        switch (res)
        {
            case HamletResource.Food: return 16;
            case HamletResource.Firewood: return 6;
            case HamletResource.Hides: return 15;
            default: return 20;  // herbs
        }
    }

    /// <summary>A catalogue price brought into the range of its goods (<paramref name="units"/> store units of <paramref name="res"/>).</summary>
    public static int ClampCatalogue(int price, HamletResource res, int units)
    {
        units = Mathf.Max(1, units);
        return Mathf.Clamp(price, UnitBuyMin(res) * units, UnitBuyMax(res) * units);
    }

    /// <summary>What the shop asks once the traveller's standing in its hamlet is counted (SPEC_reputation).</summary>
    public static int WithStanding(int price, float factor)
    {
        return Mathf.Max(1, Mathf.RoundToInt(price * factor));
    }

    /// <summary>What the shop asks for an item of (already clamped) price <paramref name="basePrice"/>.</summary>
    public static int BuyPrice(int basePrice, float level01)
    {
        return Mathf.Max(1, Mathf.RoundToInt(basePrice * Scarcity(level01)));
    }

    /// <summary>What the shop pays the player for goods worth <paramref name="value"/> (table value) at this store level.</summary>
    public static int SellPrice(int value, float level01)
    {
        return Mathf.Max(1, Mathf.RoundToInt(value * Scarcity(level01)));
    }
}
