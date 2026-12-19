using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Work stations of the artisans (the trade done hands-on at its workplace, as a chore: NPCRoutine.Chores.cs):
///   - Smith (rétameur, forgeron... <see cref="CraftStations.IsMetalWorker"/>): hammer blows at the anvil of the forge
///     (InteriorDressing/Forge/Smith_Anvil, Blacksmith's Tools dressing);
///   - Wheelwright (charron): kneeling at the cart wheel waiting for its tyre behind the forge (InteriorDressing/Forge/Out_Wheel).
/// One artisan per station; a smith without a free anvil takes the wheel, and the other way round. The hammer is a tool
/// laid in the world (<see cref="WorldTools"/>): fetched before the work, put back after.
/// Without the forge dressing the artisans keep their old day (lingering at their workplace).
/// </summary>
public static class WorkStations
{
    struct Station
    {
        public ChoreKind kind;
        public Vector3 work;      // point worked on (faced)
        public Vector3 stand;     // feet of the artisan
        public bool ok;           // a standable spot was found
    }

    // Station objects of the forge dressing: name, kind, stand-off (m), stand on the side of the forge's middle (else away from it).
    const string DressingRoot = "InteriorDressing", ForgeGroup = "Forge";
    static readonly (string name, ChoreKind kind, float reach, bool inward)[] Defs =
    {
        ("Smith_Anvil", ChoreKind.Smith, 0.8f, true),
        ("Out_Wheel", ChoreKind.Wheelwright, 0.75f, false),
    };

    static List<Station> stations;
    static bool hooked;
    static readonly Dictionary<int, Object> claims = new Dictionary<int, Object>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { stations = null; hooked = false; claims.Clear(); }

    /// <summary>Craft done at a station by <paramref name="role"/> (Smith, Wheelwright); false for any other trade.</summary>
    public static bool TryGetCraftKind(string role, out ChoreKind kind)
    {
        kind = ChoreKind.None;
        if (string.IsNullOrEmpty(role)) return false;
        if (CraftStations.IsMetalWorker(role)) kind = ChoreKind.Smith;
        else if (QuestTokenDetector.NormalizeForMatch(role).Contains("charron")) kind = ChoreKind.Wheelwright;
        return kind != ChoreKind.None;
    }

    /// <summary>Clip of the work at a station (null: another kind, or the clip is missing).</summary>
    public static AnimationClip WorkClip(ChoreKind kind)
    {
        NPCToolProps props = NPCToolProps.Load();
        if (props == null) return null;
        switch (kind)
        {
            case ChoreKind.Smith: return props.smithWork;
            case ChoreKind.Wheelwright: return props.wheelWork;
            default: return null;
        }
    }

    /// <summary>
    /// Claims a free station within <paramref name="radius"/> of <paramref name="home"/> for <paramref name="who"/>: one
    /// of its own <paramref name="kind"/> first, else the other forge station. The stand spot, the point to face and the
    /// work done there (<paramref name="work"/>: a smith at the wheel fits its tyre, a wheelwright at the anvil forges).
    /// </summary>
    public static bool TryClaim(ChoreKind kind, Vector3 home, float radius, Object who, out Vector3 spot, out Vector3 facing, out ChoreKind work)
    {
        Ensure();
        spot = facing = Vector3.zero;
        work = kind;
        Release(who);
        int best = -1;
        float bestScore = float.MaxValue;
        for (int i = 0; i < stations.Count; i++)
        {
            Station s = stations[i];
            if (!s.ok || !IsFree(i, who)) continue;
            float d = WorldRouteGraph.FlatDistance(s.stand, home);
            if (d > radius) continue;
            float score = d + (s.kind == kind ? 0f : 10000f);   // its own trade first
            if (score < bestScore) { bestScore = score; best = i; }
        }
        if (best < 0) return false;
        claims[best] = who;
        spot = stations[best].stand;
        facing = stations[best].work;
        work = stations[best].kind;
        return true;
    }

    /// <summary>Frees the station claimed by <paramref name="who"/>.</summary>
    public static void Release(Object who)
    {
        int key = -1;
        foreach (var kv in claims) if (kv.Value == who) { key = kv.Key; break; }
        if (key >= 0) claims.Remove(key);
    }

    static bool IsFree(int key, Object who)
    {
        if (!claims.TryGetValue(key, out Object owner) || owner == who) return true;
        return owner == null || (owner is Behaviour b && !b.isActiveAndEnabled);
    }

    static void Ensure()
    {
        if (!hooked)
        {
            hooked = true;
            SceneManager.sceneLoaded += (scene, mode) => { stations = null; claims.Clear(); };
        }
        if (stations != null) return;
        stations = new List<Station>();
        for (int s = 0; s < SceneManager.sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.isLoaded) continue;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != DressingRoot) continue;
                Transform forge = root.transform.Find(ForgeGroup);
                if (forge == null) continue;
                Vector3 middle = MiddleOf(forge);
                foreach (var def in Defs)
                {
                    Transform piece = forge.Find(def.name);
                    if (piece == null || !piece.gameObject.activeInHierarchy) continue;
                    stations.Add(Make(piece, def.kind, def.reach, def.inward, middle));
                }
            }
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] Postes de travail des artisans : {stations.Count} (enclume, roue de la forge)");
    }

    /// <summary>Centre of the forge dressing (its pieces' renderers): the inside of the forge.</summary>
    static Vector3 MiddleOf(Transform group)
    {
        Renderer[] rs = group.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return group.position;
        Bounds b = rs[0].bounds;
        foreach (Renderer r in rs) b.Encapsulate(r.bounds);
        return b.center;
    }

    /// <summary>The artisan stands <paramref name="reach"/> off the piece, toward the forge's middle (or away from it), else around.</summary>
    static Station Make(Transform piece, ChoreKind kind, float reach, bool inward, Vector3 middle)
    {
        Vector3 work = piece.position;
        Renderer[] rs = piece.GetComponentsInChildren<Renderer>();
        if (rs.Length > 0)
        {
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            work = b.center;
            reach += 0.5f * Mathf.Max(b.size.x, b.size.z) * 0.6f;
        }
        Vector3 toMiddle = middle - work;
        toMiddle.y = 0f;
        Vector3 start = toMiddle.sqrMagnitude > 0.01f ? toMiddle.normalized : piece.forward;
        if (!inward) start = -start;
        var station = new Station { kind = kind, work = work };
        foreach (float a in new[] { 0f, 40f, -40f, 80f, -80f, 130f, -130f, 180f })
        {
            Vector3 p = work + Quaternion.Euler(0f, a, 0f) * start * reach;
            p.y = ChoreSites.GroundHeight(p, piece.position.y);
            if (!ChoreSites.IsStandable(p)) continue;
            station.stand = p;
            station.ok = true;
            break;
        }
        return station;
    }
}
