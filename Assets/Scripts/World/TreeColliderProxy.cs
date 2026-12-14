using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One pooled set of buttress boxes, placed on a terrain tree by
/// <see cref="TreeColliderProxyPool"/>. Its colliders count as terrain trees for
/// ObstacleFeelers (see <c>ObstacleFeelers.IsTerrainTree</c>).
/// </summary>
[DisallowMultipleComponent]
public class TreeColliderProxy : MonoBehaviour
{
    readonly List<BoxCollider> boxes = new List<BoxCollider>();

    public void Place(TreeCollisionShape shape, Vector3 root, float yawDeg, float widthScale, float heightScale)
    {
        List<TreeCollisionShape.Buttress> list = shape.buttresses;
        while (boxes.Count < list.Count)
        {
            var go = new GameObject("Buttress") { layer = gameObject.layer };
            go.transform.SetParent(transform, false);
            boxes.Add(go.AddComponent<BoxCollider>());
        }

        transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        for (int i = 0; i < boxes.Count; i++)
        {
            bool used = i < list.Count;
            boxes[i].gameObject.SetActive(used);
            if (!used) continue;
            TreeCollisionShape.BoxFor(list[i], root, yawDeg, widthScale, heightScale,
                out Vector3 center, out Quaternion rotation, out Vector3 size);
            boxes[i].transform.SetPositionAndRotation(center, rotation);
            boxes[i].size = size;
        }
    }
}
