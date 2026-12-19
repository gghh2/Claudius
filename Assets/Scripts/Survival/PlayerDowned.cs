using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// « À terre » (multiplayer, ETUDE_MULTIJOUEUR §7.4, lot mp_mort): in a session of several players, 0 HP does not open
/// the death screen (<see cref="PlayerDeathFlow"/>). The player lies down (the death pose of <see cref="PlayerBodyStates"/>,
/// the vitals stay « dead »: no damage, no needs), the controls are cut but the camera turns, and a HUD line counts down
/// <see cref="DownSeconds"/>. The others see it on the avatar (<see cref="NetPlayerDowned"/>) and one of them may hold E
/// next to the body (<see cref="PlayerReviveAction"/>): the host checks the request and sends it here, the player gets
/// up with <see cref="ReviveHealth"/> HP, needs and bag kept.
/// At the end of the count, when the player gives up (hold Entrée) or when nobody is left standing: back at the rest
/// point (else the spawn point) with 50 HP, the food in a <see cref="DeathBag"/> where the body lay, as in solo, but
/// without the six hours (the world's time is shared).
/// Solo and a session with one player never come here: the death flow is unchanged.
/// On the player's GameObject (rules « prêt pour le multi »: no player state in a singleton), added on the first fall.
/// </summary>
public class PlayerDowned : MonoBehaviour
{
    public const float DownSeconds = 60f;
    public const float ReviveHealth = 30f;
    public const KeyCode GiveUpKey = KeyCode.Return;
    public const float GiveUpHoldSeconds = 1.5f;
    /// <summary>Everyone down for this long (the state has crossed the network): nobody can lift anyone.</summary>
    const float AllDownConfirmSeconds = 1.5f;
    const float FadeOutSeconds = 1.2f;
    const float FadeInSeconds = 1f;
    const float GraceSeconds = 3f;
    const int SortingOrder = 31990;   // under the ScreenFader (32000): the black covers it at the end

    PlayerVitals vitals;
    PlayerControllerCC controller;
    DamageCause cause;
    bool down, ending;
    float endsAt, giveUpHeld, allDownSince = -1f;

    GameObject hudRoot;
    TextMeshProUGUI hudTitle, hudHint;
    int shownSeconds = -1;
    float shownGiveUp = -1f;

    /// <summary>On the ground, waiting for a teammate (or the end of the count).</summary>
    public bool IsDown => down;

    /// <summary>Seconds before the return to the rest point.</summary>
    public float SecondsLeft => down ? Mathf.Max(0f, endsAt - Time.unscaledTime) : 0f;

    /// <summary>The down state of the player <paramref name="who"/> belongs to, or null (never fell).</summary>
    public static PlayerDowned Of(Component who)
    {
        PlayerIdentity id = PlayerIdentity.Of(who);
        return id != null ? id.GetComponent<PlayerDowned>() : null;
    }

    /// <summary>The down state of this machine's player, or null.</summary>
    public static PlayerDowned Local
    {
        get
        {
            PlayerControllerCC pc = PlayerRegistry.Local;
            return pc != null ? pc.GetComponent<PlayerDowned>() : null;
        }
    }

    /// <summary>This machine's player is down.</summary>
    public static bool LocalIsDown
    {
        get { PlayerDowned d = Local; return d != null && d.down; }
    }

    /// <summary>
    /// 0 HP goes « down » instead of the death screen: a network session with another player, in the game scene,
    /// for this machine's player. False in solo (nothing changes there).
    /// </summary>
    public static bool ShouldGoDown(PlayerVitals vitals)
    {
        return vitals != null && NetSession.IsActive && NetSession.PlayerCount > 1 && SceneNames.IsGameActive
               && PlayerRegistry.IsLocal(vitals);
    }

    public static void Begin(PlayerVitals vitals, DamageCause cause)
    {
        if (vitals == null) return;
        PlayerDowned d = vitals.GetComponent<PlayerDowned>();
        if (d == null) d = vitals.gameObject.AddComponent<PlayerDowned>();
        d.GoDown(vitals, cause);
    }

