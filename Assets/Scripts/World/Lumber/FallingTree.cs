using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A felled tree (SPEC_bucheronnage §1): the terrain tree's own prototype as a GameObject, hinged at the cut
/// (<see cref="LumberConfig.StumpHeight"/>), that tips over and lies. The fall is animated, not simulated: a rod
/// pivoting on its foot (θ'' = 3g / 2L · sin θ), from a creak to the impact, a small rebound, then at rest on the
/// ground's slope (<see cref="LumberWorld"/> gives the rest angle). Same result on every machine (ADR 0003).
/// While it sweeps the last part of its arc, whoever is under the trunk is hurt once: the player
/// (<see cref="PlayerVitals.TakeDamage"/>), an animal (<see cref="CreatureLife.TakeDamage"/>). NPCs are never
/// hurt (ADR 0001); the feller warns them before (NPCRoutine.Lumber.cs, PlayerLumber), and the feller himself is
/// never hurt by his own tree. Colliders on once lying.
/// A trunk loaded from a save is placed lying at once.
/// </summary>
public class FallingTree : MonoBehaviour
{
    const float CreakSeconds = 1.4f;
    const float Gravity = 9.81f;
    const float SweepFromDeg = 35f;

    Vector3 axis;            // hinge axis (horizontal, across the fall)
    Transform feller;        // who felled it: never hurt by it (the same rule for an NPC and the player)
    float restDeg;
    float lengthM, radiusM;
    float theta, omega;      // degrees, degrees per second
    float creak;
    bool landed, bounced;
    readonly HashSet<Object> hurt = new HashSet<Object>();
    Collider[] colliders;
    static readonly Collider[] hits = new Collider[32];

    /// <summary>Still moving (not yet at rest on the ground).</summary>
    public bool Falling => !landed;

    /// <summary>
    /// Builds the trunk: <paramref name="prefab"/> (the terrain prototype) at the tree's place, scale and yaw, hinged at
    /// the cut, falling toward <paramref name="dir"/> down to <paramref name="restDeg"/> from the vertical.
    /// <paramref name="animate"/> false: lying at once (a load).
    /// </summary>
    public static FallingTree Spawn(Transform parent, GameObject prefab, Vector3 foot, float yawDeg, float widthScale, float heightScale,
                                    float radius, float length, Vector3 dir, float restDeg, bool animate, Transform feller = null)
    {
        var pivot = new GameObject("Lumber_FallenTree");
        pivot.transform.SetParent(parent, false);
        pivot.transform.SetPositionAndRotation(foot + Vector3.up * LumberConfig.StumpHeight, Quaternion.identity);
        if (prefab != null)
        {
            GameObject model = Instantiate(prefab, pivot.transform, false);
            model.name = prefab.name;
            model.transform.localPosition = new Vector3(0f, -LumberConfig.StumpHeight, 0f);
            model.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            model.transform.localScale = new Vector3(widthScale, heightScale, widthScale);
            foreach (Rigidbody rb in model.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
        }
        var tree = pivot.AddComponent<FallingTree>();
        tree.axis = Vector3.Cross(Vector3.up, dir).normalized;
        tree.feller = feller;
        tree.restDeg = restDeg;
        tree.lengthM = Mathf.Max(2f, length);
        tree.radiusM = radius;
        tree.colliders = pivot.GetComponentsInChildren<Collider>(true);
        NavCarve.Box(pivot, new Vector3(0f, tree.lengthM * 0.5f, 0f), new Vector3(radius * 2f, tree.lengthM, radius * 2f)).enabled = !animate;   // lying trunk: NavMesh carving once down (ADR 0006)
        if (animate)
        {
            tree.SetColliders(false);
            LumberAudio.Play(LumberAudio.Kind.Crack, foot + Vector3.up);
        }
        else
        {
            tree.theta = restDeg;
            tree.landed = true;
            tree.Apply();
        }
        return tree;
    }

    void SetColliders(bool on)
    {
        if (colliders == null) return;
        foreach (Collider c in colliders) if (c != null) c.enabled = on;
    }

    void Apply() => transform.rotation = Quaternion.AngleAxis(theta, axis);

    void Update()
    {
        if (landed) return;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        if (creak < CreakSeconds)
        {
            // the hinge gives: a slow lean before the real fall
            creak += dt;
            theta = Mathf.Lerp(0f, LumberConfig.FallStartDeg, creak / CreakSeconds);
            Apply();
            if (creak >= CreakSeconds) LumberAudio.Play(LumberAudio.Kind.Fall, transform.position + Vector3.up * lengthM * 0.5f);
            return;
        }
        float k = 1.5f * Gravity / lengthM * Mathf.Rad2Deg;   // θ'' in deg/s² per sin θ
        omega += k * Mathf.Sin(theta * Mathf.Deg2Rad) * dt;
        theta += omega * dt;
        if (theta >= SweepFromDeg && !bounced) Sweep();
        if (theta >= restDeg)
        {
            theta = restDeg;
            if (!bounced)
            {
                bounced = true;
                omega = -omega * LumberConfig.FallRebound;
                LumberAudio.Play(LumberAudio.Kind.Impact, transform.position + Quaternion.AngleAxis(theta, axis) * Vector3.up * lengthM * 0.6f);
            }
            else
            {
                landed = true;
                SetColliders(true);
                NavCarve.Set(gameObject, true);
            }
        }
        Apply();
    }

    /// <summary>Whoever is under the trunk's sweeping part is hurt, once.</summary>
    void Sweep()
    {
        Vector3 up = Quaternion.AngleAxis(theta, axis) * Vector3.up;
        Vector3 a = transform.position + up * lengthM * 0.25f;
        Vector3 b = transform.position + up * lengthM * 0.95f;
        int n = Physics.OverlapCapsuleNonAlloc(a, b, radiusM + 0.35f, hits, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float dm = radiusM * 20f;
        float damage = LumberConfig.CrushDamage * Mathf.Clamp(dm / 4f, 0.5f, 2f);
        for (int i = 0; i < n; i++)
        {
            Collider c = hits[i];
            if (c == null || c is TerrainCollider || c.transform.IsChildOf(transform)) continue;
            if (feller != null && c.transform.IsChildOf(feller)) continue;
            PlayerVitals vitals = c.GetComponentInParent<PlayerVitals>();
            if (vitals != null)
            {
                if (hurt.Add(vitals))
                {
                    vitals.TakeDamage(damage, DamageCause.Other);
                    if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log($"[LUMBER] Arbre tombé sur le joueur : -{damage:F0} PV.");
                }
                continue;
            }
            CreatureLife life = c.GetComponentInParent<CreatureLife>();
            if (life != null && hurt.Add(life))
                life.TakeDamage(new DamageInfo(damage * 3f, DamageSourceKind.Creature, null, c.ClosestPoint(b), transform.position));
        }
    }
}
