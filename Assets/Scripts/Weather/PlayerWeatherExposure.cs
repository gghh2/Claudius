using UnityEngine;

/// <summary>What the weather does to the body (SPEC_meteo §4.1), from cold to hot.</summary>
public enum ThermalFeel { Shivering, Cold, Comfortable, Warm, Hot }

/// <summary>
/// The weather on one player's body (SPEC_meteo §4.1). Lives on the player's GameObject (character
/// state, ADR 0003: no singleton); added by <see cref="WeatherSystem"/> next to PlayerVitals.
///
///  - Wetness 0..1: rain on an unroofed body (canopy lets ~65 % through), swimming soaks at once;
///    dries with the air's vapour pressure deficit, the wind and the sun; a fire dries in ~30 min.
///  - Felt temperature: apparent temperature (Steadman) at the place, minus evaporative cooling of a wet
///    body (up to 7 °C with wind), plus a fire within 3.5 m (up to +8 °C).
///  - Effects through PlayerVitals: cold drains energy (x up to 1.8) and slows stamina regeneration; heat
///    drains water (x up to 2) and slows stamina above 36 °C felt. No direct damage (tropics: no frost).
///  - Rain fills the flask only by hand (<see cref="PlayerRainCatch"/>, hold E under 3 mm/h or more; 2026-12-16).
/// Not saved: the body dries in about an hour, and the next frame reads the weather again.
/// </summary>
public class PlayerWeatherExposure : MonoBehaviour, ITimeSkipListener
{
    const float SiteRefresh = 0.5f;
    const float ValleyRefresh = 5f;
    const float FireRefresh = 2f;
    const float FireRadius = 3.5f;

    PlayerVitals vitals;
    PlayerControllerCC controller;
    float wetness;
    float felt = 26f;
    ThermalFeel feel = ThermalFeel.Comfortable;
    float pendingWater, pendingEnergy;
    bool soakedToastShown, wasWet;

    WeatherSite site;
    float nextSite, nextValley, nextFire;
    float fireWarmth;
    WeatherLocal local;

    public float Wetness => wetness;
    public float FeltTemperature => felt;
    public ThermalFeel Feel => feel;
    public bool Roofed => site.roofed;
    public float FireWarmth => fireWarmth;
    public WeatherLocal Local => local;

    /// <summary>Multiplies the stamina regeneration (read by PlayerVitals.StaminaRegenFactor).</summary>
    public float StaminaRegenFactor
    {
        get
        {
            float cold = 1f - Mathf.Clamp(19f - felt, 0f, 10f) * 0.04f;
            float heat = 1f - Mathf.Clamp(felt - 36f, 0f, 10f) * 0.03f;
            return Mathf.Min(cold, heat);
        }
    }

    /// <summary>Water drain multiplier from the heat (1 below 31 °C felt, 2 at ~48 °C).</summary>
    public float WaterDrainFactor => 1f + Mathf.Clamp((felt - 31f) * 0.06f, 0f, 1f);
    /// <summary>Energy drain multiplier from the cold (1 above 19 °C felt, 1.8 at 9 °C).</summary>
    public float EnergyDrainFactor => 1f + Mathf.Clamp((19f - felt) * 0.08f, 0f, 0.8f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void HookConsole()
    {
        WeatherBodyReport.Provider = go =>
        {
            PlayerWeatherExposure e = go != null ? go.GetComponent<PlayerWeatherExposure>() : null;
            return e == null ? null
                : $"corps : mouillé {e.wetness:P0}, ressenti {e.felt:0.0} °C ({Label(e.feel)}), eau x{e.WaterDrainFactor:0.00}, énergie x{e.EnergyDrainFactor:0.00}, " +
                  $"endurance x{e.StaminaRegenFactor:0.00}, feu {e.fireWarmth:0.00}, toit {e.site.roofed}";
        };
    }

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
        controller = GetComponent<PlayerControllerCC>();
        if (GetComponent<PlayerRainCatch>() == null) gameObject.AddComponent<PlayerRainCatch>();   // the flask under the rain, by hand
    }

    void OnEnable() { TimeSkipBus.Register(this); }
    void OnDisable() { TimeSkipBus.Unregister(this); }

    public static string Label(ThermalFeel f)
    {
        switch (f)
        {
            case ThermalFeel.Shivering: return "grelotte";
            case ThermalFeel.Cold: return "froid";
            case ThermalFeel.Warm: return "chaud";
            case ThermalFeel.Hot: return "chaleur accablante";
            default: return "bien";
        }
    }

