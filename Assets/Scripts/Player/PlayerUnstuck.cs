using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// « Se débloquer » (BUG-20261214-194540): puts the player back on safe, walkable ground when the
/// terrain or the decor holds them (wedged between two slopes too steep to stand on, caught in props).
///   - Safe positions are recorded on the way: on the ground, not steep, dry, controls on, at least
///     <see cref="RecordSpacing"/> apart (the last <see cref="MaxSafe"/> kept).
///   - <see cref="TryUnstick"/> moves the player to the most recent of them that is not the stuck
///     spot itself (within <see cref="MaxSafeDistance"/>); without one, to the nearest free, dry,
///     walkable spot found around (<see cref="GroundSnap"/>); without that, to the spawn point.
///   - Refused while swimming, dead, in a time skip, in combat (hurt in the last
///     <see cref="CombatSeconds"/> s or a creature hunting the player) and during the cooldown.
/// Entry points: the pause menu (« Se débloquer », key U there) and the console (« debloquer »).
/// Stuck on a steep slope while pushing a move key, a hint tells where the action is.
/// Installs itself on the player in any scene that has one.
/// </summary>
public class PlayerUnstuck : MonoBehaviour
{
    public const float CooldownSeconds = 20f;
    const float CombatSeconds = 8f;
    const float CombatCreatureRadius = 60f;
    const float RecordInterval = 0.5f;
    const float RecordSpacing = 2f;
    const int MaxSafe = 12;
    const float MinMoveAway = 2.5f;      // a safe point closer than this is the stuck spot itself
    const float MaxSafeDistance = 80f;   // older than that: search around instead
    const float SearchRadius = 8f;
    const float WalkableMargin = 5f;     // degrees under the controller's slope limit
    const float StuckHintSeconds = 2.5f;
    const float StuckHintRepeat = 90f;
    const float StuckMoveEpsilon = 0.3f;
    const float FallThroughDepth = 2f;    // feet this far under the terrain surface: fell through
    const float VoidDepth = -100f;        // off the terrain, under this height: fell into the void
    const float FallCheckInterval = 0.25f;

