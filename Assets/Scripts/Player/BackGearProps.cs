using System.Collections.Generic;
using UnityEngine;

/// <summary>Long or bulky gear carried on the back when not in hand (<see cref="BackGear"/>).</summary>
public enum BackItem { Spear, FishSpear, Rod, Bow, Basket }

/// <summary>
/// How the gear sits on the back (<see cref="PlayerBackGear"/>, <see cref="NPCBackGear"/>): one slot per
/// item, in priority order (the first <see cref="maxShown"/> owned and not in hand are shown). One asset
/// in Resources (<see cref="ResourcePath"/>), built by « Tools/Claudius/Characters/Back Gear - Build »;
/// without it the code defaults (<see cref="Defaults"/>) are used.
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

        /// <summary>Rotation in back space: shaft up the spine, tilted in the back plane, leaned out, spun.</summary>
        public Quaternion Rotation =>
            Quaternion.Euler(0f, 0f, -tilt) * Quaternion.Euler(-90f - lean, 0f, 0f) * Quaternion.Euler(0f, 0f, spin);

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

    /// <summary>
    /// Code defaults (tuned in Play 2026-12-15 from behind the player): spear and rod crossed diagonally,
    /// then the basket (the creel model, top at the shoulder blades), then the fish spear and the bow.
    /// </summary>
    public static List<Slot> Defaults(bool forNpc)
    {
        float back = forNpc ? -0.17f : -0.2f;   // the player's armour is thicker
        return new List<Slot>
        {
            new Slot { item = BackItem.Spear, offset = new Vector3(0.22f, -0.38f, back - 0.03f), tilt = -35f, lean = 6f },
            new Slot { item = BackItem.Rod, offset = new Vector3(-0.22f, -0.32f, back), tilt = 35f, lean = 6f },
            new Slot { item = BackItem.Basket, offset = new Vector3(0f, forNpc ? 0.1f : 0.12f, back + (forNpc ? 0.02f : 0.03f)), tilt = 0f, lean = -90f,
                       scale = forNpc ? 1.2f : 1.25f },   // the creel model: top at the shoulder blades
            new Slot { item = BackItem.FishSpear, offset = new Vector3(0.18f, -0.38f, back - 0.07f), tilt = -25f, lean = 8f },
            new Slot { item = BackItem.Bow, offset = new Vector3(0f, -0.05f, back - 0.02f), tilt = 30f, lean = 0f },
        };
    }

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
        List<Slot> list = forNpc ? npc : player;
        if (list == null) return null;
        foreach (Slot s in list) if (s != null && s.item == item) return s.enabled ? s : null;
        return null;
    }
}
