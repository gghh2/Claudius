using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The fires the player lights with the craft (Lot C2, SPEC_survie §1.10): a <see cref="Campfire"/>
/// placed in front of him that burns <see cref="BurnHours"/> game hours, then goes out
/// (<see cref="Campfire.ForceLit"/> false); a fagot relights it (<see cref="CampfireCooking.Relight"/>).
/// A fire out and not relit for <see cref="AshesHours"/> (one game day, counted from the moment it
/// went out, so every fagot that relights it restarts the count) is removed, wherever the player is,
/// after a time skip too (game time), and it is not written in a save once expired (BUG-20261215-093856). While it burns it is a fire like the
/// hamlet's: it cooks (<see cref="CampfireCooking"/>), it is the Fire station of the craft, and
/// sleeping near it counts as « près du feu » (<see cref="RestSpot"/>).
/// Game time (<see cref="GameClock.TotalMinutes"/>): a sleep or a wait burns it down too.
/// Saved (<see cref="PlayerFiresSaveData"/>). The prefab comes from <see cref="CraftingAssets"/>.
/// </summary>
public class PlayerCampfires : MonoBehaviour
{
    public const float BurnHours = 4f;
    public const float AshesHours = 24f;
    public const int MaxFires = 6;
    const float PlaceDistance = 1.6f;
    const float MinSpacing = 4f;
    const float MaxSlopeStep = 0.6f;

    class Record
    {
        public Vector3 position;
        public float yaw;
        public float outAt;      // game minute the fire goes out
        public Campfire fire;    // spawned instance (null until the Game scene has one)
    }

