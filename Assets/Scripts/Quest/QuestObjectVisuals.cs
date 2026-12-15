using UnityEngine;

/// <summary>
/// Dresses a spawned quest object: the logic prefab (a bare sphere for items, a cube for the old
/// « terminal ») keeps its components, its own renderer is hidden and a model from
/// <see cref="QuestVisualProps"/> is hung under it, standing on the ground. Items get a container
/// picked from their name; INTERACT objects get the engraved stone (« inscription »).
/// Nothing found (asset missing, packs absent): an item becomes a sack of primitives, an INTERACT
/// object keeps its old look.
/// Called from <see cref="QuestManagerHelper.ConfigureQuestObject"/>, the one place every spawned
/// quest object goes through (new quests and reloaded ones alike).
/// </summary>
public static class QuestObjectVisuals
{
    const string HolderName = "QuestVisual";
    const float GroundProbeUp = 1.5f, GroundProbeDown = 5f;

    static Material sackCloth, sackRope;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { sackCloth = sackRope = null; }

    public static void Apply(GameObject obj, string objectName, QuestObjectType type)
    {
        if (obj == null) return;
        if (type != QuestObjectType.Item && type != QuestObjectType.InteractableObject) return;
        if (obj.GetComponent<NPC>() != null) return;                 // an INTERACT prefab that is a character
        if (obj.transform.Find(HolderName) != null) return;          // already dressed

        QuestVisualProps props = QuestVisualProps.Load();
        QuestVisualProps.Entry entry = null;
        GameObject prefab = null;
        if (props != null)
        {
            if (type == QuestObjectType.InteractableObject) entry = props.inscription;
            else
            {
                entry = props.Match(objectName);
                if (entry == null || entry.Model() == null) entry = props.defaultItem;
            }
            if (entry != null) prefab = entry.Model();
        }
        if (prefab == null && type == QuestObjectType.InteractableObject) return;   // keep the old look

        // Holder cancelling the root's scale (the old prefabs are scaled, some not uniformly), kept
        // inactive while the model is prepared so its colliders never reach the physics scene.
        var holder = new GameObject(HolderName);
        holder.SetActive(false);
        Transform root = obj.transform;
        holder.transform.SetParent(root, false);
        Vector3 s = root.lossyScale;
        holder.transform.localScale = new Vector3(Inv(s.x), Inv(s.y), Inv(s.z));
        holder.transform.rotation = Quaternion.identity;

        GameObject model = prefab != null ? Object.Instantiate(prefab, holder.transform, false) : BuildSack(holder.transform);
        model.name = "Model";
        model.transform.localPosition = Vector3.zero;
        bool yaw = entry == null || entry.randomYaw;
        model.transform.localRotation = Quaternion.Euler(0f, yaw ? Random.Range(0f, 360f) : 0f, 0f);
        foreach (Rigidbody rb in model.GetComponentsInChildren<Rigidbody>(true)) Object.Destroy(rb);
        foreach (Collider c in model.GetComponentsInChildren<Collider>(true))
        {
            c.enabled = false;
            Object.Destroy(c);
        }

        // Size and seat: scale to the wanted height, then put the bottom centre of the bounds on the ground.
        float height = entry != null ? Mathf.Max(0.05f, entry.height) : 0.45f;
        Bounds b;
        if (LocalBounds(model.transform, holder.transform, out b) && b.size.y > 1e-4f)
        {
            float k = height / b.size.y;
            model.transform.localScale *= k;
            Vector3 foot = new Vector3(b.center.x, b.min.y, b.center.z) * k;
            Vector3 ground = GroundUnder(root, obj);
            model.transform.position = ground - holder.transform.TransformVector(foot);
        }

        Renderer own = obj.GetComponent<Renderer>();
        if (own != null) own.enabled = false;
        holder.SetActive(true);
    }

    static float Inv(float v) => 1f / Mathf.Max(1e-4f, Mathf.Abs(v));

    /// <summary>Bounds of every mesh under <paramref name="model"/>, in the space of <paramref name="space"/> (works on inactive objects).</summary>
    static bool LocalBounds(Transform model, Transform space, out Bounds bounds)
    {
        bounds = new Bounds();
        bool any = false;
        Matrix4x4 toSpace = space.worldToLocalMatrix;
        foreach (MeshFilter mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null) continue;
            Matrix4x4 m = toSpace * mf.transform.localToWorldMatrix;
            Bounds mb = mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (any) bounds.Encapsulate(p);
                else { bounds = new Bounds(p, Vector3.zero); any = true; }
            }
        }
        return any;
    }

    /// <summary>Ground point under the object (solid colliders only, not its own); its own position when nothing is hit.</summary>
    static Vector3 GroundUnder(Transform root, GameObject self)
    {
        Vector3 from = root.position + Vector3.up * GroundProbeUp;
        RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, GroundProbeUp + GroundProbeDown, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Vector3 point = root.position;
        foreach (RaycastHit h in hits)
        {
            if (h.collider == null || h.collider.transform.IsChildOf(self.transform)) continue;
            if (h.collider.GetComponentInParent<QuestObject>() != null) continue;    // another quest item of the same pile
            if (h.distance < best) { best = h.distance; point = h.point; }
        }
        return point;
    }

    // ───────── Last resort: a tied sack ─────────

    static GameObject BuildSack(Transform parent)
    {
        var root = new GameObject("Sack");
        root.transform.SetParent(parent, false);
        Part(root, PrimitiveType.Sphere, Cloth(), new Vector3(0f, 0.2f, 0f), new Vector3(0.42f, 0.4f, 0.38f));
        Part(root, PrimitiveType.Sphere, Cloth(), new Vector3(0.02f, 0.38f, 0f), new Vector3(0.24f, 0.2f, 0.22f));
        Part(root, PrimitiveType.Cylinder, Rope(), new Vector3(0.03f, 0.46f, 0f), new Vector3(0.1f, 0.012f, 0.1f));
        Part(root, PrimitiveType.Sphere, Cloth(), new Vector3(0.04f, 0.5f, 0f), new Vector3(0.16f, 0.08f, 0.15f));
        return root;
    }

    static void Part(GameObject root, PrimitiveType type, Material material, Vector3 position, Vector3 scale)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        Collider c = part.GetComponent<Collider>();
        if (c != null) { c.enabled = false; Object.Destroy(c); }
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        if (material != null) part.GetComponent<Renderer>().sharedMaterial = material;
    }

    static Material Cloth() => sackCloth != null ? sackCloth : (sackCloth = Lit("QuestSack_Cloth", new Color(0.55f, 0.46f, 0.32f)));
    static Material Rope() => sackRope != null ? sackRope : (sackRope = Lit("QuestSack_Rope", new Color(0.36f, 0.28f, 0.17f)));

    static Material Lit(string name, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return null;
        var m = new Material(shader) { name = name };
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", 0.08f);
        return m;
    }
}
