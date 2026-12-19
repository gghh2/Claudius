using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Name label of an NPC (BUG-20261217-222403), drawn on screen and shown only when it matters:
/// - only for the NPC looked at (<see cref="NPCLookTarget"/>: nearest the aim point, small cone, 12 m, in plain
///   view), or for the interaction focus (<see cref="NPCInteractionFocus"/>) when there is one, so the name on
///   screen is always the NPC that E talks to. It fades in and out. Around the fire, one name, not five;
/// - the interaction prompt (« [E] Parler   [B] Boutique ») is a smaller second line (<see cref="SetPrompt"/>);
/// - a quest ready to hand in (<see cref="SetQuestMarker"/>) shows a « ? » even when not looked at, from farther;
///   an NPC with a real need who wants a word (<see cref="SetOfferMarker"/>, <see cref="NPCErrandBoard"/>) a smaller,
///   softer « ! » the same way (the « ? » wins);
/// - a discreet dark plate in the theme font, white text; a thin line under the name in the colour of what the
///   NPC's hamlet thinks of the player (<see cref="ReputationGauge.ColorFor"/>), none when neutral;
/// - in the screen overlay canvas of the speech bubbles (<see cref="SpeechBubbles.GetOverlay"/>): a world-space
///   text writes no depth and the fog and clouds composite (<see cref="AtmosphereRenderFeature"/>, after the
///   transparents) washed it out against the sky. Bounded size, kept inside the screen;
/// - the speaker's bubble sits above it (<see cref="TryGetScreenTop"/>, read by <see cref="SpeechBubble"/>);
/// - hidden while a panel or a dialogue is open, during a time-lapse and while the NPC debug overlay (Tab)
///   shows its own panels (<see cref="SpeechBubbles.HiddenByUI"/>).
/// Height set by <see cref="NPCAppearance"/> from the model (<see cref="SetAnchorHeight"/>); follows the head
/// down when the NPC sits or lies.
/// </summary>
public class NPCNameDisplay : MonoBehaviour
{
    [Header("Name Display Settings")]
    [Tooltip("Unused since the label is drawn on screen (kept for the serialized data)")]
    public GameObject nameDisplayPrefab;
    [Tooltip("Label position above the pivot (overridden from the model height by NPCAppearance)")]
    public Vector3 nameOffset = new Vector3(0, 2.3f, 0);
    [Tooltip("The quest « ? » shows within this distance × 2.5 of the player (m)")]
    public float maxDisplayDistance = 15f;
    [Tooltip("Unused (kept for the serialized data)")]
    public float fadeStartDistance = 10f;
    [Tooltip("Always show the name, looked at or not")]
    public bool alwaysShow = false;

    [Header("Text Settings")]
    [Tooltip("Unused since the label is drawn on screen (kept for the serialized data and CharacterSetupMenu)")]
    public float fontSize = 1.8f;
    [Tooltip("Unused (kept for the serialized data)")]
    public float referenceCameraDistance = 6f;
    [Tooltip("Unused (kept for the serialized data)")]
    public Vector2 distanceScaleRange = new Vector2(0.8f, 2f);
    [Range(0f, 1f), Tooltip("Unused (kept for the serialized data)")]
    public float dimmedAlpha = 0.45f;
    [Tooltip("Unused: the name is drawn in the theme text colour (kept for the serialized data)")]
    public Color textColor = Color.white;
    [Tooltip("Unused: NPC colours are random data, often illegible (kept for the serialized data)")]
    public bool useNPCColor = true;
    [Tooltip("Unused (kept for the serialized data)")]
    public float stackLiftSpeed = 1.5f;
    [Tooltip("Unused (kept for the serialized data)")]
    public float stackGapPixels = 2f;