    PlayerControllerCC player;
    CharacterController cc;
    PlayerVitals vitals;
    readonly List<Vector3> safe = new List<Vector3>();
    float nextRecord;
    float lastUse = -999f;
    float lastHurt = -999f;
    float stuckSince = -1f;
    Vector3 stuckFrom;
    float lastHint = -999f;
    float nextFallCheck;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        var p = PlayerRegistry.Local;
        if (p == null || p.GetComponent<PlayerUnstuck>() != null) return;
        p.gameObject.AddComponent<PlayerUnstuck>();
    }

    void Awake()
    {
        player = GetComponent<PlayerControllerCC>();
        cc = GetComponent<CharacterController>();
    }

    void OnDestroy()
    {
        if (vitals != null) vitals.Damaged -= OnDamaged;
    }

    void OnDamaged(float amount, DamageCause cause) { lastHurt = Time.time; }

    void Update()
    {
        if (vitals == null && PlayerIdentity.VitalsOf(this) != null)
        {
            vitals = PlayerIdentity.VitalsOf(this);
            vitals.Damaged += OnDamaged;
        }
        if (player == null) return;
        CatchFallThrough();
        if (GamePause.IsPaused) return;
        if (Time.time >= nextRecord)
        {
            nextRecord = Time.time + RecordInterval;
            RecordIfSafe();
        }
        WatchForStuck();
    }

    void RecordIfSafe()
    {
        if (!player.ControlsEnabled || !player.IsGrounded || player.OnSteepSlope || player.IsSwimming()) return;
        if (PlayerIdentity.FireSeatOf(this)?.IsSeated == true || TimeSkipDirector.IsBusy) return;
        if (cc != null && !cc.enabled) return;
        Vector3 p = transform.position;
        if (!NPCMovement.IsDryPoint(p)) return;
        if (safe.Count > 0 && (safe[safe.Count - 1] - p).sqrMagnitude < RecordSpacing * RecordSpacing) return;
        safe.Add(p);
        if (safe.Count > MaxSafe) safe.RemoveAt(0);
    }

    /// <summary>
    /// Safety net: the player under the terrain (placed a hair below its surface, a long frame hitch, a hole in
    /// the collider) or under <see cref="VoidDepth"/> off the terrain is put back on the ground at once: the
    /// latest safe point near above, else the terrain surface right there, else the spawn point. No cooldown.
    /// </summary>
    void CatchFallThrough()
    {
        if (Time.unscaledTime < nextFallCheck) return;
        nextFallCheck = Time.unscaledTime + FallCheckInterval;
        if (cc != null && !cc.enabled) return; // a teleport or a scripted move is placing the player
        Vector3 p = transform.position;
        bool onTerrain = TryGroundHeight(p, out float ground);
        if (onTerrain ? p.y > ground - FallThroughDepth : p.y > VoidDepth) return;

        Vector3 target;
        string how;
        if (TryLastSafeAbove(p, out target)) how = "derniere position sure";
        else if (onTerrain) { target = new Vector3(p.x, ground, p.z); how = "surface du terrain"; }
        else if (PlayerSpawnPoint.HasValue) { target = PlayerSpawnPoint.Position; how = "point de reapparition"; }
        else return;

        PlayerRespawn.TeleportTo(gameObject, target + Vector3.up * 0.1f, transform.rotation);
        Debug.LogWarning($"[Player] Tombe sous le terrain en {p} : remis en {target} ({how}).");
    }

    bool TryLastSafeAbove(Vector3 from, out Vector3 target)
    {
        for (int i = safe.Count - 1; i >= 0; i--)
        {
            Vector3 s = safe[i];
            float dx = s.x - from.x, dz = s.z - from.z;
            if (dx * dx + dz * dz > MaxSafeDistance * MaxSafeDistance || !IsStandable(s)) continue;
            target = s;
            return true;
        }
        target = from;
        return false;
    }

    /// <summary>World height of the terrain surface under <paramref name="p"/>; false off every terrain.</summary>
    public static bool TryGroundHeight(Vector3 p, out float height)
    {
        Terrain[] terrains = Terrain.activeTerrains;
        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain t = terrains[i];
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition();
            Vector3 size = t.terrainData.size;
            if (p.x < o.x || p.z < o.z || p.x > o.x + size.x || p.z > o.z + size.z) continue;
            height = t.SampleHeight(p) + o.y;
            return true;
        }
        height = 0f;
        return false;
    }

    /// <summary>Pushing a key on steep ground without getting anywhere: tells about the action, now and then.</summary>
    void WatchForStuck()
    {
        bool trying = player.HasMoveInput && player.OnSteepSlope && !player.IsSwimming();
        if (!trying) { stuckSince = -1f; return; }
        if (stuckSince < 0f || (transform.position - stuckFrom).sqrMagnitude > StuckMoveEpsilon * StuckMoveEpsilon)
        {
            stuckSince = Time.time;
            stuckFrom = transform.position;
            return;
        }
        if (Time.time - stuckSince < StuckHintSeconds || Time.time - lastHint < StuckHintRepeat) return;
        lastHint = Time.time;
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo($"Bloqué ? {GameInput.Label(GameAction.Pause, "Échap")}, puis « Se débloquer ».", 4f);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Player] Coince sur une pente raide en {transform.position}.");
    }

    /// <summary>
    /// Moves the player <paramref name="who"/> belongs to to safe ground (the UI passes PlayerRegistry.LocalIdentity).
    /// Returns null when done, else why not (text for the player).
    /// </summary>
    public static string TryUnstick(Component who)
    {
        PlayerUnstuck u = PlayerIdentity.UnstuckOf(who);
        if (u == null) return "Aucun joueur.";
        return u.Unstick();
    }

    string Unstick()
    {
        if (vitals != null && vitals.IsDead) return "Impossible : vous êtes mort.";
        if (player.IsSwimming()) return "Impossible en nageant : rejoignez la rive.";
        if (TimeSkipDirector.IsBusy) return "Impossible pendant que le temps passe.";
        if (InCombat()) return "Impossible en plein combat.";
        float wait = lastUse + CooldownSeconds - Time.time;
        if (wait > 0f) return $"Patientez encore {Mathf.CeilToInt(wait)} s.";

        Vector3 from = transform.position;
        Vector3 target;
        string how;
        if (TryLastSafe(from, out target)) how = "derniere position sure";
        else if (TrySearchAround(from, out target)) how = "sol praticable proche";
        else
        {
            if (!PlayerSpawnPoint.HasValue) return "Aucun endroit sûr trouvé.";
            target = PlayerSpawnPoint.Position;
            how = "point de reapparition";
        }

        lastUse = Time.time;
        stuckSince = -1f;
        Vector3 look = from - target;
        look.y = 0f;
        Quaternion rotation = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look.normalized) : transform.rotation;
        PlayerRespawn.TeleportTo(gameObject, target + Vector3.up * 0.05f, rotation);
        // The way back to the stuck spot is not « safe » any more than the spot itself.
        for (int i = safe.Count - 1; i >= 0; i--)
            if ((safe[i] - from).sqrMagnitude < MinMoveAway * MinMoveAway) safe.RemoveAt(i);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Player] Debloque : {from} -> {target} ({how}).");
        return null;
    }

    bool InCombat()
    {
        if (Time.time - lastHurt < CombatSeconds) return true;
        Vector3 p = transform.position;
        IReadOnlyList<CreatureBrain> creatures = CreatureBrain.Active;
        for (int i = 0; i < creatures.Count; i++)
        {
            CreatureBrain c = creatures[i];
            if (c == null || !FaunaBehaviourReader.IsHuntingPlayer(c)) continue;
            if ((c.transform.position - p).sqrMagnitude < CombatCreatureRadius * CombatCreatureRadius) return true;
        }
        return false;
    }

    bool TryLastSafe(Vector3 from, out Vector3 target)
    {
        for (int i = safe.Count - 1; i >= 0; i--)
        {
            Vector3 s = safe[i];
            float d = (s - from).sqrMagnitude;
            if (d < MinMoveAway * MinMoveAway || d > MaxSafeDistance * MaxSafeDistance) continue;
            if (!IsStandable(s)) continue;
            target = s;
            return true;
        }
        target = from;
        return false;
    }

    bool TrySearchAround(Vector3 from, out Vector3 target)
    {
        float radius = cc != null ? cc.radius : 0.3f;
        float height = cc != null ? cc.height : 1.8f;
        Vector3 feet;
        bool found = GroundSnap.FindSpot(from, radius, height, transform, SearchRadius,
            p => (p - from).sqrMagnitude >= MinMoveAway * MinMoveAway && IsWalkable(p) && NPCMovement.IsDryPoint(p), out feet);
        target = feet;
        return found;
    }

    /// <summary>Still free and dry (a cart, an NPC or the rising water may have taken it since).</summary>
    bool IsStandable(Vector3 feet)
    {
        float radius = cc != null ? cc.radius : 0.3f;
        float height = cc != null ? cc.height : 1.8f;
        return NPCMovement.IsDryPoint(feet) && GroundSnap.IsFree(feet, radius, height, transform);
    }

    /// <summary>Terrain not steeper than the controller can stand on, at the point and around it (no V-shaped gully).</summary>
    bool IsWalkable(Vector3 p)
    {
        float limit = (player != null ? player.slopeLimit : 45f) - WalkableMargin;
        const float probe = 0.6f;
        return SlopeAt(p) <= limit
            && SlopeAt(p + new Vector3(probe, 0f, 0f)) <= limit && SlopeAt(p - new Vector3(probe, 0f, 0f)) <= limit
            && SlopeAt(p + new Vector3(0f, 0f, probe)) <= limit && SlopeAt(p - new Vector3(0f, 0f, probe)) <= limit;
    }

    static float SlopeAt(Vector3 p)
    {
        Terrain[] terrains = Terrain.activeTerrains;
        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain t = terrains[i];
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition();
            Vector3 size = t.terrainData.size;
            if (p.x < o.x || p.z < o.z || p.x > o.x + size.x || p.z > o.z + size.z) continue;
            return t.terrainData.GetSteepness((p.x - o.x) / size.x, (p.z - o.z) / size.z);
        }
        return 0f; // off the terrain (a floor, a deck): flat enough
    }
}
