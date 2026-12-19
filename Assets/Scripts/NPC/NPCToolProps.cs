using UnityEngine;

/// <summary>
/// Models of the chore tools carried by NPCs (<see cref="NPCChoreTools"/>), with how each sits in
/// the fist. One asset in Resources (<see cref="ResourcePath"/>) so the build carries the
/// references; no asset path is read at runtime. Built by the editor menu
/// « Tools/Claudius/Characters/NPC - Tool Props ». A missing asset or model (some packs are kept
/// out of the repository) falls back to the primitive tool.
/// Tool space of the fist (<see cref="NPCChoreTools.Attach"/>): grip at the origin, handle out of
/// the top of the fist along +Z, blade / edge toward the fingers along +Y. The basket hangs from
/// its handle along +Y. The night lantern is apart: it hangs from the fist on a pendulum
/// (<see cref="NPCLanterns"/>), so its entry is read in that hanging space.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/NPC Tool Props", fileName = "NPCToolProps")]
public class NPCToolProps : ScriptableObject
{
    public const string ResourcePath = "NPC/NPCToolProps";

    [System.Serializable]
    public class Entry
    {
        [Tooltip("Tool model. Its colliders and rigidbody are removed when held. Empty = primitive tool.")]
        public GameObject prefab;
        [Tooltip("Model position in the fist's tool space (metres): moves the handle onto the grip.")]
        public Vector3 gripOffset = Vector3.zero;
        [Tooltip("Model rotation in the fist's tool space (degrees).")]
        public Vector3 gripEuler = Vector3.zero;
        [Tooltip("Uniform scale of the model.")]
        public float scale = 1f;
    }

    [Header("Axe (wood chores) — Gardening Tools, Axe_001")]
    public Entry axe = new Entry();
    [Header("Sickle (vegetable beds) — Gardening Tools, Sickle_001")]
    public Entry sickle = new Entry();
    [Header("Basket (picking, left hand) — 3D model Pack Baskets, Basket_01_light (pack not in the repository)")]
    public Entry basket = new Entry();
    [Header("Hide scraper (hide racks) — Gardening Tools, Knife_003 (broad blade)")]
    public Entry scraper = new Entry { gripOffset = new Vector3(0f, 0f, 0.03f), gripEuler = new Vector3(90f, 90f, 0f), scale = 0.5f };

    // Long tools (corvees2). The pack's models stand upright, head at the bottom: gripEuler (90,0,0) lays
    // the handle along +Z, the menu sets gripOffset so the fist holds the handle part-way up.
    [Header("Broom (sweeping) — Gardening Tools, Broom_001")]
    public Entry broom = new Entry { gripEuler = new Vector3(90f, 0f, 0f) };
    [Header("Rake (vegetable beds) — Gardening Tools, Rake_002")]
    public Entry rake = new Entry { gripEuler = new Vector3(90f, 0f, 0f) };
    [Header("Pitchfork (hay, pens) — Gardening Tools, Pitchfork_001")]
    public Entry pitchfork = new Entry { gripEuler = new Vector3(90f, 0f, 0f) };
    [Header("Scythe (tall grass) — Gardening Tools, Scythe_001")]
    public Entry scythe = new Entry { gripEuler = new Vector3(90f, 0f, 0f) };

    // outils_pnj: the artisans' hammer (smith at the anvil, wheelwright at the wheel), taken where it lies (WorldTools).
    [Header("Hammer (smith, wheelwright) — Blacksmith's Tools Hammer, else Gardening Tools Hammer_001")]
    [Tooltip("Filled by the menu: handle along +Z, head out of the top of the fist, about 40 cm long. The hammer laid on the anvil is this model at this scale.")]
    public Entry hammer = new Entry();

    [Header("Gestures and artisans' work (outils_pnj) — UAL clips, filled by the menu")]
    [Tooltip("Taking / putting down a tool lying low (ground): PickUp_Kneeling.")]
    public AnimationClip pickUpLow;
    [Tooltip("Taking / putting down a tool at hand height (bench, anvil, leaning on a wall): PickUp_Table.")]
    public AnimationClip pickUpHigh;
    [Tooltip("The smith's hammer blows at the anvil: TreeChopping_Loop (the woodpile's downward swing).")]
    public AnimationClip smithWork;
    [Tooltip("The wheelwright kneeling at a cart wheel: Fixing_Kneeling.")]
    public AnimationClip wheelWork;

    [Header("Fishing rod (SPEC_peche) — Prefabs/Props/Fishing/FishingRod (CC-BY-NC: replace before any commercial release). Empty = branch rod")]
    [Tooltip("The one place the rod model is referenced: player and NPC fishers both hold it. Prefab space: grip at the origin, tip along +Z.")]
    public Entry rod = new Entry { gripEuler = new Vector3(-10f, 0f, 180f) };   // raised ~25°, reel under the fist
    [Tooltip("Tip of the rod in the prefab's space (metres): the line starts there.")]
    public Vector3 rodTip = new Vector3(0f, 0f, 1.6f);

    [Header("Lantern carried at night (NPCLanterns) — our Hand_Lantern (Prefabs/Props/Rustic). Empty = glowing bulb")]
    [Tooltip("Hangs from the fist and swings: offset / euler / scale are in the hanging space (origin = the fist, -Y = down).")]
    public Entry lantern = new Entry();
    [Tooltip("Where the flame is, in the hanging space (metres): the lantern's light sits there.")]
    public Vector3 lanternFlame = new Vector3(0f, -0.22f, 0f);

    /// <summary>Held model of a tool laid in the world (<see cref="WorldTools"/>), or null.</summary>
    public Entry EntryFor(ToolKind kind)
    {
        switch (kind)
        {
            case ToolKind.Axe: return axe;
            case ToolKind.Sickle: return sickle;
            case ToolKind.Scraper: return scraper;
            case ToolKind.Broom: return broom;
            case ToolKind.Rake: return rake;
            case ToolKind.Pitchfork: return pitchfork;
            case ToolKind.Scythe: return scythe;
            case ToolKind.Hammer: return hammer;
            default: return null;
        }
    }

    static NPCToolProps cached;
    static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; loaded = false; }

    /// <summary>The asset from Resources, or null (primitives are used then).</summary>
    public static NPCToolProps Load()
    {
        if (!loaded)
        {
            loaded = true;
            cached = Resources.Load<NPCToolProps>(ResourcePath);
        }
        return cached;
    }
}
