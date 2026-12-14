using UnityEngine;

/// <summary>
/// The NPC's house (<see cref="NPCHome"/>, a bed claimed): given at spawn, near its home point and
/// in its zone first (it used to be searched on the first evening only), and saved (door position)
/// so that a reload keeps everyone in the same house. A saved house already full when the save is
/// applied evicts the NPC that took the bed at spawn; that one finds another bed at nightfall
/// (<see cref="PickNightSpot"/> keeps the old lazy search as a fallback).
/// </summary>
public partial class NPCRoutine
{
    const float SavedDoorTolerance = 1f;

    bool hasSavedHouse;
    bool houseFromSave;      // this load gave it its saved bed: never evicted by another saved NPC
    Vector3 savedHouseDoor;

    /// <summary>Has a bed in a house.</summary>
    public bool HasHouse => myHome != null;

    /// <summary>Start: the saved house, else a free bed near home.</summary>
    void AssignHouse()
    {
        if (!errandsEnabled) return;
        if (hasSavedHouse)
        {
            hasSavedHouse = false;
            if (ClaimSavedHouse(savedHouseDoor)) return;
        }
        if (myHome != null) return;
        NPCHome free = NPCHome.FindFree(home, homeZone != null ? homeZone.zoneName : null, HomeSearchRadius);
        if (free != null && free.Claim(gameObject)) myHome = free;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} : maison {(myHome != null ? myHome.name : "aucune")}");
    }

    /// <summary>Takes the bed of the house whose door is at <paramref name="door"/>, evicting a non-restored occupant if full.</summary>
    bool ClaimSavedHouse(Vector3 door)
    {
        NPCHome house = HouseAt(door);
        if (house == null) return false;
        if (myHome == house) return true;
        if (!house.Claim(gameObject))
        {
            for (int i = house.Occupants.Count - 1; i >= 0; i--)
            {
                GameObject other = house.Occupants[i];
                NPCRoutine r = other != null ? other.GetComponent<NPCRoutine>() : null;
                if (r == null || r.houseFromSave) continue;
                r.ForgetHouse();
                break;
            }
            if (!house.Claim(gameObject)) return false;
        }
        if (myHome != null && myHome != house) myHome.Release(gameObject);
        myHome = house;
        houseFromSave = true;
        return true;
    }

    void ForgetHouse()
    {
        if (myHome != null) myHome.Release(gameObject);
        myHome = null;
    }

    static NPCHome HouseAt(Vector3 door)
    {
        NPCHome best = null;
        float bestSq = SavedDoorTolerance * SavedDoorTolerance;
        foreach (NPCHome h in NPCHome.All)
        {
            if (h == null) continue;
            float sq = (h.Door - door).sqrMagnitude;
            if (sq <= bestSq) { bestSq = sq; best = h; }
        }
        return best;
    }

    // ───────────────────────── Save ─────────────────────────

    /// <summary>Door of the NPC's house (saved with the NPC); false without a house.</summary>
    public static bool TryGetHouse(GameObject npcObject, out Vector3 door)
    {
        NPCRoutine routine = npcObject != null ? npcObject.GetComponent<NPCRoutine>() : null;
        door = routine != null && routine.myHome != null ? routine.myHome.Door
             : routine != null && routine.hasSavedHouse ? routine.savedHouseDoor : Vector3.zero;
        return door != Vector3.zero;
    }

    /// <summary>Restores the saved house (load): now if the routine runs, else at its Start.</summary>
    public static void RestoreHouse(GameObject npcObject, Vector3 door)
    {
        NPCRoutine routine = npcObject != null ? npcObject.GetComponent<NPCRoutine>() : null;
        if (routine == null) return;   // RestoreHome adds the routine first
        routine.hasSavedHouse = true;
        routine.savedHouseDoor = door;
        if (!routine.started) return;
        routine.hasSavedHouse = false;
        routine.ClaimSavedHouse(door);
    }
}
