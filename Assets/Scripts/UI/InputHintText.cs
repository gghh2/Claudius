using System;
using TMPro;
using UnityEngine;

/// <summary>
/// A help line built once (bottom of a panel, « Échap : fermer ») that follows the device in use
/// (BUG-20261218-151911): its text is rebuilt when it shows and when the player switches between the
/// keyboard / mouse and the pad (<see cref="GameInput.DeviceChanged"/>). Sits on the text's GameObject.
/// </summary>
[DisallowMultipleComponent]
public sealed class InputHintText : MonoBehaviour
{
    TMP_Text text;
    Func<string> build;

    /// <summary>The text shows <paramref name="keyboard"/> or <paramref name="pad"/> depending on the device.</summary>
    public static InputHintText Bind(TMP_Text target, string keyboard, string pad) =>
        Bind(target, () => GameInput.Pick(keyboard, pad));

    /// <summary>The text shows what <paramref name="builder"/> returns, rebuilt on show and on a device switch.</summary>
    public static InputHintText Bind(TMP_Text target, Func<string> builder)
    {
        if (target == null || builder == null) return null;
        InputHintText hint = target.GetComponent<InputHintText>();
        if (hint == null) hint = target.gameObject.AddComponent<InputHintText>();
        hint.text = target;
        hint.build = builder;
        hint.Apply();
        return hint;
    }

    void OnEnable()
    {
        GameInput.DeviceChanged += Apply;
        Apply();
    }

    void OnDisable() => GameInput.DeviceChanged -= Apply;

    /// <summary>Rebuilds the text now (call it when what the builder reads changed).</summary>
    public void Apply()
    {
        if (text == null || build == null) return;
        text.text = build();
    }
}
