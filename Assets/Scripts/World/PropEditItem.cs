using UnityEngine;

/// <summary>
/// Marker of a prop opened for hand editing (editor tool Tools/Claudius/World/Éditer les props): a temporary
/// prefab instance standing for one instance of a <see cref="PathPropSet"/> (or a new prop when
/// <see cref="index"/> is -1). Lives only in the unsaved edit scene; never in Game.unity, never at run time.
/// </summary>
[AddComponentMenu("")]
[DisallowMultipleComponent]
public class PropEditItem : MonoBehaviour
{
    [Tooltip("Set the prop comes from (new props: the set chosen in the window).")]
    public PathPropSet set;
    [Tooltip("Instance index in the set when the zone was opened; -1 for a prop added by hand.")]
    public int index = -1;
    [Tooltip("Roadside vignette id (0: ordinary dressing). Kept as is.")]
    public byte story;
    [Tooltip("Solid near the player (the prefab's colliders, or a fitted box when it has none).")]
    public bool solid;

    // Transform when opened (change detection).
    [HideInInspector] public Vector3 originalPosition;
    [HideInInspector] public Quaternion originalRotation = Quaternion.identity;
    [HideInInspector] public Vector3 originalScale = Vector3.one;
}
