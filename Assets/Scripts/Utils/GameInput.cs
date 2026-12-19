using System;
using UnityEngine;

/// <summary>Physical inputs of an Xbox pad (Windows, legacy Input Manager). Triggers and d-pad are axes read as buttons.</summary>
public enum PadButton
{
    A, B, X, Y, LB, RB, Back, Start, LeftStick, RightStick,
    DPadUp, DPadDown, DPadLeft, DPadRight, LT, RT,
    Count
}

/// <summary>
/// What the game asks for. Each action combines its keyboard key (passed by the caller, so the keys stay
/// where they are configured) and its pad binding (<see cref="GameInput"/>'s table).
/// </summary>
public enum GameAction
{
    None,
    // Exploration
    Jump, Interact, Sprint, Crouch, ViewToggle, Observe, Torch, Flask,
    Attack, Aim, NextWeapon, PreviousWeapon, ZoomIn, ZoomOut,
    // Panels
    Pause, Map, Inventory, Craft, QuestJournal, FaunaNotebook,
    // Inside menus / panels
    MenuBack, Submit, MenuX, MenuY, TabPrevious, TabNext, PagePrevious, PageNext, ListUp, ListDown,
    // Back held + button
    TimeSkip, Shop, WalkToggle, BugReport, AdventureJournal, Identify, QuickSave,
    // Menu selection with the d-pad (left / right; up / down are ListUp / ListDown)
    NavLeft, NavRight,
    // Labels only (on-screen prompts, see GameInput.Label): sticks and the weapon keys
    Move, Look, WeaponSlots,
}

/// <summary>
/// Single input layer: keyboard / mouse as before, plus an Xbox pad (BACKLOG « manette »).
/// Stateless about the player (device state only, local to this machine): the scripts ask
/// <c>GameInput.Down(GameAction.Jump, KeyCode.Space)</c> instead of <c>Input.GetKeyDown(KeyCode.Space)</c>.
///
/// Pad behaviours beyond a plain press:
/// - Back is a modifier: a quick Back alone (on release) is <see cref="GameAction.Pause"/>; Back held
///   + a button is a combo (time skip, bug report...), and the button's usual action does not fire.
/// - Y: tap = torch, held = observe. R3: tap = crouch, held = first / third person.
/// - L3 latches the sprint until the left stick comes back to rest.
/// - A button used to close a menu is consumed until released (it never also acts in the game).
/// The right stick, the triggers and the d-pad need the axes of
/// <c>Tools/Claudius/Input/Manette - installer les axes</c>; without them only the buttons work.
/// </summary>
public static partial class GameInput
{
    // ----- Axis names (installed by the editor menu GamepadAxesMenu) -----
    public const string LookXAxis = "Pad Look X";
    public const string LookYAxis = "Pad Look Y";
    public const string DPadXAxis = "Pad DPad X";
    public const string DPadYAxis = "Pad DPad Y";
    public const string LeftTriggerAxis = "Pad LT";
    public const string RightTriggerAxis = "Pad RT";
    public const string MoveXAxis = "Pad Move X";
    public const string MoveYAxis = "Pad Move Y";

    // ----- Settings (machine, PlayerPrefs, like the mouse sensitivity) -----
    public const string LookSensitivityPrefsKey = "Claudius.PadLookSensitivity";
    public const string DeadZonePrefsKey = "Claudius.PadDeadZone";
    public const float MinLookSensitivity = 0.3f, MaxLookSensitivity = 3f, DefaultLookSensitivity = 1f;
    public const float MinDeadZone = 0.05f, MaxDeadZone = 0.5f, DefaultDeadZone = 0.2f;

    public static float LookSensitivity =>
        Mathf.Clamp(PlayerPrefs.GetFloat(LookSensitivityPrefsKey, DefaultLookSensitivity), MinLookSensitivity, MaxLookSensitivity);
    public static void SetLookSensitivity(float v)
    {
        PlayerPrefs.SetFloat(LookSensitivityPrefsKey, Mathf.Clamp(v, MinLookSensitivity, MaxLookSensitivity));
        PlayerPrefs.Save();
    }
    public static float DeadZone =>
        Mathf.Clamp(PlayerPrefs.GetFloat(DeadZonePrefsKey, DefaultDeadZone), MinDeadZone, MaxDeadZone);
    public static void SetDeadZone(float v)
    {
        PlayerPrefs.SetFloat(DeadZonePrefsKey, Mathf.Clamp(v, MinDeadZone, MaxDeadZone));
        PlayerPrefs.Save();
    }

