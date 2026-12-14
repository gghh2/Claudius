using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

[Serializable]
public class EquipmentSaveData
{
    public List<string> owned = new List<string>();
}

/// <summary>
/// Equipment owned by the player (ids from EquipmentCatalog). Self-bootstrapped
/// in the Game scene; deliberately NOT DontDestroyOnLoad: a new game starts
/// with nothing, a loaded game restores the list through SaveGameManager.
/// Systems react through OnEquipmentChanged rather than polling.
/// </summary>
public class PlayerEquipment : MonoBehaviour
{
    public static PlayerEquipment Instance { get; private set; }

    readonly HashSet<string> owned = new HashSet<string>();

    /// <summary>Raised after any change (grant or load). Argument: the id granted, or null after a load.</summary>
    public event Action<string> OnEquipmentChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Instance != null || scene.name != SceneNames.Game) return;
        new GameObject("PlayerEquipment").AddComponent<PlayerEquipment>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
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
        return new EquipmentSaveData { owned = new List<string>(owned) };
    }

    /// <summary>Replaces the owned set (null = old save = nothing owned). No toast.</summary>
    public void LoadSaveData(EquipmentSaveData data)
    {
        owned.Clear();
        if (data != null && data.owned != null)
            foreach (var id in data.owned)
                if (EquipmentCatalog.IsEquipment(id)) owned.Add(EquipmentCatalog.ResolveId(id)); // old ids migrated
        OnEquipmentChanged?.Invoke(null);
    }
}
