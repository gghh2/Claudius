using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Main menu layout and look (lot menu_principal, BUG-20261219-132619), built at runtime over the scene's panel like
/// the other themed screens: the logo top left, the buttons in one column under it on a dark veil fading from the
/// left edge (<see cref="MenuBackdrop"/>), the artwork's colonist and T-rex left free on the right, the version
/// (« v0.1.0 · WarpZone », from <see cref="Application.version"/> and <see cref="Application.companyName"/>) bottom right
/// and a key help line bottom left that follows the device (<see cref="InputHintText"/>).
///
/// The scene's buttons are reused (their listeners stay those of <see cref="MainMenuManager"/> and
/// <see cref="MultiplayerMenu"/>), restyled with <see cref="UITheme"/>, re-ordered and re-labelled.
/// The root canvas is switched to the theme scaling (match height): the layout is in reference units of a 1080-high
/// screen whatever the aspect (4:3 to 32:9), so the logo and the column never overlap.
///
/// Navigation: mouse (hover selects), keyboard (arrows, Entrée / Espace; O = Options, Q = Quitter like the pause menu),
/// pad (stick / d-pad, A; <see cref="GamepadUIFocus"/> frames the selection). The first button gets the focus.
/// Sits on the main menu panel: its Update only runs while the menu itself is shown.
/// Layout, button style and navigation are shared with the pause menu (<see cref="MenuColumn"/>, lot menu_pause).
/// </summary>
[DisallowMultipleComponent]
public sealed class MainMenuColumn : MenuColumn
{
    /// <summary>
    /// Lays out the panel once and returns the component. Buttons in menu order; a null one is skipped.
    /// <paramref name="multiplayerButton"/> is the one <see cref="MultiplayerMenu.Attach"/> added (found by name when null).
    /// </summary>
    public static MainMenuColumn Attach(GameObject panel, Button continueButton, Button newGameButton, Button loadButton,
                                        Button multiplayerButton, Button optionsButton, Button creditsButton, Button quitButton)
    {
        if (panel == null) return null;
        var col = panel.GetComponent<MainMenuColumn>();
        if (col != null) return col;
        col = panel.AddComponent<MainMenuColumn>();
        if (multiplayerButton == null)
        {
            Button anchor = newGameButton != null ? newGameButton : loadButton;
            Transform found = anchor != null ? anchor.transform.parent.Find("MultiplayerButton") : null;
            if (found != null) multiplayerButton = found.GetComponent<Button>();
        }
        col.Add(continueButton, "Continuer", null, KeyCode.None);
        col.Add(newGameButton, "Nouvelle partie", null, KeyCode.None);
        col.Add(loadButton, "Charger une partie", null, KeyCode.None);
        col.Add(multiplayerButton, "Multijoueur", null, KeyCode.None);
        col.Add(optionsButton, "Options", "O", KeyCode.O);
        col.Add(creditsButton, "Crédits", null, KeyCode.None);
        col.Add(quitButton, "Quitter", "Q", KeyCode.Q);
        col.Build();
        return col;
    }

    // ---------- Build ----------

    void Build()
    {
        var theme = UITheme.Current;
        var panel = (RectTransform)transform;

        // Height-matched scaling (theme): BUG-20261219-132619, the scene canvas matched 0.5, so an ultra-wide screen
        // (3440×1248) had only ~870 units of height and the centred column ran under the logo.
        Canvas canvas = GetComponentInParent<Canvas>();
        CanvasScaler scaler = canvas != null ? canvas.rootCanvas.GetComponent<CanvasScaler>() : null;
        if (scaler != null)
        {
            theme.StyleScaler(scaler);
            scaler.matchWidthOrHeight = 1f;   // even if the theme asset is changed: this layout counts on a fixed height
        }

        MenuBackdrop.ApplyToMainMenu(gameObject, ColumnRight);
        Image logo = MenuBackdrop.ApplyLogoToMainMenu(gameObject, LogoSize, LogoLeft, LogoTop);

        // The column: the scene's ButtonsContainer (parent of the buttons), re-anchored top left under the logo.
        BuildColumn(theme);

        // The scene's « V.2.07.25 », floating mid-screen, is reused bottom right with the real version.
        BuildVersion(theme, panel);
        BuildHint(theme, panel, "Flèches : choisir   ·   Entrée : valider",
                                "Croix ou stick : choisir   ·   A : valider");
        if (logo != null) logo.transform.SetAsLastSibling();
        RefreshNavigation();
    }
}
