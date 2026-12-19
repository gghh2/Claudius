using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// « Multijoueur » screen of the main menu (lot mp_session), built in code with <see cref="UITheme"/>:
/// - home: player name, host (Internet code or LAN, new game or one of the host's saves), join by code,
///   join on the LAN by IP;
/// - connecting: status + cancel;
/// - waiting room: code / address to give (copy), players with ready state, « Prêt », « Lancer » (host), « Quitter ».
/// Pad: every control is a Selectable, <see cref="GamepadUIFocus"/> selects and frames them; B = back.
/// The text fields need a keyboard (no on-screen keyboard yet).
/// A « Multijoueur » button is added to the main menu next to « Charger ».
/// </summary>
public class MultiplayerMenu : MonoBehaviour
{
    static readonly Vector2 PanelSize = new Vector2(900f, 720f);
    const float Pad = 28f;
    const float RowH = 44f;

    GameObject mainMenuPanel;
    Action onBack;

    RectTransform home, connecting, room;
    TMP_InputField nameField, codeField, ipField;
    Button modeButton, gameButton, hostButton, joinCodeButton, joinLanButton;
    TextMeshProUGUI statusText, connectingText, roomTitle, addressText, playersText, roomStatus;
    Button copyButton, readyButton, launchButton, leaveButton, cancelButton;

    NetMode hostMode = NetMode.Relay;
    readonly List<string> gameChoices = new List<string>(); // null entry = new game
    int gameIndex;
    bool busy;
    string deferredMessage;
    float nextRefresh;

    const string LastIpKey = "Net.LastIp";
    /// <summary>Last session code typed or hosted (shared with <see cref="NetSession"/>): kept in the field.</summary>
    public const string LastCodeKey = "Net.LastCode";

    /// <summary>Adds the « Multijoueur » button under <paramref name="loadGameButton"/> and builds the screen (once).</summary>
    public static MultiplayerMenu Attach(GameObject mainMenuPanel, Button templateButton, Button loadGameButton, Action onBack)
    {
        if (mainMenuPanel == null || templateButton == null) return null;
        Transform canvas = mainMenuPanel.transform.parent;
        if (canvas == null) return null;
        var existing = canvas.GetComponentInChildren<MultiplayerMenu>(true);
        if (existing != null) return existing;

        var go = new GameObject("MultiplayerPanel", typeof(RectTransform));
        go.transform.SetParent(canvas, false);
        go.transform.SetAsLastSibling();
        var menu = go.AddComponent<MultiplayerMenu>();
        menu.mainMenuPanel = mainMenuPanel;
        menu.onBack = onBack;
        menu.Build();
        go.SetActive(false);
        menu.AddMenuButton(templateButton, loadGameButton != null ? loadGameButton : templateButton);

        // After a session ended (host gone, connection lost): show why, once MainMenuManager.Start has shown its menu.
        string pending = NetSession.ConsumePendingMessage();
        if (!string.IsNullOrEmpty(pending)) { menu.deferredMessage = pending; go.SetActive(true); }
        return menu;
    }

    void AddMenuButton(Button template, Button after)
    {
        Transform container = template.transform.parent;
        GameObject clone = Instantiate(template.gameObject, container);
        clone.name = "MultiplayerButton";
        clone.transform.SetSiblingIndex(after.transform.GetSiblingIndex() + 1);
        var button = clone.GetComponent<Button>();
        button.onClick = new Button.ButtonClickedEvent(); // drop the copied « Nouvelle partie » listeners
        button.interactable = true;
        button.onClick.AddListener(OpenFromMainMenu);
        var tmp = clone.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) tmp.text = "Multijoueur";
        var legacy = clone.GetComponentInChildren<Text>(true);
        if (legacy != null) legacy.text = "Multijoueur";

