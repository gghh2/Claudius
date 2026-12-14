using UnityEngine;
using TMPro;

/// <summary>
/// Name label above an NPC (world-space TextMeshPro, billboarded):
/// - small, thin font with a light outline (one shared material for all NPCs);
/// - size compensated with the camera distance (stays readable, never huge);
/// - fades out between <see cref="fadeStartDistance"/> and <see cref="maxDisplayDistance"/>;
/// - the interaction prompt ("[E] Parler / [B] Boutique") is a smaller second
///   line, shown only on the focused NPC (see <see cref="NPCInteractionFocus"/>),
///   other names nearby are dimmed;
/// - labels that overlap on screen are stacked: the nearest (or focused) one
///   keeps its place, the others are lifted just above it.
/// Height set by <see cref="NPCAppearance"/> from the model (<see cref="SetAnchorHeight"/>).
/// </summary>
public class NPCNameDisplay : MonoBehaviour
{
    [Header("Name Display Settings")]
    public GameObject nameDisplayPrefab; // Optionnel : préfab personnalisé
    [Tooltip("Label position above the pivot (overridden from the model height by NPCAppearance)")]
    public Vector3 nameOffset = new Vector3(0, 2.3f, 0);
    [Tooltip("Names fully faded out beyond this distance from the player (m)")]
    public float maxDisplayDistance = 15f;
    [Tooltip("Names start fading beyond this distance (m)")]
    public float fadeStartDistance = 10f;
    public bool alwaysShow = false;

    [Header("Text Settings")]
    [Tooltip("Font size at the reference camera distance")]
    public float fontSize = 1.8f;
    [Tooltip("Camera distance (m) at which the label has its nominal size")]
    public float referenceCameraDistance = 6f;
    [Tooltip("Size multiplier clamp: near (min) / far (max)")]
    public Vector2 distanceScaleRange = new Vector2(0.8f, 2f);
    [Range(0f, 1f)] public float dimmedAlpha = 0.45f;
    public Color textColor = Color.white;
    public bool useNPCColor = true; // Utilise la couleur du NPC

    const string PromptSizeTag = "<size=78%>";

    static Material sharedLabelMaterial;
    static readonly System.Collections.Generic.List<NPCNameDisplay> Active = new System.Collections.Generic.List<NPCNameDisplay>();
    static readonly System.Collections.Generic.List<Rect> Placed = new System.Collections.Generic.List<Rect>();
    static int resolvedFrame = -1;

    [Tooltip("Lift speed when labels stack / unstack (m/s)")]
    public float stackLiftSpeed = 1.5f;
    [Tooltip("Screen gap kept between stacked labels (px)")]
    public float stackGapPixels = 2f;

    float lift;          // current world lift applied to the label
    float targetLift;    // lift wanted by the overlap resolver
    float sortDistance;  // camera distance, for the resolver

    private GameObject nameDisplay;
    private TextMeshPro nameText;
    private Transform playerTransform;
    private Camera mainCamera;
    private NPC npcScript;
    private string displayName;
    private string prompt;
    private Color baseColor = Color.white;

    void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
    void OnDisable() { Active.Remove(this); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Active.Clear(); resolvedFrame = -1; }

    void Start()
    {
        npcScript = GetComponent<NPC>();
        mainCamera = Camera.main;

        PlayerControllerCC player = FindFirstObjectByType<PlayerControllerCC>();
        if (player != null) playerTransform = player.transform;

        CreateNameDisplay();
        Invoke(nameof(RefreshDisplayName), 0.1f); // le nom peut changer apres Start
    }

