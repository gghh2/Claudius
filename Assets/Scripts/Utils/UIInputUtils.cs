using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public static class UIInputUtils
{
    // Frames after the field loses focus during which keys still count as typed:
    // the Entrée that submits a field (bug report, dialogue) closes it during the
    // EventSystem update, before the gameplay scripts read the same key press.
    const int GraceFrames = 2;
    static int lastTypingFrame = -100;

    /// <summary>
    /// True while text is being typed: a TMP_InputField or legacy InputField has
    /// the focus, a widget owns the keyboard (<see cref="IsKeyboardCaptured"/>),
    /// or the field lost the focus a frame ago (its Entrée / Échap). Every keyboard
    /// shortcut and player input (moving, jumping, sprinting, crouching, the torch,
    /// B, I, J, L...) must ignore keys then, or a typed letter triggers the action.
    /// </summary>
    public static bool IsTypingInInputField()
    {
        if (IsInputFieldSelected())
        {
            lastTypingFrame = Time.frameCount;
            return true;
        }
        return IsKeyboardCaptured || Time.frameCount - lastTypingFrame <= GraceFrames;
    }

    static bool IsInputFieldSelected()
    {
        var es = EventSystem.current;
        if (es == null) return false;
        var go = es.currentSelectedGameObject;
        // A field left selected in a closed panel (dialogue closed by code) is not typing.
        if (go == null || !go.activeInHierarchy) return false;
        // Selected is not typing: only a field with the caret (focused) receives the keys. A field
        // left selected without focus blocked the moves until the EventSystem's navigation (it reads
        // the same Horizontal / Vertical axes) moved the selection off it: the first Z/Q/S/D press
        // was lost (BUG-20261215-222725). The Entrée that ends the typing still counts as typed
        // (TypingWatcher notes the focus before the EventSystem drops it, then GraceFrames).
        TMP_InputField tmp = go.GetComponent<TMP_InputField>();
        if (tmp != null) return tmp.isFocused;
        InputField legacy = go.GetComponent<InputField>();
        return legacy != null && legacy.isFocused;
    }

    // Notes the focus before any other script runs (the EventSystem may drop it
    // during this frame on Entrée), so the grace window starts from the right frame.
    [DefaultExecutionOrder(-10000)]
    sealed class TypingWatcher : MonoBehaviour
    {
        void Update()
        {
            if (IsInputFieldSelected()) lastTypingFrame = Time.frameCount;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void CreateWatcher()
    {
        lastTypingFrame = -100;
        var go = new GameObject("UITypingWatcher");
        Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideInHierarchy;
        go.AddComponent<TypingWatcher>();
    }

    static object keyboardOwner;
    static int releasedFrame = -1;

    /// <summary>
    /// True while a widget owns the keyboard (e.g. renaming a save): global
    /// shortcuts AND Échap navigation must ignore keys. Still true during the
    /// frame the capture ends, so the Échap that cancels an edit does not also
    /// close the panel behind it.
    /// </summary>
    public static bool IsKeyboardCaptured =>
        keyboardOwner != null || Time.frameCount == releasedFrame;

    public static void CaptureKeyboard(object owner) => keyboardOwner = owner;

    public static void ReleaseKeyboard(object owner)
    {
        if (keyboardOwner != owner) return;
        keyboardOwner = null;
        releasedFrame = Time.frameCount;
    }
}
