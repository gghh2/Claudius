using UnityEngine;

/// <summary>
/// Carries a billet on the right shoulder (SPEC_bucheronnage §4): the billet rests on the shoulder, lengthwise
/// along the walk, its front end a little up; the right hand holds it in front of the shoulder (two-bone IK on the
/// arm, applied after the animation each frame, so walking, idling and talking keep playing underneath; no state
/// added to any controller). Added on the model (the Animator's GameObject) by whoever carries: an NPC
/// woodcutter (NPCRoutine.Lumber.cs), later the player. Not a humanoid: the billet just rides above the shoulder.
/// </summary>
[DisallowMultipleComponent]
public class ShoulderCarry : MonoBehaviour
{
    const float FadeSeconds = 0.3f;
    const float FrontUpDeg = 12f;   // front end raised

    Animator body;
    Transform item;
    float radius = 0.12f, length = 1.2f;
    float weight;
    Transform upperArm, lowerArm, hand, chest;

    public bool Carrying => item != null;

    void Awake()
    {
        body = GetComponent<Animator>();
        if (body != null && body.isHuman)
        {
            upperArm = body.GetBoneTransform(HumanBodyBones.RightUpperArm);
            lowerArm = body.GetBoneTransform(HumanBodyBones.RightLowerArm);
            hand = body.GetBoneTransform(HumanBodyBones.RightHand);
            chest = body.GetBoneTransform(HumanBodyBones.UpperChest);
            if (chest == null) chest = body.GetBoneTransform(HumanBodyBones.Chest);
        }
    }

    /// <summary>Puts <paramref name="billet"/> on the shoulder (its length along its +Z, centred).</summary>
    public void Carry(GameObject billet, float billetRadius, float billetLength)
    {
        if (billet == null) return;
        if (item != null && item.gameObject != billet) Release();
        item = billet.transform;
        radius = billetRadius;
        length = billetLength;
        item.SetParent(chest != null ? chest : transform, true);
        Place();
    }

    /// <summary>Takes the billet off the shoulder (unparented, where it is); the arm goes back to the animation.</summary>
    public GameObject Release()
    {
        if (item == null) return null;
        GameObject go = item.gameObject;
        item.SetParent(null, true);
        item = null;
        return go;
    }

    void LateUpdate()
    {
        weight = Mathf.MoveTowards(weight, item != null ? 1f : 0f, Time.deltaTime / FadeSeconds);
        if (item != null) Place();
        if (weight > 0f && upperArm != null && lowerArm != null && hand != null) SolveArm();
    }

    Vector3 Forward => Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
    Vector3 Right => Vector3.Cross(Vector3.up, Forward);

    /// <summary>Shoulder joint, or a guess above the root for a model without bones.</summary>
    Vector3 Shoulder => upperArm != null ? upperArm.position : transform.position + Vector3.up * 1.45f + Right * 0.18f;

    void Place()
    {
        Vector3 f = Forward, r = Right;
        // on top of the shoulder, a little in toward the neck, the balance point just behind it
        Vector3 at = Shoulder + Vector3.up * (radius + 0.05f) - r * 0.04f - f * 0.05f;
        Vector3 along = Quaternion.AngleAxis(-FrontUpDeg, r) * f;
        item.SetPositionAndRotation(at, Quaternion.LookRotation(along, Vector3.up));
    }

    /// <summary>Right hand on the billet in front of the shoulder, elbow down and out (two bones, plane from the hint).</summary>
    void SolveArm()
    {
        Vector3 f = Forward, r = Right;
        Vector3 s = upperArm.position;
        Vector3 target = item != null
            ? item.position + item.forward * Mathf.Min(0.32f, length * 0.3f) + Vector3.up * radius * 0.5f
            : hand.position;
        Vector3 hint = s + f * 0.2f - Vector3.up * 0.3f + r * 0.2f;

        Quaternion upperAnim = upperArm.rotation, lowerAnim = lowerArm.rotation;
        float ab = Vector3.Distance(upperArm.position, lowerArm.position);
        float bc = Vector3.Distance(lowerArm.position, hand.position);
        Vector3 toTarget = target - s;
        float d = Mathf.Clamp(toTarget.magnitude, 0.05f, ab + bc - 0.002f);
        Vector3 dir = toTarget.sqrMagnitude > 1e-6f ? toTarget.normalized : f;
        Vector3 axis = Vector3.Cross(dir, hint - s);
        if (axis.sqrMagnitude < 1e-6f) axis = Vector3.Cross(dir, -Vector3.up);
        axis.Normalize();
        float cosA = Mathf.Clamp((ab * ab + d * d - bc * bc) / (2f * ab * d), -1f, 1f);
        Vector3 elbow = s + Quaternion.AngleAxis(Mathf.Acos(cosA) * Mathf.Rad2Deg, axis) * dir * ab;

        upperArm.rotation = Quaternion.FromToRotation(lowerArm.position - s, elbow - s) * upperArm.rotation;
        lowerArm.rotation = Quaternion.FromToRotation(hand.position - lowerArm.position, s + dir * d - lowerArm.position) * lowerArm.rotation;
        if (weight < 1f)
        {
            upperArm.rotation = Quaternion.Slerp(upperAnim, upperArm.rotation, weight);
            lowerArm.rotation = Quaternion.Slerp(lowerAnim, lowerArm.rotation, weight);
        }
    }

    void OnDisable()
    {
        weight = 0f;
    }
}
