using UnityEngine;

/// <summary>
/// The player's camp (SPEC_survie §1.10): a tent and a bedroll pitched where the player goes
/// to sleep, outside the villages, when he owns both (equipment « tente » + « sac_de_couchage »).
/// One camp at a time: pitching elsewhere moves it. Sleeping within <see cref="UseRadius"/>
/// of it is « Camp » quality (90 %). Saved with the vitals.
///
/// Visual: the prefab Resources/Survival/PlayerCamp if it exists (forest / props agent),
/// else a placeholder (ridge tent and bedroll) built from primitives.
/// </summary>
public class PlayerCamp : MonoBehaviour
{
    public const string PrefabPath = "Survival/PlayerCamp";
    public const float UseRadius = 6f;
    /// <summary>No camp this close to a house: villages have inns.</summary>
    public const float VillageRadius = 35f;
    const float MaxSlopeDegrees = 18f;

    public static PlayerCamp Current { get; private set; }

    public static bool OwnsGear
    {
        get
        {
            PlayerEquipment e = PlayerEquipment.Instance;
            return e != null && e.Has(EquipmentCatalog.Tent) && e.Has(EquipmentCatalog.Bedroll);
        }
    }

    public static bool IsNear(Vector3 position)
    {
        if (Current == null) return false;
        Vector3 d = Current.transform.position - position;
        d.y = 0f;
        return d.sqrMagnitude <= UseRadius * UseRadius;
    }

    /// <summary>Can a camp be pitched here? <paramref name="reason"/> says why not.</summary>
    public static bool CanPitchAt(Vector3 position, out string reason)
    {
        reason = null;
        if (!OwnsGear) { reason = "Il vous faut une tente et un sac de couchage."; return false; }
        foreach (NPCHome h in NPCHome.All)
        {
            if (h == null) continue;
            Vector3 d = h.transform.position - position;
            d.y = 0f;
            if (d.sqrMagnitude < VillageRadius * VillageRadius) { reason = "Trop près du village pour camper."; return false; }
        }
        if (!NPCMovement.IsDryPoint(position)) { reason = "Le sol est trempé."; return false; }
        RaycastHit hit;
        if (Physics.Raycast(position + Vector3.up * 2f, Vector3.down, out hit, 5f, ~0, QueryTriggerInteraction.Ignore)
            && Vector3.Angle(hit.normal, Vector3.up) > MaxSlopeDegrees)
        { reason = "Le terrain est trop pentu."; return false; }
        return true;
    }

    /// <summary>Pitches (or moves) the camp at <paramref name="position"/>, facing <paramref name="yaw"/>.</summary>
    public static PlayerCamp PitchAt(Vector3 position, float yaw)
    {
        Remove();
        Vector3 feet;
        GroundSnap.FindSpot(position, 1.2f, 1.4f, null, 3f, NPCMovement.IsDryPoint, out feet);
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);

        GameObject prefab = Resources.Load<GameObject>(PrefabPath);
        GameObject go = prefab != null ? Instantiate(prefab, feet, rot) : BuildPlaceholder(feet, rot);
        go.name = "PlayerCamp";
        PlayerCamp camp = go.GetComponent<PlayerCamp>();
        if (camp == null) camp = go.AddComponent<PlayerCamp>();
        Current = camp;
        return camp;
    }

    public static void Remove()
    {
        if (Current != null) Destroy(Current.gameObject);
        Current = null;
    }

    void OnDestroy()
    {
        if (Current == this) Current = null;
    }

    // ===== Save =====

    public static void WriteSave(PlayerVitalsSaveData d)
    {
        d.hasCamp = Current != null;
        if (!d.hasCamp) return;
        d.campPosition = Current.transform.position;
        d.campYaw = Current.transform.eulerAngles.y;
    }

    public static void ReadSave(PlayerVitalsSaveData d)
    {
        Remove();
        if (d == null || !d.hasCamp || !SceneNames.IsGameActive) return;
        PitchAt(d.campPosition, d.campYaw);
    }

    // ===== Placeholder =====

    static GameObject BuildPlaceholder(Vector3 feet, Quaternion rot)
    {
        var root = new GameObject("PlayerCamp");
        root.transform.SetPositionAndRotation(feet, rot);
        Color canvas = new Color(0.47f, 0.42f, 0.32f);

        // Ridge tent: two canvas slopes leaning on each other.
        for (int side = -1; side <= 1; side += 2)
        {
            GameObject slope = Part(root.transform, PrimitiveType.Cube, "Slope", canvas);
            slope.transform.localPosition = new Vector3(side * 0.45f, 0.55f, 0f);
            slope.transform.localRotation = Quaternion.Euler(0f, 0f, side * -50f);
            slope.transform.localScale = new Vector3(1.35f, 0.04f, 2.1f);
        }
        GameObject ridge = Part(root.transform, PrimitiveType.Cylinder, "Ridge", new Color(0.3f, 0.22f, 0.14f));
        ridge.transform.localPosition = new Vector3(0f, 1.05f, 0f);
        ridge.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        ridge.transform.localScale = new Vector3(0.05f, 1.1f, 0.05f);

        // Bedroll in front of the entrance.
        GameObject roll = Part(root.transform, PrimitiveType.Cube, "Bedroll", new Color(0.33f, 0.37f, 0.27f));
        roll.transform.localPosition = new Vector3(0f, 0.05f, 1.6f);
        roll.transform.localScale = new Vector3(0.7f, 0.1f, 1.8f);
        return root;
    }

    static GameObject Part(Transform parent, PrimitiveType type, string name, Color color)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Collider c = go.GetComponent<Collider>();
        if (c != null) Destroy(c);
        go.transform.SetParent(parent, false);
        Renderer r = go.GetComponent<Renderer>();
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (r != null && lit != null)
        {
            var m = new Material(lit);
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", 0.1f);
            r.sharedMaterial = m;
        }
        return go;
    }
}