    // Screen label, in canvas units (1080-high reference of the SpeechBubbles canvas).
    const float NameFontSize = 18f;
    const string PromptSizeTag = "<size=80%>";
    const string TradeSizeTag = "<size=78%>";
    const string MarkerSizeTag = "<size=140%>";
    const string OfferSizeTag = "<size=115%>";
    const float PadX = 9f, PadY = 3f;
    const float ReferenceDistance = 7f;
    const float MinScale = 0.85f, MaxScale = 1.1f;
    const float ScreenMargin = 12f;
    const float FadeInSpeed = 1f / 0.15f, FadeOutSpeed = 1f / 0.25f;   // alpha per second (real time)
    const float PlateAlpha = 0.7f;
    const float RelationLineHeight = 2f;
    const float RelationRefresh = 2f;
    /// <summary>The quest « ? » reads from farther than a looked-at name.</summary>
    const float MarkerRangeFactor = 2.5f;

    // Follows the head down when the NPC sits or lies (vigil at the fire, sleep): the offset is
    // a standing height, so the label drops by how much lower the head is than its standing height.
    const float HeadDropDeadZone = 0.15f;   // walking bob and small bends: no move
    const float HeadLookupInterval = 2f;    // the model can be swapped (NPCAppearance)
    const float StandingLabelAboveHeadBone = 0.4f; // name margin (0.25) + skull above the head bone
    Transform headBone;
    float standingHeadHeight;               // highest head height seen above the pivot
    float nextHeadLookup;
    float headDrop;                         // smoothed drop applied to the label
    int anchorFrame = -1;
    Vector3 anchorCache;

    static readonly List<NPCNameDisplay> Active = new List<NPCNameDisplay>();

    /// <summary>The enabled labels (candidates of <see cref="NPCLookTarget"/>).</summary>
    public static IReadOnlyList<NPCNameDisplay> ActiveLabels => Active;

    RectTransform root;
    CanvasGroup group;
    TextMeshProUGUI label;
    Image relationLine;
    NPC npcScript;
    Transform playerTransform;
    string displayName;
    string prompt;
    string knownTrade;        // the NPC's trade once the traveller knows it (NPCKnownTrade), else null
    bool questMarker;
    bool offerMarker;         // « ! » of a need (NPCErrandBoard)
    bool nameHidden;          // HideName (dialogue)
    bool textNamed;           // the text holds the name (else the « ? » alone)
    bool textDirty = true;
    float alpha;
    float nextRelation;
    int talkBoardVersion;     // NetTalkBoard.Version shown (lot mp_dialogue2; always 0 in solo)
    Rect restRect;            // canvas units, last placement

    /// <summary>The NPC of this label (null for a label put on a plain object).</summary>
    public NPC Npc => npcScript;

    /// <summary>May be the NPC looked at (enabled, not hidden for a dialogue).</summary>
    public bool CanBeLooked => isActiveAndEnabled && !nameHidden;

    /// <summary>Top of the head (the label anchor, follows the head down), for the aim test.</summary>
    public Vector3 HeadPoint => AnchorPosition();

