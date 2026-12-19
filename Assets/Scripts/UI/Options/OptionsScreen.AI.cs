using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Options › « Intelligence artificielle » (lot cle_hote): the game ships without any key.
/// - Moteur: En ligne (OpenAI) / Local (Ollama), same PlayerPrefs key as the editor menu
///   (<see cref="AIService.SetBackend"/>), applied at the next AI call;
/// - En ligne: the player's OpenAI key (<see cref="ApiKeyStore"/>, this machine only), shown masked
///   (last 4 characters), Enregistrer / Tester / Effacer, where to create one;
/// - Local: Ollama model and address, Enregistrer / Tester (is Ollama up, is the model pulled).
/// Joining someone else's game needs none of this: only the host calls the AI.
/// </summary>
public partial class OptionsScreen
{
    const string OpenAIKeysUrl = "https://platform.openai.com/api-keys";
    const string OllamaSiteUrl = "https://ollama.com";
    const float AIButtonWidth = 124f;
    const float EngineButtonWidth = 168f;
    const float HelpRowHeight = 64f;

    readonly List<GameObject> cloudRows = new List<GameObject>();
    readonly List<GameObject> localRows = new List<GameObject>();
    TMP_InputField keyField, modelField, urlField;
    TextMeshProUGUI aiStatus;
    Coroutine aiTest, modelList;
    RectTransform installedRow;
    readonly List<GameObject> installedChips = new List<GameObject>();
    const float ChipGap = 6f, ChipMinWidth = 96f, ChipCharWidth = 9f, ChipsMaxWidth = 560f,
                ChipHeight = 34f, ChipTop = 9f;

    void BuildAISection()
    {
        Section("Intelligence artificielle");
        EngineRow();

        // ---- En ligne (OpenAI)
        RectTransform keyRow = Row("Clé OpenAI");
        keyField = AIField(keyRow, "");
        keyField.contentType = TMP_InputField.ContentType.Password;
        keyField.characterLimit = 300;
        cloudRows.Add(keyRow.gameObject);

        RectTransform keyButtons = Row("");
        AIButton(keyButtons, "Effacer", 0, UIButtonKind.Secondary, ClearKey);
        AIButton(keyButtons, "Tester", 1, UIButtonKind.Secondary, TestKey);
        AIButton(keyButtons, "Enregistrer", 2, UIButtonKind.Primary, SaveKey);
        cloudRows.Add(keyButtons.gameObject);

        cloudRows.Add(HelpRow("Créez une clé sur platform.openai.com/api-keys (compte OpenAI, payé à l'usage). " +
                              "Elle reste sur cet ordinateur, jamais dans une sauvegarde.", OpenAIKeysUrl));

        // ---- Local (Ollama)
        RectTransform modelRow = Row("Modèle");
        modelField = AIField(modelRow, OllamaProvider.DefaultOllamaModel);
        localRows.Add(modelRow.gameObject);

        // Models already installed in Ollama: one click fills the field (F7 BUG-20261219-133412).
        installedRow = Row("Installés");
        localRows.Add(installedRow.gameObject);

        RectTransform urlRow = Row("Adresse");
        urlField = AIField(urlRow, AIService.DefaultOllamaUrl);
        localRows.Add(urlRow.gameObject);

        RectTransform localButtons = Row("");
        AIButton(localButtons, "Tester", 0, UIButtonKind.Secondary, TestOllama);
        AIButton(localButtons, "Enregistrer", 1, UIButtonKind.Primary, SaveOllama);
        localRows.Add(localButtons.gameObject);

        localRows.Add(HelpRow($"Installez Ollama (ollama.com), puis dans un terminal : « ollama pull {OllamaProvider.DefaultOllamaModel} ». " +
                              "Tout reste sur cet ordinateur.", OllamaSiteUrl));

        // ---- Result of the last action, in plain words
        RectTransform statusRow = Row("");
        aiStatus = UITheme.Current.CreateText(statusRow, "AIStatus", UITextRole.Small);
        aiStatus.textWrappingMode = TextWrappingModes.Normal;
        aiStatus.alignment = TextAlignmentOptions.MidlineLeft;
        UIThemeApplier.Stretch(aiStatus.rectTransform, new Vector2(18f, 2f), new Vector2(18f, 2f));

        syncers.Add(SyncAI);
    }

