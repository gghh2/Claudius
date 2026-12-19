using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Pause menu layout and look (lot menu_pause), the same as the main menu (<see cref="MenuColumn"/>), built at
/// runtime over the scene's PauseMenuPanel: the game stays visible behind a dark veil fading from the left edge, the
/// logo top left lined up with the column of buttons under it, the key help line bottom left, the version bottom
/// right and, in a network session, a session line above the help (join code or address, players; the world does
/// not stop for the others).
///
/// The scene's buttons are reused (their listeners stay those of <see cref="PauseMenuUI"/>), restyled, re-ordered and
/// re-labelled; the scene's full-screen dark background and « Pause » title are hidden. The keyboard shortcuts are
/// shown at the right of their buttons (hidden with the pad) but stay handled by <see cref="PauseMenuUI"/>.
/// The Game scene's UI canvas keeps its own scaling: the menu lives in a <see cref="MenuReferenceFrame"/> (1080 units
/// high at any aspect, 4:3 to 32:9). The pause itself (UnifiedUIManager / GamePause) is not touched.
/// « Reprendre » gets the focus when the menu opens and each time it comes back from a sub-screen.
/// </summary>
[DisallowMultipleComponent]
public sealed class PauseMenuColumn : MenuColumn
{
    TMP_Text sessionText;

    /// <summary>
    /// Lays out the pause panel once (call it after the buttons exist, « Se débloquer » included) and returns the
    /// component. Buttons in menu order; a null one is skipped. <paramref name="buttonsContainer"/>: the buttons' parent.
    /// </summary>
    public static PauseMenuColumn Attach(GameObject panel, Button resume, Button saveLoad, Button options,
                                         Button unstuck, Button respawn, Button mainMenu, Button quit)
    {
        if (panel == null) return null;
        var col = panel.GetComponent<PauseMenuColumn>();
        if (col != null) return col;
        col = panel.AddComponent<PauseMenuColumn>();
        // Shortcuts: shown here, keys read by PauseMenuUI.Update (KeyCode.None: not handled twice).
        col.Add(resume, "Reprendre", "C", KeyCode.None);
        col.Add(saveLoad, "Sauvegarder / Charger", null, KeyCode.None);
        col.Add(options, "Options", "O", KeyCode.None);
        col.Add(unstuck, "Se débloquer", "U", KeyCode.None);
        col.Add(respawn, "Revenir au point de départ", "R", KeyCode.None);
        col.Add(mainMenu, "Menu principal", null, KeyCode.None);
        col.Add(quit, "Quitter", "Q", KeyCode.None);
        col.Build();
        return col;
    }

    void Build()
    {
        var theme = UITheme.Current;
        var panel = (RectTransform)transform;

        // The scene's look: full-screen dark background, « Pause » title, old controls memo (already hidden).
        foreach (string old in new[] { "Background", "PauseTitle", "ControlsPanel" })
        {
            Transform t = panel.Find(old);
            if (t != null) t.gameObject.SetActive(false);
        }

        RectTransform frame = MenuReferenceFrame.Create(panel, "MenuFrame");
        frame.SetAsFirstSibling();

        // Clicks do not go through to the HUD behind (the scene's background used to stop them).
        if (frame.Find("ClickBlocker") == null)
        {
            var blocker = new GameObject("ClickBlocker", typeof(RectTransform), typeof(Image));
            blocker.transform.SetParent(frame, false);
            UIThemeApplier.Stretch((RectTransform)blocker.transform);
            var img = blocker.GetComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0f);
            img.raycastTarget = true;
        }
        if (frame.Find("SideVeil") == null) MenuBackdrop.AddSideVeil(frame, ColumnRight);
        if (frame.Find("BottomVeil") == null) MenuBackdrop.AddBottomVeil(frame, 150f, 0.5f);
        Image logo = MenuBackdrop.ApplyLogoToMainMenu(frame.gameObject, LogoSize, LogoLeft, LogoTop);

        // The column: the scene's ButtonsContainer, moved into the frame, anchored top left under the logo.
        Transform container = entries.Count > 0 ? entries[0].button.transform.parent : null;
        if (container != null && container != frame) container.SetParent(frame, false);
        BuildColumn(theme);

        BuildVersion(theme, frame);
        BuildHint(theme, frame, "Flèches : choisir   ·   Entrée : valider   ·   Échap : reprendre",
                                "Croix ou stick : choisir   ·   A : valider   ·   B : reprendre");
        BuildSessionLine(theme, frame);
        if (logo != null) logo.transform.SetAsLastSibling();
        RefreshNavigation();
    }

    // ---------- Network session (read only) ----------

    void BuildSessionLine(UITheme theme, RectTransform frame)
    {
        Transform old = frame.Find("SessionInfo");
        sessionText = old != null ? old.GetComponent<TMP_Text>() : theme.CreateText(frame, "SessionInfo", UITextRole.Small);
        sessionText.color = theme.textMuted;
        sessionText.richText = true;
        sessionText.alignment = TextAlignmentOptions.BottomLeft;
        UIThemeApplier.Place(sessionText.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(Margin, BottomMargin + 34f), new Vector2(1000f, 24f));
        RefreshSession();
    }

    /// <summary>« En ligne · code K7P2QX · 3 joueurs · la partie continue pendant la pause »; hidden in solo.</summary>
    void RefreshSession()
    {
        if (sessionText == null) return;
        if (!NetSession.IsActive)
        {
            sessionText.gameObject.SetActive(false);
            return;
        }
        string where;
        if (NetSession.Mode == NetMode.Relay && !string.IsNullOrEmpty(NetSession.JoinCode))
            where = $"En ligne  ·  code <b>{NetSession.JoinCode}</b>";
        else if (NetSession.Mode == NetMode.Lan && !string.IsNullOrEmpty(NetSession.HostAddress))
            where = NetSession.IsHost ? $"Réseau local  ·  <b>{NetSession.HostAddress}</b>" : $"Réseau local  ·  connecté à {NetSession.HostAddress}";
        else
            where = NetSession.Mode == NetMode.Lan ? "Réseau local" : "En ligne";
        int count = NetSession.PlayerCount;
        string line = $"{where}  ·  {count} / {NetSession.MaxPlayers} joueur{(count > 1 ? "s" : "")}";
        if (count > 1) line += "  ·  la partie continue pendant la pause";
        sessionText.text = line;
        sessionText.gameObject.SetActive(true);
    }

    protected override void OnEnable()
    {
        NetSession.Changed += RefreshSession;
        RefreshSession();
        base.OnEnable();
    }

    void OnDisable() => NetSession.Changed -= RefreshSession;

    /// <summary>Not over the quit / main menu confirmation (it owns the keyboard and the pad's selection).</summary>
    protected override bool MayTakeFocus => !ConfirmationDialogManager.OwnsEscape && !UIConfirmPrompt.OwnsEscape;
}
