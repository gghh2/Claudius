using System;
using UnityEngine;

/// <summary>
/// The work tool in the player's right fist that is not a weapon of <see cref="PlayerWeapon"/> (user decision
/// 2026-12-16, F7 « outils magiques »): the woodcutter's axe while felling or bucking (<see cref="PlayerLumber"/>), the
/// pickaxe while breaking a rock (<see cref="HuntInteraction"/>), a tool laid in the world and borrowed
/// (<see cref="PlayerBorrowedTool"/>). It is taken out and put away with a gesture of
/// <see cref="PlayerWeapon.GestureSeconds"/> (<see cref="PlayerWeaponAnimator.PlayDraw"/>): the prop shows in the fist
/// halfway through taking it out (and leaves the back then: <see cref="PlayerBackGear"/> reads <see cref="HeldId"/>),
/// and leaves the fist halfway through putting it away.
/// On the player's own GameObject (added by <see cref="PlayerWeapon"/>), one per player: no static instance (ADR 0003).
/// Nothing saved: a tool in hand is the gesture of the moment.
/// </summary>
[DisallowMultipleComponent]
public class PlayerHandTool : MonoBehaviour
{
    PlayerControllerCC controller;
    PlayerWeaponAnimator anim;

    GameObject prop;         // in the fist, shown from halfway through the gesture
    string propId;           // what it is (EquipmentCatalog id, or « outil:Broom » for a borrowed one)
    string propLabel;
    bool propBorrowed;
    bool shown;
    float timer, seconds;
    bool drawing, stowing;
    Action stowed, ready;

    /// <summary>Id of the tool seen in the fist now (null: none). An equipment id for the axe and the pickaxe.</summary>
    public string HeldId => shown ? propId : null;

    /// <summary>Id of the tool in the fist or coming out (null: none, or being put away).</summary>
    public string ToolId => prop != null && !stowing ? propId : null;

    /// <summary>A tool is in the fist or coming: the weapons wait (<see cref="PlayerWeapon"/>).</summary>
    public bool Holding => prop != null && !stowing;

    /// <summary>In the fist and the gesture over: the work can start.</summary>
    public bool Ready => prop != null && shown && !drawing && !stowing;

    /// <summary>A gesture is running.</summary>
    public bool Busy => drawing || stowing;

    /// <summary>Article and name, for the player's messages (« la hache »).</summary>
    public string Label => propLabel ?? "un outil";

    /// <summary>The tool was taken in the world (<see cref="PlayerBorrowedTool"/>), not from the player's own gear.</summary>
    public bool Borrowed => prop != null && propBorrowed;

    /// <summary>The prop in the fist (null when none or not shown yet).</summary>
    public Transform Prop => shown && prop != null ? prop.transform : null;

    void Awake()
    {
        controller = GetComponent<PlayerControllerCC>();
    }

    void OnDisable() => Clear();

    Animator Body => controller != null && controller.animator != null ? controller.animator : GetComponentInChildren<Animator>();

    /// <summary>
    /// Takes <paramref name="model"/> (built in the fist's tool space, inactive: grip at the origin, shaft along +Z) in
    /// the right fist, with the gesture from the back or from the bag (<paramref name="gesture"/> 0: at once). A tool
    /// already in hand goes at once. <paramref name="whenReady"/> runs once the gesture is over (not if it is cut short).
    /// False (model destroyed) without a model or a hand bone.
    /// </summary>
    public bool Draw(string id, string label, GameObject model, bool fromBack, bool borrowed,
        float gesture = PlayerWeapon.GestureSeconds, Action whenReady = null)
    {
        Clear();
        if (model == null) return false;
        if (!NPCChoreTools.Attach(model, Body, HumanBodyBones.RightHand))
        {
            Destroy(model);
            return false;
        }
        model.name = "PlayerHandTool_" + id;
        model.SetActive(false);
        prop = model;
        propId = id;
        propLabel = label;
        propBorrowed = borrowed;
        shown = false;
        timer = 0f;
        seconds = Mathf.Max(0f, gesture);
        drawing = true;
        ready = whenReady;
        Anim()?.PlayDraw(fromBack, seconds);
        Tick(0f);
        return true;
    }

