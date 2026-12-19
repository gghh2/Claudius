using UnityEngine;

/// <summary>
/// Hand tools of the chores (<see cref="ChoreKind"/>): axe (wood), sickle (vegetable beds), scraper
/// (hides), basket (picking, left hand); broom, rake, pitchfork and scythe (corvees2: long handles held
/// through the fist, head below it). Axe, sickle and basket are real models when
/// <see cref="NPCToolProps"/> has them (some packs are not in the repository); otherwise, and for
/// the scraper, they are built from primitives.
/// <see cref="Attach"/> parents one to the hand bone, oriented from the hand's own bones (knuckle
/// line and fingers), so it sits in the fist whatever the rig's bone axes. Tool space: the handle
/// runs along +Z out of the top of the fist (thumb side), the blade / edge points along +Y (the
/// way the fingers point), the grip is at the origin.
/// </summary>
public static class NPCChoreTools
{
    static Material wood, metal, wicker, line;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { wood = metal = wicker = line = null; }

    /// <summary>Hand holding the tool of <paramref name="kind"/> (the basket goes in the left hand).</summary>
    public static HumanBodyBones HandFor(ChoreKind kind) =>
        kind == ChoreKind.Gather ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;

    /// <summary>A new tool for <paramref name="kind"/>, inactive; null for none.</summary>
    public static GameObject Build(ChoreKind kind)
    {
        switch (kind)
        {
            case ChoreKind.Woodpile:
            case ChoreKind.Woodcut: return Model("ChoreTool_Axe", Props?.axe) ?? Axe();
            case ChoreKind.Field: return Model("ChoreTool_Sickle", Props?.sickle) ?? Sickle();
            case ChoreKind.Hides: return Model("ChoreTool_Scraper", Props?.scraper) ?? Scraper();
            case ChoreKind.Gather: return Model("ChoreTool_Basket", Props?.basket) ?? Basket();
            case ChoreKind.Fish: return RodModel() ?? Rod();
            // Long tools (corvees2), handle through the fist, head below it (−Z).
            case ChoreKind.Sweep: return Model("ChoreTool_Broom", Props?.broom) ?? LongTool("ChoreTool_Broom", new Vector3(0.3f, 0.06f, 0.3f));
            case ChoreKind.Rake: return Model("ChoreTool_Rake", Props?.rake) ?? LongTool("ChoreTool_Rake", new Vector3(0.45f, 0.08f, 0.04f));
            case ChoreKind.Hay: return Model("ChoreTool_Pitchfork", Props?.pitchfork) ?? LongTool("ChoreTool_Pitchfork", new Vector3(0.22f, 0.02f, 0.3f));
            case ChoreKind.Scythe: return Model("ChoreTool_Scythe", Props?.scythe) ?? LongTool("ChoreTool_Scythe", new Vector3(0.012f, 0.6f, 0.08f));
            default: return null;
        }
    }

    /// <summary>Puts <paramref name="tool"/> in the fist of <paramref name="body"/>'s <paramref name="hand"/>; false without that bone.</summary>
    public static bool Attach(GameObject tool, Animator body, HumanBodyBones hand)
    {
        if (tool == null || body == null || !body.isHuman) return false;
        Transform h = body.GetBoneTransform(hand);
        if (h == null) return false;
        bool left = hand == HumanBodyBones.LeftHand;
        Transform index = body.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
        Transform little = body.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
        Transform middle = body.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);

