using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// « Passer le temps », hybrid version (SPEC_survie §1.1, ADR 0001):
///   1. <see cref="CanSkip"/>: refused near a predator, in the water, while respawning;
///   2. time-lapse of 3 to 5 s: only the clock and the sky move (sun, light, shadows).
///      <c>Time.timeScale</c> stays at 1 and <b>nothing simulates</b>: <see cref="IsLapsing"/>
///      freezes NPC and creature locomotion, decisions and perception (they stand idle),
///      <see cref="GameClock.IsSkipping"/> freezes the ecosystem. Nothing moves fast, so
///      nothing can tunnel through a wall;
///   3. short fade to black, the clock jumps to the target, then every
///      <see cref="ITimeSkipListener"/> catches up in one block (<see cref="TimeSkipBus"/>):
///      ecosystem, merchants, NPCs placed where their routine puts them, lights snapped;
///   4. fade back, toast.
/// Échap during the lapse stops it: the skip ends at the hour reached.
///
/// Survival (P2): a wait or a sleep stops by itself before a need reaches 10
/// (<see cref="PlayerVitals.PredictSafeHours"/>); sleeping uses the place's quality
/// (<see cref="RestSpot"/>: inn bed, camp, fire, ground), pitches the camp if needed, and a
/// sleep of 4 h or more sets the rest point and saves the game.
///
/// Woken (F7 raid): the <see cref="ITimeSkipWaker"/>s are asked at the start (<see cref="TimeSkipWakers"/>); the
/// lapse stops at the earliest wake (a raid on the hamlet where the player sleeps), the hours after it are not
/// spent, and the player wakes with a start (short fade, camera jolt, gasp, warning toast).
///
/// Self-bootstrapping in the Game scene (with its <see cref="TimeSkipPanel"/>, key H).
/// Nothing is saved: a save is refused while <see cref="IsBusy"/>.
/// </summary>
public partial class TimeSkipDirector : MonoBehaviour
{
    public const float MinHours = 1f;
    public const float MaxHours = 24f;
    /// <summary>« Jusqu'à l'aube / au soir » may land a little past 24 h (e.g. 05:50 → next dawn).</summary>
    public const float MaxPresetHours = 25f;
    public const float DangerRadius = 60f;

    public static TimeSkipDirector Instance { get; private set; }

    /// <summary>The time-lapse is running (visual only: simulations must not advance).</summary>
    public static bool IsLapsing { get { return Instance != null && Instance.phase == Phase.Lapse; } }

    /// <summary>Lapse or commit in progress (no save, no new skip).</summary>
    public static bool IsBusy { get { return Instance != null && Instance.phase != Phase.Idle; } }

    [Header("Time-lapse")]
    [Tooltip("Lapse duration (real s) = base + perHour x hours, at most max.")]
    [SerializeField] float lapseBaseSeconds = 3f;
    [SerializeField] float lapsePerHourSeconds = 0.1f;
    [SerializeField] float lapseMaxSeconds = 5f;
    [Tooltip("Fade to black around the jump (real s each way).")]
    [SerializeField] float fadeSeconds = 0.3f;
    [Tooltip("Global audio volume during the lapse (the world fades into the background).")]
    [Range(0f, 1f)] [SerializeField] float lapseAudioVolume = 0.4f;

    enum Phase { Idle, Lapse, Commit }

    Phase phase = Phase.Idle;
    bool cancelRequested;
    float lapseProgress;
    TimeSkipKind currentKind;
    TimeSkipPanel panel;
    PlayerControllerCC player;

    /// <summary>0..1 during the lapse.</summary>
    public float LapseProgress { get { return lapseProgress; } }
    public TimeSkipKind CurrentKind { get { return currentKind; } }
    /// <summary>The « Passer le temps » panel (E on a tent berth opens it on « Dormir »: <see cref="PlayerTentBerth"/>).</summary>
    public TimeSkipPanel Panel { get { return panel; } }

