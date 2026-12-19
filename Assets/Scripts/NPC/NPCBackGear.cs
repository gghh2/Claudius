using UnityEngine;

/// <summary>
/// An NPC's gear on the back (<see cref="BackGear"/>, NPC slots): the hunter's spear on the way to and
/// from the hunt, the fisher's rod and the gatherer's basket on the way to and between the chore's
/// bouts (in hand during a bout, <see cref="NPCChorePose"/>). Set by <see cref="NPCRoutine"/>; built
/// lazily, so an NPC that never carries anything costs nothing. Added on the model (Animator GameObject).
/// </summary>
[DisallowMultipleComponent]
public class NPCBackGear : MonoBehaviour
{
    BackGear rack;
    readonly bool[] wanted = new bool[System.Enum.GetValues(typeof(BackItem)).Length];
    bool dirty;

    /// <summary>The rack of <paramref name="body"/>'s GameObject, added on first need; null without a humanoid Animator.</summary>
    public static NPCBackGear For(Animator body)
    {
        if (body == null || !body.isHuman) return null;
        NPCBackGear gear = body.GetComponent<NPCBackGear>();
        return gear != null ? gear : body.gameObject.AddComponent<NPCBackGear>();
    }

    /// <summary>Puts <paramref name="item"/> on the back (true) or takes it off (false).</summary>
    public void Set(BackItem item, bool on)
    {
        if (wanted[(int)item] == on) return;
        wanted[(int)item] = on;
        dirty = true;
    }

    /// <summary>A bit per <see cref="BackItem"/> wanted on the back: replicated to the network clients (lot mp_pnj_outils).</summary>
    public uint Mask
    {
        get
        {
            uint mask = 0;
            for (int i = 0; i < wanted.Length && i < 32; i++) if (wanted[i]) mask |= 1u << i;
            return mask;
        }
    }

    /// <summary>Takes everything off (load, the NPC goes indoors).</summary>
    public void ClearAll()
    {
        System.Array.Clear(wanted, 0, wanted.Length);
        dirty = true;
    }

    void LateUpdate()
    {
        if (!dirty) return;
        dirty = false;
        if (rack == null) rack = new BackGear(GetComponent<Animator>(), true);
        rack.Show(wanted);
    }

    void OnDestroy() => rack?.Clear();
}
