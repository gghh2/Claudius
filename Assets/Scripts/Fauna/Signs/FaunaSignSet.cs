using UnityEngine;

/// <summary>
/// Props used by <see cref="FaunaSignField"/> for the signs of the fauna: old bones left by the predators, the
/// sticks of a nest. Created by Tools/Claudius/Exploration/Créer le jeu de traces de faune
/// (Resources/Exploration/FaunaSignSet.asset). Without it the field still lays tracks, droppings and eggs
/// (those need no prop), only the bones and the nest sticks are missing.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Exploration/Fauna Sign Set", fileName = "FaunaSignSet")]
public class FaunaSignSet : ScriptableObject
{
    public const string ResourcePath = "Exploration/FaunaSignSet";

    [Tooltip("Bone props (Bone_*) left around the predator territories: remains of their prey.")]
    public GameObject[] bones = new GameObject[0];
    [Tooltip("Stick pile under the eggs of a nest.")]
    public GameObject nestSticks;
}
