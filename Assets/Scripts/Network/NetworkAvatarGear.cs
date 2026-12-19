using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// What a player carries, as seen by the others (lot mp_anim): the weapon prop in hand (<see cref="PlayerHeldWeapon"/>),
/// the tool in the fist (<see cref="PlayerHandTool"/>) or the fishing prop (<see cref="PlayerFishingAction.InHandItem"/>),
/// the torch lit (<see cref="PlayerTorch"/>) and the items on the back (<see cref="PlayerBackGear"/>). Small, sent when
/// it changes.
/// </summary>
public struct AvatarGearState : INetworkSerializable, IEquatable<AvatarGearState>
{
    public const byte LeftHand = 1, AtRest = 2, Nocked = 4, TorchLit = 8;

    /// <summary>0: no weapon prop in hand, else <see cref="WeaponKind"/> + 1.</summary>
    public byte Weapon;
    public byte Flags;
    /// <summary>A bit per <see cref="BackItem"/> shown on the back.</summary>
    public uint Back;
    /// <summary>Tool in the fist: <see cref="PlayerHandTool.HeldId"/>, or « peche:&lt;item&gt; » while fishing; empty: none.</summary>
    public FixedString64Bytes Tool;

    public bool Has(byte flag) => (Flags & flag) != 0;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref Weapon);
        s.SerializeValue(ref Flags);
        s.SerializeValue(ref Back);
        s.SerializeValue(ref Tool);
    }

    public bool Equals(AvatarGearState o) => Weapon == o.Weapon && Flags == o.Flags && Back == o.Back && Tool.Equals(o.Tool);
    public override bool Equals(object obj) => obj is AvatarGearState g && Equals(g);
    public override int GetHashCode() => Weapon ^ (Flags << 8) ^ (int)Back ^ Tool.GetHashCode();
}

/// <summary>
/// The gear of a network avatar on the other machines (added by <see cref="NetworkAvatar"/> on spawn, never on its owner,
/// never in solo): the same models in the same bones as on the player, built by the player's own code
/// (<see cref="PlayerHeldWeapon.BuildProp"/>, <see cref="PlayerHandTool.BuildById"/>, <see cref="NPCChoreTools.Attach"/>,
/// <see cref="BackGear"/>, the torch prefab posed by <see cref="PlayerTorch.PoseInHand"/>), rebuilt when the owner's
/// <see cref="AvatarGearState"/> changes. The fishing line and bobber are not shown.
/// </summary>
public class NetworkAvatarGear : MonoBehaviour
{
    const string FishingPrefix = "peche:";

    Animator body;
    AvatarGearState state;
    bool dirty;

    GameObject weapon;
    WeaponKind weaponKind;
    HumanBodyBones weaponHand;
    Vector3 weaponPosition;
    Quaternion weaponRotation;
    GameObject nock;

    GameObject tool;
    string toolId;

    HandTorch torch;
    Transform torchHand;
    bool torchFailed;

    BackGear rack;
    readonly bool[] wanted = new bool[Enum.GetValues(typeof(BackItem)).Length];

    // ---------- Owner: what the local player carries ----------

    /// <summary>What <paramref name="player"/> (this machine's) carries now.</summary>
    public static AvatarGearState Capture(PlayerControllerCC player)
    {
        var s = new AvatarGearState();
        if (player == null) return s;
        bool rodInHand = false;
        var held = player.GetComponent<PlayerHeldWeapon>();
        if (held != null && held.TryGetShown(out WeaponKind kind, out HumanBodyBones hand, out bool atRest, out bool nocked))
        {
            s.Weapon = (byte)((int)kind + 1);
            if (hand == HumanBodyBones.LeftHand) s.Flags |= AvatarGearState.LeftHand;
            if (atRest) s.Flags |= AvatarGearState.AtRest;
            if (nocked) s.Flags |= AvatarGearState.Nocked;
            rodInHand = kind == WeaponKind.Rod;
        }
        var torchHolder = player.GetComponent<PlayerTorch>();
        if (torchHolder != null && torchHolder.IsOn) s.Flags |= AvatarGearState.TorchLit;

        var hands = player.GetComponent<PlayerHandTool>();
        string id = hands != null ? hands.HeldId : null;
        if (id == null)
        {
            // Fishing: the rod already in hand casts itself (no second prop), else the rod or the spear of the action.
            string fishing = PlayerFishingAction.InHandItem;
            if (!string.IsNullOrEmpty(fishing) && !(rodInHand && fishing == FishCatalog.Line)) id = FishingPrefix + fishing;
        }
        if (!string.IsNullOrEmpty(id) && id.Length <= 60) s.Tool = new FixedString64Bytes(id);

        var back = PlayerBackGear.Shown;
        if (back != null)
            for (int i = 0; i < back.Count; i++)
                if ((int)back[i] < 32) s.Back |= 1u << (int)back[i];
        return s;
    }

