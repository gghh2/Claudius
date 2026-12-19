using UnityEngine;

/// <summary>
/// Keeps the body capsule on the animated body, sideways (BUG-20261217-214734: « la collision des protos est
/// décalée sur la droite »). The prefab builder (DinosaurAssetsBuilder.FitCapsule) puts the capsule's centre on the
/// root's axis (x = 0); on the Made_Rex dinosaurs the animated spine runs beside it (estimated from the F7 report: ~0.45 m at scale 1 on the
/// protoceratops, 0.85 m on the x1.8 pack beast), so the beast was pushed and hit beside its body. Here the capsule's
/// lateral centre is measured on the spine bones (Pelvis, Spine, Spine1, Neck) once the animation runs, then again
/// from time to time (walk and idle poses differ a little). The length axis (z), the height and the radius are kept.
/// Added by <see cref="CreatureLocomotion"/>; does nothing without a Z capsule or without those bones.
/// </summary>
[DisallowMultipleComponent]
public class CreatureBodyFit : MonoBehaviour
{
    const float FirstFitDelay = 0.5f;   // s: the Animator has posed the body
    const float RefitInterval = 2f;     // s
    const float MinShift = 0.03f;       // m (root space): smaller changes are ignored
    static readonly string[] SpineBones = { "Pelvis", "Spine", "Spine1", "Neck" };

    CapsuleCollider capsule;
    Transform[] bones;
    float nextFit;
    bool logged;

    void Awake()
    {
        capsule = GetComponent<CapsuleCollider>();
        var found = new System.Collections.Generic.List<Transform>();
        foreach (string name in SpineBones)
        {
            Transform b = CreatureRig.FindBone(transform, name);
            if (b != null) found.Add(b);
        }
        bones = found.ToArray();
        if (capsule == null || capsule.direction != 2 || bones.Length == 0) enabled = false;
        nextFit = Time.time + FirstFitDelay;
    }

    void LateUpdate()
    {
        if (Time.time < nextFit) return;
        nextFit = Time.time + RefitInterval;
        float x = 0f;
        int n = 0;
        foreach (Transform b in bones)
        {
            if (b == null) continue;
            x += transform.InverseTransformPoint(b.position).x;
            n++;
        }
        if (n == 0) { enabled = false; return; }
        x /= n;
        Vector3 c = capsule.center;
        if (Mathf.Abs(c.x - x) < MinShift) return;
        c.x = x;
        capsule.center = c;
        if (!logged && GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
        {
            logged = true;
            Debug.Log($"[Creature] {name} : capsule recentrée sur le corps (x = {x:F2} m, repère de la racine).");
        }
    }
}