    /// <summary>
    /// Puts the tool away with the gesture (to the back or the bag; <paramref name="gesture"/> 0: at once): it leaves
    /// the fist halfway through; <paramref name="done"/> then runs at the end. Nothing in hand: <paramref name="done"/> at once.
    /// </summary>
    public void Stow(bool toBack, float gesture = PlayerWeapon.GestureSeconds, Action done = null)
    {
        if (prop == null || stowing) { done?.Invoke(); return; }
        drawing = false;
        ready = null;
        stowing = true;
        stowed = done;
        timer = 0f;
        seconds = Mathf.Max(0f, gesture);
        if (shown) Anim()?.PlayDraw(toBack, seconds, true);
        else timer = seconds;   // not out yet: nothing to see
        Tick(0f);
    }

    /// <summary>
    /// Hands the prop over (detached, kept where it is in the world, inactive) and empties the fist at once: the borrowed
    /// tool laid on the ground keeps its model. Null when nothing is in hand.
    /// </summary>
    public GameObject Release()
    {
        if (prop == null) return null;
        GameObject go = prop;
        prop = null;
        go.transform.SetParent(null, true);
        go.SetActive(false);
        ResetState();
        return go;
    }

    /// <summary>Empties the fist at once (no gesture): death, water, a load.</summary>
    public void Clear()
    {
        if (prop != null) Destroy(prop);
        prop = null;
        ResetState();
    }

    void ResetState()
    {
        propId = propLabel = null;
        propBorrowed = shown = drawing = stowing = false;
        ready = null;
        Action done = stowed;
        stowed = null;
        done?.Invoke();
    }

    PlayerWeaponAnimator Anim()
    {
        if (anim == null) anim = GetComponent<PlayerWeaponAnimator>();
        return anim;
    }

    void Update()
    {
        if (GamePause.IsPaused) return;
        Tick(Time.deltaTime);
    }

    void Tick(float dt)
    {
        if (!drawing && !stowing) return;
        timer += dt;
        bool half = timer >= seconds * 0.5f;
        if (drawing)
        {
            if (half && !shown && prop != null) { prop.SetActive(true); shown = true; }
            if (timer >= seconds)
            {
                drawing = false;
                Action r = ready;
                ready = null;
                r?.Invoke();
            }
            return;
        }
        if (half && prop != null)
        {
            Destroy(prop);
            prop = null;
            shown = false;
        }
        if (timer >= seconds)
        {
            if (prop != null) { Destroy(prop); prop = null; }
            ResetState();
        }
    }

    // ───────── Models of the player's own tools ─────────

    /// <summary>
    /// The model of the tool of <paramref name="id"/> (<see cref="HeldId"/>: the axe, the pickaxe, a borrowed
    /// « outil:Kind » in its kind's model), inactive; null if unknown. The network avatar's (<see cref="NetworkAvatarGear"/>).
    /// </summary>
    public static GameObject BuildById(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (id == LumberConfig.AxeId) return BuildAxe();
        if (id == EquipmentCatalog.Pickaxe) return BuildPickaxe();
        const string borrowed = "outil:";   // PlayerBorrowedTool.IdOf
        if (id.StartsWith(borrowed) && Enum.TryParse(id.Substring(borrowed.Length), out ToolKind kind))
            return WorldTools.BuildHeld(kind);
        return null;
    }

    /// <summary>The woodcutter's axe (the NPCs' model), inactive.</summary>
    public static GameObject BuildAxe() => NPCChoreTools.Build(ChoreKind.Woodcut);

    /// <summary>
    /// The pickaxe of <see cref="BackGearProps.pickaxe"/> held near the end of its handle (head along +Z, as on the
    /// back), inactive; null without its model.
    /// </summary>
    public static GameObject BuildPickaxe()
    {
        GameObject go = NPCChoreTools.Model("HandTool_Pickaxe", BackGearProps.Load().pickaxe);
        if (go == null) return null;
        bool any = false;
        Bounds b = default(Bounds);
        Matrix4x4 toRoot = go.transform.worldToLocalMatrix;
        foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds local = mf.sharedMesh.bounds;
            Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
            Vector3 c = local.center, e = local.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = m.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
                if (!any) { b = new Bounds(corner, Vector3.zero); any = true; }
                else b.Encapsulate(corner);
            }
        }
        if (any)
        {
            // The fist a hand's width from the end of the handle (−Z), the head (+Z) out of the top of the fist.
            var grip = new Vector3(b.center.x, b.center.y, b.min.z + 0.15f * b.size.z);
            foreach (Transform child in go.transform) child.localPosition -= grip;
        }
        return go;
    }
}
