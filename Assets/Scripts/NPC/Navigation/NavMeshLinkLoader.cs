using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Adds the links of a <see cref="NavMeshLinkSet"/> to the NavMesh while enabled (edit mode too: the bake tests the
/// paths through them). Sits on the NavMeshWorld root written by the world bake.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class NavMeshLinkLoader : MonoBehaviour
{
    [SerializeField] NavMeshLinkSet set;

    readonly List<NavMeshLinkInstance> instances = new List<NavMeshLinkInstance>();

    public NavMeshLinkSet Set { get => set; set { this.set = value; Reload(); } }
    public int LoadedCount => instances.Count;

    void OnEnable() => AddAll();
    void OnDisable() => RemoveAll();

    /// <summary>Removes and adds every link again (after the set changed).</summary>
    public void Reload()
    {
        RemoveAll();
        if (isActiveAndEnabled) AddAll();
    }

    void AddAll()
    {
        if (set == null || set.links == null) return;
        foreach (NavMeshLinkSet.Link l in set.links)
        {
            var data = new NavMeshLinkData
            {
                startPosition = l.start,
                endPosition = l.end,
                width = Mathf.Max(0f, l.width),
                costModifier = -1f,
                bidirectional = true,
                area = 0,
                agentTypeID = set.agentTypeID,
            };
            NavMeshLinkInstance i = NavMesh.AddLink(data);
            if (NavMesh.IsLinkValid(i)) { NavMesh.SetLinkOwner(i, this); instances.Add(i); }
        }
    }

    void RemoveAll()
    {
        foreach (NavMeshLinkInstance i in instances) if (NavMesh.IsLinkValid(i)) NavMesh.RemoveLink(i);
        instances.Clear();
    }
}
