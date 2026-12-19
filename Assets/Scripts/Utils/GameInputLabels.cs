using System.Text.RegularExpressions;

/// <summary>
/// On-screen key names (BUG-20261218-151911): one place that says « E » or « B », « clic gauche » or « RT »,
/// depending on the last device used (<see cref="GameInput.UsingPad"/>). Prompts built every frame follow
/// on their own; texts built once listen to <see cref="GameInput.DeviceChanged"/> (see <see cref="InputHintText"/>).
/// The keyboard names are those the game showed before (AZERTY, French).
/// </summary>
public static partial class GameInput
{
    /// <summary>Name of the action's key on the device in use: the keyboard one, or its pad binding.</summary>
    public static string Label(GameAction action) => UsingPad ? PadLabel(action) : KeyboardLabel(action);

    /// <summary>
    /// <paramref name="keyboard"/> as written by the caller (« E », « clic gauche », « touche 4 »...) with the
    /// keyboard / mouse, the action's pad binding with the pad.
    /// </summary>
    public static string Label(GameAction action, string keyboard) => UsingPad ? PadLabel(action) : keyboard;

    /// <summary>« [E] » / « [B] »: the bracketed form of the over-the-head prompts.</summary>
    public static string Bracket(GameAction action) => "[" + Label(action) + "]";

    /// <summary>Pick a whole text per device (help lines whose wording differs: « clic », « survol »...).</summary>
    public static string Pick(string keyboard, string pad) => UsingPad ? pad : keyboard;

    static readonly Regex Token = new Regex(@"%([A-Za-z]+)(?::([^%]+))?%");

    /// <summary>
    /// Replaces each <c>%Action%</c> (a <see cref="GameAction"/> name) by <see cref="Label(GameAction)"/>,
    /// and each <c>%Action:keyboard text%</c> by <see cref="Label(GameAction, string)"/> (« %WeaponSlots:touche 4% »):
    /// for texts kept in data (equipment hints). An unknown name is left as it is.
    /// </summary>
    public static string Expand(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('%') < 0) return text;
        return Token.Replace(text, m =>
        {
            if (!System.Enum.TryParse(m.Groups[1].Value, out GameAction a)) return m.Value;
            return m.Groups[2].Success ? Label(a, m.Groups[2].Value) : Label(a);
        });
    }

    /// <summary>Keyboard / mouse name of an action (the game's default keys, as shown in Options > Contrôles).</summary>
    public static string KeyboardLabel(GameAction action)
    {
        switch (action)
        {
            case GameAction.Jump: return "Espace";
            case GameAction.Interact: return "E";
            case GameAction.Sprint: return "Maj";
            case GameAction.Crouch: return "C";
            case GameAction.ViewToggle: return "V";
            case GameAction.Observe: return "O";
            case GameAction.Torch: return "T";
            case GameAction.Flask: return "X";
            case GameAction.Attack: return "clic gauche";
            case GameAction.Aim: return "clic droit";
            case GameAction.NextWeapon:
            case GameAction.PreviousWeapon:
            case GameAction.ZoomIn:
            case GameAction.ZoomOut: return "molette";
            case GameAction.Pause:
            case GameAction.MenuBack: return "Échap";
            case GameAction.Map: return "M";
            case GameAction.Inventory: return "I";
            case GameAction.Craft: return "P";
            case GameAction.QuestJournal: return "J";
            case GameAction.FaunaNotebook: return "K";
            case GameAction.Submit: return "Entrée";
            case GameAction.MenuX: return "Espace";
            case GameAction.MenuY: return "A";
            case GameAction.TabPrevious:
            case GameAction.TabNext: return "clic sur l'onglet";
            case GameAction.PagePrevious: return "flèche gauche";
            case GameAction.PageNext: return "flèche droite";
            case GameAction.ListUp: return "flèche haut";
            case GameAction.ListDown: return "flèche bas";
            case GameAction.NavLeft: return "flèche gauche";
            case GameAction.NavRight: return "flèche droite";
            case GameAction.TimeSkip: return "H";
            case GameAction.Shop: return "B";
            case GameAction.WalkToggle: return "W";
            case GameAction.BugReport: return "F7";
            case GameAction.AdventureJournal: return "L";
            case GameAction.Identify: return "N";
            case GameAction.QuickSave: return "F5";
            case GameAction.Move: return "ZQSD";
            case GameAction.Look: return "souris";
            case GameAction.WeaponSlots: return "1 à 4";
            default: return "";
        }
    }

    /// <summary>
    /// Pad name of an action: its button, « Back + A », « croix haut »... A hold (Y = observe) is named by its
    /// button only: the texts already say « maintenir ».
    /// </summary>
    public static string PadLabel(GameAction action)
    {
        switch (action)
        {
            case GameAction.Move: return "stick gauche";
            case GameAction.Look: return "stick droit";
            case GameAction.WeaponSlots: return "LB / RB";
            case GameAction.MenuBack: return "B";
        }
        Binding b = Table[(int)action];
        if (b.button == PadButton.Count) return KeyboardLabel(action);
        string name = ButtonName(b.button);
        switch (b.kind)
        {
            case Kind.Combo: return "Back + " + name;
            default: return name;
        }
    }

    /// <summary>French name of a pad button, as printed on screen.</summary>
    public static string ButtonName(PadButton b)
    {
        switch (b)
        {
            case PadButton.LeftStick: return "clic stick gauche";
            case PadButton.RightStick: return "clic stick droit";
            case PadButton.DPadUp: return "croix haut";
            case PadButton.DPadDown: return "croix bas";
            case PadButton.DPadLeft: return "croix gauche";
            case PadButton.DPadRight: return "croix droite";
            default: return b.ToString();   // A, B, X, Y, LB, RB, LT, RT, Back, Start
        }
    }
}