    // ----- Tuning -----
    /// <summary>Y shorter than this is the torch, longer is observing.</summary>
    const float ObserveHoldSeconds = 0.25f;
    /// <summary>R3 shorter than this is crouch, longer switches the view.</summary>
    const float ViewHoldSeconds = 0.4f;
    /// <summary>Back held longer than this without a combo is not a pause (the player changed their mind).</summary>
    const float BackTapMaxSeconds = 1f;
    const float TriggerPress = 0.35f, TriggerRelease = 0.2f;
    const float DPadPress = 0.5f;
    /// <summary>Left stick below this ends the L3 sprint latch.</summary>
    const float SprintLatchRelease = 0.2f;
    /// <summary>Held list moves (d-pad up / down in a list): first repeat, then every.</summary>
    const float RepeatDelay = 0.4f, RepeatInterval = 0.12f;

    enum Kind { Press, TapRelease, HoldAfter, Combo, BackTap, SprintLatch, Repeat }

    struct Binding
    {
        public Kind kind;
        public PadButton button;
        public float seconds;
        public Binding(Kind kind, PadButton button, float seconds = 0f) { this.kind = kind; this.button = button; this.seconds = seconds; }
    }

    static readonly Binding[] Table = BuildTable();

    static Binding[] BuildTable()
    {
        var t = new Binding[Enum.GetValues(typeof(GameAction)).Length];
        void Set(GameAction a, Kind k, PadButton b, float s = 0f) => t[(int)a] = new Binding(k, b, s);
        for (int i = 0; i < t.Length; i++) t[i] = new Binding(Kind.Press, PadButton.Count);

        Set(GameAction.Jump, Kind.Press, PadButton.A);
        Set(GameAction.Interact, Kind.Press, PadButton.B);
        Set(GameAction.Sprint, Kind.SprintLatch, PadButton.LeftStick);
        Set(GameAction.Crouch, Kind.TapRelease, PadButton.RightStick, ViewHoldSeconds);
        Set(GameAction.ViewToggle, Kind.HoldAfter, PadButton.RightStick, ViewHoldSeconds);
        Set(GameAction.Observe, Kind.HoldAfter, PadButton.Y, ObserveHoldSeconds);
        Set(GameAction.Torch, Kind.TapRelease, PadButton.Y, ObserveHoldSeconds);
        Set(GameAction.Flask, Kind.Press, PadButton.X);
        Set(GameAction.Attack, Kind.Press, PadButton.RT);
        Set(GameAction.Aim, Kind.Press, PadButton.LT);
        Set(GameAction.NextWeapon, Kind.Press, PadButton.RB);
        Set(GameAction.PreviousWeapon, Kind.Press, PadButton.LB);
        Set(GameAction.ZoomIn, Kind.Press, PadButton.RB);
        Set(GameAction.ZoomOut, Kind.Press, PadButton.LB);

        Set(GameAction.Pause, Kind.BackTap, PadButton.Back);
        Set(GameAction.Map, Kind.Press, PadButton.Start);
        Set(GameAction.Inventory, Kind.Press, PadButton.DPadUp);
        Set(GameAction.Craft, Kind.Press, PadButton.DPadRight);
        Set(GameAction.QuestJournal, Kind.Press, PadButton.DPadDown);
        Set(GameAction.FaunaNotebook, Kind.Press, PadButton.DPadLeft);

        Set(GameAction.MenuBack, Kind.Press, PadButton.B);   // + the Back tap, see MenuBackDown
        Set(GameAction.Submit, Kind.Press, PadButton.A);
        Set(GameAction.MenuX, Kind.Press, PadButton.X);
        Set(GameAction.MenuY, Kind.Press, PadButton.Y);
        Set(GameAction.TabPrevious, Kind.Press, PadButton.LB);
        Set(GameAction.TabNext, Kind.Press, PadButton.RB);
        Set(GameAction.PagePrevious, Kind.Press, PadButton.LT);
        Set(GameAction.PageNext, Kind.Press, PadButton.RT);
        Set(GameAction.ListUp, Kind.Repeat, PadButton.DPadUp);
        Set(GameAction.ListDown, Kind.Repeat, PadButton.DPadDown);
        Set(GameAction.NavLeft, Kind.Repeat, PadButton.DPadLeft);
        Set(GameAction.NavRight, Kind.Repeat, PadButton.DPadRight);

        Set(GameAction.TimeSkip, Kind.Combo, PadButton.A);
        Set(GameAction.Shop, Kind.Combo, PadButton.B);
        Set(GameAction.WalkToggle, Kind.Combo, PadButton.X);
        Set(GameAction.BugReport, Kind.Combo, PadButton.Y);
        Set(GameAction.AdventureJournal, Kind.Combo, PadButton.LB);
        Set(GameAction.Identify, Kind.Combo, PadButton.RB);
        Set(GameAction.QuickSave, Kind.Combo, PadButton.Start);
        return t;
    }

