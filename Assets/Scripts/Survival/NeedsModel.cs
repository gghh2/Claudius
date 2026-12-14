using System;
using UnityEngine;

/// <summary>Satiety, hydration, energy: 0..100, 100 = fine (SPEC_survie §1.2). Shared by the player (P2) and the NPCs (P4).</summary>
[Serializable]
public struct NeedsState
{
    public float satiety;
    public float hydration;
    public float energy;

    public NeedsState(float satiety, float hydration, float energy)
    {
        this.satiety = satiety;
        this.hydration = hydration;
        this.energy = energy;
    }

    public static NeedsState Full { get { return new NeedsState(100f, 100f, 100f); } }

    public float Get(NeedKind kind)
    {
        switch (kind)
        {
            case NeedKind.Satiety: return satiety;
            case NeedKind.Hydration: return hydration;
            default: return energy;
        }
    }

    public void Set(NeedKind kind, float value)
    {
        value = Mathf.Clamp(value, 0f, 100f);
        switch (kind)
        {
            case NeedKind.Satiety: satiety = value; break;
            case NeedKind.Hydration: hydration = value; break;
            default: energy = value; break;
        }
    }
}

public enum NeedKind { Satiety, Hydration, Energy }

/// <summary>Ok ≥ 50, Low 25-50, Critical 0-25, Empty = 0.</summary>
public enum NeedLevel { Ok, Low, Critical, Empty }

public enum NeedsActivity { Awake, Exerting, Sleeping }

/// <summary>Where the player sleeps, from the worst to the best (SPEC_survie §1.10).</summary>
public enum SleepQuality { None, Outdoors, Campfire, Camp, Shelter }

/// <summary>Détente: half drain, the gauges never hurt; Normal; Rude: drain ×1.5.</summary>
public enum SurvivalDifficulty { Detente, Normal, Rude }

/// <summary>
/// Rates of one kind of body (SPEC_survie §2.1). The player's values are the code defaults
/// (no asset needed); an asset at Resources/Survival/PlayerNeeds overrides them if present.
/// </summary>
[CreateAssetMenu(fileName = "PlayerNeeds", menuName = "Claudius/Survival/Needs Profile")]
public class NeedsProfile : ScriptableObject
{
    public const string PlayerResourcePath = "Survival/PlayerNeeds";

    [Header("Hours from 100 to 0 (awake)")]
    public float satietyHoursToEmpty = 40f;
    public float hydrationHoursToEmpty = 24f;
    public float energyAwakeHoursToEmpty = 36f;

    [Header("Sleep")]
    [Tooltip("Energy gained per hour in the best bed (Shelter). Other places: x SleepEfficiency.")]
    public float sleepEnergyPerHour = 12.5f;
    [Tooltip("Satiety and hydration drain while asleep.")]
    public float sleepDrainFactor = 0.5f;

    [Header("Exertion (sprint, swim)")]
    public float exertSatietyFactor = 1.3f;
    public float exertHydrationFactor = 1.5f;
    public float exertEnergyFactor = 1.5f;

    [Header("Difficulty")]
    [Tooltip("Off for the NPCs: their needs follow the Normal rates whatever the player's difficulty.")]
    public bool followsDifficulty = true;

    [Header("Thresholds")]
    public float lowThreshold = 50f;
    public float criticalThreshold = 25f;

    [Header("Damage at 0 (HP per hour)")]
    public float hungerDamagePerHour = 3f;
    public float thirstDamagePerHour = 6f;
    public float exhaustionDamagePerHour = 2f;

    static NeedsProfile player;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { player = null; }

    /// <summary>The player's profile: the Resources asset, else the code defaults.</summary>
    public static NeedsProfile Player
    {
        get
        {
            if (player == null)
            {
                player = Resources.Load<NeedsProfile>(PlayerResourcePath);
                if (player == null)
                {
                    player = CreateInstance<NeedsProfile>();
                    player.name = "PlayerNeeds (defaults)";
                    player.hideFlags = HideFlags.DontSave;
                }
            }
            return player;
        }
    }

    public float HoursToEmpty(NeedKind kind)
    {
        switch (kind)
        {
            case NeedKind.Satiety: return satietyHoursToEmpty;
            case NeedKind.Hydration: return hydrationHoursToEmpty;
            default: return energyAwakeHoursToEmpty;
        }
    }

    public float ExertFactor(NeedKind kind)
    {
        switch (kind)
        {
            case NeedKind.Satiety: return exertSatietyFactor;
            case NeedKind.Hydration: return exertHydrationFactor;
            default: return exertEnergyFactor;
        }
    }

    public float DamagePerHourAtZero(NeedKind kind)
    {
        switch (kind)
        {
            case NeedKind.Satiety: return hungerDamagePerHour;
            case NeedKind.Hydration: return thirstDamagePerHour;
            default: return exhaustionDamagePerHour;
        }
    }
}

