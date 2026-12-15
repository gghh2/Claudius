using UnityEngine;

/// <summary>
/// Assets the craft needs at run time (Lot C2), loaded from <c>Resources/Survival/CraftingAssets</c>:
/// the campfire prefab the player lights (<see cref="PlayerCampfires"/>; the hamlet one,
/// Assets/Prefabs/World/Campfire/Campfire.prefab, not in Resources). Missing: the campfire
/// recipe is refused with a clear reason, nothing else breaks.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Survival/Crafting Assets", fileName = "CraftingAssets")]
public class CraftingAssets : ScriptableObject
{
    public const string ResourcePath = "Survival/CraftingAssets";

    [Tooltip("Campfire placed by the « Feu de camp » recipe (a prefab with a Campfire component).")]
    public GameObject campfirePrefab;

    static CraftingAssets cached;
    static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; loaded = false; }

    public static CraftingAssets Instance
    {
        get
        {
            if (!loaded)
            {
                loaded = true;
                cached = Resources.Load<CraftingAssets>(ResourcePath);
                if (cached == null) Debug.LogWarning("[Craft] Resources/" + ResourcePath + " introuvable : pas de feu de camp du joueur.");
            }
            return cached;
        }
    }

    public static GameObject CampfirePrefab => Instance != null ? Instance.campfirePrefab : null;
}