    void CreateNameDisplay()
    {
        if (nameDisplayPrefab != null)
        {
            nameDisplay = Instantiate(nameDisplayPrefab, transform.position + nameOffset, Quaternion.identity);
            nameDisplay.transform.SetParent(transform);
            nameText = nameDisplay.GetComponent<TextMeshPro>();
        }
        else
        {
            nameDisplay = new GameObject($"{gameObject.name}_NameDisplay");
            nameDisplay.transform.SetParent(transform);
            nameDisplay.transform.localPosition = nameOffset;
            nameText = nameDisplay.AddComponent<TextMeshPro>();
        }
        if (nameText == null) return;

        nameText.fontSize = fontSize;
        nameText.fontStyle = FontStyles.Normal;
        nameText.enableAutoSizing = false;
        nameText.alignment = TextAlignmentOptions.Bottom; // grows upward from the anchor
        nameText.textWrappingMode = TextWrappingModes.NoWrap;
        nameText.rectTransform.pivot = new Vector2(0.5f, 0f); // anchor = bottom of the text
        nameText.rectTransform.sizeDelta = new Vector2(6f, 1f);
        nameText.fontSharedMaterial = LabelMaterial(nameText.fontSharedMaterial);

        baseColor = useNPCColor && npcScript != null ? npcScript.npcColor : textColor;
        displayName = npcScript != null ? TextFormatter.FormatName(npcScript.npcName) : gameObject.name;
        ApplyText();
    }

