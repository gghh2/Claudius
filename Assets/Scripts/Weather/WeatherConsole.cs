using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// Console « meteo » (SPEC_meteo §5.2):
///   meteo                          state now: region, at the player, ground, next change
///   meteo force &lt;regime&gt; [heures] beau | nuageux | averses | pluie | orage | brume (3 h by default)
///   meteo stop                     back to the natural weather (1 h fade)
///   meteo prevision [heures]       the natural regimes to come (24 h by default)
///   meteo stats [jours]            rainfall and regime shares simulated over N days from now (60 by default)
///   meteo graine [n]               shows / sets the world seed
///   meteo log                      toggles the [WEATHER] logs
///   meteo eclair [metres]           a lightning strike now (flash, thunder)
///   meteo test                     hash golden vectors
/// </summary>
public static class WeatherConsole
{
    public static string Run(string[] a)
    {
        string sub = a.Length > 0 ? a[0].ToLowerInvariant() : "";
        switch (sub)
        {
            case "": case "etat": return State();
            case "force": return Force(a);
            case "stop": WeatherSystem.StopForce(); return "Météo naturelle (retour en 1 h).";
            case "prevision": case "prévision": return Forecast(a.Length > 1 ? ParseF(a[1], 24f) : 24f);
            case "stats": return Stats(a.Length > 1 ? ParseF(a[1], 60f) : 60f);
            case "graine":
                if (a.Length > 1 && ulong.TryParse(a[1], out ulong seed)) { WeatherSystem.SetSeed(seed); return $"Graine : {seed}."; }
                return $"Graine : {WeatherSystem.Seed}.";
            case "log":
                WeatherSystem.ConsoleLog = !WeatherSystem.ConsoleLog;
                return "Logs [WEATHER] : " + (WeatherSystem.ConsoleLog ? "oui" : "non (sauf GlobalDebugManager)");
            case "eclair": case "éclair":
                {
                    LightningFx fx = WeatherSystem.Instance != null ? WeatherSystem.Instance.GetComponent<LightningFx>() : null;
                    if (fx == null) return "Pas d'éclairs (scène Game uniquement).";
                    fx.Strike(1f, a.Length > 1 ? ParseF(a[1], -1f) : -1f);
                    return "Éclair (tonnerre retardé de distance / 343 m/s).";
                }
            case "test": return WeatherHash.SelfTest() ? "Hachage : vecteurs témoins OK." : "<color=#ff6060>Hachage : vecteurs témoins FAUX.</color>";
            default:
                return "Usage : meteo | meteo force <beau|nuageux|averses|pluie|orage|brume> [heures] | meteo stop | meteo prevision [h] | meteo stats [jours] | meteo graine [n] | meteo log | meteo eclair [m] | meteo test";
        }
    }

    static float ParseF(string s, float fallback) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && f > 0f ? f : fallback;

    static string Force(string[] a)
    {
        if (a.Length < 2) return "Usage : meteo force <beau|nuageux|averses|pluie|orage|brume> [heures]";
        float hours = a.Length > 2 ? ParseF(a[2], 3f) : 3f;
        string r = a[1].ToLowerInvariant();
        if (r == "brume") { WeatherSystem.ForceMist(hours); return $"Brume forcée pendant {hours:0.#} h (ciel dégagé, air saturé)."; }
        WeatherRegime regime;
        switch (r)
        {
            case "beau": regime = WeatherRegime.Clear; break;
            case "nuageux": regime = WeatherRegime.Cloudy; break;
            case "averses": case "averse": regime = WeatherRegime.Showers; break;
            case "pluie": regime = WeatherRegime.Rain; break;
            case "orage": regime = WeatherRegime.Storm; break;
            default: return $"Régime inconnu : {r}.";
        }
        WeatherSystem.ForceRegime(regime, hours);
        return $"{WeatherClimate.RegimeLabel(regime)} forcé pendant {hours:0.#} h (fondu de 20 min).";
    }

