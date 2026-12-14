using UnityEngine;

/// <summary>
/// Hand tools of the chores (<see cref="ChoreKind"/>), built from primitives (low poly, no asset):
/// axe (wood), sickle (vegetable beds), scraper (hides), basket (picking, left hand).
/// <see cref="Attach"/> parents one to the hand bone, oriented from the hand's own bones (knuckle
/// line and fingers), so it sits in the fist whatever the rig's bone axes. Tool space: the handle
/// runs along +Z out of the top of the fist (thumb side), the blade / edge points along +Y (the
/// way the fingers point), the grip is at the origin.
/// </summary>
public static class NPCChoreTools
{
    static Material wood, metal, wicker;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { wood = metal = wicker = null; }

    /// <summary>Hand holding the tool of <paramref name="kind"/> (the basket goes in the left hand).</summary>
    public static HumanBodyBones HandFor(ChoreKind kind) =>
        kind == ChoreKind.Gather ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;

    /// <summary>A new tool for <paramref name="kind"/>, inactive; null for none.</summary>
    public static GameObject Build(ChoreKind kind)
    {
        switch (kind)
        {
            case ChoreKind.Woodpile:
            case ChoreKind.Woodcut: return Axe();
            case ChoreKind.Field: return Sickle();
            case ChoreKind.Hides: return Scraper();
            case ChoreKind.Gather: return Basket();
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

    /// <summary>A hunter's spear (Lot 5, carried on the way out and back), inactive; right hand.</summary>
    public static GameObject BuildSpear()
    {
        var root = new GameObject("HuntTool_Spear");
        // Carried at rest: the shaft leans up and forward from the fist (tip high), the butt below it.
        var pivot = new GameObject("Pivot");
        pivot.transform.SetParent(root.transform, false);
        pivot.transform.localEulerAngles = new Vector3(60f, 0f, 0f);
        Part(pivot, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, 0.45f), new Vector3(90f, 0f, 0f), new Vector3(0.03f, 0.85f, 0.03f));
        Part(pivot, PrimitiveType.Cube, Metal(), new Vector3(0f, 0f, 1.37f), new Vector3(0f, 0f, 45f), new Vector3(0.035f, 0.035f, 0.16f));
        root.SetActive(false);
        return root;
    }

    // ───────── Tools ─────────

    static GameObject Axe()
    {
        var root = new GameObject("ChoreTool_Axe");
        Part(root, PrimitiveType.Cylinder, Wood(), new Vector3(0f, 0f, 0.24f), new Vector3(90f, 0f, 0f), new Vector3(0.035f, 0.36f, 0.035f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, 0.06f, 0.56f), Vector3.zero, new Vector3(0.025f, 0.15f, 0.09f));
        Part(root, PrimitiveType.Cube, Metal(), new Vector3(0f, -0.02f, 0.56f), Vector3.zero, new Vector3(0.04f, 0.05f, 0.07f));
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