    // ----- Device state, refreshed once per frame -----
    const int N = (int)PadButton.Count;
    static readonly bool[] cur = new bool[N];
    static readonly bool[] prev = new bool[N];
    static readonly float[] pressTime = new float[N];
    static readonly float[] releasedAfter = new float[N];   // how long the button was held, on its release frame
    static readonly bool[] underBack = new bool[N];         // pressed while Back was held: a combo, not its own action
    static readonly bool[] consumed = new bool[N];
    static readonly float[] nextRepeat = new float[N];
    static bool backComboUsed;
    static bool sprintLatched;
    static int updatedFrame = -1;
    static bool axesChecked, axesMissing;
    static float nextJoystickCheck;

    /// <summary>A pad is plugged in (checked every two seconds).</summary>
    public static bool PadConnected { get; private set; }

    /// <summary>The last input came from the pad (the UI then keeps a selection for the d-pad / stick).</summary>
    public static bool UsingPad { get; private set; }

    /// <summary>
    /// <see cref="UsingPad"/> changed (keyboard / mouse to pad or back): on-screen key prompts rebuild
    /// (<see cref="Label(GameAction, string)"/>, <see cref="InputHintText"/>).
    /// </summary>
    public static event Action DeviceChanged;

    /// <summary>The pad axes of the installer menu are missing: right stick, triggers and d-pad are off.</summary>
    public static bool AxesMissing { get { Refresh(); return axesMissing; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Array.Clear(cur, 0, N); Array.Clear(prev, 0, N); Array.Clear(consumed, 0, N);
        Array.Clear(underBack, 0, N); Array.Clear(lastRepeatFrame, 0, N);
        backComboUsed = false; sprintLatched = false; updatedFrame = -1;
        axesChecked = false; axesMissing = false; UsingPad = false; PadConnected = false; nextJoystickCheck = 0f;
        DeviceChanged = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void CreateRunner()
    {
        var go = new GameObject("GameInputRunner");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideInHierarchy;
        go.AddComponent<Runner>();
    }

    /// <summary>Refreshes the edges first thing each frame, so no frame is skipped when nobody asks.</summary>
    [DefaultExecutionOrder(-10001)]
    sealed class Runner : MonoBehaviour
    {
        void Update() => Refresh();
    }

    static void Refresh()
    {
        if (updatedFrame == Time.frameCount) return;
        updatedFrame = Time.frameCount;
        float now = Time.unscaledTime;

        if (now >= nextJoystickCheck)
        {
            nextJoystickCheck = now + 2f;
            PadConnected = false;
            foreach (string name in Input.GetJoystickNames())
                if (!string.IsNullOrEmpty(name)) { PadConnected = true; break; }
        }
        if (!axesChecked) CheckAxes();

        for (int i = 0; i < N; i++)
        {
            prev[i] = cur[i];
            cur[i] = ReadRaw((PadButton)i, prev[i]);
        }
        int back = (int)PadButton.Back;
        if (cur[back] && !prev[back]) backComboUsed = false;
        bool anyPad = false;
        for (int i = 0; i < N; i++)
        {
            if (cur[i] && !prev[i])
            {
                anyPad = true;
                pressTime[i] = now;
                nextRepeat[i] = now + RepeatDelay;
                // Pressed while Back is held (Back already down last frame): a combo, not its own action.
                underBack[i] = i != back && cur[back] && prev[back];
                if (underBack[i]) backComboUsed = true;
            }
            if (!cur[i] && prev[i]) releasedAfter[i] = now - pressTime[i];
            if (!cur[i] && !prev[i]) consumed[i] = false;
        }

        // L3 latches the sprint until the stick rests.
        if (cur[(int)PadButton.LeftStick] && !prev[(int)PadButton.LeftStick] && !underBack[(int)PadButton.LeftStick]) sprintLatched = true;
        if (sprintLatched && LeftStick().magnitude < SprintLatchRelease) sprintLatched = false;

        bool wasPad = UsingPad;
        if (anyPad || LookRaw().sqrMagnitude > 0.25f || !axesMissing && LeftStick().sqrMagnitude > 0.25f) UsingPad = true;
        else if (UsingPad && (Mathf.Abs(Input.GetAxisRaw("Mouse X")) > 0.5f || Mathf.Abs(Input.GetAxisRaw("Mouse Y")) > 0.5f
                 || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || KeyboardKeyDown()))
            UsingPad = false;
        if (UsingPad != wasPad) RaiseDeviceChanged();
    }

    static void RaiseDeviceChanged()
    {
        Action handlers = DeviceChanged;
        if (handlers == null) return;
        foreach (Action h in handlers.GetInvocationList())
        {
            try { h(); }
            catch (Exception e) { Debug.LogException(e); }   // one broken listener must not stop the input layer
        }
    }

    static bool KeyboardKeyDown()
    {
        if (!Input.anyKeyDown) return false;
        for (int b = 0; b < 20; b++)
            if (Input.GetKeyDown(KeyCode.JoystickButton0 + b)) return false;
        return true;
    }

    static void CheckAxes()
    {
        axesChecked = true;
        try
        {
            Input.GetAxisRaw(LookXAxis); Input.GetAxisRaw(LookYAxis);
            Input.GetAxisRaw(DPadXAxis); Input.GetAxisRaw(DPadYAxis);
            Input.GetAxisRaw(LeftTriggerAxis); Input.GetAxisRaw(RightTriggerAxis);
            Input.GetAxisRaw(MoveXAxis); Input.GetAxisRaw(MoveYAxis);
        }
        catch (ArgumentException)
        {
            axesMissing = true;
            Debug.LogWarning("[INPUT] Axes manette absents : lancer Tools/Claudius/Input/Manette - installer les axes " +
                             "(stick droit, gâchettes et croix inactifs en attendant).");
        }
    }

    static float Axis(string name) => axesMissing ? 0f : Input.GetAxisRaw(name);

    static bool ReadRaw(PadButton b, bool wasDown)
    {
        switch (b)
        {
            case PadButton.DPadUp: return Axis(DPadYAxis) > DPadPress;
            case PadButton.DPadDown: return Axis(DPadYAxis) < -DPadPress;
            case PadButton.DPadRight: return Axis(DPadXAxis) > DPadPress;
            case PadButton.DPadLeft: return Axis(DPadXAxis) < -DPadPress;
            case PadButton.LT: return Axis(LeftTriggerAxis) > (wasDown ? TriggerRelease : TriggerPress);
            case PadButton.RT: return Axis(RightTriggerAxis) > (wasDown ? TriggerRelease : TriggerPress);
            default: return Input.GetKey(KeyCode.JoystickButton0 + (int)b);
        }
    }

    // ===== Public API =====

    /// <summary>Keyboard key pressed this frame, or the action's pad binding fired.</summary>
    public static bool Down(GameAction action, KeyCode key) => Input.GetKeyDown(key) || PadDown(action);

    /// <summary>Keyboard key held, or the action's pad binding held.</summary>
    public static bool Held(GameAction action, KeyCode key) => Input.GetKey(key) || PadHeld(action);

    /// <summary>Keyboard key released this frame, or the action's pad button released this frame.</summary>
    public static bool Up(GameAction action, KeyCode key) => Input.GetKeyUp(key) || PadUp(action);

    /// <summary>The pad binding of <paramref name="action"/> fired this frame.</summary>
    public static bool PadDown(GameAction action)
    {
        Refresh();
        Binding b = Table[(int)action];
        if (b.button == PadButton.Count) return false;
        int i = (int)b.button;
        float held = Time.unscaledTime - pressTime[i];
        switch (b.kind)
        {
            case Kind.Press:
                return cur[i] && !prev[i] && !underBack[i] && !consumed[i];
            case Kind.Repeat:
                if (!cur[i] || underBack[i] || consumed[i]) return false;
                if (!prev[i] || lastRepeatFrame[i] == Time.frameCount) return true;
                if (Time.unscaledTime < nextRepeat[i]) return false;
                nextRepeat[i] = Time.unscaledTime + RepeatInterval;
                lastRepeatFrame[i] = Time.frameCount;
                return true;
            case Kind.TapRelease:
                return !cur[i] && prev[i] && !underBack[i] && !consumed[i] && releasedAfter[i] < b.seconds;
            case Kind.HoldAfter:
                return cur[i] && !underBack[i] && !consumed[i] && held >= b.seconds && held - Time.unscaledDeltaTime < b.seconds;
            case Kind.Combo:
                return cur[i] && !prev[i] && underBack[i] && !consumed[i];
            case Kind.BackTap:
                return !cur[i] && prev[i] && !backComboUsed && !consumed[i] && releasedAfter[i] < BackTapMaxSeconds;
            case Kind.SprintLatch:
                return sprintLatched && cur[i] && !prev[i];
        }
        return false;
    }

    static readonly int[] lastRepeatFrame = new int[N];

    /// <summary>The pad binding of <paramref name="action"/> is held.</summary>
    public static bool PadHeld(GameAction action)
    {
        Refresh();
        Binding b = Table[(int)action];
        if (b.button == PadButton.Count) return false;
        int i = (int)b.button;
        switch (b.kind)
        {
            case Kind.SprintLatch: return sprintLatched;
            case Kind.HoldAfter: return cur[i] && !underBack[i] && !consumed[i] && Time.unscaledTime - pressTime[i] >= b.seconds;
            case Kind.Press:
            case Kind.Repeat:
            case Kind.Combo:
                return cur[i] && !consumed[i] && (b.kind == Kind.Combo) == underBack[i];
            default: return false;
        }
    }

    /// <summary>The pad button of <paramref name="action"/> was released this frame (Press bindings).</summary>
    public static bool PadUp(GameAction action)
    {
        Refresh();
        Binding b = Table[(int)action];
        if (b.button == PadButton.Count || b.kind != Kind.Press) return false;
        int i = (int)b.button;
        return !cur[i] && prev[i] && !underBack[i] && !consumed[i];
    }

    /// <summary>
    /// Closing a menu: Échap, or pad B, or a quick Back. Consumes the pad button that did it, so the same
    /// press does not also act in the game (B is also « interact »).
    /// </summary>
    public static bool MenuBackDown() => Input.GetKeyDown(KeyCode.Escape) || PadMenuBackDown();

    /// <summary>Pad half of <see cref="MenuBackDown"/> (B or a quick Back), consuming the button.</summary>
    public static bool PadMenuBackDown()
    {
        if (PadDown(GameAction.MenuBack)) { Consume(PadButton.B); return true; }
        if (PadDown(GameAction.Pause)) { Consume(PadButton.Back); return true; }
        return false;
    }

    /// <summary>The button no longer reports anything until it is released.</summary>
    public static void Consume(PadButton button)
    {
        Refresh();
        if (button != PadButton.Count) consumed[(int)button] = true;
    }

    /// <summary>Consumes the pad button of <paramref name="action"/>.</summary>
    public static void Consume(GameAction action) => Consume(Table[(int)action].button);

    /// <summary>Raw state of a pad button (for menus that do their own edges).</summary>
    public static bool PadButtonHeld(PadButton b) { Refresh(); return b != PadButton.Count && cur[(int)b]; }

    // ===== Sticks =====

    /// <summary>Right stick, dead zone applied (radial, rescaled), squared response for fine aim; up = +y.</summary>
    public static Vector2 Look() => Shape(LookRaw());

    /// <summary>Left stick, dead zone applied (linear response); up = +y. The player still moves on Horizontal / Vertical.</summary>
    public static Vector2 LeftStickShaped()
    {
        Vector2 v = LeftStick();
        float m = v.magnitude, dz = DeadZone;
        if (m <= dz) return Vector2.zero;
        return v / m * Mathf.Clamp01((m - dz) / (1f - dz));
    }

    static Vector2 LookRaw() => new Vector2(Axis(LookXAxis), Axis(LookYAxis));
    // Without the installed axes, the shared Horizontal / Vertical (keyboard + stick) stand in.
    static Vector2 LeftStick() => axesMissing
        ? new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"))
        : new Vector2(Axis(MoveXAxis), Axis(MoveYAxis));

    static Vector2 Shape(Vector2 v)
    {
        float m = v.magnitude, dz = DeadZone;
        if (m <= dz) return Vector2.zero;
        float t = Mathf.Clamp01((m - dz) / (1f - dz));
        return v / m * (t * t);
    }

    /// <summary>
    /// Pad wheel ticks this frame, as the mouse wheel's sign: RB = +1, LB = -1 (only one per press).
    /// </summary>
    public static float PadWheel(GameAction up, GameAction down)
    {
        float w = 0f;
        if (PadDown(up)) w += 1f;
        if (PadDown(down)) w -= 1f;
        return w;
    }
}
