using UnityEngine;

/// <summary>
/// Settings for the NPC bodies built by <see cref="NPCAppearance"/>: which modular
/// character to assemble, which Animator drives it, and the odds that shape
/// the variety (helmets, beards, mixed armour colours, height).
/// Lives in Resources/ so every NPC (prefab, hand-placed, restored from a save)
/// finds it without a serialized reference.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/NPC Appearance Config", fileName = "NPCAppearanceConfig")]
public class NPCAppearanceConfig : ScriptableObject
{
    public const string ResourcePath = "NPCAppearanceConfig";

    [Header("Assets")]
    [Tooltip("Modular character holding every part (GanzSe 'Update 1_1' prefab): ARMOR PARTS / FACE DETAILS PARTS categories")]
    public GameObject modularCharacterPrefab;
    [Tooltip("Humanoid controller with Speed / LocoSpeed / MoveAnimSpeed / IsTalking parameters")]
    public RuntimeAnimatorController animatorController;

    [Header("Variety")]
    [Tooltip("Chance of a helmet (hides the face parts, like the pack's demo)")]
    [Range(0f, 1f)] public float helmetChance = 0.2f;
    [Tooltip("Helmet chance for guards / soldiers (role matched by guardRoleKeywords)")]
    [Range(0f, 1f)] public float guardHelmetChance = 0.8f;
    [Tooltip("Role words (lower case, accents removed) that make an NPC a guard")]
    public string[] guardRoleKeywords = { "garde", "securite", "soldat", "milic", "mercenaire", "sentinelle", "chasseur", "gardien", "patrouill" };
    [Range(0f, 1f)] public float facialHairChance = 0.4f;
    [Range(0f, 1f)] public float baldChance = 0.1f;
    [Tooltip("Chance that a woman NPC wears long hair (shoulder length or braid); never bald nor bearded")]
    [Range(0f, 1f)] public float femaleLongHairChance = 0.5f;
    [Tooltip("Chance that each armour piece picks its own colour instead of the outfit colour")]
    [Range(0f, 1f)] public float mixedColourChance = 0.25f;
    [Tooltip("Global body scale (the player body uses it too)")]
    [Min(0.1f)] public float bodyScale = 1.04f;
    [Tooltip("Per-NPC scale range, multiplied by bodyScale (height variety)")]
    public Vector2 scaleRange = new Vector2(0.93f, 1.07f);

    [Header("Body")]
    [Tooltip("Collider radius (m)")]
    [Min(0.1f)] public float colliderRadius = 0.3f;
    [Tooltip("Gap between the top of the head and the name label (m)")]
    [Min(0f)] public float nameMarginAboveHead = 0.25f;

    [Header("Animation")]
    // Locomotion cadence: UALLocomotion (blend tree thresholds at the clips' own speeds).
    [Tooltip("Head look-at weight toward the player while talking")]
    [Range(0f, 1f)] public float talkLookAtWeight = 0.9f;
    [Tooltip("NPCs also glance at the player within this distance (m), 0 = only in dialogue")]
    [Min(0f)] public float glanceDistance = 4f;

    static NPCAppearanceConfig cached;

    public static NPCAppearanceConfig Load()
    {
        if (cached == null) cached = Resources.Load<NPCAppearanceConfig>(ResourcePath);
        return cached;
    }
}
