using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The villagers' hand lanterns hang by the door of their house (user decision of 2026-12-16, lanternes_crochet):
/// one iron hook per bed (<see cref="NPCHome.Capacity"/>, <see cref="MaxPerHome"/> at most) on the wall beside the
/// door, a lantern (<see cref="NPCToolProps.lantern"/>, unlit) on each; a house without a wall there (an open hut, a
/// door on stilts) gets a short wooden post beside the door with the hooks on top. Built at run time when the tool
/// registry is (<see cref="WorldTools"/>, kind <see cref="ToolKind.Lantern"/>): no scene object, no asset, the same
/// on every machine. A villager takes its lantern at dusk and hangs it back at dawn (NPCRoutine.Lantern.cs); the
/// lantern model on the hook is hidden while it is carried.
/// </summary>
public static class LanternHooks
{
    public const int MaxPerHome = 4;
    const float HookHeight = 1.8f;     // the hook's arm on the wall (m above the door point)
    const float ArmLength = 0.2f;      // out from the wall
    const float Spacing = 0.4f;        // between two hooks
    const float DoorClear = 0.95f;     // first hook this far beside the door's middle (past the frame)
    const float WallProbe = 3f;
    const float PostHeight = 1.95f;
    const float PostSide = 1.1f;       // a post this far beside the door point

    static GameObject root;
    static Material iron, wood;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { root = null; iron = null; wood = null; }

    /// <summary>Builds the hooks and lanterns of every home (again: the previous ones go) and adds the lanterns to <paramref name="into"/>.</summary>
    internal static int Build(List<LaidTool> into)
    {
        if (root != null) Object.Destroy(root);
        root = null;
        NPCToolProps props = NPCToolProps.Load();
        NPCToolProps.Entry entry = props != null ? props.lantern : null;
        if (entry == null || entry.prefab == null)
        {
            if (Log) Debug.LogWarning("[NPC] Lanternes au crochet : NPCToolProps.lantern vide, aucune lanterne près des portes (les PNJ marchent sans lumière).");
            return 0;
        }
        root = new GameObject("LanternHooks");
        var homes = new List<NPCHome>(NPCHome.All);
        homes.Sort((a, b) => string.CompareOrdinal(PathOf(a.transform), PathOf(b.transform)));   // stable keys
        int count = 0, posts = 0;
        foreach (NPCHome home in homes)
        {
            if (home == null) continue;
            int n = Mathf.Clamp(home.Capacity, 1, MaxPerHome);
            Vector3 outward = home.DoorFacing * Vector3.forward;
            outward.y = 0f;
            outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.forward;
            var hooks = new List<(Vector3 tip, Vector3 normal, Vector3 wall)>();
            WallHooks(home.Door, outward, n, hooks);
            if (hooks.Count < n && PostHooks(home.Door, outward, n - hooks.Count, hooks)) posts++;
            string key = "lantern:" + PathOf(home.transform) + "#";
            for (int i = 0; i < hooks.Count; i++)
            {
                LaidTool t = Hang(entry, hooks[i].tip, hooks[i].normal, key + i);
                if (t == null) continue;
                into.Add(t);
                count++;
            }
        }
        if (Log) Debug.Log($"[NPC] Lanternes au crochet : {count} près des portes de {homes.Count} maisons ({posts} sur un poteau).");
        return count;
    }

    static bool Log => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    // ───────── Places ─────────