    /// <summary>A save was loaded (the vitals are reset): no longer down, no return, controls back.</summary>
    public static void AbortLocal()
    {
        PlayerDowned d = Local;
        if (d == null || !d.down) return;
        d.StopAllCoroutines();
        d.down = false;
        d.ending = false;
        d.ShowHud(false);
        if (d.controller != null) d.controller.EnableControls(true);
        if (ScreenFader.Instance != null) ScreenFader.Instance.FadeIn(FadeInSeconds);
    }

    // ===== Going down =====

    void GoDown(PlayerVitals v, DamageCause c)
    {
        if (down) return;
        vitals = v;
        controller = GetComponent<PlayerControllerCC>();
        cause = c;
        down = true;
        ending = false;
        endsAt = Time.unscaledTime + DownSeconds;
        giveUpHeld = 0f;
        allDownSince = -1f;
        if (controller != null) controller.EnableControls(false);
        ShowHud(true);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log("[Vitals][NET] À terre : " + c);
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowWarning("À terre : " + PlayerDeathFlow.CauseLabel(c).ToLowerInvariant() + ".");
    }

    void Update()
    {
        if (!down || ending) return;
        // Revived by something else (a save load, the console): nothing more to do.
        if (vitals != null && !vitals.IsDead) { down = false; ShowHud(false); return; }
        // A closed panel hands the controls back: not while down.
        if (controller != null && controller.ControlsEnabled) controller.EnableControls(false);

        bool typing = UIInputUtils.IsTypingInInputField();
        if (!typing && GameInput.Held(GameAction.Submit, GiveUpKey)) giveUpHeld += Time.unscaledDeltaTime;
        else giveUpHeld = 0f;

        if (NetPlayerDowned.AnyOtherStanding()) allDownSince = -1f;
        else if (allDownSince < 0f) allDownSince = Time.unscaledTime;

        if (giveUpHeld >= GiveUpHoldSeconds) { StartCoroutine(BackToRestPoint(EndReason.GaveUp)); return; }
        if (SecondsLeft <= 0f) { StartCoroutine(BackToRestPoint(EndReason.TimeUp)); return; }
        if (allDownSince >= 0f && Time.unscaledTime - allDownSince >= AllDownConfirmSeconds)
        {
            StartCoroutine(BackToRestPoint(EndReason.NobodyStanding));
            return;
        }
        RefreshHud();
    }

    // ===== Lifted by a teammate =====

    /// <summary>
    /// The host accepted « Relever » from <paramref name="rescuerName"/> (<see cref="NetPlayerDowned"/>): back up with
    /// <see cref="ReviveHealth"/> HP, nothing lost. False when no longer down (time up, gave up).
    /// </summary>
    public bool ReviveBy(string rescuerName)
    {
        if (!down || ending) return false;
        down = false;
        giveUpHeld = 0f;
        ShowHud(false);
        if (vitals != null) vitals.ReviveDowned(ReviveHealth);
        PlayerRespawn.Protect(this, GraceSeconds);
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (controller != null && (ui == null || !ui.IsShowingPanel)) controller.EnableControls(true);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log("[Vitals][NET] Relevé par " + rescuerName);
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess((string.IsNullOrEmpty(rescuerName) ? "Un compagnon" : rescuerName) + " vous a relevé.");
        return true;
    }

    // ===== Back to the rest point =====

    enum EndReason { TimeUp, GaveUp, NobodyStanding }