    /// <summary>Thin face + light dark outline, created once from the font material.</summary>
    static Material LabelMaterial(Material fontMaterial)
    {
        if (sharedLabelMaterial != null || fontMaterial == null) return sharedLabelMaterial != null ? sharedLabelMaterial : fontMaterial;
        sharedLabelMaterial = new Material(fontMaterial) { name = "NPCLabel (runtime)" };
        Shader fullShader = Shader.Find("TextMeshPro/Distance Field");
        if (fullShader != null) sharedLabelMaterial.shader = fullShader;
        sharedLabelMaterial.SetFloat(ShaderUtilities.ID_FaceDilate, -0.08f);
        sharedLabelMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.18f);
        sharedLabelMaterial.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0f, 0f, 0f, 0.85f));
        sharedLabelMaterial.EnableKeyword(ShaderUtilities.Keyword_Outline);
        return sharedLabelMaterial;
    }

    void LateUpdate()
    {
        if (resolvedFrame == Time.frameCount) return;
        resolvedFrame = Time.frameCount;
        ResolveAll();
    }

    /// <summary>Updates every label (billboard, size, fade), then stacks the overlapping ones.</summary>
    static void ResolveAll()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        NPC focused = NPCInteractionFocus.Current;

        foreach (NPCNameDisplay label in Active) label.UpdateLabel(cam, focused);

        // Focused label first, then nearest first: they keep their place.
        Active.Sort((x, y) =>
        {
            bool fx = x.npcScript != null && x.npcScript == focused, fy = y.npcScript != null && y.npcScript == focused;
            if (fx != fy) return fx ? -1 : 1;
            return x.sortDistance.CompareTo(y.sortDistance);
        });

        Placed.Clear();
        foreach (NPCNameDisplay label in Active) label.Stack(cam);
    }

    void UpdateLabel(Camera cam, NPC focused)
    {
        if (nameDisplay == null) return;
        Transform camT = cam.transform;
        nameDisplay.transform.rotation = Quaternion.LookRotation(camT.forward);

        // Constant-ish screen size, clamped.
        Vector3 anchor = transform.position + nameOffset;
        sortDistance = Vector3.Distance(camT.position, anchor);
        float scale = Mathf.Clamp(sortDistance / referenceCameraDistance, distanceScaleRange.x, distanceScaleRange.y);
        Vector3 parentScale = transform.lossyScale;
        nameDisplay.transform.localScale = new Vector3(scale / Mathf.Max(1e-4f, parentScale.x),
                                                       scale / Mathf.Max(1e-4f, parentScale.y),
                                                       scale / Mathf.Max(1e-4f, parentScale.z));

        float alpha = 1f;
        if (!alwaysShow && playerTransform != null)
        {
            float d = Vector3.Distance(transform.position, playerTransform.position);
            alpha = 1f - Mathf.InverseLerp(fadeStartDistance, maxDisplayDistance, d);
        }
        if (focused != null && focused != npcScript) alpha *= dimmedAlpha;

        bool visible = alpha > 0.01f && nameDisplay.activeSelf;
        if (nameText != null && nameText.enabled != visible) nameText.enabled = visible;
        if (visible && nameText != null) nameText.alpha = alpha;
        if (!visible) sortDistance = float.MaxValue;
    }

    /// <summary>Lifts this label above the already placed labels it overlaps on screen.</summary>
    void Stack(Camera cam)
    {
        if (nameDisplay == null || nameText == null) return;
        targetLift = 0f;
        if (nameText.enabled && sortDistance < float.MaxValue)
        {
            Transform t = nameDisplay.transform;
            Vector3 basePos = transform.position + nameOffset;
            t.position = basePos;
            Bounds b = nameText.textBounds;
            if (b.size.y > 0f)
            {
                Vector3 lo = cam.WorldToScreenPoint(t.TransformPoint(new Vector3(b.min.x, b.min.y, 0f)));
                Vector3 hi = cam.WorldToScreenPoint(t.TransformPoint(new Vector3(b.max.x, b.max.y, 0f)));
                if (lo.z > 0f && hi.z > 0f)
                {
                    var rect = Rect.MinMaxRect(Mathf.Min(lo.x, hi.x), Mathf.Min(lo.y, hi.y), Mathf.Max(lo.x, hi.x), Mathf.Max(lo.y, hi.y));
                    float worldPerPixel = (b.size.y * t.lossyScale.y) / Mathf.Max(1f, rect.height);
                    // Move up past every placed label it touches (a few passes settle chains).
                    for (int pass = 0; pass < 4; pass++)
                    {
                        bool moved = false;
                        foreach (Rect other in Placed)
                        {
                            if (!rect.Overlaps(other)) continue;
                            float dy = other.yMax + stackGapPixels - rect.yMin;
                            rect.y += dy;
                            moved = true;
                        }
                        if (!moved) break;
                    }
                    targetLift = (rect.yMin - Mathf.Min(lo.y, hi.y)) * worldPerPixel;
                    Placed.Add(rect);
                }
            }
        }
        lift = Mathf.MoveTowards(lift, targetLift, stackLiftSpeed * Time.deltaTime);
        nameDisplay.transform.position = transform.position + nameOffset + cam.transform.up * lift;
    }

    void ApplyText()
    {
        if (nameText == null) return;
        nameText.text = string.IsNullOrEmpty(prompt) ? displayName : $"{displayName}\n{PromptSizeTag}{prompt}</size>";
        // The NPC colour is data (any value, sometimes dark blue): kept legible over the world.
        nameText.color = string.IsNullOrEmpty(prompt) ? UIThemeApplier.ReadableOnDark(baseColor) : Color.white;
    }

    /// <summary>Places the label at <paramref name="height"/> m above the pivot (called by NPCAppearance from the model height).</summary>
    public void SetAnchorHeight(float height)
    {
        nameOffset = new Vector3(0f, height, 0f);
        if (nameDisplay != null) nameDisplay.transform.localPosition = nameOffset;
    }

    /// <summary>Second, smaller line (interaction prompt); null or empty to clear.</summary>
    public void SetPrompt(string promptText)
    {
        prompt = promptText;
        ApplyText();
    }

    public void SetNameColor(Color newColor)
    {
        baseColor = newColor;
        ApplyText();
    }

    /// <summary>Replaces the displayed name (formatted).</summary>
    public void SetDisplayName(string newName)
    {
        displayName = TextFormatter.FormatName(newName);
        ApplyText();
    }

    /// <summary>Re-reads the name and colour from the NPC component.</summary>
    public void RefreshDisplayName()
    {
        if (npcScript == null) return;
        displayName = TextFormatter.FormatName(npcScript.npcName);
        if (useNPCColor) baseColor = npcScript.npcColor;
        ApplyText();
    }

    // Cache temporairement le nom (utile pendant les dialogues)
    public void HideName()
    {
        if (nameDisplay != null) nameDisplay.SetActive(false);
    }

    public void ShowName()
    {
        if (nameDisplay != null) nameDisplay.SetActive(true);
    }
}