    static string State()
    {
        if (!WeatherSystem.HasWeather) return "Pas de météo (scène Game uniquement).";
        WeatherState s = WeatherSystem.Now;
        var sb = new StringBuilder();
        sb.Append("Région (niveau de la mer, à découvert) : ").Append(WeatherSystem.Describe(s)).Append('\n');
        sb.Append($"Saison : {WeatherClimate.SeasonLabel(s.minutes)} (humidité de saison {s.season:0.00}) ; sol mouillé {WeatherSystem.GroundWetness:P0} ; pluie ~24 h {WeatherSystem.Rain24h:0.0} mm, depuis le début {WeatherSystem.RainTotal:0} mm\n");
        sb.Append($"Drapeaux : orage {WeatherSystem.IsStorm}, PNJ à l'abri {WeatherSystem.KeepsPeopleIn}, veillée annulée {WeatherSystem.VigilRainedOut}, volatiles posés {WeatherSystem.GroundsFlyers}, pauses faune x{WeatherSystem.FaunaIdleMultiplier:0.00}\n");
        PlayerVitals v = PlayerRegistry.LocalVitals;
        if (v != null)
        {
            Vector3 p = v.transform.position;
            var site = new WeatherSite { roofed = WeatherSystem.IsRoofed(p, v.transform), valley = WeatherSystem.ValleyAt(p) };
            AmbienceDirector amb = AmbienceDirector.Instance;
            if (amb != null && amb.IsReady) { site.forest = amb.Biomes.forest; site.water = amb.Biomes.water; }
            WeatherLocal l = WeatherSystem.LocalAt(p, site);
            sb.Append($"Joueur (alt. {p.y - WeatherSystem.SeaLevel:0} m, forêt {site.forest:0.0}, eau {site.water:0.0}, creux {site.valley:0.0}, toit {site.roofed}) : " +
                      $"{l.temp:0.0} °C, HR {l.rh:0} %, vent {l.wind:0.0} m/s, pluie {l.precip:0.0} mm/h, brume {l.mist:0.00}, ressenti {l.apparent:0.0} °C");
            string body = WeatherBodyReport.Describe(v.gameObject);
            if (body != null) sb.Append(" ; ").Append(body);
            sb.Append('\n');
        }
        WeatherModel m = WeatherSystem.Model;
        double change = m.NextChangeAfter(s.minutes);
        sb.Append($"Prochain changement naturel : {WeatherClimate.RegimeLabel(m.NaturalRegimeAt(change + 1.0))} dans {(change - s.minutes) / 60.0:0.0} h");
        string trend = WeatherSystem.TrendWords();
        if (trend != null) sb.Append(" (« ").Append(trend).Append(" »)");
        if (m.HasForce && m.ForceEnd > s.minutes) sb.Append($" ; forçage {WeatherClimate.RegimeLabel(m.ForcedRegime)} encore {(m.ForceEnd - s.minutes) / 60.0:0.0} h");
        return sb.ToString();
    }

    static string Forecast(float hours)
    {
        WeatherModel m = WeatherSystem.Model;
        double t = GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0.0;
        double end = t + hours * 60.0;
        var sb = new StringBuilder($"Prévision naturelle sur {hours:0} h (graine {m.Seed}) :");
        int guard = 0;
        while (t < end && guard++ < 200)
        {
            double next = m.NextChangeAfter(t);
            WeatherState s = m.Sample(t + 1.0);
            sb.Append($"\n  J{1 + (int)(t / 1440.0)} {((t / 60.0) % 24.0):00.0} h : {WeatherClimate.RegimeLabel(m.NaturalRegimeAt(t))} jusqu'à {((next / 60.0) % 24.0):00.0} h, {s.temp:0} °C");
            t = next + 0.01;
        }
        return sb.ToString();
    }

    static string Stats(float days)
    {
        // A fresh model with the same seed: the cache of the live one is not filled far ahead for nothing.
        var m = new WeatherModel(WeatherSystem.Seed);
        double t0 = GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0.0;
        var dry = new float[5]; var wet = new float[5];
        float rainDry = 0f, rainWet = 0f, minDry = 0f, minWet = 0f, tMin = 99f, tMax = -99f;
        const float step = 20f;
        for (double t = t0; t < t0 + days * 1440.0; t += step)
        {
            WeatherState s = m.Sample(t);
            tMin = Mathf.Min(tMin, s.temp); tMax = Mathf.Max(tMax, s.temp);
            if (s.season < 0.3f) { dry[(int)s.regime] += step; rainDry += s.precip * step / 60f; minDry += step; }
            else if (s.season > 0.7f) { wet[(int)s.regime] += step; rainWet += s.precip * step / 60f; minWet += step; }
        }
        return $"Sur {days:0} jours : saison sèche {Shares(dry, minDry)}, {(minDry > 0 ? rainDry / (minDry / 1440f) : 0):0.0} mm/j ; " +
               $"saison des pluies {Shares(wet, minWet)}, {(minWet > 0 ? rainWet / (minWet / 1440f) : 0):0.0} mm/j ; T de {tMin:0.0} à {tMax:0.0} °C (niveau de la mer).";
    }

    static string Shares(float[] v, float total)
    {
        if (total <= 0f) return "(absente)";
        var sb = new StringBuilder();
        for (int i = 0; i < 5; i++) sb.Append(i == 0 ? "" : ", ").Append($"{WeatherClimate.RegimeLabel((WeatherRegime)i)} {100f * v[i] / total:0} %");
        return sb.ToString();
    }
}

/// <summary>Hook for the console: what the weather does to the player's body (filled by lot 3, PlayerWeatherExposure).</summary>
public static class WeatherBodyReport
{
    public static System.Func<GameObject, string> Provider;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Provider = null; }

    public static string Describe(GameObject player) => Provider != null && player != null ? Provider(player) : null;
}