    static readonly List<Record> records = new List<Record>();
    static PlayerCampfires runner;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { records.Clear(); runner = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == SceneNames.MainMenu) records.Clear();
        foreach (Record r in records) r.fire = null;   // the old scene's instances are gone
        if (records.Count > 0) EnsureRunner();         // a load applied from the menu: spawn them here
    }

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    static void EnsureRunner()
    {
        if (runner != null) return;
        runner = new GameObject("PlayerCampfires").AddComponent<PlayerCampfires>();
    }

    void OnDestroy()
    {
        if (runner == this) runner = null;
    }

    // ───────────────────────── Queries ─────────────────────────

    public static bool IsPlayerFire(Campfire fire)
    {
        if (fire == null) return false;
        foreach (Record r in records) if (r.fire == fire) return true;
        return false;
    }

    /// <summary>Hours a player fire still burns (0: out), or -1 if not a player fire.</summary>
    public static float HoursLeft(Campfire fire)
    {
        foreach (Record r in records)
            if (r.fire == fire) return Mathf.Max(0f, (r.outAt - Now) / 60f);
        return -1f;
    }

    /// <summary>Hours before an out player fire is removed (-1: not a player fire, or still burning).</summary>
    public static float HoursUntilRemoved(Campfire fire)
    {
        foreach (Record r in records)
            if (r.fire == fire) return Now < r.outAt ? -1f : Mathf.Max(0f, r.outAt / 60f + AshesHours - Now / 60f);
        return -1f;
    }

    /// <summary>Can a fire be placed in front of <paramref name="player"/>? <paramref name="reason"/>: why not, in French.</summary>
    public static bool CanPlace(Transform player, out string reason)
    {
        reason = null;
        if (player == null) { reason = "Pas de joueur."; return false; }
        if (CraftingAssets.CampfirePrefab == null) { reason = "Feu de camp indisponible (prefab manquant)."; return false; }
        PlayerControllerCC pc = player.GetComponent<PlayerControllerCC>();
        if (pc != null && pc.IsSwimming()) { reason = "Pas dans l'eau."; return false; }
        if (!TrySpot(player, out Vector3 spot)) { reason = "Le sol devant vous ne convient pas."; return false; }
        if (!NPCMovement.IsDryPoint(spot)) { reason = "Pas dans l'eau."; return false; }
        foreach (Campfire f in Object.FindObjectsByType<Campfire>(FindObjectsSortMode.None))
        {
            Vector3 d = f.transform.position - spot;
            d.y = 0f;
            if (d.sqrMagnitude < MinSpacing * MinSpacing) { reason = "Il y a déjà un feu ici."; return false; }
        }
        return true;
    }

    static bool TrySpot(Transform player, out Vector3 spot)
    {
        Vector3 fwd = player.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
        Vector3 p = player.position + fwd.normalized * PlaceDistance;
        spot = p;
        if (!GroundSnap.TryGroundHeight(p, player, out float y)) return false;
        if (Mathf.Abs(y - player.position.y) > MaxSlopeStep + 0.4f) return false;
        spot = new Vector3(p.x, y, p.z);
        return true;
    }

    // ───────────────────────── Placing, fuel ─────────────────────────

    /// <summary>Lights a fire in front of <paramref name="player"/> (checked by <see cref="CanPlace"/>).</summary>
    public static Campfire PlaceInFront(Transform player)
    {
        if (player == null || !TrySpot(player, out Vector3 spot)) return null;
        if (records.Count >= MaxFires) RemoveAt(OldestIndex());
        var r = new Record { position = spot, yaw = player.eulerAngles.y, outAt = Now + BurnHours * 60f };
        records.Add(r);
        EnsureRunner();
        Spawn(r);
        return r.fire;
    }

    /// <summary>A fagot on the player's fire: it burns <see cref="BurnHours"/> more from now (or from its current end).</summary>
    public static bool Refuel(Campfire fire)
    {
        foreach (Record r in records)
        {
            if (r.fire != fire) continue;
            r.outAt = Mathf.Max(r.outAt, Now) + BurnHours * 60f;
            Apply(r);
            fire.SnapNow();
            return true;
        }
        return false;
    }

    static void Spawn(Record r)
    {
        GameObject prefab = CraftingAssets.CampfirePrefab;
        if (prefab == null) return;
        GameObject go = Instantiate(prefab, r.position, Quaternion.Euler(0f, r.yaw, 0f));
        go.name = "PlayerCampfire";
        r.fire = go.GetComponent<Campfire>();
        Apply(r);
        if (r.fire != null) r.fire.SnapNow();
        CampfireCooking.Invalidate();
    }

    static void Apply(Record r)
    {
        if (r.fire == null) return;
        bool lit = Now < r.outAt;
        if (r.fire.ForceLit != lit) r.fire.ForceLit = lit;
    }

    static int OldestIndex()
    {
        int best = 0;
        for (int i = 1; i < records.Count; i++) if (records[i].outAt < records[best].outAt) best = i;
        return best;
    }

    static void RemoveAt(int i)
    {
        if (i < 0 || i >= records.Count) return;
        if (records[i].fire != null) Destroy(records[i].fire.gameObject);
        records.RemoveAt(i);
        CampfireCooking.Invalidate();
    }

    // ───────────────────────── Tick ─────────────────────────

    void Update()
    {
        if (records.Count == 0) return;
        float now = Now;
        for (int i = records.Count - 1; i >= 0; i--)
        {
            Record r = records[i];
            if (now >= r.outAt + AshesHours * 60f) { RemoveAt(i); continue; }
            if (r.fire == null) Spawn(r);   // after a load
            Apply(r);
        }
    }

    /// <summary>Console « craft feux »: the player's fires, burning hours left or hours since they went out.</summary>
    public static string Describe()
    {
        if (records.Count == 0) return "Aucun feu du joueur.";
        var sb = new System.Text.StringBuilder();
        float now = Now;
        foreach (Record r in records)
        {
            float h = (r.outAt - now) / 60f;
            sb.Append($"Feu ({r.position.x:0}, {r.position.z:0}) : ");
            sb.Append(h > 0f ? $"brûle encore {h:0.0} h" : $"éteint depuis {-h:0.0} h, retiré dans {AshesHours + h:0.0} h");
            sb.AppendLine(r.fire != null ? "" : " (pas encore recréé)");
        }
        return sb.ToString().TrimEnd();
    }

    // ───────────────────────── Save ─────────────────────────

    public static PlayerFiresSaveData Capture()
    {
        var data = new PlayerFiresSaveData();
        float now = Now;
        foreach (Record r in records)
            if (now < r.outAt + AshesHours * 60f)   // an expired fire is not saved (the runner may not have ticked yet)
                data.fires.Add(new PlayerFireSave { position = r.position, yaw = r.yaw, outAtMinute = r.outAt });
        return data;
    }

    /// <summary>Replaces the player's fires (load). Null (save before Lot C2): none.</summary>
    public static void Apply(PlayerFiresSaveData data)
    {
        for (int i = records.Count - 1; i >= 0; i--)
            if (records[i].fire != null) Destroy(records[i].fire.gameObject);
        records.Clear();
        CampfireCooking.Invalidate();
        if (data == null || data.fires == null) return;
        foreach (PlayerFireSave f in data.fires)
            records.Add(new Record { position = f.position, yaw = f.yaw, outAt = f.outAtMinute });
        if (records.Count > 0) EnsureRunner();   // spawns them on its next Update
    }
}

[System.Serializable]
public class PlayerFireSave
{
    public Vector3 position;
    public float yaw;
    public float outAtMinute;
}

/// <summary>The player's campfires in the save (Lot C2).</summary>
[System.Serializable]
public class PlayerFiresSaveData
{
    public List<PlayerFireSave> fires = new List<PlayerFireSave>();
}
