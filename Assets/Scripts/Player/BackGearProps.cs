using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Long or bulky gear carried on the back when not in hand (<see cref="BackGear"/>). Appended at the end, never
/// renumbered (the asset stores the numbers). outil_dos (2026-12-18): a villager's work tool put away while its chore
/// is interrupted (<see cref="WorldTools.Stow"/>): the short ones at the belt (hip space, <see cref="BackGearProps.Slot.hip"/>),
/// the long ones on the back. One item per tool kind: each its own pose (a sickle is not hung like an axe).
/// </summary>
public enum BackItem
{
    Spear, FishSpear, Rod, Bow, Basket, Pickaxe,
    BeltAxe, BeltSickle, BeltScraper, BeltHammer, BackBroom, BackRake, BackPitchfork, BackScythe
}

/// <summary>
/// How the gear sits on the back (<see cref="PlayerBackGear"/>, <see cref="NPCBackGear"/>): one slot per
/// item, in priority order (the first <see cref="maxShown"/> owned and not in hand are shown). One asset
/// in Resources (<see cref="ResourcePath"/>), built by « Tools/Claudius/Characters/Back Gear - Build »;
/// without it the code defaults (<see cref="Defaults"/>) are used; with it, the stowed work tools' slots it lacks
/// come from the defaults (<see cref="SlotsFor"/>). Those (outil_dos) are not the rack's: the villager places its own
/// tool model on them (<see cref="BackGear.Place"/>), so <see cref="maxShown"/> never hides it.
/// Back space (<see cref="BackGear.Frame"/>), rig independent: origin on the chest bone, +X toward the
/// right shoulder, +Y up the spine, +Z forward (the back is toward −Z). The item is the hand tool of
/// <see cref="NPCChoreTools"/> (grip at the origin, shaft along +Z), turned by <see cref="Slot.Rotation"/>.
/// The player and the NPCs have their own slots (other rigs, other armour thickness).
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Back Gear Props", fileName = "BackGearProps")]
public class BackGearProps : ScriptableObject
{
    public const string ResourcePath = "Player/BackGearProps";

    [System.Serializable]
    public class Slot
    {
        public BackItem item;
        public bool enabled = true;
        [Tooltip("Hung at the belt: the offset and angles are in hip space (hips bone, +Y up the spine, +X toward the " +
                 "right hip, +Z forward) instead of back space. The villagers' short tools put away (outil_dos).")]
        public bool hip;
        [Tooltip("Grip position in back space (m): x right shoulder, y up the spine, z forward (the back is at about −0.15).")]
        public Vector3 offset;
        [Tooltip("Shaft angle from vertical in the back plane (°): + = top toward the right shoulder.")]
        public float tilt;
        [Tooltip("Top leaning away from the back (°). The basket uses −90: upright, hanging like a pack.")]
        public float lean;
        [Tooltip("Turn about the shaft (°): which side the reel, blade or handles face.")]
        public float spin;
        [Tooltip("Uniform scale over the hand tool's own size.")]
        public float scale = 1f;
        [Tooltip("Optional model replacing the hand tool on the back (e.g. a bow, a back basket). Empty = the hand tool.")]
        public GameObject prefab;

        [Header("While the basket is worn too")]
        [Tooltip("Use the pose below when the basket is on the back with this item, so the item does not cross it " +
                 "(strapped along the basket's side, or against its outer face).")]
        public bool basketPose;
        [Tooltip("Grip position in back space while the basket is worn (m).")]
        public Vector3 basketOffset;
        [Tooltip("Shaft angle from vertical while the basket is worn (°).")]
        public float basketTilt;
        [Tooltip("Top leaning away from the back while the basket is worn (°).")]
        public float basketLean;

        /// <summary>Rotation in back space: shaft up the spine, tilted in the back plane, leaned out, spun.</summary>
        public Quaternion Rotation => RotationOf(tilt, lean);

        /// <summary>Grip position and rotation in back space, with or without the basket worn too.</summary>
        public void Pose(bool withBasket, out Vector3 position, out Quaternion rotation)
        {
            bool alt = withBasket && basketPose && item != BackItem.Basket;
            position = alt ? basketOffset : offset;
            rotation = alt ? RotationOf(basketTilt, basketLean) : RotationOf(tilt, lean);
        }

        Quaternion RotationOf(float t, float l) =>
            Quaternion.Euler(0f, 0f, -t) * Quaternion.Euler(-90f - l, 0f, 0f) * Quaternion.Euler(0f, 0f, spin);

        public Slot Copy() => (Slot)MemberwiseClone();
    }

    [Tooltip("At most this many items on the back at once (the first in priority order).")]
    [Range(1, 5)] public int maxShown = 3;

