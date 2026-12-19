using UnityEngine;

/// <summary>
/// One berth of a <see cref="PassersTent"/> as an aimable target (BUG-20261217-224553): the reticle
/// (<see cref="InteractionAim"/>) is tested against the mattress (<see cref="TryGetAimShape"/>), and
/// <see cref="PlayerTentBerth"/> offers « [E] Dormir » on it. Added at run time by the tent on each berth point
/// (on the ground under the mattress, +Z along it); it owns no collider nor renderer.
/// </summary>
[DisallowMultipleComponent]
public class PassersTentBerth : MonoBehaviour, IAimShape
{
    /// <summary>Mattress, in the berth's frame (PassersTentMenu: 0.78 × 1.95 m, 0.12 m high, blanket and pillow on it).</summary>
    public const float Width = 0.8f, Length = 2f, Height = 0.3f;

    public PassersTent Tent { get; private set; }
    public int Index { get; private set; } = -1;

    public void Bind(PassersTent tent, int index)
    {
        Tent = tent;
        Index = index;
    }

    /// <summary>The mattress's world box (axis-aligned around the turned berth).</summary>
    public bool TryGetAimShape(out Bounds shape)
    {
        Vector3 e = new Vector3(Width * 0.5f, Height * 0.5f, Length * 0.5f);
        Vector3 c = transform.position + Vector3.up * e.y;
        Quaternion q = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        shape = new Bounds(c, Vector3.zero);
        for (int i = 0; i < 8; i++)
            shape.Encapsulate(c + q * new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
        return true;
    }

    /// <summary>
    /// Does <paramref name="ray"/> cross the mattress itself (its turned box, not the wider axis-aligned one)?
    /// <paramref name="distance"/>: along the ray. Two berths side by side in a turned tent overlap as boxes: this picks one.
    /// </summary>
    public bool RayHits(Ray ray, out float distance)
    {
        Quaternion q = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        Quaternion inv = Quaternion.Inverse(q);
        Vector3 origin = inv * (ray.origin - transform.position);
        Vector3 dir = inv * ray.direction;
        var box = new Bounds(new Vector3(0f, Height * 0.5f, 0f), new Vector3(Width, Height, Length));
        return box.IntersectRay(new Ray(origin, dir), out distance);
    }
}
