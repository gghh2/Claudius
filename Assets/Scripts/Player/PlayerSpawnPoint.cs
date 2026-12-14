using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Point de reapparition du joueur (source unique pour le « Respawn » du menu
/// pause et pour <see cref="PlayerRespawn"/>).
///
/// Toujours la position initiale du joueur dans la scene (relevee au
/// chargement, avant qu'une sauvegarde ne deplace le joueur) : se faire
/// croquer ramene au vrai point de depart, pas a l'endroit de la sauvegarde.
/// </summary>
public static class PlayerSpawnPoint
{
    public static bool HasValue { get; private set; }
    public static Vector3 Position { get; private set; }
    public static Quaternion Rotation { get; private set; } = Quaternion.identity;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Init()
    {
        HasValue = false;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    // sceneLoaded arrive apres les Awake de la scene mais avant les Start et
    // avant l'application d'une sauvegarde : le joueur est a sa place d'origine.
    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        // Ne jamais effacer un point deja releve par le joueur (Awake) si on
        // ne retrouve pas le joueur ici.
        var player = Object.FindFirstObjectByType<PlayerControllerCC>();
        if (player != null) Set(player.transform.position, player.transform.rotation);
    }

    /// <summary>Enregistre la position du joueur si aucun point n'est encore connu pour cette scene.</summary>
    public static void CaptureIfUnset(Transform player)
    {
        if (HasValue || player == null) return;
        Set(player.position, player.rotation);
        Debug.Log($"[Respawn] Point de depart enregistre : {player.position}");
    }

    public static void Set(Vector3 position, Quaternion rotation)
    {
        Position = position;
        Rotation = rotation;
        HasValue = true;
    }
}