    /// <summary>Raised after the fade back, once the world caught up.</summary>
    public event Action<TimeSkip> Completed;

    /// <summary>Quality of the place of the sleep in progress (None while waiting): read by PlayerVitals.</summary>
    public static SleepQuality CurrentSleepQuality { get; private set; }

    RestSpotInfo currentSpot;
    string stopReason;

    static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        hooked = false;
        CurrentSleepQuality = SleepQuality.None;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != SceneNames.Game || Instance != null) return;
        var go = new GameObject("TimeSkipDirector");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<TimeSkipDirector>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        panel = gameObject.AddComponent<TimeSkipPanel>();
    }

    void OnDestroy()
    {
        if (Instance != this) return;
        // Scene change in the middle of a skip: never leave the world accelerated or mute.
        if (phase != Phase.Idle)
        {
            GamePause.ClearTimeScaleOverride(this);
            AudioListener.volume = 1f;
            if (GameClock.Instance != null && GameClock.Instance.IsSkipping) GameClock.Instance.EndSkip(GameClock.Instance.TotalMinutes);
        }
        Instance = null;
    }

    // ===== Queries =====

    PlayerControllerCC Player
    {
        get
        {
            if (player == null) player = PlayerRegistry.Local;
            return player;
        }
    }

    /// <summary>Can the player let time pass now? <paramref name="reason"/>: French text for the panel.</summary>
    public bool CanSkip(out string reason)
    {
        reason = null;
        if (phase != Phase.Idle) { reason = "Le temps passe déjà."; return false; }
        if (GameClock.Instance == null) { reason = "Pas d'horloge dans cette scène."; return false; }

        PlayerControllerCC pc = Player;
        if (pc == null || !pc.gameObject.activeInHierarchy || !pc.enabled) { reason = "Impossible ici."; return false; }
        if (PlayerRespawn.IsProtectedFor(pc) || PlayerDeathFlow.IsRunning) { reason = "Pas maintenant."; return false; }

        PlayerSwimming swimming = pc.GetComponent<PlayerSwimming>();
        if (swimming != null && swimming.IsInWater) { reason = "Impossible dans l'eau."; return false; }

        string danger;
        if (FindDanger(pc.transform.position, pc.GetComponent<HuntTarget>(), out danger)) { reason = danger; return false; }
        return true;
    }

    /// <summary>
    /// A predator hunting the player, or any predator closer than <see cref="DangerRadius"/>.
    /// The reason names the animal and its rounded distance (« Un raptor rôde à 45 m. »).
    /// </summary>
    static bool FindDanger(Vector3 position, HuntTarget playerTarget, out string reason)
    {
        reason = null;
        var brains = CreatureBrain.Active;
        float bestSq = DangerRadius * DangerRadius;
        CreatureBrain closest = null;
        for (int i = 0; i < brains.Count; i++)
        {
            CreatureBrain b = brains[i];
            if (b == null || !b.isActiveAndEnabled) continue;
            CreatureLife life = b.Life;
            if (life != null && life.IsDead) continue;
            bool predator = b.IsThreat || (life != null && life.IsBound && life.Profile.IsPredator);
            if (!predator) continue;

            Vector3 d = b.transform.position - position;
            d.y = 0f;
            if (playerTarget != null && b.IsPursuing(playerTarget))
            {
                reason = "Impossible : " + CreatureSpecies.WithArticle(CreatureSpecies.Identify(b)) +
                         " vous traque, à " + Mathf.RoundToInt(d.magnitude) + " m.";
                return true;
            }
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; closest = b; }
        }
        if (closest == null) return false;
        reason = "Impossible : " + CreatureSpecies.WithArticle(CreatureSpecies.Identify(closest)) +
                 " rôde à " + Mathf.Max(1, Mathf.RoundToInt(Mathf.Sqrt(bestSq))) + " m.";
        return true;
    }

    public float SunriseHour { get { DayNightCycle c = Cycle; return c != null ? c.sunriseHour : 6f; } }
    public float SunsetHour { get { DayNightCycle c = Cycle; return c != null ? c.sunsetHour : 18f; } }

    DayNightCycle cycle;
    DayNightCycle Cycle
    {
        get
        {
            if (cycle == null) cycle = FindFirstObjectByType<DayNightCycle>();
            return cycle;
        }
    }

    /// <summary>Hours from now to the next <paramref name="targetHour"/> (0..24), at least a quarter of an hour.</summary>
    public float HoursUntil(float targetHour)
    {
        if (GameClock.Instance == null) return MinHours;
        float h = Mathf.Repeat(targetHour - GameClock.Instance.HourOfDay, 24f);
        if (h < 0.25f) h += 24f; // already there: the next one
        return h;
    }

    // ===== Skip =====

    /// <summary>Starts a skip of <paramref name="hours"/> (clamped). False if refused.</summary>
    public bool Begin(TimeSkipKind kind, float hours) => Begin(kind, hours, null, -1);

    /// <summary>
    /// Same, sleeping on berth <paramref name="berth"/> of <paramref name="tent"/> when one was chosen (E on it,
    /// BUG-20261217-224553); null / −1: the place is found as usual (<see cref="RestSpot.Evaluate(Vector3)"/>).
    /// </summary>
    public bool Begin(TimeSkipKind kind, float hours, PassersTent tent, int berth)
    {
        string reason;
        if (kind != TimeSkipKind.Debug && !CanSkip(out reason))
        {
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(reason);
            return false;
        }
        if (phase != Phase.Idle || GameClock.Instance == null) return false;
        hours = Mathf.Clamp(hours, 0.25f, MaxPresetHours);

        // Survival: where the player sleeps, and how long the body allows.
        PlayerControllerCC pc = Player;
        currentSpot = kind == TimeSkipKind.Sleep && pc != null ? RestSpot.Evaluate(pc.transform.position, pc.gameObject, tent, berth) : default(RestSpotInfo);
        stopReason = null;
        string refusal;
        float allowed = AllowedHours(kind, hours, currentSpot.quality, out refusal, out stopReason);
        if (allowed < 0.25f)
        {
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(refusal);
            return false;
        }
        hours = allowed;
        // Shared world (more than one player): the host asks everyone first (NetTimeSkip, mp_temps).
        if (NetTimeSkip.InSharedWorld) return NetTimeSkip.Request(kind, hours, tent, berth);

        CurrentSleepQuality = kind == TimeSkipKind.Sleep ? currentSpot.quality : SleepQuality.None;
        if (kind == TimeSkipKind.Sleep && pc != null) RestSpot.BeforeSleep(currentSpot, pc.transform);
        StartCoroutine(Run(kind, hours));
        return true;
    }

    /// <summary>
    /// The hours the body allows (a need would fall to 10 before): <paramref name="refusal"/> when
    /// it is already too late, <paramref name="stop"/> = « la soif vous réveille » when it shortens the skip.
    /// </summary>
    public float AllowedHours(TimeSkipKind kind, float hours, SleepQuality quality, out string refusal, out string stop)
    {
        refusal = null;
        stop = null;
        PlayerVitals v = PlayerRegistry.LocalVitals;
        if (v == null || kind == TimeSkipKind.Debug) return hours;
        NeedKind limiting;
        float safe = v.PredictSafeHours(hours, kind, quality, out limiting);
        if (safe >= hours) return hours;
        bool sleep = kind == TimeSkipKind.Sleep;
        switch (limiting)
        {
            case NeedKind.Satiety:
                refusal = "Vous avez trop faim pour " + (sleep ? "dormir" : "attendre") + ". Mangez d'abord.";
                stop = sleep ? "la faim vous réveille" : "la faim vous presse";
                break;
            case NeedKind.Hydration:
                refusal = "Vous avez trop soif pour " + (sleep ? "dormir" : "attendre") + ". Buvez d'abord.";
                stop = sleep ? "la soif vous réveille" : "la soif vous presse";
                break;
            default:
                refusal = "Vous êtes trop épuisé pour attendre : dormez.";
                stop = "vous tombez de sommeil";
                break;
        }
        return safe;
    }

    /// <summary>Debug: jump without lapse nor fade (console « skip N instant »).</summary>
    public void SkipInstant(float hours)
    {
        GameClock clock = GameClock.Instance;
        if (clock == null || phase != Phase.Idle || hours <= 0f) return;
        if (NetTimeSkip.InSharedWorld) { Debug.Log("[TimeSkip] Saut instantané ignoré : le temps est partagé en réseau."); return; }
        phase = Phase.Commit;
        float from = clock.TotalMinutes;
        clock.BeginSkip();
        clock.EndSkip(from + hours * 60f);
        TimeSkip skip = CatchUp(from, clock.TotalMinutes, TimeSkipKind.Debug);
        phase = Phase.Idle;
        if (Completed != null) Completed(skip);
    }

    /// <summary>Échap during the lapse: the skip ends at the hour reached.</summary>
    public void Cancel()
    {
        if (phase == Phase.Lapse && !remoteRun) cancelRequested = true; // a network client follows the host's lapse
    }

    IEnumerator Run(TimeSkipKind kind, float hours)
    {
        GameClock clock = GameClock.Instance;
        phase = Phase.Lapse;
        currentKind = kind;
        cancelRequested = false;
        lapseProgress = 0f;

        float from = clock.TotalMinutes;
        float to = from + hours * 60f;
        // Something wakes the sleeper before the end (a raid on his hamlet): the lapse stops there.
        float wakeAt = float.MaxValue;
        string wakeReason = null;
        bool woken = false;
        PlayerControllerCC sleeper = Player;
        if (kind != TimeSkipKind.Debug && TryFindWake(from, to, kind, sleeper, out float wake, out string why))
        {
            wakeAt = wake;
            wakeReason = why;
        }
        float duration = Mathf.Min(lapseMaxSeconds, lapseBaseSeconds + lapsePerHourSeconds * hours);
        float audioBefore = AudioListener.volume;
        NetLapseBegins(from, Mathf.Min(to, wakeAt), kind, duration);

        clock.BeginSkip();
        panel.ShowLapse(kind);
        AudioListener.volume = audioBefore * lapseAudioVolume;
        // The lapse overlay is a blocking UI panel (pause requested): keep real time for idle animations,
        // water and particles. Never above 1: movement is frozen by IsLapsing, not by speed.
        GamePause.SetTimeScaleOverride(this, 1f, "time skip");

        float t = 0f;
        while (t < duration && !cancelRequested)
        {
            t += Time.unscaledDeltaTime;
            lapseProgress = Mathf.Clamp01(t / duration);
            float k = lapseProgress * lapseProgress * (3f - 2f * lapseProgress); // ease in-out
            float visual = Mathf.Lerp(from, to, k);
            if (visual >= wakeAt)
            {
                clock.SetVisualMinutes(wakeAt);
                woken = true;
                break;
            }
            clock.SetVisualMinutes(visual);
            yield return null;
        }
        if (!woken && !cancelRequested && wakeAt <= to) woken = true;   // the last frames went past it
        float reached = woken ? wakeAt : cancelRequested ? clock.TotalMinutes : to;

        // ---- Jump, hidden by a short fade
        phase = Phase.Commit;
        SetPlayerControls(false);
        if (ScreenFader.Instance != null) yield return ScreenFader.Instance.FadeOut(fadeSeconds);

        clock.EndSkip(reached);
        TimeSkip skip = CatchUp(from, reached, kind);
        NetLapseEnds(skip, woken, wakeReason);

        panel.HideLapse();
        GamePause.ClearTimeScaleOverride(this);
        AudioListener.volume = audioBefore;
        if (woken) WakeJolt();
        if (ScreenFader.Instance != null) yield return ScreenFader.Instance.FadeIn(woken ? fadeSeconds * 0.35f : fadeSeconds);
        SetPlayerControls(true);

        phase = Phase.Idle;
        CurrentSleepQuality = SleepQuality.None;
        if (kind == TimeSkipKind.Sleep) RestSpot.AfterSleep(currentSpot, skip.Hours, Player != null ? Player.transform : null);
        if (woken) WakeToast(skip, wakeReason);
        else Toast(skip, cancelRequested, cancelRequested ? null : stopReason);
        if (Completed != null) Completed(skip);
    }

    /// <summary>Woken with a start: a jolt of the camera and a gasp (<c>Resources/Sounds/Player/WakeGasp*</c>, optional).</summary>
    void WakeJolt()
    {
        PlayerControllerCC pc = Player;
        if (pc == null) return;
        CameraShake.Impulse(pc.transform.position, 0.6f, 5f);
        AudioClip[] clips = Resources.LoadAll<AudioClip>("Sounds/Player");
        var gasps = new System.Collections.Generic.List<AudioClip>();
        foreach (AudioClip c in clips) if (c != null && c.name.StartsWith("WakeGasp")) gasps.Add(c);
        if (gasps.Count > 0) WeaponFx.Play(gasps[UnityEngine.Random.Range(0, gasps.Count)], pc.transform.position + Vector3.up * 1.6f, 0.9f, 8f);
    }

    /// <summary>« Réveillé en sursaut après 3 h 10 (02:29) : des bêtes rôdent autour de X ! » (or the wait cut short).</summary>
    static void WakeToast(TimeSkip skip, string reason)
    {
        if (NotificationManager.Instance == null || GameClock.Instance == null) return;
        string head = skip.Kind == TimeSkipKind.Sleep ? "Réveillé en sursaut après " : "Attente interrompue après ";
        string message = head + TimeSkipPanel.FormatDuration(skip.Hours) + " (" + GameClock.Instance.FormatNow() + ") : "
                         + (string.IsNullOrEmpty(reason) ? "du bruit dehors !" : reason);
        NotificationManager.Instance.ShowNotification(message, NotificationType.Warning, 7f);
    }

    /// <summary>Daylight first (NPCs read the night from it), then the listeners, then the lights.</summary>
    TimeSkip CatchUp(float from, float to, TimeSkipKind kind)
    {
        var skip = new TimeSkip(from, to, kind);
        WorldDaylight.Refresh();
        if (skip.Minutes >= 1f) TimeSkipBus.Publish(skip);
        SnapLights();
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log("[TimeSkip] " + kind + " " + skip.Hours.ToString("F2") + " h -> " +
                      (GameClock.Instance != null ? GameClock.Instance.FormatNow() : "?") +
                      " (" + TimeSkipBus.Count + " systemes rattrapes)");
        return skip;
    }

    /// <summary>Fires and lamps take their new level at once (no 3-4 s fade after the jump).</summary>
    static void SnapLights()
    {
        foreach (Campfire c in FindObjectsByType<Campfire>(FindObjectsSortMode.None)) c.SnapNow();
        foreach (NightLight l in FindObjectsByType<NightLight>(FindObjectsSortMode.None)) l.SnapNow();
    }

    void SetPlayerControls(bool enable)
    {
        PlayerControllerCC pc = Player;
        if (pc != null) pc.EnableControls(enable);
    }

    static void Toast(TimeSkip skip, bool interrupted, string stopReason)
    {
        if (NotificationManager.Instance == null || GameClock.Instance == null) return;
        string verb = skip.Kind == TimeSkipKind.Sleep ? "dormi" : "attendu";
        string tail = interrupted ? " (interrompu)" : stopReason != null ? " (" + stopReason + ")" : "";
        string message = "Vous avez " + verb + " " + TimeSkipPanel.FormatDuration(skip.Hours) +
                         ". " + GameClock.Instance.FormatNow() + tail + ".";
        NotificationManager.Instance.ShowInfo(message);
    }
}