    void RefreshSite()
    {
        Vector3 p = transform.position;
        if (Time.unscaledTime >= nextSite)
        {
            nextSite = Time.unscaledTime + SiteRefresh;
            site.roofed = WeatherSystem.IsRoofed(p, transform);
            AmbienceDirector amb = AmbienceDirector.Instance;
            if (amb != null && amb.IsReady && amb.Player == transform) { site.forest = amb.Biomes.forest; site.water = amb.Biomes.water; }
            else { site.forest = 0f; site.water = 0f; }
        }
        if (Time.unscaledTime >= nextValley)
        {
            nextValley = Time.unscaledTime + ValleyRefresh;
            site.valley = WeatherSystem.ValleyAt(p);
        }
        if (Time.unscaledTime >= nextFire)
        {
            nextFire = Time.unscaledTime + FireRefresh;
            fireWarmth = FireNear(p);
        }
    }

    /// <summary>0..1: a burning fire within 3.5 m (1 at the stones).</summary>
    static float FireNear(Vector3 p)
    {
        float best = 0f;
        foreach (Campfire f in FindObjectsByType<Campfire>(FindObjectsSortMode.None))
        {
            if (f.ForceLit == false) continue; // put out (player fire spent, villagers' order)
            float d = Vector3.Distance(f.transform.position, p);
            if (d > FireRadius) continue;
            float w = 1f - Mathf.InverseLerp(1f, FireRadius, d);
            // A hamlet fire only smoulders by day: it dries a little.
            if (!f.ForceLit.HasValue) w *= Mathf.Lerp(0.3f, 1f, WorldDaylight.LightsOn(0.25f, 0.6f));
            best = Mathf.Max(best, w);
        }
        return best;
    }

    void Update()
    {
        if (!WeatherSystem.HasWeather || vitals == null || vitals.IsDead) return;
        RefreshSite();
        local = WeatherSystem.LocalAt(transform.position, site);
        GameClock clock = GameClock.Instance;
        float minutes = clock != null ? clock.SimulationDeltaMinutes : 0f;
        bool swimming = controller != null && controller.IsSwimming();
        if (minutes > 0f) Step(minutes, swimming, false, clock.NeedsDeltaMinutes);
        else UpdateFelt();
        UpdateFeel(true);
        ApplyPending(false);
    }

    void UpdateFelt()
    {
        float cooling = wetness * Mathf.Min(7f, 1.5f + 0.6f * local.wind);
        felt = local.apparent - cooling + 8f * fireWarmth;
    }

    /// <summary>Wetness, felt temperature and the extra drains over <paramref name="minutes"/>.</summary>
    /// <param name="needsMinutes">Minutes for the extra needs drain: <see cref="GameClock.NeedsDeltaMinutes"/> live, the game minutes in a skip.</param>
    void Step(float minutes, bool swimming, bool asleep, float needsMinutes)
    {
        WeatherState s = WeatherSystem.Now;
        if (swimming) wetness = 1f;
        else
        {
            wetness = Mathf.Clamp01(wetness + local.precip * 0.035f * minutes);
            float vpd = WeatherPhysics.VapourPressureDeficit(local.temp, local.dew);
            float sun = local.sunRadiation / 100f;
            float dryPerHour = (0.1f + 0.35f * vpd * (1f + 0.25f * local.wind)) * (1f + sun) + 2.5f * fireWarmth;
            if (local.precip < 0.2f) wetness = Mathf.Clamp01(wetness - dryPerHour * minutes / 60f);
        }
        UpdateFelt();

        // Extra drain on top of NeedsModel's (same difficulty scaling).
        NeedsProfile p = vitals.Profile;
        float scale = SurvivalSettings.DrainMultiplier * Mathf.Max(0f, PlayerVitals.DebugRate) * needsMinutes / 60f;
        float waterPerHour = 100f / Mathf.Max(1f, p.hydrationHoursToEmpty);
        float energyPerHour = 100f / Mathf.Max(1f, p.energyAwakeHoursToEmpty);
        pendingWater += waterPerHour * (WaterDrainFactor - 1f) * scale * (asleep ? p.sleepDrainFactor : 1f);
        pendingEnergy += energyPerHour * (EnergyDrainFactor - 1f) * scale;
        // Rainwater for the flask: no longer automatic, an action (PlayerRainCatch).
    }

    void ApplyPending(bool force)
    {
        if (!force && pendingWater < 0.2f && pendingEnergy < 0.2f) return;
        if (pendingWater <= 0f && pendingEnergy <= 0f) return;
        vitals.ApplyWeatherDrain(pendingWater, pendingEnergy);
        pendingWater = pendingEnergy = 0f;
    }

