using UnityEngine;

/// <summary>
/// The beasts of the pen eat the hamlet's fodder (hay, <see cref="HamletResource.Fodder"/>, user decision of
/// 2026-12-16), made by the pitchfork and scythe chores (<see cref="ChoreYield"/>: the keeper's daily hay).
/// On game time (<see cref="GameClock.TotalMinutes"/>, a time skip in one block): a beast's hunger rises by
/// <see cref="HungerPerDay"/>; from <see cref="FeedFromHunger"/>, a beast at the pen (within
/// <see cref="FeedRadiusFactor"/> × its radius) gets a bale from the hamlet stores (<see cref="HamletStores.TryTake"/>,
/// one request per beast and check), which takes <see cref="BaleMeal"/> off its hunger. Without hay (empty stores,
/// or led far away) it grazes: its hunger rises no higher than <see cref="GrazeHunger"/> — no harm, but no birth
/// (DomesticPen.Save.cs: a mother must be fed). Hunger is saved with each beast (DomesticBeastState).
/// </summary>
public partial class DomesticPen
{
    /// <summary>Hunger a beast gathers in a game day (0 sated, 1 starving).</summary>
    const float HungerPerDay = 0.8f;
    /// <summary>Grazing alone holds the hunger here.</summary>
    const float GrazeHunger = 0.5f;
    /// <summary>A beast is given hay from this hunger.</summary>
    const float FeedFromHunger = 0.3f;
    /// <summary>Hunger a bale takes away (about one bale a day per beast).</summary>
    const float BaleMeal = 0.8f;
    const float FeedRadiusFactor = 4f;
    const float FeedCheckSeconds = 5f;
    /// <summary>Longest span fed at once (game days): a skip longer than that is not chained in bales.</summary>
    const float MaxFeedDays = 60f;
    const string FodderSource = "bêtes de l'enclos";

    float lastFeedMinute = -1f;
    float nextFeedCheck;

    /// <summary>True if a pen of the scene belongs to <paramref name="zoneId"/> (its stores keep fodder).</summary>
    public static bool AnyIn(string zoneId)
    {
        if (string.IsNullOrEmpty(zoneId)) return false;
        foreach (DomesticPen p in pens)
            if (p != null && p.hamletZoneId == zoneId) return true;
        return false;
    }

    /// <summary>Stores of the pen's hamlet, with room for fodder (the pen may come after the stores).</summary>
    public HamletStores Stores
    {
        get
        {
            HamletStores s = HamletStores.Get(hamletZoneId);
            if (s != null) s.EnsureCapacity(HamletResource.Fodder, HamletStores.FodderCapacity);
            return s;
        }
    }

    void UpdateFeeding()
    {
        if (Time.time < nextFeedCheck || GameClock.Instance == null) return;
        nextFeedCheck = Time.time + FeedCheckSeconds;
        float now = GameClock.Instance.TotalMinutes;
        if (lastFeedMinute < 0f || now < lastFeedMinute) { lastFeedMinute = now; return; }
        float days = Mathf.Min(MaxFeedDays, (now - lastFeedMinute) / MinutesPerDay);
        lastFeedMinute = now;
        if (days <= 0f) return;
        HamletStores store = Stores;
        Collect(beasts);
        int bales = 0;
        foreach (DomesticAnimal a in beasts) bales += Feed(a, days, store);
        if (bales > 0 && Log) Debug.Log($"[Domestic] Enclos {Id} : {bales} botte(s) de foin mangée(s), reste {store.Amount(HamletResource.Fodder)}.");
    }

    /// <summary><paramref name="days"/> of a beast's life: hunger, hay if it is at the pen, else grazing. Returns the bales eaten.</summary>
    int Feed(DomesticAnimal a, float days, HamletStores store)
    {
        AnimalRecord r = a.Life.Record;
        if (r == null) return 0;
        float hunger = r.hunger + HungerPerDay * days;
        int eaten = 0;
        Vector3 d = a.transform.position - Centre;
        d.y = 0f;
        bool atPen = d.magnitude <= radius * FeedRadiusFactor;
        if (atPen && store != null && hunger >= FeedFromHunger)
        {
            int want = Mathf.CeilToInt((hunger - FeedFromHunger) / BaleMeal + 1e-4f);
            int take = Mathf.Min(want, store.Amount(HamletResource.Fodder));
            if (take > 0 && store.TryTake(HamletResource.Fodder, take, FodderSource))
            {
                hunger -= take * BaleMeal;
                eaten = take;
            }
        }
        if (hunger > GrazeHunger) hunger = GrazeHunger;   // grazing the pen (or the road) holds it there
        r.hunger = Mathf.Clamp(hunger, -a.Life.Profile.satietyReserve, 1f);
        return eaten;
    }

    /// <summary>Console: sets the hunger of every beast of the pen (0 sated, 1 starving).</summary>
    public int SetHunger(float hunger)
    {
        Collect(beasts);
        foreach (DomesticAnimal a in beasts) a.Life.Record.hunger = Mathf.Clamp(hunger, -a.Life.Profile.satietyReserve, 1f);
        return beasts.Count;
    }
}