        Vector3 grip = h.position;
        Quaternion rotation = h.rotation;
        if (index != null && little != null && middle != null)
        {
            Vector3 knuckles = index.position - little.position;   // out of the top of the fist
            Vector3 fingers = middle.position - h.position;          // where the fingers point
            if (knuckles.sqrMagnitude > 1e-6f && fingers.sqrMagnitude > 1e-6f)
            {
                rotation = Quaternion.LookRotation(knuckles.normalized, fingers.normalized);
                grip = Vector3.Lerp(h.position, middle.position, 0.6f);
            }
        }
        tool.transform.SetParent(h, false);
        tool.transform.position = grip;
        tool.transform.rotation = rotation;
        // Authored size whatever the scale of the hand bone.
        Vector3 s = h.lossyScale;
        tool.transform.localScale = new Vector3(1f / Mathf.Max(1e-4f, s.x), 1f / Mathf.Max(1e-4f, s.y), 1f / Mathf.Max(1e-4f, s.z));
        return true;
    }

    /// <summary>
    /// A spear (the player's, the fish spear, a hunter's), inactive; right hand. <paramref name="tilt"/>:
    /// the shaft's lean from the fist's axis (60°: carried at rest, tip high, the butt below the fist;
    /// 0: straight along +Z, for the back, <see cref="BackGear"/>).
    /// </summary>
    public static GameObject BuildSpear(float tilt = 60f)
    {
        var root = new GameObject("HuntTool_Spear");
        var pivot = new GameObject("Pivot");
        pivot.transform.SetParent(root.transform, false);
        pivot.transform.localEulerAngles = new Vector3(tilt, 0f, 0f);
        GameObject model = Model("Spear", HeldWeaponProps.Load()?.spear);
        if (model != null)
        {
            model.transform.SetParent(pivot.transform, false);
            model.SetActive(true);   // the root stays inactive
            root.SetActive(false);
            return root;
        }
        Part(pivot, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, 0.45f), new Vector3(90f, 0f, 0f), new Vector3(0.03f, 0.85f, 0.03f));
        Part(pivot, PrimitiveType.Cube, Metal(), new Vector3(0f, 0f, 1.37f), new Vector3(0f, 0f, 45f), new Vector3(0.035f, 0.035f, 0.16f));
        root.SetActive(false);
        return root;
    }

    /// <summary>
    /// The bow model of <see cref="HeldWeaponProps.bow"/> in tool space (limbs along +Z, string toward −Y),
    /// inactive; null without a model (no primitive bow: nothing is shown then).
    /// </summary>
    public static GameObject BuildBow() => Model("HeldWeapon_Bow", HeldWeaponProps.Load()?.bow);

    /// <summary>
    /// The spear model laid in projectile space (point at the origin, shaft toward −Z), inactive; null
    /// without a model.
    /// </summary>
    public static GameObject BuildSpearProjectile()
    {
        HeldWeaponProps props = HeldWeaponProps.Load();
        GameObject model = props != null ? Model("Spear", props.spear) : null;
        if (model == null) return null;
        NPCToolProps.Entry e = props.spear;
        Vector3 tip = e.gripOffset + Quaternion.Euler(e.gripEuler) * (props.spearTip * Mathf.Max(0.01f, e.scale));
        var root = new GameObject("SpearProjectile");
        root.SetActive(false);
        model.transform.SetParent(root.transform, false);
        model.transform.localPosition = -tip;
        model.SetActive(true);
        return root;
    }

    /// <summary>The arrow model of <see cref="HeldWeaponProps.arrow"/> in projectile space, inactive; null without a model.</summary>
    public static GameObject BuildArrowProjectile() => Model("Arrow", HeldWeaponProps.Load()?.arrow);

    /// <summary>
    /// The player's hunting knife (BUG-20261214-200039), inactive; right hand. Blade out of the top
    /// of the fist (+Z), edge toward the fingers (+Y), like a knife held for a slash.
    /// </summary>
    public static GameObject BuildKnife()
    {
        var root = new GameObject("HeldWeapon_Knife");
        Part(root, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, 0.005f), new Vector3(90f, 0f, 0f), new Vector3(0.028f, 0.055f, 0.028f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, 0f, 0.065f), Vector3.zero, new Vector3(0.022f, 0.05f, 0.012f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, 0.004f, 0.15f), Vector3.zero, new Vector3(0.005f, 0.03f, 0.16f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, -0.004f, 0.235f), new Vector3(-30f, 0f, 0f), new Vector3(0.005f, 0.018f, 0.03f));
        root.SetActive(false);
        return root;
    }

    // ───────── Models ─────────

    static NPCToolProps Props => NPCToolProps.Load();

    /// <summary>
    /// The model of <paramref name="entry"/> under a root in tool space, inactive; null without a
    /// model (asset missing, or its pack absent on this machine: the caller builds the primitive).
    /// </summary>
    internal static GameObject Model(string name, NPCToolProps.Entry entry)
    {
        if (entry == null || entry.prefab == null) return null;
        var root = new GameObject(name);
        root.SetActive(false); // the model's colliders never reach the physics scene
        GameObject model = Object.Instantiate(entry.prefab, root.transform, false);
        model.transform.localPosition = entry.gripOffset;
        model.transform.localRotation = Quaternion.Euler(entry.gripEuler);
        model.transform.localScale = Vector3.one * Mathf.Max(0.01f, entry.scale);
        // A held prop is a picture: no collider, no rigidbody.
        foreach (Rigidbody rb in model.GetComponentsInChildren<Rigidbody>(true)) Object.Destroy(rb);
        foreach (Collider c in model.GetComponentsInChildren<Collider>(true))
        {
            c.enabled = false;
            Object.Destroy(c);
        }
        return root;
    }

    // ───────── Tools (primitives) ─────────

    static GameObject Axe()
    {
        var root = new GameObject("ChoreTool_Axe");
        Part(root, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, 0.24f), new Vector3(90f, 0f, 0f), new Vector3(0.035f, 0.36f, 0.035f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, 0.06f, 0.56f), Vector3.zero, new Vector3(0.025f, 0.15f, 0.09f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, -0.02f, 0.56f), Vector3.zero, new Vector3(0.04f, 0.05f, 0.07f));
        root.SetActive(false);
        return root;
    }

    /// <summary>A long-handled tool from primitives: a 1.6 m pole through the fist, a head of <paramref name="head"/> at its low end.</summary>
    static GameObject LongTool(string name, Vector3 head)
    {
        var root = new GameObject(name);
        Part(root, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, -0.1f), new Vector3(90f, 0f, 0f), new Vector3(0.035f, 0.8f, 0.035f));
        Part(root, PrimitiveType.Cube, head.x > 0.2f && head.z > 0.2f ? Wicker() : Metal(), new Vector3(0f, head.y * 0.5f, -0.9f), Vector3.zero, head);
        root.SetActive(false);
        return root;
    }

    static GameObject Sickle()
    {
        var root = new GameObject("ChoreTool_Sickle");
        Part(root, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, 0.06f), new Vector3(90f, 0f, 0f), new Vector3(0.03f, 0.08f, 0.03f));
        // blade: three short segments bending into a hook
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, 0.02f, 0.2f), new Vector3(-15f, 0f, 0f), new Vector3(0.006f, 0.03f, 0.14f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, 0.08f, 0.29f), new Vector3(-60f, 0f, 0f), new Vector3(0.006f, 0.03f, 0.1f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, 0.15f, 0.29f), new Vector3(-115f, 0f, 0f), new Vector3(0.006f, 0.025f, 0.08f));
        root.SetActive(false);
        return root;
    }

    static GameObject Scraper()
    {
        var root = new GameObject("ChoreTool_Scraper");
        Part(root, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, 0.03f), new Vector3(90f, 0f, 0f), new Vector3(0.03f, 0.07f, 0.03f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, 0.05f, 0.02f), Vector3.zero, new Vector3(0.008f, 0.06f, 0.13f));
        root.SetActive(false);
        return root;
    }

    /// <summary>
    /// The rod model of <see cref="NPCToolProps.rod"/> (the one swappable reference), with a "Tip"
    /// child at <see cref="NPCToolProps.rodTip"/> and the line hanging from it; null without a model.
    /// </summary>
    static GameObject RodModel()
    {
        NPCToolProps props = Props;
        GameObject root = props != null ? Model("ChoreTool_FishingRod", props.rod) : null;
        if (root == null) return null;
        NPCToolProps.Entry e = props.rod;
        Quaternion r = Quaternion.Euler(e.gripEuler);
        var tip = new GameObject("Tip");
        tip.transform.SetParent(root.transform, false);
        tip.transform.localPosition = e.gripOffset + r * (props.rodTip * Mathf.Max(0.01f, e.scale));
        tip.transform.localRotation = r;
        Part(tip, PrimitiveType.Cylinder, Line(), new Vector3(0f, -0.6f, 0f), Vector3.zero, new Vector3(0.004f, 0.6f, 0.004f));
        return root;
    }

    /// <summary>A rustic fishing rod (SPEC_peche): a long thin branch out of the top of the fist, a line hanging from its tip.</summary>
    static GameObject Rod()
    {
        var root = new GameObject("ChoreTool_FishingRod");
        // Held forward and up: the rod rises 35° from the fist's axis, 2.2 m long.
        var pivot = new GameObject("Pivot");
        pivot.transform.SetParent(root.transform, false);
        pivot.transform.localEulerAngles = new Vector3(-35f, 0f, 0f);
        Part(pivot, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, 1.0f), new Vector3(90f, 0f, 0f), new Vector3(0.022f, 1.1f, 0.022f));
        Part(pivot, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, -0.1f), new Vector3(90f, 0f, 0f), new Vector3(0.035f, 0.12f, 0.035f));
        // The line: a thin dark thread hanging 1.2 m from the tip (world down when the rod is held up).
        var tip = new GameObject("Tip");
        tip.transform.SetParent(pivot.transform, false);
        tip.transform.localPosition = new Vector3(0f, 0f, 2.1f);
        Part(tip, PrimitiveType.Cylinder, Line(), new Vector3(0f, -0.6f, 0f), Vector3.zero, new Vector3(0.004f, 0.6f, 0.004f));
        root.SetActive(false);
        return root;
    }

    static GameObject Basket()
    {
        var root = new GameObject("ChoreTool_Basket");
        // hangs from its handle beyond the fingers (down when the arm hangs)
        Part(root, PrimitiveType.Cylinder, Wicker(), new Vector3(0f, 0.22f, 0f), Vector3.zero, new Vector3(0.3f, 0.09f, 0.3f));
        Part(root, PrimitiveType.Cube, Wicker(), new Vector3(0f, 0.08f, 0.14f), Vector3.zero, new Vector3(0.02f, 0.18f, 0.015f));
        Part(root, PrimitiveType.Cube, Wicker(), new Vector3(0f, 0.08f, -0.14f), Vector3.zero, new Vector3(0.02f, 0.18f, 0.015f));
        root.SetActive(false);
        return root;
    }

    static void Part(GameObject root, PrimitiveType type, Material material, Vector3 position, Vector3 euler, Vector3 scale)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        Object.Destroy(part.GetComponent<Collider>());
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localEulerAngles = euler;
        part.transform.localScale = scale;
        Renderer r = part.GetComponent<Renderer>();
        if (material != null) r.sharedMaterial = material;
    }

    static Material Wood() => wood != null ? wood : (wood = Lit("ChoreTool_Wood", new Color(0.42f, 0.29f, 0.17f), 0.25f, 0f));
    static Material Metal() => metal != null ? metal : (metal = Lit("ChoreTool_Iron", new Color(0.45f, 0.45f, 0.47f), 0.55f, 0.8f));
    static Material Wicker() => wicker != null ? wicker : (wicker = Lit("ChoreTool_Wicker", new Color(0.62f, 0.5f, 0.3f), 0.15f, 0f));
    static Material Line() => line != null ? line : (line = Lit("ChoreTool_Line", new Color(0.18f, 0.16f, 0.12f), 0.1f, 0f));

    static Material Lit(string name, Color color, float smoothness, float metallic)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return null;
        var m = new Material(shader) { name = name };
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", metallic);
        return m;
    }
}