    /// <summary>Hooks on the house wall beside the door: one side first, then the other.</summary>
    static void WallHooks(Vector3 door, Vector3 outward, int n, List<(Vector3, Vector3, Vector3)> hooks)
    {
        Vector3 from = door + Vector3.up * HookHeight + outward * 0.3f;
        if (!WallRay(from, -outward, WallProbe, out RaycastHit wall) || Mathf.Abs(wall.normal.y) > 0.3f) return;
        Vector3 normal = Flat(wall.normal);
        if (normal == Vector3.zero) return;
        Vector3 along = Vector3.Cross(Vector3.up, normal);
        foreach (float side in new[] { 1f, -1f })
        {
            for (int i = 0; hooks.Count < n && i < MaxPerHome; i++)
            {
                Vector3 p = wall.point + along * side * (DoorClear + i * Spacing);
                if (!WallRay(p + normal * 0.6f, -normal, 0.9f, out RaycastHit at) || Vector3.Dot(Flat(at.normal), normal) < 0.85f) break;
                // Room for the lantern below the hook (no shelf, no barrel in the way).
                Vector3 tip = at.point + normal * ArmLength;
                if (Physics.CheckSphere(tip + Vector3.down * 0.2f, 0.1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                AddArm(at.point, normal);
                hooks.Add((tip + Vector3.down * 0.02f, normal, at.point));
            }
            if (hooks.Count >= n) return;
        }
    }

    /// <summary>No wall: a wooden post beside the door, the hooks around its top. False if no room for it.</summary>
    static bool PostHooks(Vector3 door, Vector3 outward, int n, List<(Vector3, Vector3, Vector3)> hooks)
    {
        Vector3 right = Vector3.Cross(Vector3.up, outward);
        foreach (float side in new[] { 1f, -1f })
        {
            Vector3 foot = door + right * side * PostSide + outward * 0.2f;
            foot.y = ChoreSites.GroundHeight(foot, door.y);
            if (Physics.CheckCapsule(foot + Vector3.up * 0.3f, foot + Vector3.up * (PostHeight - 0.1f), 0.12f,
                                     Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            Part(PrimitiveType.Cylinder, Wood(), foot + Vector3.up * (PostHeight * 0.5f), Quaternion.identity, new Vector3(0.1f, PostHeight * 0.5f, 0.1f));
            for (int i = 0; i < n; i++)
            {
                Vector3 normal = Quaternion.Euler(0f, 360f * i / Mathf.Max(1, n), 0f) * outward;
                Vector3 at = foot + Vector3.up * (PostHeight - 0.12f) + normal * 0.05f;
                AddArm(at, normal);
                hooks.Add((at + normal * ArmLength + Vector3.down * 0.02f, normal, at));
            }
            return true;
        }
        return false;
    }

    /// <summary>A wall or post hit, not a body (an NPC standing at its door, the player).</summary>
    static bool WallRay(Vector3 from, Vector3 dir, float range, out RaycastHit hit)
    {
        RaycastHit[] hits = Physics.RaycastAll(from, dir, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit h in hits)
        {
            if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;
            if (h.collider.GetComponentInParent<NPC>() != null || h.collider.GetComponentInParent<CharacterController>() != null) continue;
            if (h.collider is TerrainCollider) break;
            hit = h;
            return true;
        }
        hit = default;
        return false;
    }

    // ───────── Models ─────────

    /// <summary>An iron arm out of the wall (a small plate on the wall, the bar, a hook bent down at its tip).</summary>
    static void AddArm(Vector3 wall, Vector3 normal)
    {
        Quaternion r = Quaternion.LookRotation(normal, Vector3.up);
        Part(PrimitiveType.Cube, Iron(), wall + normal * 0.005f, r, new Vector3(0.05f, 0.09f, 0.01f));
        Part(PrimitiveType.Cube, Iron(), wall + normal * (ArmLength * 0.5f), r, new Vector3(0.018f, 0.018f, ArmLength));
        Part(PrimitiveType.Cube, Iron(), wall + normal * (ArmLength - 0.01f) + Vector3.down * 0.02f, r, new Vector3(0.014f, 0.045f, 0.014f));
    }

    /// <summary>The lantern hanging from a hook tip (its handle there), unlit; registered as a laid tool.</summary>
    static LaidTool Hang(NPCToolProps.Entry entry, Vector3 tip, Vector3 normal, string key)
    {
        GameObject lantern = NPCChoreTools.Model("HookLantern", entry);
        if (lantern == null) return null;
        lantern.transform.SetParent(root.transform, false);
        lantern.transform.SetPositionAndRotation(tip, Quaternion.LookRotation(normal, Vector3.up));
        foreach (Light own in lantern.GetComponentsInChildren<Light>(true)) own.enabled = false;   // lit only when carried at night (NPCLanterns)
        lantern.SetActive(true);
        Vector3 centre = tip + Vector3.down * 0.15f;
        Renderer[] rs = lantern.GetComponentsInChildren<Renderer>();
        if (rs.Length > 0)
        {
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            centre = b.center;
        }
        float ground = ChoreSites.GroundHeight(centre, centre.y - HookHeight);
        return new LaidTool(ToolKind.Lantern, centre, centre.y - ground, entry.prefab, Vector3.one * Mathf.Max(0.01f, entry.scale), key,
                            null, -1, lantern);
    }

    static void Part(PrimitiveType type, Material m, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = "LanternHook_" + type;
        Collider c = go.GetComponent<Collider>();
        if (c != null) { c.enabled = false; Object.Destroy(c); }
        go.transform.SetParent(root.transform, false);
        go.transform.SetPositionAndRotation(position, rotation);
        go.transform.localScale = scale;
        Renderer r = go.GetComponent<Renderer>();
        if (r != null && m != null) r.sharedMaterial = m;
    }

    static Material Iron() => iron != null ? iron : (iron = Lit("LanternHook_Iron", new Color(0.16f, 0.15f, 0.14f), 0.35f, 0.7f));
    static Material Wood() => wood != null ? wood : (wood = Lit("LanternHook_Wood", new Color(0.36f, 0.26f, 0.17f), 0.15f, 0f));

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

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.zero;
    }

    static string PathOf(Transform t)
    {
        string path = t.name;
        for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
        return path + "@" + t.GetSiblingIndex();
    }
}
