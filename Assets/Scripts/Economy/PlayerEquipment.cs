using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

[Serializable]
public class EquipmentSaveData
{
    public List<string> owned = new List<string>();
    /// <summary>The line lost its hook on a big fish (moved here from FishStocksSaveData: it is this character's line).</summary>
    public bool hookLost;
}

/// <summary>
/// Equipment owned by the player (ids from EquipmentCatalog). Lives on the player (ADR 0003, no static
/// Instance: PlayerRegistry.LocalEquipment / PlayerIdentity.Equipment), added by PlayerIdentity.
/// Every load of the Game scene starts from nothing (as when it was a scene object): a new game has
/// nothing, a loaded game restores the list through SaveGameManager.
/// Systems react through OnEquipmentChanged rather than polling.
/// </summary>
public class PlayerEquipment : MonoBehaviour
{
    readonly HashSet<string> owned = new HashSet<string>();

    /// <summary>Raised after any change (grant or load). Argument: the id granted, or null after a load.</summary>
    public event Action<string> OnEquipmentChanged;

    /// <summary>This player's line lost its hook (a big fish broke it): one hook is mounted before the next cast.</summary>
    public bool HookLost { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != SceneNames.Game) return;
        // The player outlives the scene (DontDestroyOnLoad): back in the Game scene, its equipment starts empty.
        PlayerControllerCC p = PlayerRegistry.Local;
        if (p == null) return;
        PlayerEquipment eq = p.GetComponent<PlayerEquipment>();
        if (eq == null) p.gameObject.AddComponent<PlayerEquipment>();
        else eq.ResetForNewScene();
    }

    /// <summary>Back to an empty set (new load of the Game scene). Raises OnEquipmentChanged(null) if anything was owned.</summary>
    void ResetForNewScene()
    {
        if (owned.Count == 0) return;
        owned.Clear();
        OnEquipmentChanged?.Invoke(null);
    }

    // Ids go through EquipmentCatalog.ResolveId: an old id (lanterne_a_plasma) is its new one.
    public bool Has(string id) => !string.IsNullOrEmpty(id) && owned.Contains(EquipmentCatalog.ResolveId(id));

    public IEnumerable<string> Owned => owned;

    /// <summary>Gives an item to the player. Returns false if unknown or already owned.</summary>
    public bool Grant(string id)
    {
        id = EquipmentCatalog.ResolveId(id);
        if (!EquipmentCatalog.IsEquipment(id) || owned.Contains(id)) return false;
        owned.Add(id);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Equipment] +{id}");
        OnEquipmentChanged?.Invoke(id);
        return true;
    }

    public EquipmentSaveData GetSaveData()
    {
        return new EquipmentSaveData { owned = new List<string>(owned), hookLost = HookLost };
    }

    /// <summary>Replaces the owned set (null = old save = nothing owned). No toast.</summary>
    public void LoadSaveData(EquipmentSaveData data)
    {
        owned.Clear();
        HookLost = data != null && data.hookLost;
        if (data != null && data.owned != null)
            foreach (var id in data.owned)
                if (EquipmentCatalog.IsEquipment(id)) owned.Add(EquipmentCatalog.ResolveId(id)); // old ids migrated
        OnEquipmentChanged?.Invoke(null);
    }
}
