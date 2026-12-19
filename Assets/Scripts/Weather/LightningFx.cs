using UnityEngine;

/// <summary>
/// Lightning of a storm (SPEC_meteo §3.1): random strikes (Poisson, up to one every ~4 s at the
/// storm's peak), 300 m to 8 km away, closer ones rarer. A strike flashes an extra directional light
/// (2-3 flickers in 0.3 s, brighter when near, visible by day as by night) and asks
/// <see cref="WeatherAudio.PlayThunder"/> for the thunder, delayed by the distance (343 m/s).
/// Visual and sound only. In a network session the host draws the strikes, each at a world point near one of the
/// players (<see cref="NetVisualFx.LightningCentre"/>), and sends it to the clients (point + seed, lot mp_visuel): every
/// machine flashes from that point's side and hears the thunder after its own distance. A client draws none.
/// </summary>
public class LightningFx : MonoBehaviour
{
    Light flash;
    float[] pulses = new float[0];
    float flashStart = -1f, flashPeak;

    public static int StrikeCount { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { StrikeCount = 0; }

    void Start()
    {
        var go = new GameObject("LightningFlash");
        go.transform.SetParent(transform, false);
        flash = go.AddComponent<Light>();
        flash.type = LightType.Directional;
        flash.color = new Color(0.82f, 0.87f, 1f);
        flash.shadows = LightShadows.None;
        flash.intensity = 0f;
        flash.enabled = false;
    }

    void Update()
    {
        if (flash == null) return;
        float dt = Time.unscaledDeltaTime;
        float storm = WeatherSystem.HasWeather ? WeatherSystem.Now.storm : 0f;
        bool paused = GamePause.IsPaused;
        if (!paused && storm > 0.12f && !NetSession.IsClientOnly)
        {
            float rate = 0.02f + 0.25f * storm * storm; // strikes per real second
            if (Random.value < rate * dt) Strike(storm);
        }
        UpdateFlash();
    }

    /// <summary>Console / tests: a strike now at <paramref name="distance"/> metres (random if &lt;= 0).</summary>
    public void Strike(float storm, float distance = -1f)
    {
        // A distance asked (console): from this machine's listener; else near any player (host) or this one (solo).
        Vector3 centre = distance > 0f ? Listener() : NetVisualFx.LightningCentre(Listener());
        if (distance <= 0f) distance = 300f + 7700f * Mathf.Pow(Random.value, 0.7f);
        float azimuth = Random.Range(0f, 360f) * Mathf.Deg2Rad;
        Vector3 point = centre + new Vector3(Mathf.Sin(azimuth), 0f, Mathf.Cos(azimuth)) * distance;
        int seed = Random.Range(int.MinValue, int.MaxValue);
        StrikeAt(point, seed);
        NetVisualFx.ShareLightning(point, seed);   // the clients see the same strike (mp_visuel)
    }

    /// <summary>
    /// A strike at the world <paramref name="point"/> (its look drawn from <paramref name="seed"/>): brightness, side and
    /// thunder delay from this machine's listener. Called by <see cref="Strike"/> and, on a client, by the network.
    /// </summary>
    public void StrikeAt(Vector3 point, int seed)
    {
        if (flash == null) return;
        StrikeCount++;
        var rng = new System.Random(seed);
        Vector3 toListener = Listener() - point;
        toListener.y = 0f;
        float distance = Mathf.Max(150f, toListener.magnitude);
        float heading = toListener.sqrMagnitude > 1f ? Mathf.Atan2(toListener.x, toListener.z) * Mathf.Rad2Deg : (float)rng.NextDouble() * 360f;
        float elevation = Mathf.Lerp(35f, 70f, (float)rng.NextDouble());
        flash.transform.rotation = Quaternion.Euler(elevation, heading, 0f);   // the light comes from the strike's side
        float night = WorldDaylight.Night;
        flashPeak = Mathf.Clamp(2200f / distance, 0.08f, 1.6f) * Mathf.Lerp(1.4f, 0.6f, night);
        int n = 2 + rng.Next(2);
        pulses = new float[n * 2];
        float t = 0f;
        for (int i = 0; i < n; i++)
        {
            pulses[i * 2] = t;                                                        // start
            pulses[i * 2 + 1] = Mathf.Lerp(0.03f, 0.08f, (float)rng.NextDouble());   // length
            t += Mathf.Lerp(0.06f, 0.14f, (float)rng.NextDouble());
        }
        flashStart = Time.unscaledTime;
        if (WeatherAudio.Instance != null) WeatherAudio.Instance.PlayThunder(distance);
        WeatherSystem.Log($"éclair à {distance:0} m");
    }

    /// <summary>Where this machine sees and hears from: its player, else the camera.</summary>
    static Vector3 Listener()
    {
        Transform p = PlayerRegistry.LocalTransform;
        if (p != null) return p.position;
        Camera cam = Camera.main;
        return cam != null ? cam.transform.position : Vector3.zero;
    }

    void UpdateFlash()
    {
        if (flashStart < 0f) return;
        float t = Time.unscaledTime - flashStart;
        float v = 0f;
        bool done = true;
        for (int i = 0; i < pulses.Length; i += 2)
        {
            float s = pulses[i], len = pulses[i + 1];
            if (t < s + len + 0.15f) done = false;
            if (t >= s && t < s + len) v = Mathf.Max(v, 1f - (t - s) / len * 0.4f);
            else if (t >= s + len && t < s + len + 0.15f) v = Mathf.Max(v, 0.25f * (1f - (t - s - len) / 0.15f));
        }
        flash.intensity = v * flashPeak;
        flash.enabled = v > 0.001f;
        if (done) { flashStart = -1f; flash.enabled = false; }
    }
}