    [Tooltip("Player slots, in priority order.")]
    public List<Slot> player = new List<Slot>();
    [Tooltip("NPC slots, in priority order.")]
    public List<Slot> npc = new List<Slot>();

    [Tooltip("Equipment id that puts a basket on the player's back (the « hotte »). Empty = never.")]
    public string playerBasketItemId = EquipmentCatalog.BackBasket;

    [Header("Back basket (hotte) — Prefabs/Props/Rustic/BackBasket (creel, CC0). Empty = the picking basket")]
    [Tooltip("The one place the back basket model is referenced, for the player and the NPC gatherers. " +
             "Prefab space: top of the back face at the origin, mouth up (+Y), body toward −Z.")]
    public NPCToolProps.Entry basket = new NPCToolProps.Entry();

    [Header("Pickaxe (pioche) — RPG MEDIEVAL PROPS (URP), Pickaxe. Empty = not shown on the back")]
    [Tooltip("The model is centred on the grip by its mesh bounds; this turns its handle (+Y in the model) along " +
             "the shaft (+Z), head up the spine. Flip to −90 if the head hangs at the hip.")]
    public NPCToolProps.Entry pickaxe = new NPCToolProps.Entry { gripEuler = new Vector3(90f, 0f, 0f) };

    /// <summary>
    /// Code defaults (tuned in Play 2026-12-15 from behind the player): spear and rod crossed diagonally,
    /// then the basket (the creel model, top at the shoulder blades), then the fish spear and the bow.
    /// The spears ride high (butt at the hip, not the knee) and a little shorter (0.9). With the basket
    /// worn, the spear and the fish spear stand upright along its right side, the rod along its left side,
    /// the bow against its outer face: nothing crosses the basket.
    /// The bow is turned a quarter about its stave (spin 90, BUG-20261215-215640): its string, toward −Y in
    /// the model, then runs along the back beside the stave, both lying flat on it, instead of standing
    /// edge-on with only the string touching.
    /// </summary>
    public static List<Slot> Defaults(bool forNpc)
    {
        float back = forNpc ? -0.17f : -0.2f;   // the player's armour is thicker
        // The creel (0.33 x 0.42 x 0.30 m, scaled 1.25 / 1.2) hangs from back + 0.03 / 0.02 to about back - 0.35:
        // its sides are at x = ±0.21, its middle depth at back - 0.16, its outer face at back - 0.38.
        float side = 0.27f, mid = back - 0.16f, outer = back - 0.38f;
        var list = new List<Slot>
        {
            new Slot { item = BackItem.Spear, offset = new Vector3(0.22f, -0.2f, back - 0.03f), tilt = -35f, lean = 6f, scale = 0.9f,
                       basketPose = true, basketOffset = new Vector3(side, -0.02f, mid), basketTilt = 0f, basketLean = 3f },
            new Slot { item = BackItem.Rod, offset = new Vector3(-0.22f, -0.32f, back), tilt = 35f, lean = 6f,
                       basketPose = true, basketOffset = new Vector3(-side, -0.08f, mid), basketTilt = 0f, basketLean = 3f },
            new Slot { item = BackItem.Basket, offset = new Vector3(0f, forNpc ? 0.1f : 0.12f, back + (forNpc ? 0.02f : 0.03f)), tilt = 0f, lean = -90f,
                       scale = forNpc ? 1.2f : 1.25f },   // the creel model: top at the shoulder blades
            new Slot { item = BackItem.FishSpear, offset = new Vector3(0.18f, -0.22f, back - 0.07f), tilt = -25f, lean = 8f, scale = 0.9f,
                       basketPose = true, basketOffset = new Vector3(side + 0.05f, -0.02f, mid - 0.08f), basketTilt = 0f, basketLean = 3f },
            new Slot { item = BackItem.Bow, offset = new Vector3(0f, -0.05f, back - 0.03f), tilt = 30f, lean = 0f, spin = 90f,
                       basketPose = true, basketOffset = new Vector3(0f, -0.1f, outer - 0.03f), basketTilt = 30f, basketLean = 0f },
            // Last in priority: the pickaxe hangs nearly upright down the middle of the back, head at the shoulders
            // (its grip is the middle of the handle); with the basket, against its outer face.
            new Slot { item = BackItem.Pickaxe, offset = new Vector3(0.02f, -0.12f, back - 0.06f), tilt = -10f, lean = 4f,
                       basketPose = true, basketOffset = new Vector3(0.04f, -0.12f, outer - 0.06f), basketTilt = -10f, basketLean = 2f },
        };
        if (forNpc) list.AddRange(StowedToolDefaults(back));
        return list;
    }

