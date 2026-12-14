using UnityEngine;

/// <summary>
/// Read-only description of a waterfall placed by Tools/Claudius/Water/Place Waterfalls
/// (sits on the Waterfalls/&lt;name&gt; group). Handy for gameplay hooks later
/// (quest targets, ambience zones) without re-measuring the terrain.
/// </summary>
[DisallowMultipleComponent]
public class WaterfallInfo : MonoBehaviour
{
    public bool big;
    [Tooltip("Height of the fall, lip to water surface (m).")]
    public float drop;
    [Tooltip("Width of the falling water at the lip (m).")]
    public float width;
    [Tooltip("World position of the lip.")]
    public Vector3 lip;
    public int rocks;
    public int plants;
}