    void UpdateFeel(bool toasts)
    {
        // Thresholds with 1 °C of hysteresis.
        ThermalFeel target = feel;
        float up = 0.5f, down = -0.5f;
        float f = felt;
        if (f < 14f + (feel == ThermalFeel.Shivering ? up : down)) target = ThermalFeel.Shivering;
        else if (f < 19f + (feel <= ThermalFeel.Cold ? up : down)) target = ThermalFeel.Cold;
        else if (f >= 41f + (feel == ThermalFeel.Hot ? down : up)) target = ThermalFeel.Hot;
        else if (f >= 34f + (feel >= ThermalFeel.Warm ? down : up)) target = ThermalFeel.Warm;
        else target = ThermalFeel.Comfortable;

        if (target != feel)
        {
            ThermalFeel before = feel;
            feel = target;
            WeatherSystem.Log($"joueur : {Label(before)} -> {Label(feel)} (ressenti {felt:0.0} °C, mouillé {wetness:P0})");
            if (toasts)
            {
                if (feel == ThermalFeel.Shivering) Toast("Vous grelottez : abritez-vous, approchez-vous d'un feu.", true);
                else if (feel == ThermalFeel.Cold && before > ThermalFeel.Cold) Toast(wetness > 0.5f ? "Trempé, vous avez froid." : "Vous avez froid.", false);
                else if (feel == ThermalFeel.Hot) Toast("La chaleur est accablante : cherchez l'ombre, buvez.", true);
                else if (feel == ThermalFeel.Warm && before < ThermalFeel.Warm) Toast("Il fait chaud et lourd : vous aurez soif plus vite.", false);
            }
        }

        if (wetness >= 0.8f && !soakedToastShown) { soakedToastShown = true; if (toasts) Toast("Vous êtes trempé.", false); }
        if (wetness >= 0.5f) wasWet = true;
        if (wetness < 0.1f)
        {
            if (wasWet && toasts) Toast("Vos vêtements sont secs.", false);
            wasWet = false;
            soakedToastShown = false;
        }
    }

    static void Toast(string msg, bool warning)
    {
        NotificationManager n = NotificationManager.Instance;
        if (n == null) return;
        if (warning) n.ShowWarning(msg); else n.ShowInfo(msg);
    }

    // ───────────────────────── Time skip ─────────────────────────

    public int SkipOrder => 55; // after PlayerVitals (50): its own drain first

    public void OnTimeSkipped(TimeSkip skip)
    {
        if (!WeatherSystem.HasWeather || vitals == null || vitals.IsDead) return;
        bool asleep = skip.Kind == TimeSkipKind.Sleep;
        // Asleep in a bed or a tent: sheltered whatever the roof probe says.
        SleepQuality q = TimeSkipDirector.CurrentSleepQuality;
        WeatherSite at = site;
        if (asleep && (q == SleepQuality.Shelter || q == SleepQuality.Camp)) at.roofed = true;
        fireWarmth = FireNear(transform.position);
        const float step = 10f;
        WeatherModel model = WeatherSystem.Model;
        for (double m = skip.FromMinutes; m < skip.ToMinutes; m += step)
        {
            float dt = (float)System.Math.Min(step, skip.ToMinutes - m);
            local = LocalFromState(model.Sample(m), at);
            Step(dt, false, asleep, dt);
        }
        ApplyPending(true);
        local = WeatherSystem.LocalAt(transform.position, site);
        UpdateFelt();
        UpdateFeel(false);
    }

    /// <summary><see cref="WeatherSystem.LocalAt"/> for a past/future minute (time skip): same maths, given state.</summary>
    WeatherLocal LocalFromState(WeatherState s, WeatherSite at)
    {
        // LocalAt reads WeatherSystem.Now: approximate with the sampled precipitation and temperature offsets.
        WeatherLocal now = WeatherSystem.LocalAt(transform.position, at);
        WeatherState cur = WeatherSystem.Now;
        now.temp += s.temp - cur.temp;
        now.dew = Mathf.Min(now.temp, now.dew + s.dew - cur.dew);
        now.precip = at.roofed ? 0f : s.precip * (1f - 0.35f * at.forest);
        now.wind = Mathf.Max(0.2f, now.wind + (s.wind - cur.wind) * (1f - 0.65f * at.forest));
        now.rh = WeatherPhysics.RelativeHumidity(now.temp, now.dew);
        float hour = (float)((s.minutes / 60.0) % 24.0);
        now.sunRadiation = at.roofed ? 0f : 100f * WeatherPhysics.SunFactor(hour) * (1f - 0.8f * s.cloud) * (1f - 0.85f * at.forest);
        now.apparent = WeatherPhysics.ApparentTemperature(now.temp, now.dew, now.wind, now.sunRadiation);
        return now;
    }
}
