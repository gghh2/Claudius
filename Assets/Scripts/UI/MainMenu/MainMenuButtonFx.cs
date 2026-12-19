using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Feedback of a main menu button (<see cref="MainMenuColumn"/>): the mouse hovering it selects it (one lit button
/// at a time, shared with the keyboard and the pad); while selected, the theme's accent bar shows on its left edge
/// and its label brightens; a selection made by the player plays the UI hover sound when the project has one
/// (SoundEffectsManager « UI_Hover », none configured today: silent, no warning).
/// </summary>
[DisallowMultipleComponent]
public sealed class MainMenuButtonFx : MonoBehaviour, IPointerEnterHandler, ISelectHandler, IDeselectHandler
{
    /// <summary>Set while the menu selects a button itself (no sound).</summary>
    public static bool Silent;

    GameObject accent;
    TMP_Text label;
    Color idleColor, litColor;
    Selectable selectable;

    public void Init(GameObject accentBar, TMP_Text labelText, Color idle, Color lit)
    {
        accent = accentBar;
        label = labelText;
        idleColor = idle;
        litColor = lit;
        selectable = GetComponent<Selectable>();
        bool selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
        Show(selected);
    }

    void OnEnable()
    {
        bool selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
        Show(selected);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (selectable == null || !selectable.IsInteractable() || EventSystem.current == null) return;
        if (EventSystem.current.currentSelectedGameObject != gameObject)
            EventSystem.current.SetSelectedGameObject(gameObject);
    }

    public void OnSelect(BaseEventData eventData)
    {
        Show(true);
        if (!Silent) MenuSound.Play(AudioConstants.UI.HOVER);
    }

    public void OnDeselect(BaseEventData eventData) => Show(false);

    void Show(bool selected)
    {
        if (accent != null) accent.SetActive(selected);
        if (label != null) label.color = selected ? litColor : idleColor;
    }
}

/// <summary>UI sounds of the menus, played only when the SoundEffectsManager has them (no « not found » warning).</summary>
public static class MenuSound
{
    public static void Play(string soundName)
    {
        SoundEffectsManager sfx = SoundEffectsManager.Instance;
        if (sfx == null || sfx.soundEffects == null) return;
        foreach (SoundEffect s in sfx.soundEffects)
        {
            if (s != null && s.soundName == soundName && s.audioClip != null)
            {
                sfx.PlaySound(s);
                return;
            }
        }
    }
}