    /// <summary>
    /// outil_dos (2026-12-18, first guess, to tune in Play): the villagers' work tools put away on them.
    /// Belt, hip space (the belt is about 0.1 m above the hips bone): on the right hip, a little behind the side seam
    /// (out of the swinging arm's way), handle down and head up at the belt, the blade backward; the bottom of the
    /// handle a few degrees out from the thigh. The grip (tool origin) is below the head by the tool's own length.
    /// Back, back space: like the spear but head up (tilt 155: the shaft from the right buttock to above the left
    /// shoulder, the head there, its broad side flat on the back), a little off the back; the scythe turned a quarter
    /// about its snath (spin 90) so its blade lies across, over the head, not out of the back.
    /// </summary>
    static List<Slot> StowedToolDefaults(float back)
    {
        const float x = 0.2f, z = -0.06f, tiltOut = -6f;
        const float longTilt = 155f, longLean = -3f;
        var grip = new Vector3(0.02f, -0.05f, back - 0.06f);
        return new List<Slot>
        {
            new Slot { item = BackItem.BeltAxe, hip = true, offset = new Vector3(x, -0.36f, z), tilt = tiltOut },
            new Slot { item = BackItem.BeltSickle, hip = true, offset = new Vector3(x, -0.06f, z), tilt = tiltOut },
            new Slot { item = BackItem.BeltScraper, hip = true, offset = new Vector3(x - 0.01f, 0.02f, z + 0.03f), tilt = tiltOut },
            new Slot { item = BackItem.BeltHammer, hip = true, offset = new Vector3(x, -0.22f, z), tilt = tiltOut },
            new Slot { item = BackItem.BackBroom, offset = grip, tilt = longTilt, lean = longLean },
            new Slot { item = BackItem.BackRake, offset = grip, tilt = longTilt, lean = longLean },
            new Slot { item = BackItem.BackPitchfork, offset = grip, tilt = longTilt, lean = longLean },
            new Slot { item = BackItem.BackScythe, offset = grip, tilt = longTilt, lean = longLean, spin = 90f },
        };
    }

    /// <summary>True for the villagers' work tools put away on them (outil_dos): placed by <see cref="NPCRoutine"/>, not the rack's items.</summary>
    public static bool IsStowedTool(BackItem item) => item >= BackItem.BeltAxe && item <= BackItem.BackScythe;

    static BackGearProps cached;
    static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; loaded = false; }

    /// <summary>The asset from Resources, or an in-memory one with the code defaults.</summary>
    public static BackGearProps Load()
    {
        if (!loaded)
        {
            loaded = true;
            cached = Resources.Load<BackGearProps>(ResourcePath);
            if (cached == null)
            {
                cached = CreateInstance<BackGearProps>();
                cached.name = "BackGearProps (defaults)";
                cached.hideFlags = HideFlags.DontSave;
                cached.player = Defaults(false);
                cached.npc = Defaults(true);
            }
        }
        return cached;
    }

    /// <summary>The slot of <paramref name="item"/> for the player or the NPCs, or null (absent or disabled).</summary>
    public Slot Find(BackItem item, bool forNpc)
    {
        List<Slot> list = SlotsFor(forNpc);
        foreach (Slot s in list) if (s != null && s.item == item) return s.enabled ? s : null;
        return null;
    }

    static readonly List<Slot> NoSlots = new List<Slot>();
    [System.NonSerialized] List<Slot> mergedNpc;
    [System.NonSerialized] List<Slot> mergedNpcFrom;
    [System.NonSerialized] int mergedNpcCount = -1;

    /// <summary>
    /// The slots for the player or the NPCs, in priority order: the asset's own, then the stowed work tools'
    /// (<see cref="IsStowedTool"/>, outil_dos) the asset does not have yet, from the code defaults, so an asset built
    /// before them needs no menu run (« Back Gear - Build » writes them into it). Only those are filled in: a slot
    /// removed from the asset by hand stays removed. The asset itself is never changed here.
    /// </summary>
    public List<Slot> SlotsFor(bool forNpc)
    {
        List<Slot> own = (forNpc ? npc : player) ?? NoSlots;
        if (!forNpc) return own;
        if (mergedNpc != null && mergedNpcFrom == own && mergedNpcCount == own.Count) return mergedNpc;
        var list = new List<Slot>(own);
        foreach (Slot d in Defaults(true))
            if (IsStowedTool(d.item) && !own.Exists(s => s != null && s.item == d.item)) list.Add(d);
        mergedNpc = list;
        mergedNpcFrom = own;
        mergedNpcCount = own.Count;
        return list;
    }
}
