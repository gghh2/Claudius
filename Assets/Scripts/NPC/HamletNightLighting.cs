using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Evening state of the hamlets (user decision of 2026-12-16: no more lighting « by itself » at 20:00).
///   - dusk: every hamlet still under the daylight automatism goes dark (<see cref="NPCHamlet.BeginEvening"/>):
///     only its villagers light it, the fire then the lanterns one by one (NPCRoutine.Lighting.cs). A hamlet
///     nobody is back in stays dark;
///   - morning: the hamlets left dark, with no lantern lit, go back to daylight. The lanterns still lit are put out
///     by hand, one by one, by the villagers up (NPCRoutine.Lighting.cs, <see cref="NPCHamlet.TryDouse"/>); the
///     last one out, the hamlet goes back to daylight;
///   - safety put-out, one hour after sunrise (user decision of 2026-12-17, <see cref="SafetyHour"/>): a hamlet still
///     lit (nobody came by to put its lanterns out: all away, all held up) goes back to daylight by itself;
///   - after a time skip or a load landing in the evening: a hamlet with a villager present is lit at once
///     (it was lit during the hours not played), the others are dark.
/// World state only (host side in multiplayer), no save: it is re-derived from the hour and the villagers.
/// </summary>
public class HamletNightLighting : MonoBehaviour, ITimeSkipListener
{
    const float DuskLevel = 0.3f;       // WorldDaylight.Night: where the lamps would come on by themselves (NightLight)
    const float MorningLevel = 0.3f;    // same as NPCRoutine.NightOffLevel
    const float EveningLevel = 0.55f;   // same as NPCRoutine.NightOnLevel: villagers are home
    const float SafetyAfterSunrise = 1f; // game hours after sunrise: safety put-out of the hamlets still lit

    /// <summary>Hour of the safety put-out: one hour after sunrise (DayNightCycle.sunriseHour, through AmbienceClock).</summary>
    public static float SafetyHour => AmbienceClock.SunriseHour + SafetyAfterSunrise;
    const float CheckInterval = 5f;     // real seconds
    const float LoadSettleSeconds = 2f; // after a scene load: the save (clock, villagers) is applied by then
    const float PresentRadius = 120f;   // a villager this close to its hamlet's fire is « at home »

    static HamletNightLighting instance;
    float nextCheck;
    float loadPassTime = -1f;

    public int SkipOrder => 210; // after the villagers (NPCRoutine: 200) are at their night spots

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("HamletNightLighting");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<HamletNightLighting>();
        instance.loadPassTime = Time.unscaledTime + LoadSettleSeconds;
    }

    void OnEnable()
    {
        TimeSkipBus.Register(this);
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        TimeSkipBus.Unregister(this);
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode) => loadPassTime = Time.unscaledTime + LoadSettleSeconds;

    static bool Log => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    /// <summary>Evening or night hours (after noon, or before 4:00), dark enough for lamps.</summary>
    static bool EveningDark(float hour) => WorldDaylight.Night >= DuskLevel && (hour >= 12f || hour < 4f);

    void Update()
    {
        if (GameClock.Instance == null || TimeSkipDirector.IsLapsing) return;
        if (loadPassTime >= 0f && Time.unscaledTime >= loadPassTime)
        {
            loadPassTime = -1f;
            CatchUpEvening(true, "chargement");
            nextCheck = Time.unscaledTime + CheckInterval;
            return;
        }
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + CheckInterval;
        float hour = GameClock.Instance.HourOfDay;

        if (hour >= SafetyHour && !EveningDark(hour))
        {
            // An hour after sunrise: nobody put the lanterns out, the hamlet goes back to daylight by itself.
            foreach (NPCHamlet h in NPCHamlet.All)
            {
                if (h == null || !h.Lit.HasValue) continue;
                h.SetLit(null);
                if (Log) Debug.Log($"[NPC] {HamletLabel.Of(HamletStores.KeyOf(h))} : extinction de secours, 1 h après le lever du soleil (personne n'a éteint, {hour:F1} h).");
            }
            return;
        }
        if (WorldDaylight.Night <= MorningLevel && hour >= 4f && hour < 12f)
        {
            // Morning: back to daylight for the hamlets left dark with nothing lit (nothing to put out by hand).
            foreach (NPCHamlet h in NPCHamlet.All) if (h != null && h.Lit == false) h.TryEndNight();
            return;
        }
        if (!EveningDark(hour)) return;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null || h.Lit.HasValue) continue;
            h.BeginEvening();
            if (Log) Debug.Log($"[NPC] {HamletLabel.Of(HamletStores.KeyOf(h))} : la nuit tombe, sombre tant que personne n'allume ({hour:F1} h).");
        }
    }

    public void OnTimeSkipped(TimeSkip skip) => CatchUpEvening(false, "saut de temps");

    /// <summary>
    /// Evening reached without being played (time skip, load): a hamlet with a villager present is lit at once,
    /// one with nobody is dark. A hamlet already lit is left as it is.
    /// </summary>
    void CatchUpEvening(bool snap, string why)
    {
        if (GameClock.Instance == null) return;
        float hour = GameClock.Instance.HourOfDay;
        if (!EveningDark(hour) || WorldDaylight.Night < EveningLevel) return;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null || h.Lit == true) continue;
            bool present = AnyoneHome(h);
            if (present) h.LightAllNow();
            else h.BeginEvening();
            if (snap) Snap(h);
            if (Log) Debug.Log($"[NPC] {HamletLabel.Of(HamletStores.KeyOf(h))} après {why} : {(present ? "allumé (habitants présents)" : "sombre (personne)")}.");
        }
    }

    static bool AnyoneHome(NPCHamlet h)
    {
        foreach (NPCRoutine r in HamletLabel.Residents(HamletStores.KeyOf(h)))
        {
            if (r == null || !r.isActiveAndEnabled || r.Current == NPCRoutine.State.Away) continue;
            if (WorldRouteGraph.FlatDistance(r.transform.position, h.GatheringPoint) <= PresentRadius) return true;
        }
        return false;
    }

    /// <summary>The fire and the lamps take their level at once (no fade after a load).</summary>
    static void Snap(NPCHamlet h)
    {
        if (h.Campfire != null) h.Campfire.SnapNow();
        foreach (NightLight l in h.Lanterns) if (l != null) l.SnapNow();
    }
}
