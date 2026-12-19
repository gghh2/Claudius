using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Horloge du temps in-game. Avance à <see cref="MinutesPerRealSecond"/> minutes de jeu par
/// seconde réelle : <see cref="dayMinutesPerRealSecond"/> du lever au coucher (0,2 : le jour de
/// 12 h dure 1 h réelle), <see cref="nightMinutesPerRealSecond"/> la nuit (0,6 : 20 min réelles),
/// avec un fondu de <see cref="speedBlendMinutes"/> centré sur l'aube et le crépuscule (pas
/// d'à-coup du soleil). Les besoins du joueur ne suivent pas cette vitesse : ils prennent
/// <see cref="NeedsDeltaMinutes"/> (temps réel x <see cref="NeedsMinutesPerRealSecond"/>).
/// HUD auto-généré si aucune cible TMP n'est câblée. Save/load via
/// <see cref="GameClockSaveData"/>.
/// </summary>
public class GameClock : MonoBehaviour
{
    public static GameClock Instance { get; private set; }

    // L'ancien champ sérialisé « minutesPerRealSecond » (0,5 dans Game.unity) n'existe plus :
    // Unity ignore la clé restée dans la scène, les deux vitesses ci-dessous prennent leur défaut.
    [Header("Vitesse (jour 1 h réelle, nuit 20 min)")]
    [Tooltip("Minutes de jeu par seconde réelle de jour (lever -> coucher). 0,2 : 12 h de jour = 60 min réelles.")]
    public float dayMinutesPerRealSecond = 0.2f;
    [Tooltip("Minutes de jeu par seconde réelle de nuit. 0,6 : 12 h de nuit = 20 min réelles.")]
    public float nightMinutesPerRealSecond = 0.6f;
    [Tooltip("Durée (minutes de jeu) du fondu de vitesse, centré sur le lever et sur le coucher.")]
    public float speedBlendMinutes = 30f;

    /// <summary>
    /// Rythme fixe des besoins du joueur (faim, soif, fatigue) en direct : celui de l'ancienne horloge
    /// (0,5 min/s), quelle que soit l'heure. Les sauts de temps et le sommeil comptent, eux, les heures de jeu.
    /// </summary>
    public const float NeedsMinutesPerRealSecond = 0.5f;

    float forcedSpeed = -1f;
    DayNightCycle cycle;
    float nextCycleSearch;

    /// <summary>Vitesse courante (minutes de jeu par seconde réelle) : celle de l'heure, ou la vitesse forcée (console « setspeed »).</summary>
    public float MinutesPerRealSecond => SpeedForced ? forcedSpeed : SpeedAtHour(HourOfDay);

    /// <summary>Une vitesse forcée (tests) remplace le cycle jour/nuit jusqu'à <see cref="ClearForcedSpeed"/>. Non sauvée.</summary>
    public bool SpeedForced => forcedSpeed >= 0f;
    public void ForceSpeed(float minutesPerRealSecond) => forcedSpeed = Mathf.Max(0f, minutesPerRealSecond);
    public void ClearForcedSpeed() => forcedSpeed = -1f;

