using System.Collections.Generic;
using UnityEngine;

/// <summary>Where a laid tool is, as the host sees it (lot mp_pnj_outils).</summary>
public enum NetToolPlace : byte
{
    /// <summary>In its place (free, or only reserved).</summary>
    Home = 0,
    /// <summary>In a hand or put away on someone: its place is empty.</summary>
    Away = 1,
    /// <summary>Lying on the ground away from its place.</summary>
    Dropped = 2,
}

/// <summary>One laid tool on the wire: its id, where it is, the ground point and heading when it lies on the ground.</summary>
public struct NetToolState
{
    public uint Id;
    public NetToolPlace Place;
    public Vector3 Ground;
    public float Yaw;

    public bool SameAs(in NetToolState o) =>
        Place == o.Place && (Place != NetToolPlace.Dropped || ((Ground - o.Ground).sqrMagnitude < 0.0001f && Mathf.Approximately(Yaw, o.Yaw)));
}

/// <summary>
/// The laid tools in a network session (lot mp_pnj_outils): the host's registry is the world's; a client's copy
/// only shows it (<see cref="NetNpcGearSync"/>): a tool taken on the host leaves its place empty on the client, comes
/// back when it is put back, lies on the ground where the host's lies. Id: a hash of the tool's stable key
/// (<see cref="LaidTool.Key"/>: dressing set + instance, scene path, house hook), the same on every machine.
/// On a client, a tool away on the host is reserved by a stand-in holder (its local player cannot take it); a tool
/// its local player borrowed is left alone. Nothing here runs in solo.
/// </summary>
public static partial class WorldTools
{
    static Dictionary<uint, LaidTool> netIndex;
    static List<LaidTool> netIndexOf;
    static GameObject netHolder;

    /// <summary>The registry is built (the host has something to say about it).</summary>
    internal static bool NetReady => tools != null;

    /// <summary>Network id of <paramref name="tool"/> (FNV-1a of its key and kind; never 0).</summary>
    public static uint NetId(LaidTool tool)
    {
        if (tool == null) return 0;
        unchecked
        {
            uint h = 2166136261;
            string key = tool.key ?? "";
            for (int i = 0; i < key.Length; i++) { h ^= key[i]; h *= 16777619; }
            h ^= (uint)tool.Kind;
            h *= 16777619;
            return h == 0 ? 1u : h;
        }
    }

    /// <summary>The tool of network id <paramref name="id"/> on this machine, null if unknown (or the registry not built yet).</summary>
    public static LaidTool NetFind(uint id)
    {
        if (tools == null || id == 0) return null;
        if (netIndexOf != tools || netIndex == null)
        {
            netIndexOf = tools;
            netIndex = new Dictionary<uint, LaidTool>();
            foreach (LaidTool t in tools)
            {
                uint k = NetId(t);
                if (!netIndex.ContainsKey(k)) netIndex[k] = t;
            }
        }
        return netIndex.TryGetValue(id, out LaidTool found) ? found : null;
    }

    /// <summary>Host: where every tool is now (<paramref name="into"/> cleared first).</summary>
    internal static void NetCapture(List<NetToolState> into)
    {
        into.Clear();
        if (tools == null) return;
        foreach (LaidTool t in tools)
        {
            var s = new NetToolState { Id = NetId(t) };
            if (t.inHand || t.stowed) s.Place = NetToolPlace.Away;
            else if (t.dropped)
            {
                s.Place = NetToolPlace.Dropped;
                s.Ground = t.dropGround;
                s.Yaw = t.dropYaw;
            }
            into.Add(s);
        }
    }

    /// <summary>Client: shows the host's state of one tool (no request, no reservation of its own but the stand-in).</summary>
    internal static void NetApply(in NetToolState s)
    {
        Ensure();
        LaidTool t = NetFind(s.Id);
        if (t == null) return;
        if (t.holder != null && !ReferenceEquals(t.holder, netHolder) && !IsFreeHolder(t)) return;   // this machine's player has it
        switch (s.Place)
        {
            case NetToolPlace.Home:
                if (t.dropped) ClearDrop(t);
                SetHidden(t, false);
                t.inHand = false;
                t.stowed = false;
                t.holder = null;
                break;
            case NetToolPlace.Away:
                if (t.dropped) ClearDrop(t);
                SetHidden(t, true);
                t.inHand = true;
                t.stowed = false;
                t.holder = NetHolder();
                break;
            case NetToolPlace.Dropped:
                if (t.dropped && (t.dropGround - s.Ground).sqrMagnitude < 0.0001f && Mathf.Approximately(t.dropYaw, s.Yaw) && t.holder == null) break;
                SetHidden(t, true);
                t.inHand = false;
                t.stowed = false;
                t.holder = null;
                LayDown(t, s.Ground, s.Ground.y, s.Yaw);
                break;
        }
    }

    /// <summary>A holder that left the world (destroyed, disabled) holds nothing.</summary>
    static bool IsFreeHolder(LaidTool t) => t.holder is Behaviour b ? b == null || !b.isActiveAndEnabled : t.holder == null;

    /// <summary>The stand-in holder of the tools away on the host (a live object: never taken for gone by <see cref="IsFree"/>).</summary>
    static Object NetHolder()
    {
        if (netHolder != null) return netHolder;
        netHolder = new GameObject("NetWorldToolsHolder");
        netHolder.hideFlags = HideFlags.HideInHierarchy;
        Object.DontDestroyOnLoad(netHolder);
        return netHolder;
    }
}
