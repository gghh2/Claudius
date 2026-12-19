using System.Collections;
using UnityEngine;

/// <summary>
/// Service de « mise hors jeu » du joueur (croque par un dinosaure, plus tard :
/// chute dans l'eau...) : coupe les commandes, fondu au noir, teleporte le
/// joueur a son point de reapparition (<see cref="PlayerSpawnPoint"/>), recale
/// la camera, fondu retour, puis quelques secondes d'invulnerabilite.
///
/// Les morsures passent desormais par PlayerVitals (points de vie) ; la mort
/// (PlayerDeathFlow) se sert de TeleportTo et Protect.
/// Added to the player on first use (nothing to place in the scene): the state (respawning, grace) is that
/// player's own (ADR 0003, step 0.3b). Access: <see cref="IsProtectedFor"/>, <see cref="Protect"/>,
/// <see cref="TryCatchPlayer"/>, given the player concerned.
/// </summary>
public class PlayerRespawn : MonoBehaviour
{
    [Tooltip("Duree (s) du fondu au noir.")]
    [SerializeField] float fadeOutDuration = 0.6f;
    [Tooltip("Duree (s) d'ecran noir pendant la teleportation.")]
    [SerializeField] float blackHoldDuration = 0.5f;
    [Tooltip("Duree (s) du retour de l'image.")]
    [SerializeField] float fadeInDuration = 0.8f;
    [Tooltip("Invulnerabilite (s) apres la reapparition : les creatures ignorent le joueur.")]
    [SerializeField] float invulnerabilityDuration = 3f;
    [Tooltip("Message affiche apres la reapparition (vide = aucun).")]
    [SerializeField] string respawnMessage = "Croqué ! Retour au point de départ.";

    bool isRespawning;
    float invulnerableUntil;

    /// <summary>
    /// Vrai pendant un respawn et la periode d'invulnerabilite qui suit : le
    /// joueur ne peut pas etre attrape.
    /// </summary>
    public bool IsProtected => isRespawning || Time.time < invulnerableUntil;

    /// <summary>True when the player <paramref name="who"/> belongs to is protected (respawning, grace).</summary>
    public static bool IsProtectedFor(Component who)
    {
        PlayerRespawn r = PlayerIdentity.RespawnOf(who);
        return r != null && r.IsProtected;
    }

    // ===== API =====

    /// <summary>
    /// Le joueur se fait attraper. Renvoie faux si c'est impossible (deja en
    /// cours de respawn, invulnerable, pas de joueur).
    /// </summary>
    /// <param name="who">The player caught (or one of its components).</param>
    /// <param name="cause">Texte pour les logs (ex. nom de la creature).</param>
    public static bool TryCatchPlayer(Component who, string cause)
    {
        PlayerControllerCC player = who != null ? who.GetComponentInParent<PlayerControllerCC>() : null;
        if (player == null || IsProtectedFor(player)) return false;

        PlayerRespawn service = GetOrCreate(player);
        if (service == null) return false;
        service.isRespawning = true; // protege des la morsure (avant la 1re frame de la coroutine)
        service.StartCoroutine(service.RespawnRoutine(player, cause));
        return true;
    }

    /// <summary>
    /// Teleporte immediatement le joueur a son point de reapparition (sans
    /// fondu). Utilise aussi par le bouton « Respawn » du menu pause.
    /// </summary>
    public static void TeleportToSpawn(GameObject player)
    {
        if (player == null) return;
        if (!PlayerSpawnPoint.HasValue)
        {
            Debug.LogWarning("[Respawn] Aucun point de reapparition enregistre : joueur laisse sur place.");
            return;
        }
        TeleportTo(player, PlayerSpawnPoint.Position, PlayerSpawnPoint.Rotation);
    }

    /// <summary>
    /// Teleporte immediatement le joueur en <paramref name="position"/> (sans fondu) et recale
    /// la camera. Utilise aussi par la mort (reapparition au lieu de repos, PlayerDeathFlow).
    /// </summary>
    public static void TeleportTo(GameObject player, Vector3 position, Quaternion rotation)
    {
        if (player == null) return;

        // Un CharacterController actif ecrase la position assignee : le couper.
        var controller = player.GetComponent<CharacterController>();
        bool wasEnabled = controller != null && controller.enabled;
        if (controller != null) controller.enabled = false;

        player.transform.SetPositionAndRotation(position, rotation);
        // The fall speed gathered before the teleport must not carry the player straight back down.
        var pcc = player.GetComponent<PlayerControllerCC>();
        if (pcc != null) pcc.ResetFall();

        var body = player.GetComponent<Rigidbody>();
        if (body != null && !body.isKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        if (controller != null && wasEnabled) controller.enabled = true;

        Camera main = Camera.main;
        CameraFollow follow = main != null ? main.GetComponent<CameraFollow>() : null;
        if (follow != null && follow.enabled) follow.SnapToTarget();
    }

    /// <summary>Quelques secondes d'invulnerabilite (apres une reapparition) : les creatures ignorent le joueur.</summary>
    public static void Protect(Component who, float seconds)
    {
        PlayerRespawn service = GetOrCreate(who);
        if (service == null) return;
        service.invulnerableUntil = Mathf.Max(service.invulnerableUntil, Time.time + seconds);
    }

    // ===== Interne =====

    /// <summary>The service of the player <paramref name="who"/> belongs to, added to it if needed; null off a player.</summary>
    static PlayerRespawn GetOrCreate(Component who)
    {
        PlayerIdentity id = PlayerIdentity.Of(who);
        if (id == null) return null;
        PlayerRespawn r = id.Respawn;
        return r != null ? r : id.gameObject.AddComponent<PlayerRespawn>();
    }

    IEnumerator RespawnRoutine(PlayerControllerCC player, string cause)
    {
        isRespawning = true;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log($"[Respawn] Joueur attrape ({cause}) -> retour au point {PlayerSpawnPoint.Position}");

        player.EnableControls(false);
        ScreenFader fader = ScreenFader.Instance;
        yield return fader.FadeOut(fadeOutDuration);

        if (player != null) TeleportToSpawn(player.gameObject);
        yield return new WaitForSecondsRealtime(blackHoldDuration);

        yield return fader.FadeIn(fadeInDuration);
        if (player != null) player.EnableControls(true);

        isRespawning = false;
        invulnerableUntil = Time.time + invulnerabilityDuration;

        if (!string.IsNullOrEmpty(respawnMessage) && NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo(respawnMessage);
    }
}
