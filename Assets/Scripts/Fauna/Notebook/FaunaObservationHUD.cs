using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Discreet observation gauge at the bottom of the screen (« Observation :
/// vélociraptor... ») and toasts when the notebook gets a page or an update.
/// HUD chrome: shared <see cref="UITheme"/> look (not the notebook's paper style).
/// Lives on the FaunaNotebook object; builds its own Canvas.
/// </summary>
public class FaunaObservationHUD : MonoBehaviour
{
    const int SortingOrder = 5;

    FaunaObservationTracker tracker;
    GameObject root;
    CanvasGroup group;
    TextMeshProUGUI label;
    Image fill;
    GameObject bar;

    void Start()
    {
        tracker = GetComponent<FaunaObservationTracker>();
        BuildUI();
        FaunaNotebook.EntryUpdated += OnEntryUpdated;
    }

    void OnDestroy()
    {
        FaunaNotebook.EntryUpdated -= OnEntryUpdated;
        if (root != null) Destroy(root);
    }

    void Update()
    {
        if (root == null || tracker == null) return;
        bool status = tracker.Target != null && tracker.CurrentStatus != FaunaObservationTracker.Status.Idle;
        bool cue = !status && !string.IsNullOrEmpty(tracker.Cue) && Time.time < tracker.CueUntil;
        bool show = status || cue;
        float targetAlpha = show ? 1f : 0f;
        group.alpha = Mathf.MoveTowards(group.alpha, targetAlpha, Time.unscaledDeltaTime * 4f);
        if (!show) return;

        UITheme theme = UITheme.Current;
        string key = ControlsReference.KeyName(FaunaObservationTracker.ObserveKey);
        if (cue)
        {
            // Heard, not seen (BUG-20261215-143815): a hint, never a note.
            bar.SetActive(false);
            label.text = tracker.Cue;
            label.color = theme.textMuted;
            return;
        }
        bool known = FaunaNotebook.Instance != null && FaunaNotebook.Instance.Knows(tracker.TargetSpecies);
        string subject = known ? CreatureSpecies.SingularName(tracker.TargetSpecies) : "créature inconnue";
        // What this observation will add (a new species needs no explanation).
        string novelty = known && !string.IsNullOrEmpty(tracker.Novelty) ? $" ({tracker.Novelty})" : "";
        bar.SetActive(tracker.CurrentStatus != FaunaObservationTracker.Status.Known
                      && tracker.CurrentStatus != FaunaObservationTracker.Status.Spotted);
        switch (tracker.CurrentStatus)
        {
            case FaunaObservationTracker.Status.Spotted:
                label.text = $"Quelque chose bouge…  [{GameInput.Label(GameAction.Observe, key)}] (maintenir) Observer";
                label.color = theme.textMuted;
                break;
            case FaunaObservationTracker.Status.Unclear:
                label.text = $"Observation : {subject} — trop loin ou mal cadré : approchez-vous et centrez-le";
                label.color = theme.textMuted;
                break;
            case FaunaObservationTracker.Status.Known:
                label.text = $"{FaunaSpeciesRegistry.DisplayName(tracker.TargetSpecies)} : déjà noté dans le carnet";
                label.color = theme.textMuted;
                break;
            case FaunaObservationTracker.Status.Noticed:
                label.text = $"Observation : {subject}{novelty} — il vous a repéré...";
                label.color = theme.accentWarning;
                break;
            case FaunaObservationTracker.Status.Danger:
                label.text = $"{FaunaSpeciesRegistry.DisplayName(tracker.TargetSpecies)} en chasse — trop dangereux pour l'observer !";
                label.color = theme.accentError;
                break;
            default:
                label.text = $"Observation : {subject}{novelty}...";
                label.color = theme.textPrimary;
                break;
        }
        fill.fillAmount = tracker.Progress;
    }

    void OnEntryUpdated(CreatureSpeciesId species, bool isNew)
    {
        if (NotificationManager.Instance == null) return;
        FaunaNotebookEntry entry = FaunaNotebook.Instance != null ? FaunaNotebook.Instance.Find(species) : null;
        if (entry == null) return;
        string name = FaunaSpeciesRegistry.DisplayName(species);
        int reward = FaunaNotebook.Instance.LastReward;
        string bonus = reward > 0 ? $"  +{reward} cr" : "";
        if (isNew)
            NotificationManager.Instance.ShowSuccess($"Nouvelle esquisse : {name} — carnet de faune ({GameInput.Label(GameAction.FaunaNotebook, "K")}){bonus}");
        else if (tracker != null && tracker.LastNoveltySpecies == species && !string.IsNullOrEmpty(tracker.LastNovelty))
            NotificationManager.Instance.ShowInfo($"Carnet de faune : {name} — {tracker.LastNovelty}{bonus}");
        else
            NotificationManager.Instance.ShowInfo($"Carnet de faune : {name} ({entry.sightings} observations){bonus}");
    }

    void BuildUI()
    {
        UITheme theme = UITheme.Current;
        root = new GameObject("FaunaObservationHUD");
        DontDestroyOnLoad(root);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        theme.StyleScaler(root.AddComponent<CanvasScaler>());
        group = root.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;

        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(root.transform, false);
        var prt = (RectTransform)panel.transform;
        prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0f);
        prt.pivot = new Vector2(0.5f, 0f);
        prt.anchoredPosition = new Vector2(0f, 150f);
        prt.sizeDelta = new Vector2(640f, 64f);
        Image background = panel.GetComponent<Image>();
        theme.StyleCard(background, theme.hudColor, UIAccent.Fauna);
        background.raycastTarget = false;

        label = theme.CreateText(panel.transform, "Label", UITextRole.Body);
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        var lrt = label.rectTransform;
        lrt.anchorMin = new Vector2(0f, 0.35f);
        lrt.anchorMax = new Vector2(1f, 1f);
        lrt.offsetMin = new Vector2(16f, 0f);
        lrt.offsetMax = new Vector2(-16f, -2f);

        var barBg = new GameObject("Bar", typeof(RectTransform), typeof(Image));
        bar = barBg;
        barBg.transform.SetParent(panel.transform, false);
        var brt = (RectTransform)barBg.transform;
        brt.anchorMin = new Vector2(0.06f, 0.16f);
        brt.anchorMax = new Vector2(0.94f, 0.16f);
        brt.sizeDelta = new Vector2(0f, theme.accentThickness);
        Image barImage = barBg.GetComponent<Image>();
        barImage.color = new Color(theme.textMuted.r, theme.textMuted.g, theme.textMuted.b, 0.25f);
        barImage.raycastTarget = false;

        var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fillGo.transform.SetParent(barBg.transform, false);
        var frt = (RectTransform)fillGo.transform;
        frt.anchorMin = Vector2.zero;
        frt.anchorMax = Vector2.one;
        frt.offsetMin = frt.offsetMax = Vector2.zero;
        fill = fillGo.GetComponent<Image>();
        fill.sprite = FaunaNotebookStyle.WhiteSprite;
        fill.type = Image.Type.Filled;
        fill.fillMethod = Image.FillMethod.Horizontal;
        fill.color = theme.accentFauna;
        fill.fillAmount = 0f;
        fill.raycastTarget = false;
    }
}
