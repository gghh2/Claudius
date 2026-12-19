using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Lot cle_hote: the distributed game has no OpenAI key. When a game starts on this machine as solo or host,
/// with the online engine and no key, a themed notice says so once per run, with a direct way to
/// Options › Intelligence artificielle (pause menu › Options) or « Continuer sans IA » (the NPCs then answer
/// with short fallback lines). Never on a network client: only the host calls the AI.
/// Auto-bootstrapped; registered in UnifiedUIManager as a runtime panel (Échap / B = continue).
/// </summary>
public class AIKeyWarning : MonoBehaviour
{
    public const string PanelName = "AIKeyWarning";
    const string GameSceneName = "Game";
    const string GameState = "GAME";            // UnifiedUIManager's « no panel » state
    const int PanelSortOrder = 5000;
    const float FirstDelay = 1.5f;              // let the scene settle (guided start, loading fade)
    const float GiveUpAfter = 120f;             // a panel stays up: do not pop over it later
    static readonly Vector2 CardSize = new Vector2(660f, 340f);

    static AIKeyWarning instance;
    static bool shownThisRun;

    GameObject canvasGo, panel;
    Coroutine waiting;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; shownThisRun = false; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("AIKeyWarning");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<AIKeyWarning>();
        SceneManager.sceneLoaded += instance.OnSceneLoaded;
        instance.OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (instance == this) instance = null;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (shownThisRun || scene.name != GameSceneName) return;
        if (waiting != null) StopCoroutine(waiting);
        waiting = StartCoroutine(WaitAndShow());
    }

    /// <summary>Solo or host, online engine, no key (none typed, and no developer key in the editor).</summary>
    static bool ShouldWarn() => !NetSession.IsClientOnly && AIService.MissingOpenAIKey;

    // What the card says: no OpenAI key, or (local engine) Ollama not answering / model missing.
    string titleText = "Pas de clé OpenAI";
    string bodyText = NoKeyBody;
    TextMeshProUGUI titleLabel, bodyLabel;

    const string NoKeyBody =
        "Les habitants parlent grâce à une IA en ligne (OpenAI), qui demande votre propre clé.\n" +
        "Sans clé, ils répondront par des phrases simples.\n\n" +
        "Ajoutez-la dans Options › Intelligence artificielle, ou choisissez le moteur local (Ollama).";

    IEnumerator WaitAndShow()
    {
        yield return new WaitForSecondsRealtime(FirstDelay);

        // Local engine: check once that Ollama answers and has the model (same test as Options › Tester).
        bool localProblem = false;
        if (!NetSession.IsClientOnly && AIService.IsLocalBackend)
        {
            AIConnectionTest.Outcome outcome = AIConnectionTest.Outcome.Ok;
            string message = null;
            yield return AIConnectionTest.TestOllama(AIService.OllamaBaseUrl, AIService.OllamaModel,
                (o, m) => { outcome = o; message = m; });
            if (outcome == AIConnectionTest.Outcome.Ok) { waiting = null; yield break; }
            localProblem = true;
            titleText = outcome == AIConnectionTest.Outcome.Invalid ? "Modèle d'IA locale absent" : "L'IA locale (Ollama) ne répond pas";
            bodyText = message + "\n\nSans IA, les habitants répondront par des phrases simples. Vous pouvez aussi passer sur " +
                       "l'IA en ligne (OpenAI, avec votre clé) dans Options › Intelligence artificielle.";
            Debug.LogWarning($"[IA] Moteur local indisponible : {message}");
        }

        float until = Time.realtimeSinceStartup + GiveUpAfter;
        while (Time.realtimeSinceStartup < until)
        {
            if (shownThisRun || (!localProblem && !ShouldWarn())) { waiting = null; yield break; }
            UnifiedUIManager ui = UnifiedUIManager.Instance;
            bool ready = ui != null && ui.CurrentPanelName == GameState && !GameLoadingManager.IsLoadingSave
                         && PlayerRegistry.Local != null;
            if (ready)
            {
                Show(ui);
                break;
            }
            yield return new WaitForSecondsRealtime(0.5f);
        }
        waiting = null;
    }

    void Show(UnifiedUIManager ui)
    {
        if (panel == null) Build();
        titleLabel.text = titleText;
        bodyLabel.text = bodyText;
        ui.RegisterRuntimePanel(PanelName, panel, PanelSortOrder);
        ui.NavigateTo(PanelName);
        if (ui.CurrentPanelName != PanelName) return;   // refused (modal up): retried at the next game start
        shownThisRun = true;
        Debug.Log($"[IA] Avertissement affiché : {titleText} (Options › Intelligence artificielle).");
    }

    void OpenOptions()
    {
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui == null) { if (panel != null) panel.SetActive(false); return; }
        // Pause menu then its Options page, without resuming the game in between; « Retour » leads back to the pause menu.
        bool switched = ui.SwitchTopLevelPanel(() =>
        {
            ui.NavigateTo(UnifiedUIPanelNames.PauseMenu);
            ui.NavigateTo(UnifiedUIPanelNames.Settings);
        });
        if (!switched) Continue();
    }

    void Continue()
    {
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.CurrentPanelName == PanelName) ui.NavigateBack();
        else if (panel != null) panel.SetActive(false);
    }

    // ---------- UI ----------

    void Build()
    {
        UITheme theme = UITheme.Current;
        canvasGo = new GameObject("AIKeyWarningCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = PanelSortOrder;
        theme.StyleScaler(canvasGo.AddComponent<CanvasScaler>());
        canvasGo.AddComponent<GraphicRaycaster>();
        canvasGo.AddComponent<DedicatedCanvas>();

        // Panel = full-screen dimmer with its own sub-Canvas (UnifiedUIManager convention).
        panel = new GameObject("AIKeyWarningPanel", typeof(RectTransform));
        panel.transform.SetParent(canvasGo.transform, false);
        UIThemeApplier.Stretch((RectTransform)panel.transform);
        var sub = panel.AddComponent<Canvas>();
        sub.overrideSorting = true;
        sub.sortingOrder = PanelSortOrder;
        panel.AddComponent<GraphicRaycaster>();
        panel.AddComponent<Image>().color = theme.dimmerColor;

        var card = new GameObject("Card", typeof(RectTransform), typeof(Image));
        card.transform.SetParent(panel.transform, false);
        var cardRT = (RectTransform)card.transform;
        UIThemeApplier.Place(cardRT, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, CardSize);
        UIThemeApplier.Panel(card.GetComponent<Image>(), UIAccent.Warning, alpha: 1f);

        TextMeshProUGUI title = theme.CreateText(cardRT, "Title", UITextRole.Heading);
        title.fontStyle = FontStyles.Bold;
        title.text = titleText;
        titleLabel = title;
        UIThemeApplier.Place(title.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f),
            new Vector2(0f, -22f), new Vector2(-56f, 30f));

        TextMeshProUGUI body = theme.CreateText(cardRT, "Message", UITextRole.Body);
        body.textWrappingMode = TextWrappingModes.Normal;
        body.alignment = TextAlignmentOptions.TopLeft;
        body.text = bodyText;
        bodyLabel = body;
        UIThemeApplier.Place(body.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f),
            new Vector2(0f, -64f), new Vector2(-56f, 190f));

        Button cont = theme.CreateButton(cardRT, "Continuer sans IA", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)cont.transform, Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(28f, 22f), new Vector2(220f, 44f));
        cont.onClick.AddListener(Continue);

        Button options = theme.CreateButton(cardRT, "Ouvrir les Options", UIButtonKind.Primary);
        UIThemeApplier.Place((RectTransform)options.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-28f, 22f), new Vector2(240f, 44f));
        options.onClick.AddListener(OpenOptions);

        panel.SetActive(false);
    }
}
