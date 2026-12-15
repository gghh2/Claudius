using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Gear on the back (user request 2026-12-15): the spear, the fish spear, the fishing rod, the bow (once
/// it has a model) and the basket are seen on the back when owned but not in hand, instead of vanishing.
/// One rack per body (<see cref="PlayerBackGear"/>, <see cref="NPCBackGear"/>): each item is built once
/// (the hand tool of <see cref="NPCChoreTools"/>, or the slot's own model), parented to the chest bone and
/// placed in the rig-independent back space (<see cref="Frame"/>); <see cref="Show"/> shows the wanted
/// ones, at most <see cref="BackGearProps.maxShown"/>, in the slots' priority order.
/// </summary>
public class BackGear
{
    readonly Animator body;
    readonly bool forNpc;
    readonly Dictionary<BackItem, GameObject> built = new Dictionary<BackItem, GameObject>();
    readonly Dictionary<BackItem, Renderer[]> renderers = new Dictionary<BackItem, Renderer[]>();
    readonly List<BackItem> shown = new List<BackItem>();
    bool shadowsOnly;

    public BackGear(Animator body, bool forNpc)
    {
        this.body = body;
        this.forNpc = forNpc;
    }

    /// <summary>Items on the back now.</summary>
    public IReadOnlyList<BackItem> Shown => shown;

    /// <summary>
    /// Shows the items of <paramref name="wanted"/> (a flag per <see cref="BackItem"/>) that have a slot and
    /// a model, in the slots' priority order, at most <see cref="BackGearProps.maxShown"/>; hides the rest.
    /// </summary>
    public void Show(bool[] wanted)
    {
        BackGearProps props = BackGearProps.Load();
        List<BackGearProps.Slot> slots = forNpc ? props.npc : props.player;
        shown.Clear();
        if (wanted != null && slots != null && body != null)
            foreach (BackGearProps.Slot slot in slots)
            {
                if (shown.Count >= props.maxShown) break;
                if (slot == null || !slot.enabled || (int)slot.item >= wanted.Length || !wanted[(int)slot.item]) continue;
                if (shown.Contains(slot.item) || Get(slot) == null) continue;
                shown.Add(slot.item);
            }
        foreach (KeyValuePair<BackItem, GameObject> kv in built)
        {
            if (kv.Value == null) continue;
            bool on = shown.Contains(kv.Key);
            if (kv.Value.activeSelf != on) kv.Value.SetActive(on);
        }
    }

    /// <summary>First person: the back gear only casts its shadow (it would cross the view).</summary>
    public void SetShadowsOnly(bool on)
    {
        if (on == shadowsOnly) return;
        shadowsOnly = on;
        foreach (Renderer[] list in renderers.Values) Apply(list);
    }

    /// <summary>Removes the built items (the body changed, or the slots were re-tuned).</summary>
    public void Clear()
    {
        foreach (GameObject go in built.Values) if (go != null) Object.Destroy(go);
        built.Clear();
        renderers.Clear();
        shown.Clear();
    }

    GameObject Get(BackGearProps.Slot slot)
    {
        if (built.TryGetValue(slot.item, out GameObject go)) return go;
        go = Build(slot);
        if (go != null && !Place(go, body, slot))
        {
            Object.Destroy(go);
            go = null;
        }
        built[slot.item] = go;
        if (go != null)
        {
            Renderer[] list = go.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in list) r.shadowCastingMode = ShadowCastingMode.On;
            renderers[slot.item] = list;
            Apply(list);
        }
        return go;
    }

    void Apply(Renderer[] list)
    {
        foreach (Renderer r in list)
            if (r != null) r.shadowCastingMode = shadowsOnly ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
    }

    /// <summary>The item's object, inactive (the slot's model, else the shared model, else the hand tool); null if it has none (a bow without its model).</summary>
    static GameObject Build(BackGearProps.Slot slot)
    {
        GameObject go;
        if (slot.prefab != null)
            go = NPCChoreTools.Model("BackGear_" + slot.item, new NPCToolProps.Entry { prefab = slot.prefab });
        else
            switch (slot.item)
            {
                case BackItem.Spear:
                case BackItem.FishSpear: go = NPCChoreTools.BuildSpear(0f); break;   // straight along +Z
                case BackItem.Rod: go = NPCChoreTools.Build(ChoreKind.Fish); break;
                case BackItem.Basket:
                    go = NPCChoreTools.Model("BackGear_Basket", BackGearProps.Load().basket) ?? NPCChoreTools.Build(ChoreKind.Gather);
                    break;
                case BackItem.Bow: go = NPCChoreTools.BuildBow(); break;              // null without its model
                default: go = null; break;
            }
        if (go == null) return null;
        go.SetActive(false);
        go.name = "BackGear_" + slot.item;
        // The rod's line hangs from its tip in the hand: not on the back.
        Transform tip = FindChild(go.transform, "Tip");
        if (tip != null) foreach (Transform c in tip) c.gameObject.SetActive(false);
        return go;
    }

    static Transform FindChild(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    /// <summary>Parents <paramref name="go"/> to the chest bone at the slot's place in back space; false without a chest bone.</summary>
    public static bool Place(GameObject go, Animator body, BackGearProps.Slot slot)
    {
        if (!Frame(body, out Transform chest, out Quaternion frame)) return false;
        go.transform.SetParent(chest, false);
        go.transform.position = chest.position + frame * slot.offset;
        go.transform.rotation = frame * slot.Rotation;
        Vector3 s = chest.lossyScale;
        float k = Mathf.Max(0.01f, slot.scale);
        go.transform.localScale = new Vector3(k / Mathf.Max(1e-4f, s.x), k / Mathf.Max(1e-4f, s.y), k / Mathf.Max(1e-4f, s.z));
        return true;
    }

    /// <summary>
    /// The back space of <paramref name="body"/>: the chest bone (upper chest, chest or spine), and a
    /// rotation whose +Y runs up to the neck and +X toward the right shoulder, from the rig's own bones
    /// (any bone axes). False without a humanoid chest.
    /// </summary>
    public static bool Frame(Animator body, out Transform chest, out Quaternion frame)
    {
        chest = null;
        frame = Quaternion.identity;
        if (body == null || !body.isHuman) return false;
        chest = body.GetBoneTransform(HumanBodyBones.UpperChest);
        if (chest == null) chest = body.GetBoneTransform(HumanBodyBones.Chest);
        if (chest == null) chest = body.GetBoneTransform(HumanBodyBones.Spine);
        if (chest == null) return false;

        Transform neck = body.GetBoneTransform(HumanBodyBones.Neck);
        if (neck == null) neck = body.GetBoneTransform(HumanBodyBones.Head);
        Transform l = body.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        Transform r = body.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Vector3 up = neck != null ? neck.position - chest.position : body.transform.up;
        Vector3 right = l != null && r != null ? r.position - l.position : body.transform.right;
        if (up.sqrMagnitude < 1e-6f) up = body.transform.up;
        if (right.sqrMagnitude < 1e-6f) right = body.transform.right;
        Vector3 forward = Vector3.Cross(right.normalized, up.normalized);
        if (forward.sqrMagnitude < 1e-6f) forward = body.transform.forward;
        frame = Quaternion.LookRotation(forward.normalized, up.normalized);
        return true;
    }
}
