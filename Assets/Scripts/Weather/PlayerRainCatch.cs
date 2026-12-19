using UnityEngine;

/// <summary>
/// Filling the flask under the rain, by hand (user decision 2026-12-16: an action, no longer automatic). Lives on the
/// player's GameObject (character state, ADR 0003: no singleton), added by <see cref="PlayerWeatherExposure"/>.
///   - with the flask (not full), under a rain of <see cref="MinRain"/> mm/h or more where the player stands (no roof;
///     the canopy holds part of it back, <see cref="PlayerWeatherExposure.Local"/>): « Recueillir la pluie dans la
///     gourde (maintenir E) »;
///   - holding E: a large leaf held out as a funnel (<see cref="FunnelArea"/> m²) pours into the flask; one charge
///     (<see cref="ChargeLitres"/> L) takes 15 / (mm/h) game minutes: 5 min at 3 mm/h, 1.5 min in a downpour of 10.
///     The water gathered stays while the rain lasts (release E, take it again); it is lost when the rain stops.
/// E belongs to everything else first: an NPC, an aimed object, the hunt, the woodcutting, fishing, drinking at the
/// water (the flask fills there too), a dig site. Nothing saved (a few seconds of rain at most).
/// </summary>
[DisallowMultipleComponent]
public class PlayerRainCatch : MonoBehaviour
{
    /// <summary>Weakest rain (mm/h, at the player) that fills the flask.</summary>
    public const float MinRain = 3f;
    /// <summary>Leaf held out as a funnel (m²): 1 m² × 1 mm = 1 L.</summary>
    const float FunnelArea = 1f;
    /// <summary>Water of one flask charge (L).</summary>
    const float ChargeLitres = 0.25f;
    const float GestureSeconds = 1.6f;

    PlayerVitals vitals;
    PlayerWeatherExposure exposure;
    PlayerWeaponAnimator anim;
    WaterDrinkInteraction drinking;
    PlayerLumber lumber;
    float litres;
    float lastMinute = -1f;
    float nextGesture;
    string shownPrompt;
    Transform promptAnchor;   // own caller: the drinking prompt is the player's transform

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
        exposure = GetComponent<PlayerWeatherExposure>();
        promptAnchor = new GameObject("RainCatchPrompt").transform;
        promptAnchor.SetParent(transform, false);
    }

    void OnDisable() { SetPrompt(null); lastMinute = -1f; }

    void Update()
    {
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        if (drinking == null) drinking = GetComponent<WaterDrinkInteraction>();
        if (lumber == null) lumber = GetComponent<PlayerLumber>();

        float rain = exposure != null && WeatherSystem.HasWeather ? exposure.Local.precip : 0f;
        if (rain < MinRain) litres = 0f;   // the rain stopped: what was in the leaf is spilt
        if (!CanOffer(rain)) { SetPrompt(null); lastMinute = -1f; return; }

        int charges = vitals.FlaskCharges;
        string count = $"gourde {charges}/{PlayerVitals.FlaskMaxCharges}";
        if (!GameInput.Held(GameAction.Interact, WaterDrinkInteraction.DrinkKey))
        {
            lastMinute = -1f;
            SetPrompt($"Recueillir la pluie dans la gourde (maintenir {GameInput.Label(GameAction.Interact, "E")}) : {count}");
            return;
        }

        // Holding E: the rain pours in, in game time (nothing while the clock stands still).
        GameClock clock = GameClock.Instance;
        float minutes = 0f;
        if (clock != null && !clock.IsSkipping)
        {
            float now = clock.TotalMinutes;
            if (lastMinute >= 0f) minutes = Mathf.Max(0f, now - lastMinute);
            lastMinute = now;
        }
        litres += rain * FunnelArea / 60f * minutes;
        if (Time.time >= nextGesture && anim != null)
        {
            nextGesture = Time.time + GestureSeconds;
            anim.PlayAction("Interact", GestureSeconds);
        }
        if (litres >= ChargeLitres)
        {
            litres -= ChargeLitres;
            vitals.SetFlaskCharges(charges + 1);
            charges = vitals.FlaskCharges;
            count = $"gourde {charges}/{PlayerVitals.FlaskMaxCharges}";
            Toast(charges >= PlayerVitals.FlaskMaxCharges ? "Gourde pleine d'eau de pluie." : $"Eau de pluie recueillie : {count}.");
            if (charges >= PlayerVitals.FlaskMaxCharges) { litres = 0f; SetPrompt(null); return; }
        }
        SetPrompt($"Vous recueillez la pluie sur une large feuille... {Mathf.RoundToInt(Mathf.Clamp01(litres / ChargeLitres) * 100f)} % ({count})");
    }

    /// <summary>The flask can take rain here and now, and E is free.</summary>
    bool CanOffer(float rain)
    {
        if (vitals == null || vitals.IsDead || rain < MinRain) return false;
        if (!vitals.HasFlask || vitals.FlaskCharges >= PlayerVitals.FlaskMaxCharges) return false;
        if (UnifiedUIManager.HudShouldHide(false) || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy) return false;
        // E belongs to the rest first.
        if (NPCInteractionFocus.Any || InteractionAim.HasTarget || PlayerIdentity.HuntOf(this)?.HasOffer == true || QuestObject.PlayerAtDigSite) return false;
        if (PlayerFishingAction.Offered || PlayerFishingAction.Active) return false;
        if (lumber != null && lumber.Busy) return false;
        if (drinking != null && drinking.Offering) return false;   // at the water: the flask fills there
        return true;
    }

    void SetPrompt(string text)
    {
        if (text == shownPrompt) return;
        shownPrompt = text;
        if (promptAnchor == null) return;
        if (text == null) InteractionPrompt.HideIfCaller(promptAnchor);
        else InteractionPrompt.Show(text, promptAnchor);
    }

    static void Toast(string msg)
    {
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo(msg);
    }
}
