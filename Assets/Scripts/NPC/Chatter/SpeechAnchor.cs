using UnityEngine;

/// <summary>
/// Where a speech bubble sits above an NPC: just over the head as it is NOW (the head bone,
/// so a villager seated at the fire gets it lower), and never under the visible name label
/// (<see cref="NPCNameDisplay"/>), which stays at standing height: the bubble stacks above it.
/// </summary>
public class SpeechAnchor
{
    /// <summary>Gap between the top of the head and the bottom of the bubble.</summary>
    public const float HeadClearance = 0.3f;
    /// <summary>Gap between the name label and the bottom of the bubble.</summary>
    public const float LabelClearance = 0.15f;
    /// <summary>Fallback when the model has neither a humanoid head nor renderers.</summary>
    const float DefaultHeight = 2.2f;

    readonly Transform root;
    readonly Transform head;
    readonly Renderer[] renderers;
    readonly NPCNameDisplay label;

    public Transform Root => root;

    public SpeechAnchor(Transform npc)
    {
        root = npc;
        label = npc.GetComponent<NPCNameDisplay>();
        Animator animator = npc.GetComponentInChildren<Animator>();
        if (animator != null && animator.isHuman) head = animator.GetBoneTransform(HumanBodyBones.Head);
        if (head == null) renderers = npc.GetComponentsInChildren<SkinnedMeshRenderer>();
    }

    /// <summary>World point of the bottom-centre of the bubble.</summary>
    public Vector3 BubbleBase()
    {
        Vector3 pos = root.position;
        float top = HeadTop();
        Vector3 p = new Vector3(pos.x, top + HeadClearance, pos.z);
        if (label != null && label.TryGetLabelTop(out Vector3 labelTop) && labelTop.y + LabelClearance > p.y)
            p.y = labelTop.y + LabelClearance;
        return p;
    }

    float HeadTop()
    {
        // The head bone is at the base of the skull: a little more for the top of the head.
        if (head != null) return head.position.y + 0.2f;
        if (renderers != null && renderers.Length > 0)
        {
            float max = float.MinValue;
            foreach (Renderer r in renderers)
                if (r != null && r.enabled) max = Mathf.Max(max, r.bounds.max.y);
            if (max > float.MinValue) return max;
        }
        return root.position.y + DefaultHeight;
    }
}