    IEnumerator BackToRestPoint(EndReason reason)
    {
        ending = true;
        ShowHud(false);
        DeathBag bag = DeathBag.DropFromInventory(transform.position);
        if (ScreenFader.Instance != null) yield return ScreenFader.Instance.FadeOut(FadeOutSeconds);

        if (vitals != null && vitals.HasRestPoint)
            PlayerRespawn.TeleportTo(gameObject, vitals.RestPoint, Quaternion.Euler(0f, vitals.RestYaw, 0f));
        else
            PlayerRespawn.TeleportToSpawn(gameObject);
        // No time skip here: in a session the world's time is shared (§7.4).
        if (vitals != null) vitals.Revive();
        PlayerRespawn.Protect(this, GraceSeconds);
        down = false;
        ending = false;
        yield return new WaitForSecondsRealtime(0.3f);

        if (ScreenFader.Instance != null) yield return ScreenFader.Instance.FadeIn(FadeInSeconds);
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (controller != null && !down && (ui == null || !ui.IsShowingPanel)) controller.EnableControls(true);

        if (NotificationManager.Instance != null)
        {
            string why = reason == EndReason.NobodyStanding ? "Personne n'a pu vous relever. "
                       : reason == EndReason.TimeUp ? "Personne n'est venu vous relever. " : "";
            string where = vitals != null && vitals.HasRestPoint ? "à votre dernier lieu de repos." : "au point de départ.";
            NotificationManager.Instance.ShowInfo(why + "Vous reprenez vos esprits " + where);
            if (bag != null)
                NotificationManager.Instance.ShowWarning("Vos provisions sont restées dans un sac, à " +
                    Mathf.RoundToInt(DeathBag.DistanceFrom(transform.position)) + " m d'ici.");
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log("[Vitals][NET] Retour au lieu de repos (" + reason + ")");
    }

    // ===== HUD =====

    void ShowHud(bool show)
    {
        if (show && hudRoot == null) BuildHud();
        if (hudRoot != null) hudRoot.SetActive(show);
        shownSeconds = -1;
        shownGiveUp = -1f;
        if (show) RefreshHud();
    }

    void RefreshHud()
    {
        if (hudRoot == null) return;
        int seconds = Mathf.CeilToInt(SecondsLeft);
        if (seconds != shownSeconds)
        {
            shownSeconds = seconds;
            hudTitle.text = "À terre — un compagnon peut vous relever — " + seconds + " s";
        }
        float giveUp = giveUpHeld > 0f ? Mathf.Round(100f * Mathf.Clamp01(giveUpHeld / GiveUpHoldSeconds)) : 0f;
        if (giveUp != shownGiveUp)
        {
            shownGiveUp = giveUp;
            string key = GameInput.Label(GameAction.Submit, "Entrée");
            hudHint.text = giveUp > 0f
                ? "Abandon... " + giveUp + " %"
                : "Maintenir " + key + " : abandonner (retour au lieu de repos)";
        }
    }

    void BuildHud()
    {
        UITheme theme = UITheme.Current;
        hudRoot = new GameObject("PlayerDownedHud");
        Canvas canvas = hudRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(hudRoot.AddComponent<CanvasScaler>());
        hudRoot.AddComponent<DedicatedCanvas>();

        var cardGo = new GameObject("Card", typeof(RectTransform));
        cardGo.transform.SetParent(hudRoot.transform, false);
        Image card = cardGo.AddComponent<Image>();
        card.raycastTarget = false;
        var bottom = new Vector2(0.5f, 0f);
        UIThemeApplier.Place(card.rectTransform, bottom, bottom, bottom, new Vector2(0f, 150f), new Vector2(720f, 96f));
        theme.StylePanel(card, UIAccent.Error);

        hudTitle = theme.CreateText(card.transform, "Title", UITextRole.Heading);
        hudTitle.alignment = TextAlignmentOptions.Center;
        hudTitle.color = theme.accentError;
        UIThemeApplier.Place(hudTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -12f), new Vector2(-24f, 38f));

        hudHint = theme.CreateText(card.transform, "Hint", UITextRole.Muted);
        hudHint.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Place(hudHint.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -54f), new Vector2(-24f, 30f));
    }

    void OnDisable()
    {
        if (hudRoot != null) hudRoot.SetActive(false);
    }

    void OnDestroy()
    {
        if (hudRoot != null) Destroy(hudRoot);
    }
}