    // ---------- Others: the avatar ----------

    public void Bind(Animator visualBody) => body = visualBody;

    public void Show(AvatarGearState s)
    {
        state = s;
        dirty = true;
    }

    void OnDestroy()
    {
        rack?.Clear();
        Drop(ref weapon);
        nock = null;
        Drop(ref tool);
        if (torch != null) Destroy(torch.gameObject);
    }

    static void Drop(ref GameObject go)
    {
        if (go != null) Destroy(go);
        go = null;
    }

    /// <summary>After the Animator: the props follow the fists, the rest poses and the upright torch as on the player.</summary>
    void LateUpdate()
    {
        if (body == null) return;
        if (dirty)
        {
            dirty = false;
            Rebuild();
        }
        if (weapon != null)
        {
            weapon.transform.localPosition = weaponPosition;
            weapon.transform.localRotation = weaponRotation;
            if (state.Has(AvatarGearState.AtRest)) PlayerHeldWeapon.PoseAtRest(weapon.transform, weaponKind, transform);
            if (nock != null && nock.activeSelf) PlayerHeldWeapon.PoseNock(nock.transform);
        }
        if (torch != null && torch.IsVisible && torchHand != null)
            PlayerTorch.PoseInHand(torch.transform, torchHand, transform, PlayerTorch.DefaultGripOffset, PlayerTorch.DefaultForwardTilt);
    }

    void Rebuild()
    {
        RebuildWeapon();
        RebuildTool();
        RebuildTorch();
        if (rack == null) rack = new BackGear(body, false);
        for (int i = 0; i < wanted.Length; i++) wanted[i] = i < 32 && (state.Back & (1u << i)) != 0;
        rack.Show(wanted);
    }

    void RebuildWeapon()
    {
        bool want = state.Weapon > 0;
        WeaponKind kind = want ? (WeaponKind)(state.Weapon - 1) : WeaponKind.Knife;
        HumanBodyBones hand = state.Has(AvatarGearState.LeftHand) ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        if (weapon != null && (!want || kind != weaponKind || hand != weaponHand))
        {
            Drop(ref weapon);
            nock = null;
        }
        if (want && weapon == null)
        {
            GameObject prop = PlayerHeldWeapon.BuildProp(kind);
            if (prop != null && NPCChoreTools.Attach(prop, body, hand))
            {
                weapon = prop;
                weaponKind = kind;
                weaponHand = hand;
                weaponPosition = prop.transform.localPosition;
                weaponRotation = prop.transform.localRotation;
                prop.SetActive(true);
            }
            else if (prop != null) Destroy(prop);
        }
        bool nocked = weapon != null && weaponKind == WeaponKind.Bow && state.Has(AvatarGearState.Nocked);
        if (nocked && nock == null) nock = PlayerHeldWeapon.BuildNock(weapon.transform);
        if (nock != null && nock.activeSelf != nocked) nock.SetActive(nocked);
    }

    void RebuildTool()
    {
        string id = state.Tool.Length > 0 ? state.Tool.ToString() : null;
        if (id == toolId) return;
        Drop(ref tool);
        toolId = id;
        if (id == null) return;
        GameObject model;
        if (id.StartsWith(FishingPrefix))
        {
            string item = id.Substring(FishingPrefix.Length);
            model = item == FishCatalog.Line ? NPCChoreTools.Build(ChoreKind.Fish) : NPCChoreTools.BuildSpear();
        }
        else model = PlayerHandTool.BuildById(id);
        if (model == null) return;
        if (!NPCChoreTools.Attach(model, body, HumanBodyBones.RightHand)) { Destroy(model); return; }
        model.SetActive(true);
        tool = model;
    }

    void RebuildTorch()
    {
        bool lit = state.Has(AvatarGearState.TorchLit);
        if (torch == null)
        {
            if (!lit || torchFailed) return;
            var prefab = Resources.Load<HandTorch>(PlayerTorch.PrefabResource);
            torchHand = body.isHuman ? body.GetBoneTransform(HumanBodyBones.LeftHand) : null;   // PlayerTorch: left hand
            if (prefab == null || torchHand == null) { torchFailed = true; return; }
            torch = Instantiate(prefab, torchHand, false);
            torch.name = "NetworkAvatarTorch";
            Vector3 s = torchHand.lossyScale;
            torch.transform.localScale = new Vector3(1f / Mathf.Max(1e-4f, s.x), 1f / Mathf.Max(1e-4f, s.y), 1f / Mathf.Max(1e-4f, s.z));
            torch.SetImmediate(false);
        }
        if (torch.IsLit != lit) torch.SetLit(lit);   // fades in / out, then hides itself
    }
}
