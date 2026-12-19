using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Options › « Personnage » (F7 BUG-20261219-140503, lot perso_options): « Modifier mon personnage » opens the
/// character creator (<see cref="CharacterCreatorScreen"/>) over the options.
/// - In game (solo, host or client): it edits the local player's look (<see cref="PlayerLook"/>). The screen is a runtime
///   panel of <see cref="UnifiedUIManager"/> (Échap / pad B back to the options; solo: the pause of the options
///   goes on, a network game never pauses: <see cref="GamePause"/>). « Valider » goes through
///   <see cref="CharacterLookRequests.TryChangeLook"/>: worn at once, kept for the next games of this machine, saved with
///   the character at the next save, seen by the others through the network avatar, described to the NPCs.
///   The name can change in solo only (a network game keeps the roster name).
/// - In the main menu: it edits the character of the next games (<see cref="CharacterStore"/>).
/// </summary>
public partial class OptionsScreen
{
    /// <summary>Above the options (pause menu layer + 1), below the save menu and the confirmations.</summary>
    const int CharacterEditorSortOrder = 25;
    const float CharacterButtonWidth = 250f;

    TextMeshProUGUI characterLabel;
    int backBlockedFrame = -1;   // the Échap that closed the creator does not also close the options

    void BuildCharacterSection()
    {
        var theme = UITheme.Current;
        Section("Personnage");
        RectTransform row = Row("Personnage");
        Transform label = row.Find("Label");
        characterLabel = label != null ? label.GetComponent<TextMeshProUGUI>() : null;
        if (characterLabel != null)
        {
            characterLabel.textWrappingMode = TextWrappingModes.NoWrap;
            characterLabel.overflowMode = TextOverflowModes.Ellipsis;
        }

        Button edit = theme.CreateButton(row, "Modifier mon personnage", UIButtonKind.Secondary);
        UIThemeApplier.Place((RectTransform)edit.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-18f, 0f), new Vector2(CharacterButtonWidth, 34f));
        edit.onClick.AddListener(OpenCharacterEditor);

        syncers.Add(RefreshCharacterLabel);
    }

    /// <summary>In game: the player's name; in the menu: what the button changes.</summary>
    void RefreshCharacterLabel()
    {
        if (characterLabel == null) return;
        PlayerLook player = InGamePlayerLook();
        characterLabel.text = player != null ? "Apparence de " + player.DisplayName : "Personnage des prochaines parties";
    }

    static PlayerLook InGamePlayerLook() => SceneNames.IsMainMenuActive ? null : PlayerLook.Local;

    void OpenCharacterEditor()
    {
        PlayerLook player = InGamePlayerLook();
        if (player == null) { OpenStoredCharacterEditor(); return; }

        UnifiedUIManager ui = UnifiedUIManager.Instance;
        bool hosted = ui != null && ui.CurrentPanelName == UnifiedUIPanelNames.Settings;
        PlayerIdentity who = PlayerIdentity.Of(player.gameObject);
        bool network = NetSession.IsActive;
        var setup = new CharacterCreatorScreen.Setup
        {
            title = "Modifier votre personnage",
            subtitle = network
                ? "Visage, coiffure, tenue : le changement se voit tout de suite, chez tous les joueurs. Le nom ne change pas en partie à plusieurs."
                : "Visage, coiffure, tenue et nom : le changement est immédiat et sera enregistré avec la partie.",
            start = player.Current,
            nameLocked = network,
            handlesBack = !hosted,
            hidesFrom = !hosted,
            commit = look => CharacterLookRequests.TryChangeLook(who, look, renameAllowed: !network),
        };

        System.Action close = hosted
            ? (System.Action)(() => { if (ui != null) ui.NavigateBack(); })
            : ReopenAfterCharacterEditor;
        CharacterCreatorScreen screen = CharacterCreatorScreen.OpenWith(gameObject, setup, close, close);
        if (screen == null)
        {
            RequestFeedback.Warning(who, "Éditeur de personnage indisponible.");
            return;
        }
        if (!hosted) return;

        ui.RegisterRuntimePanel(UnifiedUIPanelNames.CharacterEditor, screen.gameObject, CharacterEditorSortOrder);
        ui.NavigateTo(UnifiedUIPanelNames.CharacterEditor);
        if (ui.CurrentPanelName != UnifiedUIPanelNames.CharacterEditor)
        {
            // Refused (transition not allowed): no screen left over the options without a way back.
            Debug.LogWarning("[UI] Éditeur de personnage : navigation refusée depuis " + ui.CurrentPanelName + ".");
            screen.Close();
        }
    }

    /// <summary>Main menu (or a game scene without player): the character of the next games, as « Nouvelle partie » does.</summary>
    void OpenStoredCharacterEditor()
    {
        var setup = new CharacterCreatorScreen.Setup
        {
            title = "Votre personnage",
            subtitle = "Le personnage des prochaines parties, solo et multijoueur. Une partie sauvegardée garde le sien : changez-le en jeu (Options).",
        };
        if (CharacterCreatorScreen.OpenWith(gameObject, setup, ReopenAfterCharacterEditor, ReopenAfterCharacterEditor) == null
            && NotificationManager.Instance != null)
            NotificationManager.Instance.ShowWarning("Éditeur de personnage indisponible.", 3f);
    }

    void ReopenAfterCharacterEditor()
    {
        backBlockedFrame = Time.frameCount;
        gameObject.SetActive(true);
    }
}
