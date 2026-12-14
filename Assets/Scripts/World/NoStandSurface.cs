using UnityEngine;

/// <summary>
/// Marks a collider the player cannot stand on (house roofs): PlayerControllerCC
/// treats it as a slope steeper than its limit, so the player slides off it and
/// cannot walk or jump up it (BUG-20261213-224843).
/// </summary>
[DisallowMultipleComponent]
public class NoStandSurface : MonoBehaviour { }