    /// <summary>Vitesse du cycle à l'heure <paramref name="hour"/> (0..24), hors vitesse forcée.</summary>
    public float SpeedAtHour(float hour)
    {
        float rise = SunriseHour, set = SunsetHour;
        float half = Mathf.Max(0.01f, speedBlendMinutes / 120f);   // demi-fondu, en heures
        float day = 0f;
        for (int k = -1; k <= 1; k++)
        {
            float h = hour + 24f * k;
            float up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(rise - half, rise + half, h));
            float down = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(set + half, set - half, h));
            day = Mathf.Max(day, Mathf.Min(up, down));
        }
        return Mathf.Lerp(Mathf.Max(0f, nightMinutesPerRealSecond), Mathf.Max(0f, dayMinutesPerRealSecond), day);
    }

    /// <summary>
    /// Minutes de jeu qui s'écouleront pendant <paramref name="realSeconds"/> à partir de maintenant, en suivant
    /// les changements de vitesse (ex. un trajet qui finit après le coucher). Estimation, pas de pause comptée.
    /// </summary>
    public float GameMinutesOver(float realSeconds)
    {
        if (realSeconds <= 0f) return 0f;
        if (SpeedForced) return realSeconds * forcedSpeed;
        const float Step = 10f;   // s réelles : <= 6 min de jeu par pas, le fondu dure 30 min
        float minutes = 0f, left = realSeconds;
        for (int i = 0; left > 0f && i < 1000; i++)
        {
            float dt = Mathf.Min(left, Step);
            float rateNow = SpeedAtHour(Mathf.Repeat(HourOfDay + minutes / 60f, 24f));
            float rateMid = SpeedAtHour(Mathf.Repeat(HourOfDay + (minutes + 0.5f * dt * rateNow) / 60f, 24f));   // pas du milieu
            minutes += dt * rateMid;
            left -= dt;
        }
        if (left > 0f) minutes += left * nightMinutesPerRealSecond;
        return minutes;
    }

    /// <summary>Durée réelle (minutes) d'un jour de jeu entier au cycle courant (console, réglages).</summary>
    public float RealMinutesPerGameDay()
    {
        float seconds = 0f;
        for (int m = 0; m < 1440; m++)
            seconds += 1f / Mathf.Max(0.001f, SpeedAtHour((m + 0.5f) / 60f));
        return seconds / 60f;
    }

    public float SunriseHour { get { DayNightCycle c = Cycle; return c != null ? c.sunriseHour : 6f; } }
    public float SunsetHour { get { DayNightCycle c = Cycle; return c != null ? c.sunsetHour : 18f; } }

    DayNightCycle Cycle
    {
        get
        {
            if (cycle == null && Time.unscaledTime >= nextCycleSearch)
            {
                nextCycleSearch = Time.unscaledTime + 2f;   // pas de recherche à chaque image (menu principal)
                cycle = FindFirstObjectByType<DayNightCycle>();
            }
            return cycle;
        }
    }

    [Tooltip("Heure de démarrage (h, min) si pas de save.")]
    public int startHour = 8;
    public int startMinute = 0;

    [Header("HUD")]
    [Tooltip("Optionnel : si null, un HUD est généré automatiquement en haut-droite.")]
    public TextMeshProUGUI hudText;

    // Format d'affichage de l'heure — choix du joueur, persistant entre sessions.
    public enum TimeFormat { Hours24, Hours12 }
    const string PREF_KEY = "GameClock.TimeFormat";

    public static TimeFormat CurrentFormat
    {
        get => (TimeFormat)PlayerPrefs.GetInt(PREF_KEY, (int)TimeFormat.Hours24);
        set
        {
            PlayerPrefs.SetInt(PREF_KEY, (int)value);
            PlayerPrefs.Save();
            if (Instance != null) Instance.UpdateHud();
        }
    }

    public static bool Use12HourFormat => CurrentFormat == TimeFormat.Hours12;

    [Tooltip("Si vrai, l'horloge est en pause (utilisé par le menu Pause).")]
    public bool isPaused = false;
    public void Pause() => isPaused = true;
    public void Resume() => isPaused = false;

    // Minutes totales écoulées depuis le démarrage (Jour 1 00:00).
    [SerializeField] private float totalMinutes;
    public float TotalMinutes => totalMinutes;
    public int Day => 1 + Mathf.FloorToInt(totalMinutes / (24 * 60));
    public int Hour => Mathf.FloorToInt((totalMinutes % (24 * 60)) / 60);
    public int Minute => Mathf.FloorToInt(totalMinutes % 60);
    /// <summary>Continuous hour of the day (0..24) including the minute fraction: use it for anything animated (sun, moon, light) so it moves every frame instead of stepping each game minute.</summary>
    public float HourOfDay => (totalMinutes % (24 * 60)) / 60f;

    public event Action<int /*Day*/, int /*Hour*/, int /*Minute*/> OnMinuteChanged;

    // ── Time skip (TimeSkipDirector, SPEC_survie §1.1) ──
    /// <summary>
    /// A time-lapse is running: the hour shown moves (sky, sun) but no simulation must
    /// integrate it; the skipped time is handed in one block to the ITimeSkipListeners.
    /// </summary>
    public bool IsSkipping { get; private set; }

    /// <summary>Game minutes elapsed this frame for the simulations (0 while paused or skipping).</summary>
    public float SimulationDeltaMinutes { get; private set; }

    /// <summary>
    /// Player needs minutes elapsed this frame: real time x <see cref="NeedsMinutesPerRealSecond"/>, whatever the hour
    /// (day 0.2, night 0.6 min/s). 0 whenever <see cref="SimulationDeltaMinutes"/> is 0 (paused, skipping, setspeed 0).
    /// A time skip still hands its game hours to <see cref="ITimeSkipListener"/>: 8 h asleep cost 8 h of needs.
    /// </summary>
    public float NeedsDeltaMinutes { get; private set; }

    /// <summary>Starts a time-lapse: the clock stops advancing by itself.</summary>
    public void BeginSkip()
    {
        IsSkipping = true;
        SimulationDeltaMinutes = 0f;
        NeedsDeltaMinutes = 0f;
    }

    /// <summary>Hour shown during the lapse (never backwards).</summary>
    public void SetVisualMinutes(float minutes)
    {
        if (!IsSkipping) return;
        totalMinutes = Mathf.Max(totalMinutes, minutes);
        if (Minute != lastMinute) { lastMinute = Minute; UpdateHud(); }
    }

    /// <summary>Jumps to <paramref name="minutes"/> and ends the lapse (the director then publishes the skip).</summary>
    public void EndSkip(float minutes)
    {
        totalMinutes = Mathf.Max(totalMinutes, minutes);
        IsSkipping = false;
        lastMinute = -1; // next Update: HUD + OnMinuteChanged once
        if (remoteDriven) { remoteMinutes = totalMinutes; remoteStamp = Time.unscaledTime; } // network client: the host jumped to the same hour
    }

    int lastMinute = -1;
    GameObject autoHudRoot;

    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            totalMinutes = startHour * 60 + startMinute;

            // Si on est dans une hiérarchie UI (Canvas ancêtre), on N'OSE PAS
            // détacher : les enfants UI (comme un TMP HUD qu'on porte) perdraient
            // leur Canvas et cesseraient de s'afficher. On reste donc en place
            // et on saute DontDestroyOnLoad — la clock vit le temps de la scène
            // Game (comme l'AdventureJournalUI).
            if (HasCanvasAncestor())
            {
                return;
            }

            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
        }
    }

    bool HasCanvasAncestor()
    {
        Transform t = transform.parent;
        while (t != null)
        {
            if (t.GetComponent<Canvas>() != null) return true;
            t = t.parent;
        }
        return false;
    }

    void Start()
    {
        if (hudText == null) BuildAutoHud();
        UpdateHud();
    }

    void Update()
    {
        // The clock HUD sits in a screen corner the bottom dialogue panel and the
        // full-screen panels cover: hidden while any of them is open.
        if (hudText != null) hudText.enabled = !UnifiedUIManager.HudShouldHide(keepDuringDialogue: false);

        SimulationDeltaMinutes = 0f;
        NeedsDeltaMinutes = 0f;
        if (IsSkipping) return; // driven by TimeSkipDirector.SetVisualMinutes
        if (remoteDriven) { RemoteStep(); return; } // network client: the host's clock (mp_temps)
        float speed = MinutesPerRealSecond;
        if (speed <= 0f) return;
        // ECHAP / menu Pause arrête volontairement le temps — jamais en multi (le monde est partagé).
        if (isPaused && !GamePause.WorldPauseBlocked) return;
        // unscaledDeltaTime : le temps in-game continue de défiler pendant les
        // dialogues (où Time.timeScale = 0). Le menu Pause appelle Pause()
        // explicitement pour figer la clock.
        SimulationDeltaMinutes = Time.unscaledDeltaTime * speed;
        NeedsDeltaMinutes = Time.unscaledDeltaTime * NeedsMinutesPerRealSecond;
        totalMinutes += SimulationDeltaMinutes;

        if (Minute != lastMinute)
        {
            lastMinute = Minute;
            UpdateHud();
            OnMinuteChanged?.Invoke(Day, Hour, Minute);
        }
    }

    // ── Network (mp_temps, ETUDE_MULTIJOUEUR §5 step 3): on a client the host's clock is the authority ──
    bool remoteDriven;
    float remoteMinutes, remoteSpeed, remoteStamp;
    /// <summary>Beyond this gap (game minutes) the client jumps to the host's hour instead of catching up smoothly.</summary>
    const float RemoteSnapMinutes = 20f;

    /// <summary>True on a network client: the clock follows the host (<see cref="ApplyRemoteState"/>) and no longer advances alone.</summary>
    public bool IsRemoteDriven => remoteDriven;

    /// <summary>
    /// Client: the host's clock was at <paramref name="minutes"/>, running at <paramref name="speed"/> game minutes per
    /// real second (0 = stopped). The local clock extrapolates from it and closes small gaps over about a second
    /// (no visible jump); a gap over <see cref="RemoteSnapMinutes"/> (arrival) is jumped at once. Ignored during a lapse.
    /// </summary>
    public void ApplyRemoteState(float minutes, float speed)
    {
        if (IsSkipping) return;
        bool first = !remoteDriven;
        remoteDriven = true;
        remoteMinutes = minutes;
        remoteSpeed = Mathf.Max(0f, speed);
        remoteStamp = Time.unscaledTime;
        if (first || Mathf.Abs(minutes - totalMinutes) > RemoteSnapMinutes)
        {
            totalMinutes = Mathf.Max(0f, minutes);
            lastMinute = -1;
        }
    }

    /// <summary>The session ended: the clock runs alone again (solo).</summary>
    public void ClearRemote() => remoteDriven = false;

    void RemoteStep()
    {
        float dt = Time.unscaledDeltaTime;
        float target = remoteMinutes + (Time.unscaledTime - remoteStamp) * remoteSpeed;
        float delta = dt * remoteSpeed;
        float error = target - (totalMinutes + delta);
        if (Mathf.Abs(error) > RemoteSnapMinutes) { totalMinutes = Mathf.Max(0f, target); delta = 0f; lastMinute = -1; }
        else delta = Mathf.Max(0f, delta + error * Mathf.Clamp01(dt));
        SimulationDeltaMinutes = delta;
        NeedsDeltaMinutes = remoteSpeed > 0f ? dt * NeedsMinutesPerRealSecond : 0f;
        totalMinutes += delta;

        if (Minute != lastMinute)
        {
            lastMinute = Minute;
            UpdateHud();
            OnMinuteChanged?.Invoke(Day, Hour, Minute);
        }
    }

    void UpdateHud()
    {
        if (hudText != null)
            hudText.text = $"Jour {Day} — {FormatHourMinute()}";
    }

    /// <summary>
    /// Formate l'heure courante selon le format choisi par le joueur (12h/24h).
    /// </summary>
    public string FormatHourMinute()
    {
        if (Use12HourFormat)
        {
            int h12 = Hour % 12;
            if (h12 == 0) h12 = 12;
            string suffix = Hour < 12 ? "AM" : "PM";
            return $"{h12}:{Minute:00} {suffix}";
        }
        return $"{Hour:00}:{Minute:00}";
    }

    void BuildAutoHud()
    {
        // Trouve un Canvas existant ; sinon en crée un dédié.
        // Shared HUD canvas only: never a widget's own canvas (credits HUD, shop...).
        Canvas canvas = DedicatedCanvas.FindSharedOverlayCanvas();
        if (canvas == null)
        {
            var cgo = new GameObject("GameClockCanvas");
            cgo.transform.SetParent(transform);
            canvas = cgo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            cgo.AddComponent<CanvasScaler>();
            cgo.AddComponent<GraphicRaycaster>();
        }

        autoHudRoot = new GameObject("GameClockHUD");
        autoHudRoot.transform.SetParent(canvas.transform, false);
        var rt = autoHudRoot.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-20f, -20f);
        rt.sizeDelta = new Vector2(220f, 40f);

        hudText = autoHudRoot.AddComponent<TextMeshProUGUI>();
        hudText.fontSize = 22;
        hudText.alignment = TextAlignmentOptions.MidlineRight;
        hudText.color = new Color(1f, 0.95f, 0.85f);
    }

    public string FormatNow()
    {
        return $"Jour {Day}, {FormatHourMinute()}";
    }

    /// <summary>Étiquette grossière du moment de la journée pour l'IA.</summary>
    public string TimeOfDayLabel()
    {
        if (Hour < 6)  return "nuit";
        if (Hour < 9)  return "aube";
        if (Hour < 12) return "matin";
        if (Hour < 14) return "midi";
        if (Hour < 18) return "après-midi";
        if (Hour < 21) return "soir";
        return "nuit";
    }

    public GameClockSaveData GetSaveData() => new GameClockSaveData { totalMinutes = totalMinutes };

    public void LoadSaveData(GameClockSaveData data)
    {
        if (data == null) return;
        totalMinutes = Mathf.Max(0f, data.totalMinutes);
        lastMinute = -1;
        UpdateHud();
    }
}

[System.Serializable]
public class GameClockSaveData
{
    public float totalMinutes;
}