/// <summary>Global difficulty (PlayerPrefs), read by <see cref="NeedsModel"/> and <see cref="PlayerVitals"/>.</summary>
public static class SurvivalSettings
{
    const string PrefKey = "Survival.Difficulty";

    public static event Action Changed;

    public static SurvivalDifficulty Difficulty
    {
        get { return (SurvivalDifficulty)Mathf.Clamp(PlayerPrefs.GetInt(PrefKey, (int)SurvivalDifficulty.Normal), 0, 2); }
        set
        {
            PlayerPrefs.SetInt(PrefKey, (int)value);
            PlayerPrefs.Save();
            if (Changed != null) Changed();
        }
    }

    /// <summary>Multiplier of every drain: 0.5 / 1 / 1.5.</summary>
    public static float DrainMultiplier
    {
        get
        {
            switch (Difficulty)
            {
                case SurvivalDifficulty.Detente: return 0.5f;
                case SurvivalDifficulty.Rude: return 1.5f;
                default: return 1f;
            }
        }
    }

    /// <summary>Détente: an empty gauge never takes health (bites still do).</summary>
    public static bool NeedsHurt { get { return Difficulty != SurvivalDifficulty.Detente; } }

    public static string Label(SurvivalDifficulty d)
    {
        switch (d)
        {
            case SurvivalDifficulty.Detente: return "Détente";
            case SurvivalDifficulty.Rude: return "Rude";
            default: return "Normal";
        }
    }
}

/// <summary>
/// Pure needs maths (no scene): the same integration runs every frame (small dt) and over a
/// time skip (hours in one block), so a skip gives exactly what living the hours would have.
/// </summary>
public static class NeedsModel
{
    static readonly NeedKind[] kinds = { NeedKind.Satiety, NeedKind.Hydration, NeedKind.Energy };
    public static NeedKind[] Kinds { get { return kinds; } }

    /// <summary>Energy recovery of a place, relative to a bed: 100 / 90 / 80 / 55 %.</summary>
    public static float SleepEfficiency(SleepQuality q)
    {
        switch (q)
        {
            case SleepQuality.Shelter: return 1f;
            case SleepQuality.Camp: return 0.9f;
            case SleepQuality.Campfire: return 0.8f;
            case SleepQuality.Outdoors: return 0.55f;
            default: return 0f;
        }
    }

    /// <summary>Change per hour of one need (negative = drains).</summary>
    public static float RatePerHour(NeedsProfile p, NeedKind kind, NeedsActivity a, SleepQuality q)
    {
        float drain = 100f / Mathf.Max(0.01f, p.HoursToEmpty(kind)) * (p.followsDifficulty ? SurvivalSettings.DrainMultiplier : 1f);
        if (kind == NeedKind.Energy && a == NeedsActivity.Sleeping)
            return p.sleepEnergyPerHour * SleepEfficiency(q);
        if (a == NeedsActivity.Sleeping) return -drain * p.sleepDrainFactor;
        if (a == NeedsActivity.Exerting) return -drain * p.ExertFactor(kind);
        return -drain;
    }

    /// <summary>
    /// Integrates <paramref name="hours"/>. <paramref name="hoursAtZero"/> receives, per need,
    /// the time spent empty (for the damage), indexed by (int)NeedKind.
    /// </summary>
    public static NeedsState Integrate(NeedsState s, NeedsProfile p, float hours, NeedsActivity a, SleepQuality q, float[] hoursAtZero)
    {
        for (int i = 0; i < kinds.Length; i++)
        {
            NeedKind k = kinds[i];
            float v = s.Get(k);
            float rate = RatePerHour(p, k, a, q);
            float zeroHours = 0f;
            if (rate < 0f)
            {
                float toZero = v / -rate;
                if (hours > toZero) zeroHours = hours - toZero;
            }
            if (hoursAtZero != null) hoursAtZero[i] = zeroHours;
            s.Set(k, v + rate * hours);
        }
        return s;
    }

    /// <summary>Hours until need <paramref name="kind"/> reaches <paramref name="level"/> (infinity if it never does).</summary>
    public static float HoursUntil(NeedsState s, NeedsProfile p, NeedKind kind, float level, NeedsActivity a, SleepQuality q)
    {
        float v = s.Get(kind);
        if (v <= level) return 0f;
        float rate = RatePerHour(p, kind, a, q);
        if (rate >= 0f) return float.PositiveInfinity;
        return (v - level) / -rate;
    }

    public static NeedLevel Level(float value, NeedsProfile p)
    {
        if (value <= 0.001f) return NeedLevel.Empty;
        if (value < p.criticalThreshold) return NeedLevel.Critical;
        if (value < p.lowThreshold) return NeedLevel.Low;
        return NeedLevel.Ok;
    }
}
