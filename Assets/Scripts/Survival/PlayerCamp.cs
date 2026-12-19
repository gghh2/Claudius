using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The player's camp (SPEC_survie §1.10): a tent and a bedroll pitched where the player goes
/// to sleep, outside the villages, when he owns both (equipment « tente » + « sac_de_couchage »).
/// One camp at a time: pitching elsewhere moves it. Sleeping within <see cref="UseRadius"/>
/// of it is « Camp » quality (90 %). Saved with the vitals.
/// One camp per player (ADR 0003 step 0.3b): each camp knows its <see cref="Owner"/>; every call names the
/// player concerned (the sleeper, the one who pitches, the one whose vitals are saved).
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

    static readonly List<PlayerCamp> all = new List<PlayerCamp>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => all.Clear();

    /// <summary>The player whose camp this is.</summary>
    public PlayerIdentity Owner { get; private set; }

    /// <summary>The camp of the player <paramref name="who"/> belongs to, or null.</summary>
    public static PlayerCamp Of(Component who)
    {
        PlayerIdentity id = PlayerIdentity.Of(who);
        if (id == null) return null;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            if (all[i] == null) { all.RemoveAt(i); continue; }
            if (all[i].Owner == id) return all[i];
        }
        return null;
    }

    /// <summary>Does the player <paramref name="who"/> belongs to own a tent and a bedroll?</summary>
    public static bool OwnsGear(Component who)
    {
        PlayerEquipment e = PlayerIdentity.EquipmentOf(who);
        return e != null && e.Has(EquipmentCatalog.Tent) && e.Has(EquipmentCatalog.Bedroll);
    }

    /// <summary>Is <paramref name="position"/> by the camp of the player <paramref name="who"/> belongs to?</summary>
    public static bool IsNear(Component who, Vector3 position)
    {
        PlayerCamp camp = Of(who);
        if (camp == null) return false;
        Vector3 d = camp.transform.position - position;
        d.y = 0f;
        return d.sqrMagnitude <= UseRadius * UseRadius;
    }

    /// <summary>Can <paramref name="who"/>'s player pitch a camp here? <paramref name="reason"/> says why not.</summary>
    public static bool CanPitchAt(Component who, Vector3 position, out string reason)
    {
        reason = null;
        if (!OwnsGear(who)) { reason = "Il vous faut une tente et un sac de couchage."; return false; }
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

    /// <summary>Pitches (or moves) the camp of <paramref name="who"/>'s player at <paramref name="position"/>, facing <paramref name="yaw"/>.</summary>
    public static PlayerCamp PitchAt(Component who, Vector3 position, float yaw)
    {
        PlayerIdentity owner = PlayerIdentity.Of(who);
        if (owner == null) return null;
        Remove(owner);
        Vector3 feet;
        GroundSnap.FindSpot(position, 1.2f, 1.4f, null, 3f, NPCMovement.IsDryPoint, out feet);
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);

        GameObject prefab = Resources.Load<GameObject>(PrefabPath);
        GameObject go = prefab != null ? Instantiate(prefab, feet, rot) : BuildPlaceholder(feet, rot);
        go.name = "PlayerCamp";
        NavCarve.Add(go);   // the NPCs walk around the tent (NavMesh carving, ADR 0006)
        PlayerCamp camp = go.GetComponent<PlayerCamp>();
        if (camp == null) camp = go.AddComponent<PlayerCamp>();
        camp.Owner = owner;
        all.Add(camp);
        return camp;
    }

    /// <summary>Takes down the camp of the player <paramref name="who"/> belongs to.</summary>
    public static void Remove(Component who)
    {
        PlayerCamp camp = Of(who);
        if (camp == null) return;
        all.Remove(camp);
        Destroy(camp.gameObject);
    }

    void OnDestroy()
    {
        all.Remove(this);
    }

    // ===== Save =====

    /// <summary>Writes the camp of <paramref name="owner"/>'s player (its vitals) into <paramref name="d"/>.</summary>
    public static void WriteSave(Component owner, PlayerVitalsSaveData d)
    {
        PlayerCamp camp = Of(owner);
        d.hasCamp = camp != null;
        if (!d.hasCamp) return;
        d.campPosition = camp.transform.position;
        d.campYaw = camp.transform.eulerAngles.y;
    }

    /// <summary>Restores the camp of <paramref name="owner"/>'s player (its vitals) from <paramref name="d"/>.</summary>
    public static void ReadSave(Component owner, PlayerVitalsSaveData d)
    {
        Remove(owner);
        if (d == null || !d.hasCamp || !SceneNames.IsGameActive) return;
        PitchAt(owner, d.campPosition, d.campYaw);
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