    void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }

    void OnDisable()
    {
        Active.Remove(this);
        alpha = 0f;
        if (root != null) root.gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject); // lives in the overlay canvas, not under the NPC
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Active.Clear(); }

    void Start()
    {
        npcScript = GetComponent<NPC>();
        // Distance rule of the « ? » only (existing access point, see CLAUDE.md « prêt pour le multi »).
        PlayerControllerCC player = PlayerRegistry.Local;
        if (player != null) playerTransform = player.transform;
        displayName = npcScript != null ? TextFormatter.FormatName(npcScript.npcName) : gameObject.name;
        textDirty = true;
        Invoke(nameof(RefreshDisplayName), 0.1f); // le nom peut changer apres Start
    }

    void Build()
    {
        SpeechBubbles.GetOverlay(out RectTransform parent, out _, out _);
        if (parent == null) return;
        UITheme theme = UITheme.Current;
        var go = new GameObject($"{gameObject.name}_NameLabel", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        go.transform.SetAsFirstSibling(); // under the speech bubbles
        root = (RectTransform)go.transform;
        root.anchorMin = root.anchorMax = Vector2.zero;
        root.pivot = new Vector2(0.5f, 0f); // anchoredPosition = bottom centre, in canvas units

        group = go.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        group.alpha = 0f;

        var plate = go.AddComponent<Image>();
        plate.sprite = SpeechBubble.PlateSprite();
        plate.type = Image.Type.Sliced;
        Color background = theme.toastColor;
        background.a = PlateAlpha;
        plate.color = background;
        plate.raycastTarget = false;

        var fitter = go.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var layout = go.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(Mathf.RoundToInt(PadX), Mathf.RoundToInt(PadX), Mathf.RoundToInt(PadY), Mathf.RoundToInt(PadY));
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        var textGo = new GameObject("Text", typeof(RectTransform));
        textGo.transform.SetParent(go.transform, false);
        label = textGo.AddComponent<TextMeshProUGUI>();
        if (theme.font != null) label.font = theme.font;
        label.fontSize = NameFontSize;
        label.color = theme.textPrimary;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;

        // Relation line: along the bottom of the plate, outside the layout.
        var lineGo = new GameObject("Relation", typeof(RectTransform), typeof(LayoutElement));
        lineGo.transform.SetParent(go.transform, false);
        lineGo.GetComponent<LayoutElement>().ignoreLayout = true;
        relationLine = lineGo.AddComponent<Image>();
        relationLine.raycastTarget = false;
        RectTransform lr = relationLine.rectTransform;
        lr.anchorMin = new Vector2(0f, 0f);
        lr.anchorMax = new Vector2(1f, 0f);
        lr.pivot = new Vector2(0.5f, 0f);
        lr.offsetMin = new Vector2(PadX, 1f);
        lr.offsetMax = new Vector2(-PadX, 1f + RelationLineHeight);
        relationLine.enabled = false;

        go.SetActive(false);
        textDirty = true;
    }

    void LateUpdate()
    {
        Camera cam = Camera.main;
        bool named = alwaysShow || IsNamedNow();
        bool marker = !named && (questMarker || offerMarker) && InMarkerRange();
        bool want = (named || marker) && !nameHidden && !SpeechBubbles.HiddenByUI() && cam != null;

        if (!want && alpha <= 0f)
        {
            if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
            return;
        }
        if (root == null) Build();
        if (root == null) return;
        if (want && !root.gameObject.activeSelf) root.gameObject.SetActive(true); // the layout runs only when active

        // While it fades out it keeps its last text (no jump to the « ? » alone).
        if (want && textNamed != named) { textNamed = named; textDirty = true; }
        if (textDirty) ApplyText();
        if (textNamed && Time.unscaledTime >= nextRelation) RefreshRelation();

        bool placed = cam != null && Place(cam);
        if (!placed) alpha = 0f; // behind the camera: gone at once
        else alpha = Mathf.MoveTowards(alpha, want ? 1f : 0f, (want ? FadeInSpeed : FadeOutSpeed) * Time.unscaledDeltaTime);
        group.alpha = alpha;
        bool active = alpha > 0f || want;
        if (root.gameObject.activeSelf != active) root.gameObject.SetActive(active);
    }

    /// <summary>The name shows: interaction focus if any (first person: its line is under the reticle), else the NPC looked at.</summary>
    bool IsNamedNow()
    {
        if (nameHidden) return false;
        NPC focus = NPCInteractionFocus.Current;
        if (focus != null)
            return npcScript != null && focus == npcScript && !InteractionAim.FirstPerson;
        return NPCLookTarget.Looked == this;
    }

    bool InMarkerRange()
    {
        if (playerTransform == null) return true;
        float range = maxDisplayDistance * MarkerRangeFactor;
        return (transform.position - playerTransform.position).sqrMagnitude <= range * range;
    }

    /// <summary>Screen placement over the head, bounded size, inside the screen; false when behind the camera.</summary>
    bool Place(Camera cam)
    {
        Vector3 world = AnchorPosition();
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z <= cam.nearClipPlane) return false;
        SpeechBubbles.GetOverlay(out _, out float canvasScale, out Vector2 canvasSize);

        float distance = Vector3.Distance(cam.transform.position, world);
        float scale = Mathf.Clamp(ReferenceDistance / Mathf.Max(0.1f, distance), MinScale, MaxScale);
        root.localScale = new Vector3(scale, scale, 1f);

        Vector2 size = root.rect.size * scale;
        Vector2 p = new Vector2(sp.x, sp.y) / Mathf.Max(0.0001f, canvasScale);
        float minX = ScreenMargin + size.x * 0.5f, maxX = canvasSize.x - ScreenMargin - size.x * 0.5f;
        float x = maxX < minX ? canvasSize.x * 0.5f : Mathf.Clamp(p.x, minX, maxX);
        float y = Mathf.Clamp(p.y, ScreenMargin, Mathf.Max(ScreenMargin, canvasSize.y - ScreenMargin - size.y));
        root.anchoredPosition = new Vector2(x, y);
        restRect = new Rect(x - size.x * 0.5f, y, size.x, size.y);
        return true;
    }

    /// <summary>
    /// Top of the label on screen (canvas units of <see cref="SpeechBubbles.GetOverlay"/>) and its current opacity,
    /// for the speech bubble to sit above it; false when the label is not shown.
    /// </summary>
    public bool TryGetScreenTop(out float top, out float opacity)
    {
        top = 0f;
        opacity = alpha;
        if (root == null || !root.gameObject.activeSelf || alpha <= 0.01f) return false;
        top = restRect.yMax;
        return true;
    }

    void ApplyText()
    {
        textDirty = false;
        if (label == null) return;
        UITheme theme = UITheme.Current;
        string marker = questMarker
            ? $"{MarkerSizeTag}<color=#{UIThemeApplier.Hex(theme.accentQuest)}><b>?</b></color></size>"
            : offerMarker
                ? $"{OfferSizeTag}<color=#{UIThemeApplier.Hex(theme.accentQuest)}CC><b>!</b></color></size>"
                : "";
        if (!textNamed)
        {
            label.text = marker;
            if (relationLine != null) relationLine.enabled = false;
        }
        else
        {
            string text = displayName ?? "";
            knownTrade = NPCKnownTrade.Of(npcScript);
            if (!string.IsNullOrEmpty(knownTrade))   // F7 BUG-20261218-104451: the trade, once known
                text += $"\n{TradeSizeTag}<i><color=#{UIThemeApplier.Hex(theme.textMuted)}>{knownTrade}</color></i></size>";
            talkBoardVersion = NetTalkBoard.Version;
            string busy = NetTalkBoard.NpcLine(npcScript != null ? npcScript.npcName : null);   // another player talks to it (lot mp_dialogue2)
            if (busy != null) text += $"\n{TradeSizeTag}<i><color=#{UIThemeApplier.Hex(theme.textMuted)}>{busy}</color></i></size>";
            if (!string.IsNullOrEmpty(prompt))
                text += $"\n{PromptSizeTag}<color=#{UIThemeApplier.Hex(theme.textMuted)}>{prompt}</color></size>";
            label.text = string.IsNullOrEmpty(marker) ? text : marker + "\n" + text;
            nextRelation = 0f;
        }
        LayoutRebuilder.ForceRebuildLayoutImmediate(root);
    }

    /// <summary>Line under the name: what the NPC's hamlet (plus its own bias) thinks of the player; none when neutral.</summary>
    void RefreshRelation()
    {
        nextRelation = Time.unscaledTime + RelationRefresh;
        if (NPCKnownTrade.Of(npcScript) != knownTrade) textDirty = true;   // met since (dialogue), or a new trade
        if (NetTalkBoard.Version != talkBoardVersion) textDirty = true;   // someone started / stopped talking to it (lot mp_dialogue2)
        if (relationLine == null) return;
        ReputationTier tier = npcScript != null && !string.IsNullOrEmpty(npcScript.npcName)
            ? HamletReputation.TierOf(HamletReputation.Perceived(npcScript.npcName))
            : ReputationTier.Neutral;
        bool show = tier != ReputationTier.Neutral;
        relationLine.enabled = show;
        if (show) relationLine.color = ReputationGauge.ColorFor(tier);
    }

    /// <summary>Label anchor: the standing offset, lowered by how much the head is below its standing height.</summary>
    Vector3 AnchorPosition()
    {
        if (anchorFrame == Time.frameCount) return anchorCache;
        anchorFrame = Time.frameCount;
        if (headBone == null && Time.time >= nextHeadLookup)
        {
            nextHeadLookup = Time.time + HeadLookupInterval;
            Animator animator = GetComponentInChildren<Animator>();
            if (animator != null && animator.isHuman) headBone = animator.GetBoneTransform(HumanBodyBones.Head);
            // Seed from the label offset (head top + margin, measured standing by NPCAppearance), so an
            // NPC first seen seated already drops; the highest head height seen then refines it.
            standingHeadHeight = Mathf.Max(0f, nameOffset.y - StandingLabelAboveHeadBone);
        }
        float wanted = 0f;
        if (headBone != null)
        {
            float height = headBone.position.y - transform.position.y;
            standingHeadHeight = Mathf.Max(standingHeadHeight, height);
            float drop = standingHeadHeight - height;
            wanted = drop > HeadDropDeadZone ? drop : 0f;
        }
        headDrop = Mathf.MoveTowards(headDrop, wanted, 3f * Time.deltaTime);
        anchorCache = transform.position + nameOffset - Vector3.up * headDrop;
        return anchorCache;
    }

    /// <summary>Places the label at <paramref name="height"/> m above the pivot (called by NPCAppearance from the model height).</summary>
    public void SetAnchorHeight(float height)
    {
        nameOffset = new Vector3(0f, height, 0f);
        headBone = null;            // new model: look its head up again
        nextHeadLookup = 0f;
    }

    /// <summary>Shows / hides the « ? » of a quest ready to hand in (<see cref="NPCQuestTurnIn"/>).</summary>
    public void SetQuestMarker(bool show)
    {
        if (questMarker == show) return;
        questMarker = show;
        textDirty = true;
    }

    /// <summary>Shows / hides the discreet « ! » of an NPC who wants a word about a need (<see cref="NPCErrandBoard"/>).</summary>
    public void SetOfferMarker(bool show)
    {
        if (offerMarker == show) return;
        offerMarker = show;
        textDirty = true;
    }

    /// <summary>Second, smaller line (interaction prompt); null or empty to clear.</summary>
    public void SetPrompt(string promptText)
    {
        if (prompt == promptText) return;
        prompt = promptText;
        textDirty = true;
    }

    /// <summary>Kept for callers: the name is drawn in the theme colour (NPC colours are random data).</summary>
    public void SetNameColor(Color newColor) { }

    /// <summary>Replaces the displayed name (formatted).</summary>
    public void SetDisplayName(string newName)
    {
        displayName = TextFormatter.FormatName(newName);
        textDirty = true;
    }

    /// <summary>Re-reads the name from the NPC component.</summary>
    public void RefreshDisplayName()
    {
        if (npcScript == null) return;
        displayName = TextFormatter.FormatName(npcScript.npcName);
        textDirty = true;
    }

    /// <summary>Hides the name (during a dialogue with this NPC), until <see cref="ShowName"/>.</summary>
    public void HideName() { nameHidden = true; }

    public void ShowName() { nameHidden = false; }
}