    void EngineRow()
    {
        var theme = UITheme.Current;
        RectTransform row = Row("Moteur");
        Button online = theme.CreateButton(row, "En ligne (OpenAI)", UIButtonKind.Secondary);
        Button local = theme.CreateButton(row, "Local (Ollama)", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)local.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-18f, 0f), new Vector2(EngineButtonWidth, 34f));
        UIThemeApplier.Place((RectTransform)online.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-(18f + EngineButtonWidth + 6f), 0f), new Vector2(EngineButtonWidth, 34f));

        System.Action show = () =>
        {
            bool isLocal = AIService.IsLocalBackend;
            UIThemeApplier.Button(online, isLocal ? UIButtonKind.Secondary : UIButtonKind.Primary, "En ligne (OpenAI)");
            UIThemeApplier.Button(local, isLocal ? UIButtonKind.Primary : UIButtonKind.Secondary, "Local (Ollama)");
        };
        online.onClick.AddListener(() => { SetEngine(AIService.BackendCloud); show(); });
        local.onClick.AddListener(() => { SetEngine(AIService.BackendOllama); show(); RefreshInstalledModels(); });
        syncers.Add(show);
    }

    void SetEngine(string backend)
    {
        AIService.SetBackend(backend);
        ShowEngineRows();
        if (AIService.BackendForcedByCommandLine)
            SetAIStatus("Moteur imposé par la ligne de commande (-aiBackend) : ce choix sera pris en compte au prochain lancement sans cet argument.", UIAccent.Warning);
        else if (backend == AIService.BackendOllama)
            SetAIStatus("Moteur local (Ollama) : pris en compte tout de suite. Aucune clé n'est nécessaire.", UIAccent.Info);
        else
            SetAIStatus(KeyStateText(), ApiKeyStore.Has(ApiKeyStore.Service.OpenAI) ? UIAccent.Info : UIAccent.Warning);
    }

    void SyncAI()
    {
        if (keyField == null) return;
        keyField.SetTextWithoutNotify("");
        RefreshKeyPlaceholder();
        modelField.SetTextWithoutNotify(AIService.OllamaModel);
        urlField.SetTextWithoutNotify(AIService.OllamaBaseUrl);
        ShowEngineRows();
        RefreshInstalledModels();
        if (AIService.IsLocalBackend)
            SetAIStatus($"Moteur local : {AIService.OllamaModel} sur {AIService.OllamaBaseUrl}.", UIAccent.Info);
        else
            SetAIStatus(KeyStateText(), ApiKeyStore.Has(ApiKeyStore.Service.OpenAI) ? UIAccent.Info : UIAccent.Warning);
    }

    void ShowEngineRows()
    {
        bool isLocal = AIService.IsLocalBackend;
        foreach (GameObject go in cloudRows) go.SetActive(!isLocal);
        foreach (GameObject go in localRows) go.SetActive(isLocal);
    }

    static string KeyStateText()
    {
        string saved = ApiKeyStore.GetSaved(ApiKeyStore.Service.OpenAI);
        if (saved.Length > 0) return $"Clé enregistrée sur cet ordinateur : {ApiKeyStore.Masked(saved)}.";
        if (ApiKeyStore.Has(ApiKeyStore.Service.OpenAI, out string source))
            return $"Aucune clé saisie : l'éditeur utilise la clé de développement ({source}).";
        return "Aucune clé : les PNJ répondront par des phrases simples. Vous pouvez rejoindre la partie d'un ami sans clé.";
    }

    void RefreshKeyPlaceholder()
    {
        if (keyField == null || !(keyField.placeholder is TMP_Text ph)) return;
        string saved = ApiKeyStore.GetSaved(ApiKeyStore.Service.OpenAI);
        ph.text = saved.Length > 0 ? $"{ApiKeyStore.Masked(saved)} (collez-en une autre pour la remplacer)" : "Collez votre clé (sk-...)";
    }

    // ---------- Actions ----------

    void SaveKey()
    {
        string typed = ApiKeyStore.Clean(keyField.text);
        if (typed.Length == 0) { SetAIStatus("Collez d'abord une clé dans le champ.", UIAccent.Warning); return; }
        if (!ApiKeyStore.LooksLikeOpenAIKey(typed))
        {
            SetAIStatus("Ce n'est pas une clé OpenAI : elle commence par « sk- ». Rien n'a été enregistré.", UIAccent.Error);
            return;
        }
        ApiKeyStore.Save(ApiKeyStore.Service.OpenAI, typed);
        keyField.SetTextWithoutNotify("");
        RefreshKeyPlaceholder();
        SetAIStatus($"Clé enregistrée ({ApiKeyStore.Masked(typed)}). Vérification...", UIAccent.Info);
        RunOpenAITest(typed);
    }

    void TestKey()
    {
        string typed = ApiKeyStore.Clean(keyField.text);
        string key = typed.Length > 0 ? typed : ApiKeyStore.Get(ApiKeyStore.Service.OpenAI);
        if (key.Length == 0) { SetAIStatus("Aucune clé à tester : collez une clé puis « Enregistrer ».", UIAccent.Warning); return; }
        SetAIStatus(typed.Length > 0 ? "Test de la clé saisie (pas encore enregistrée)..." : "Test de la clé enregistrée...", UIAccent.Info);
        RunOpenAITest(key);
    }

    void ClearKey()
    {
        bool had = ApiKeyStore.HasSaved(ApiKeyStore.Service.OpenAI);
        ApiKeyStore.Clear(ApiKeyStore.Service.OpenAI);
        keyField.SetTextWithoutNotify("");
        RefreshKeyPlaceholder();
        string tail = ApiKeyStore.Has(ApiKeyStore.Service.OpenAI) ? " (l'éditeur garde la clé de développement)" : "";
        SetAIStatus(had ? "Clé effacée de cet ordinateur." + tail : "Aucune clé enregistrée sur cet ordinateur." + tail, UIAccent.Info);
    }

    void SaveOllama()
    {
        AIService.SetOllama(modelField.text, urlField.text);
        modelField.SetTextWithoutNotify(AIService.OllamaModel);
        urlField.SetTextWithoutNotify(AIService.OllamaBaseUrl);
        SetAIStatus("Réglages enregistrés. Vérification d'Ollama...", UIAccent.Info);
        RunOllamaTest();
    }

    void TestOllama()
    {
        SetAIStatus("Test d'Ollama...", UIAccent.Info);
        RunOllamaTest();
    }

    void RunOpenAITest(string key)
    {
        if (aiTest != null) StopCoroutine(aiTest);
        aiTest = StartCoroutine(AIConnectionTest.TestOpenAI(key, OnTestResult));
    }

    void RunOllamaTest()
    {
        if (aiTest != null) StopCoroutine(aiTest);
        string model = string.IsNullOrWhiteSpace(modelField.text) ? AIService.OllamaModel : modelField.text;
        aiTest = StartCoroutine(AIConnectionTest.TestOllama(urlField.text, model, OnTestResult));
    }

    // ---------- Installed models (Ollama) ----------

    /// <summary>Asks Ollama for its models and shows one button per model (local engine only).</summary>
    void RefreshInstalledModels()
    {
        if (installedRow == null || !AIService.IsLocalBackend || !isActiveAndEnabled) return;
        if (modelList != null) StopCoroutine(modelList);
        string url = urlField != null && !string.IsNullOrWhiteSpace(urlField.text) ? urlField.text : AIService.OllamaBaseUrl;
        modelList = StartCoroutine(AIConnectionTest.ListOllamaModels(url, ShowInstalledModels));
    }

    void ShowInstalledModels(List<string> models)
    {
        modelList = null;
        foreach (GameObject go in installedChips) if (go != null) Destroy(go);
        installedChips.Clear();
        var theme = UITheme.Current;
        float left = 18f + LabelWidth + 12f;

        if (models == null || models.Count == 0)
        {
            TextMeshProUGUI note = theme.CreateText(installedRow, "InstalledNote", UITextRole.Small);
            note.text = models == null ? "Ollama ne répond pas : lancez-le, puis « Tester »." : "Aucun modèle installé (ollama pull ...).";
            note.color = theme.textMuted;
            note.alignment = TextAlignmentOptions.MidlineLeft;
            UIThemeApplier.Place(note.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(left, 0f), new Vector2(-(left + 18f), 34f));
            installedChips.Add(note.gameObject);
            AddHeight(installedRow.gameObject, RowHeight);
            return;
        }

        string current = string.IsNullOrWhiteSpace(modelField.text) ? AIService.OllamaModel : modelField.text.Trim();
        // Chat models first; vision (« vl ») and code models last: they are poor at playing a character.
        models.Sort((a, b) => Specialised(a) != Specialised(b) ? (Specialised(a) ? 1 : -1) : string.Compare(a, b, System.StringComparison.OrdinalIgnoreCase));
        // Chips wrap onto as many lines as needed; the row grows with them.
        float rowWidth = installedRow.rect.width > 1f ? installedRow.rect.width
                       : content != null && content.rect.width > 1f ? content.rect.width : left + ChipsMaxWidth + 18f;
        float maxWidth = Mathf.Max(ChipMinWidth, rowWidth - left - 18f);
        float x = 0f;
        int line = 0;
        foreach (string name in models)
        {
            float w = Mathf.Min(maxWidth, Mathf.Max(ChipMinWidth, name.Length * ChipCharWidth + 24f));
            if (x > 0f && x + w > maxWidth) { x = 0f; line++; }
            bool selected = string.Equals(name, current, System.StringComparison.OrdinalIgnoreCase);
            Button chip = theme.CreateButton(installedRow, name, selected ? UIButtonKind.Primary : UIButtonKind.Secondary);
            UIThemeApplier.Place((RectTransform)chip.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(left + x, -(ChipTop + line * (ChipHeight + ChipGap))), new Vector2(w, ChipHeight));
            string pick = name;
            chip.onClick.AddListener(() => PickModel(pick));
            installedChips.Add(chip.gameObject);
            x += w + ChipGap;
        }
        int lines = line + 1;
        AddHeight(installedRow.gameObject, Mathf.Max(RowHeight, ChipTop * 2f + lines * ChipHeight + line * ChipGap));
    }

    static bool Specialised(string model) =>
        model.IndexOf("vl", System.StringComparison.OrdinalIgnoreCase) >= 0 || model.IndexOf("coder", System.StringComparison.OrdinalIgnoreCase) >= 0
        || model.IndexOf("vision", System.StringComparison.OrdinalIgnoreCase) >= 0;

    void PickModel(string name)
    {
        modelField.SetTextWithoutNotify(name);
        SaveOllama();   // saves, then tests (is it really there)
        RefreshInstalledModels();
    }

    void OnTestResult(AIConnectionTest.Outcome outcome, string message)
    {
        aiTest = null;
        if (AIService.IsLocalBackend) RefreshInstalledModels();
        SetAIStatus(message, outcome == AIConnectionTest.Outcome.Ok ? UIAccent.Success
                           : outcome == AIConnectionTest.Outcome.Invalid ? UIAccent.Error : UIAccent.Warning);
    }

    void SetAIStatus(string text, UIAccent accent)
    {
        if (aiStatus == null) return;
        aiStatus.text = text;
        aiStatus.color = UITheme.Current.Accent(accent);
    }

    // ---------- Widgets ----------

    /// <summary>Input field filling the row right of its label (same look as the lobby's fields).</summary>
    TMP_InputField AIField(RectTransform row, string placeholder)
    {
        var theme = UITheme.Current;
        var go = new GameObject("Field", typeof(RectTransform), typeof(Image));
        go.SetActive(false);
        go.transform.SetParent(row, false);
        var area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
        area.transform.SetParent(go.transform, false);
        var art = (RectTransform)area.transform;
        art.anchorMin = Vector2.zero;
        art.anchorMax = Vector2.one;
        art.offsetMin = new Vector2(10f, 2f);
        art.offsetMax = new Vector2(-10f, -2f);
        TextMeshProUGUI ph = theme.CreateText(art, "Placeholder", UITextRole.Body);
        UIThemeApplier.Stretch(ph.rectTransform);
        TextMeshProUGUI text = theme.CreateText(art, "Text", UITextRole.Body);
        UIThemeApplier.Stretch(text.rectTransform);

        var field = go.AddComponent<TMP_InputField>();
        field.targetGraphic = go.GetComponent<Image>();
        field.textViewport = art;
        field.textComponent = text;
        field.placeholder = ph;
        field.lineType = TMP_InputField.LineType.SingleLine;
        UIThemeApplier.InputField(field, UIAccent.Info, placeholder);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(18f + LabelWidth + 12f, -17f);
        rt.offsetMax = new Vector2(-18f, 17f);
        go.SetActive(true);
        return field;
    }

    /// <summary>Button <paramref name="slot"/> from the right of the row (0 = rightmost).</summary>
    static void AIButton(RectTransform row, string label, int slot, UIButtonKind kind, UnityEngine.Events.UnityAction onClick)
    {
        Button b = UITheme.Current.CreateButton(row, label, kind);
        UIThemeApplier.Place((RectTransform)b.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-(18f + slot * (AIButtonWidth + 6f)), 0f), new Vector2(AIButtonWidth, 34f));
        b.onClick.AddListener(onClick);
    }

    /// <summary>Explanation on two lines and an « Ouvrir la page » button (browser).</summary>
    GameObject HelpRow(string text, string url)
    {
        var theme = UITheme.Current;
        RectTransform row = Row("");
        AddHeight(row.gameObject, HelpRowHeight);
        var t = theme.CreateText(row, "Help", UITextRole.Small);
        t.text = text;
        t.color = theme.textMuted;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.alignment = TextAlignmentOptions.MidlineLeft;
        UIThemeApplier.Place(t.rectTransform, Vector2.zero, new Vector2(1f, 1f), new Vector2(0f, 0.5f),
            new Vector2(18f, 0f), new Vector2(-(18f + 160f + 18f + 18f), -8f));
        Button open = theme.CreateButton(row, "Ouvrir la page", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)open.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-18f, 0f), new Vector2(160f, 34f));
        open.onClick.AddListener(() => Application.OpenURL(url));
        return row.gameObject;
    }
}
