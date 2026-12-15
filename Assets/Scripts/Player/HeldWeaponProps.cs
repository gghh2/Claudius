using UnityEngine;

/// <summary>
/// Models of the weapons held by the player (<see cref="PlayerHeldWeapon"/>), with how each sits
/// in the fist. One asset in Resources (<see cref="ResourcePath"/>) so the build carries the
/// references; no asset path is read at runtime. A missing asset or model falls back to the
/// primitive props (<see cref="NPCChoreTools"/>).
/// Tool space of the fist (<see cref="NPCChoreTools.Attach"/>): grip at the origin, blade out of the
/// top of the fist along +Z, edge toward the fingers along +Y.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Held Weapon Props", fileName = "HeldWeaponProps")]
public class HeldWeaponProps : ScriptableObject
{
    public const string ResourcePath = "Player/HeldWeaponProps";

    [Header("Knife")]
    [Tooltip("Knife model (Gardening Tools pack, Knife_001). Its colliders and rigidbody are removed when held.")]
    public GameObject knifePrefab;
    [Tooltip("Model position in the fist's tool space (metres): moves the handle centre onto the grip.")]
    public Vector3 knifeGripOffset = Vector3.zero;
    [Tooltip("Model rotation in the fist's tool space (degrees): blade along +Z, edge along +Y.")]
    public Vector3 knifeGripEuler = new Vector3(300f, 160f, 270f); // Knife_001: blade forward, down and out from the thigh
    [Tooltip("Uniform scale of the model (the source knife is 48 cm long; 0.6 = 29 cm).")]
    public float knifeScale = 0.6f;

    [Header("Spear — Prefabs/Props/Weapons/Spear (prehistoric spear, CC0). Empty = primitive spear")]
    [Tooltip("The one place the spear model is referenced: the player's spear (hand and back), the fish spear, " +
             "the NPC hunters' spear and the thrown spear. Prefab space: grip at the origin, tip along +Z (1.9 m long).")]
    public NPCToolProps.Entry spear = new NPCToolProps.Entry();
    [Tooltip("Spear point in the prefab's space (metres): the thrown spear sticks by it.")]
    public Vector3 spearTip = new Vector3(0f, 0f, 1.48f);

    [Header("Bow — Prefabs/Props/Weapons/HuntingBow (recurve bow, CC-BY Harry McNeill). Empty = no bow shown")]
    [Tooltip("The bow in hand (left fist) when equipped, and on the back. Prefab space: grip at the origin, " +
             "limbs along ±Z, string toward −Y (the archer).")]
    public NPCToolProps.Entry bow = new NPCToolProps.Entry();

    [Header("Arrow — Prefabs/Props/Weapons/Arrow (CC-BY Teslov). Empty = primitive shaft")]
    [Tooltip("The arrow in flight and stuck. Projectile space: point at the origin, shaft toward −Z (0.75 m).")]
    public NPCToolProps.Entry arrow = new NPCToolProps.Entry();

    static HeldWeaponProps cached;
    static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; loaded = false; }

    /// <summary>The asset from Resources, or null (primitives are used then).</summary>
    public static HeldWeaponProps Load()
    {
        if (!loaded)
        {
            loaded = true;
            cached = Resources.Load<HeldWeaponProps>(ResourcePath);
        }
        return cached;
    }
}