        // The menu column is a fixed-height vertical layout: grow it by one button.
        var layout = container.GetComponent<VerticalLayoutGroup>();
        var crt = container as RectTransform;
        if (layout != null && crt != null && container.childCount > 1)
        {
            int n = container.childCount - 1;
            float inner = crt.sizeDelta.y - layout.padding.vertical - layout.spacing * (n - 1);
            crt.sizeDelta += new Vector2(0f, inner / n + layout.spacing);
        }
    }

    // ---------- Open / close ----------

    void Open(string message)
    {
        if (mainMenuPanel != null) mainMenuPanel.SetActive(false);
        gameObject.SetActive(true);
        nameField.text = NetSession.LocalName;
        RebuildGameChoices();
        SetStatus(message, error: !string.IsNullOrEmpty(message));
        Refresh();
    }

    /// <summary>« Multijoueur »: a machine without a character goes through the creator first (lot mp_perso).</summary>
    void OpenFromMainMenu()
    {
        if (!CharacterStore.HasCharacter && CharacterCreatorScreen.Open(mainMenuPanel, () => Open(null), onBack)) return;
        Open(null);
    }

    /// <summary>« Personnage » (home): edit the character, then back here with its name in the field.</summary>
    void EditCharacter()
    {
        if (busy || NetSession.IsActive) return;
        CharacterCreatorScreen.Open(gameObject, () => Open(null), () => Open(null));
    }

    void Close()
    {
        gameObject.SetActive(false);
        onBack?.Invoke();
    }

    void OnEnable() { NetSession.Changed += Refresh; }
    void OnDisable() { NetSession.Changed -= Refresh; }

    void Update()
    {
        if (deferredMessage != null)
        {
            string m = deferredMessage;
            deferredMessage = null;
            Open(m);
            return;
        }
        if (Time.unscaledTime >= nextRefresh) { nextRefresh = Time.unscaledTime + 0.5f; Refresh(); }
        if (!GameInput.MenuBackDown() || AnyFieldFocused()) return;
        if (NetSession.IsActive) Leave();
        else if (!busy) Close();
    }

    bool AnyFieldFocused() =>
        (nameField != null && nameField.isFocused) || (codeField != null && codeField.isFocused) || (ipField != null && ipField.isFocused);

    // ---------- Actions ----------

    async void Host()
    {
        if (busy) return;
        busy = true;
        SetStatus(hostMode == NetMode.Relay ? "Création de la partie en ligne..." : "Ouverture de la partie en réseau local...", false);
        Refresh();
        string save = gameChoices.Count > 0 ? gameChoices[gameIndex] : null;
        bool ok = await NetSession.HostAsync(hostMode, nameField.text, save);
        busy = false;
        if (this == null) return;
        SetStatus(ok ? null : NetSession.LastError, !ok);
        Refresh();
    }

    async void JoinCode()
    {
        if (busy) return;
        busy = true;
        SetStatus("Recherche de la partie...", false);
        Refresh();
        PlayerPrefs.SetString(LastCodeKey, codeField.text.Trim());
        bool ok = await NetSession.JoinByCodeAsync(codeField.text, nameField.text);
        busy = false;
        if (this == null) return;
        SetStatus(ok ? null : NetSession.LastError, !ok);
        Refresh();
    }

    void JoinLan()
    {
        PlayerPrefs.SetString(LastIpKey, ipField.text);
        bool ok = NetSession.JoinLan(ipField.text, nameField.text);
        SetStatus(ok ? null : NetSession.LastError, !ok);
        Refresh();
    }

    async void Leave()
    {
        await NetSession.LeaveAsync(null);
        if (this == null) return;
        SetStatus(null, false);
        Refresh();
    }

    void CycleMode()
    {
        hostMode = hostMode == NetMode.Relay ? NetMode.Lan : NetMode.Relay;
        Refresh();
    }

    void CycleGame()
    {
        if (gameChoices.Count == 0) return;
        gameIndex = (gameIndex + 1) % gameChoices.Count;
        Refresh();
    }

    void RebuildGameChoices()
    {
        gameChoices.Clear();
        gameChoices.Add(null);
        string[] saves = SaveGameManager.Instance != null ? SaveGameManager.Instance.GetAllSaves() : null;
        if (saves != null) gameChoices.AddRange(saves);
        gameIndex = Mathf.Clamp(gameIndex, 0, gameChoices.Count - 1);
    }

    // ---------- Refresh ----------

    void Refresh()
    {
        if (home == null) return;
        NetPhase phase = NetSession.Phase;
        // In game while the menu is still up = the game scene is loading (client joining): never the waiting room.
        bool loadingWorld = phase == NetPhase.InGame;
        bool inRoom = phase == NetPhase.Lobby;
        bool isConnecting = phase == NetPhase.Connecting || loadingWorld || (busy && !inRoom);
        home.gameObject.SetActive(!inRoom && !isConnecting);
        connecting.gameObject.SetActive(isConnecting);
        room.gameObject.SetActive(inRoom);

        SetLabel(modeButton, hostMode == NetMode.Relay ? "Mode : Internet (code de partie)" : "Mode : réseau local (LAN)");
        string choice = gameChoices.Count > 0 ? gameChoices[gameIndex] : null;
        SetLabel(gameButton, "Partie : " + (choice == null ? "nouvelle partie" : SaveSlotInfo.Read(choice).Title));

        if (loadingWorld)
            connectingText.text = "Chargement du monde de l'hôte...";
        else if (isConnecting)
        {
            connectingText.text = NetSession.Mode == NetMode.Lan && NetSession.HostAddress != null
                ? $"Connexion à {NetSession.HostAddress}..." : (statusText.text.Length > 0 ? statusText.text : "Connexion...");
        }
        if (inRoom) RefreshRoom();
    }

    void RefreshRoom()
    {
        bool host = NetSession.IsHost;
        roomTitle.text = host ? "Salle d'attente — ta partie" : $"Salle d'attente — partie de {NetSession.NameOf(0)}";
        if (NetSession.Mode == NetMode.Relay)
            addressText.text = $"Code de partie : <b>{NetSession.JoinCode}</b>";
        else
            addressText.text = host ? $"Adresse à donner : <b>{NetSession.HostAddress}</b>  (réseau local)" : $"Connecté à {NetSession.HostAddress}";
        copyButton.gameObject.SetActive(host || NetSession.Mode == NetMode.Relay);

        var sb = new System.Text.StringBuilder();
        NetRoster roster = NetRoster.Instance;
        int count = roster != null ? roster.Count : 0;
        string muted = UIThemeApplier.Hex(UITheme.Current.textMuted);
        string ok = UIThemeApplier.Hex(UITheme.Current.accentSuccess);
        for (int i = 0; i < count; i++)
        {
            NetPlayerEntry e = roster.Get(i);
            bool isHost = e.ClientId == 0;
            sb.Append("• ").Append(e.Name.ToString());
            if (isHost) sb.Append($"  <color=#{muted}>(hôte)</color>");
            else sb.Append(e.Ready ? $"  <color=#{ok}>prêt</color>" : $"  <color=#{muted}>en attente</color>");
            sb.Append('\n');
        }
        sb.Append($"<color=#{muted}>{count} / {NetSession.MaxPlayers} joueurs</color>");
        playersText.text = sb.ToString();

        readyButton.gameObject.SetActive(!host);
        SetLabel(readyButton, NetSession.LocalReady ? "Pas prêt" : "Prêt");
        launchButton.gameObject.SetActive(host);
        launchButton.interactable = NetSession.CanLaunch;
        SetLabel(launchButton, NetSession.CanLaunch ? "Lancer la partie" : "En attente des joueurs...");
        if (host && string.IsNullOrEmpty(roomStatus.text))
            roomStatus.text = (string.IsNullOrEmpty(NetSession.HostedSave)
                ? "Nouvelle partie. À cette étape, chacun voit ses propres PNJ et sa faune : seuls les joueurs se voient."
                : $"Partie : {SaveSlotInfo.Read(NetSession.HostedSave).Title}. Seuls les joueurs se voient à cette étape.")
                + (AIService.MissingOpenAIKey ? "\n<color=#" + UIThemeApplier.Hex(UITheme.Current.accentWarning) + ">Pas de clé OpenAI : les PNJ répondront par des phrases simples. "
                    + "Options › Intelligence artificielle (les joueurs qui vous rejoignent n'ont besoin d'aucune clé).</color>" : "");   // lot cle_hote
        else if (!host) roomStatus.text = "L'hôte lancera la partie quand tout le monde sera prêt.";
    }

    void SetStatus(string text, bool error)
    {
        if (statusText == null) return;
        statusText.text = text ?? "";
        statusText.color = error ? UITheme.Current.accentError : UITheme.Current.textMuted;
        if (roomStatus != null) roomStatus.text = "";
    }

    static void SetLabel(Button b, string text)
    {
        var t = b != null ? b.GetComponentInChildren<TMP_Text>(true) : null;
        if (t != null && t.text != text) t.text = text;
    }

    // ---------- Build ----------

    void Build()
    {
        var theme = UITheme.Current;
        var panel = (RectTransform)transform;
        var bg = gameObject.AddComponent<Image>();
        UIThemeApplier.Panel(bg, UIAccent.Info, alpha: 1f);
        UIThemeApplier.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, PanelSize);
        UIScreenFit.Apply(panel, PanelSize, 0.9f, 0.92f, capAtReferenceScale: true);

        var title = theme.CreateText(panel, "Title", UITextRole.Title);
        title.text = "Multijoueur";
        Place(title.rectTransform, Pad, -24f, 400f, 44f);
        var subtitle = theme.CreateText(panel, "Subtitle", UITextRole.Small);
        subtitle.text = "Coopération de 2 à 4 joueurs dans le même monde, l'hôte fait tourner la partie.";
        UIThemeApplier.Place(subtitle.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, 1f),
            new Vector2(Pad, -68f), new Vector2(-2f * Pad, 22f));

        home = Section(panel, "Home");
        connecting = Section(panel, "Connecting");
        room = Section(panel, "Room");
        BuildHome(theme);
        BuildConnecting(theme);
        BuildRoom(theme);

        var hint = theme.CreateText(panel, "Hint", UITextRole.Small);
        InputHintText.Bind(hint, "Échap : retour", "B : retour");
        hint.color = theme.textDisabled;
        hint.alignment = TextAlignmentOptions.Center;
        UIThemeApplier.Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 8f), new Vector2(300f, 22f));
    }

    static RectTransform Section(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        UIThemeApplier.Stretch(rt, new Vector2(0f, 30f), new Vector2(0f, 100f));
        return rt;
    }

    void BuildHome(UITheme theme)
    {
        float y = 0f;
        Label(theme, home, "Ton nom", y);
        nameField = Field(theme, home, "Nom du joueur", Pad + 230f, y, 360f);
        nameField.characterLimit = 24;
        nameField.onEndEdit.AddListener(v => { NetSession.SetLocalName(v); CharacterStore.Rename(v); });
        Btn(theme, home, "Personnage", UIButtonKind.Secondary, Pad + 610f, y, 230f, EditCharacter);

        y -= 70f;
        Label(theme, home, "Héberger", y);
        modeButton = Btn(theme, home, "Mode", UIButtonKind.Secondary, Pad + 230f, y, 420f, CycleMode);
        y -= RowH + 10f;
        gameButton = Btn(theme, home, "Partie", UIButtonKind.Secondary, Pad + 230f, y, 420f, CycleGame);
        hostButton = Btn(theme, home, "Héberger", UIButtonKind.Primary, Pad + 670f, y, 170f, Host);

        y -= 80f;
        Label(theme, home, "Rejoindre", y);
        codeField = Field(theme, home, "Code de la partie", Pad + 230f, y, 240f);
        codeField.characterLimit = 12;
        codeField.text = PlayerPrefs.GetString(LastCodeKey, "");
        codeField.onSubmit.AddListener(_ => JoinCode());
        joinCodeButton = Btn(theme, home, "Rejoindre par code", UIButtonKind.Primary, Pad + 490f, y, 260f, JoinCode);
        y -= RowH + 10f;
        ipField = Field(theme, home, "Adresse IP (ex. 192.168.1.20)", Pad + 230f, y, 240f);
        ipField.text = PlayerPrefs.GetString(LastIpKey, "127.0.0.1");
        ipField.onSubmit.AddListener(_ => JoinLan());
        joinLanButton = Btn(theme, home, "Rejoindre en LAN", UIButtonKind.Secondary, Pad + 490f, y, 260f, JoinLan);

        y -= 80f;
        statusText = theme.CreateText(home, "Status", UITextRole.Body);
        statusText.textWrappingMode = TextWrappingModes.Normal;
        statusText.overflowMode = TextOverflowModes.Overflow;
        statusText.alignment = TextAlignmentOptions.TopLeft;
        UIThemeApplier.Place(statusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f),
            new Vector2(Pad, y), new Vector2(-2f * Pad, 80f));

        var back = theme.CreateButton(home, "Retour", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)back.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-Pad, 10f), new Vector2(160f, RowH));
        back.onClick.AddListener(Close);
    }

    void BuildConnecting(UITheme theme)
    {
        connectingText = theme.CreateText(connecting, "Text", UITextRole.Heading);
        connectingText.alignment = TextAlignmentOptions.Center;
        connectingText.textWrappingMode = TextWrappingModes.Normal;
        UIThemeApplier.Place(connectingText.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 40f), new Vector2(-2f * Pad, 80f));
        cancelButton = theme.CreateButton(connecting, "Annuler", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)cancelButton.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, -40f), new Vector2(200f, RowH));
        cancelButton.onClick.AddListener(Leave);
    }

    void BuildRoom(UITheme theme)
    {
        roomTitle = theme.CreateText(room, "RoomTitle", UITextRole.Heading);
        Place(roomTitle.rectTransform, Pad, 0f, 820f, 32f);
        addressText = theme.CreateText(room, "Address", UITextRole.Body);
        Place(addressText.rectTransform, Pad, -44f, 600f, RowH);
        copyButton = Btn(theme, room, "Copier", UIButtonKind.Secondary, Pad + 640f, -44f, 160f, () =>
        {
            GUIUtility.systemCopyBuffer = NetSession.Mode == NetMode.Relay ? NetSession.JoinCode : NetSession.HostAddress;
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Copié dans le presse-papiers");
        });

        Label(theme, room, "Joueurs", -110f);
        playersText = theme.CreateText(room, "Players", UITextRole.Body);
        playersText.textWrappingMode = TextWrappingModes.Normal;
        playersText.overflowMode = TextOverflowModes.Overflow;
        playersText.alignment = TextAlignmentOptions.TopLeft;
        playersText.lineSpacing = 12f;
        Place(playersText.rectTransform, Pad + 230f, -110f, 560f, 200f);

        roomStatus = theme.CreateText(room, "RoomStatus", UITextRole.Small);
        roomStatus.textWrappingMode = TextWrappingModes.Normal;
        roomStatus.alignment = TextAlignmentOptions.TopLeft;
        Place(roomStatus.rectTransform, Pad, -330f, 820f, 60f);

        readyButton = theme.CreateButton(room, "Prêt", UIButtonKind.Primary);
        PlaceBottom(readyButton, -Pad - 180f, 240f);
        readyButton.onClick.AddListener(() => NetSession.SetReady(!NetSession.LocalReady));
        launchButton = theme.CreateButton(room, "Lancer la partie", UIButtonKind.Primary);
        PlaceBottom(launchButton, -Pad - 180f, 300f);
        launchButton.onClick.AddListener(NetSession.LaunchGame);
        leaveButton = theme.CreateButton(room, "Quitter", UIButtonKind.Secondary);
        PlaceBottom(leaveButton, -Pad, 160f);
        leaveButton.onClick.AddListener(Leave);
    }

    // ---------- Widgets ----------

    static void Place(RectTransform rt, float x, float y, float w, float h) =>
        UIThemeApplier.Place(rt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(w, h));

    static void PlaceBottom(Button b, float rightX, float w) =>
        UIThemeApplier.Place((RectTransform)b.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(rightX, 10f), new Vector2(w, RowH));

    static void Label(UITheme theme, RectTransform parent, string text, float y)
    {
        var t = theme.CreateText(parent, "Label_" + text, UITextRole.Label);
        t.text = text;
        t.color = theme.accentInfo;
        Place(t.rectTransform, Pad, y, 220f, RowH);
    }

    static Button Btn(UITheme theme, RectTransform parent, string label, UIButtonKind kind, float x, float y, float w, Action onClick)
    {
        var b = theme.CreateButton(parent, label, kind);
        Place((RectTransform)b.transform, x, y, w, RowH);
        b.onClick.AddListener(() => onClick());
        return b;
    }

    static TMP_InputField Field(UITheme theme, RectTransform parent, string placeholder, float x, float y, float w)
    {
        var go = new GameObject("Field", typeof(RectTransform), typeof(Image));
        go.SetActive(false);
        go.transform.SetParent(parent, false);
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
        Place((RectTransform)go.transform, x, y, w, RowH);
        go.SetActive(true);
        return field;
    }
}
