using System.Collections.Generic;
using UnityEngine;

/// <summary>The woodcutting state on the wire (<see cref="NetWorldObjects"/>): trees touched, billets on the ground or carried.</summary>
[System.Serializable]
public class LumberNetState
{
    [System.Serializable]
    public class TreeState
    {
        public uint id;
        public string owner;
        public float chopNeeded;
        public bool down;
        public float felledAt;
        public Vector3 fallDir;
        public bool bucked;
        public int billets;
    }

    [System.Serializable]
    public class BilletState
    {
        public uint id;
        public uint tree;
        public string owner;
        public string hamlet;
        public string carrier;
        public Vector3 position;
        public Quaternion rotation;
        public float radius, length;
    }

    public List<TreeState> trees = new List<TreeState>();
    public List<BilletState> billets = new List<BilletState>();
}

/// <summary>
/// The woodcutting in a network session (lot mp_requetes_2). The trees and the billets are world: the host's state is
/// mirrored to the clients (<see cref="NetCapture"/> / <see cref="NetApply"/>: a tree its woodcutters fell falls on the
/// clients' screens too, the billets lie where the host's lie). A client's player works on its own copy at once (the
/// axe strokes, the fall, the bucking are his) and tells the host each step, which applies it on its world:
///   « lumber.reserve » (the tree and its fall direction), « lumber.chop » (the work done, once a second),
///   « lumber.fell », « lumber.buck », « lumber.take » / « lumber.drop » (a billet on the shoulder, put down) and
///   « lumber.deliver » (on a hamlet's woodpile: the host's stores, the regard; its answer brings the toast).
/// On the host a client is the owner « net:&lt;client id&gt; »; a client sees itself as <see cref="LumberConfig.PlayerOwner"/>
/// and the host's own player as <see cref="HostPlayerOwner"/>. Billets bucked by a client before the host's state came
/// carry a local id (<see cref="LocalIdBit"/>): the host's billets replace them. Solo: nothing here runs.
/// </summary>
public partial class LumberWorld
{
    const string ReserveRequest = "lumber.reserve", ChopRequest = "lumber.chop", FellRequest = "lumber.fell",
                 BuckRequest = "lumber.buck", TakeRequest = "lumber.take", DropRequest = "lumber.drop",
                 DeliverRequest = "lumber.deliver";
    /// <summary>Ids of billets bucked on a client's own copy (never the host's).</summary>
    const uint LocalIdBit = 0x80000000u;
    /// <summary>A client's view of the host's own player as an owner or a carrier.</summary>
    const string HostPlayerOwner = "joueur:hote";
    const string NetOwnerPrefix = "net:";
    /// <summary>Slack over the player's reach for a client's avatar (interpolated on the host) (m).</summary>
    const float RemoteSlack = 4f;
    /// <summary>Seconds between two « lumber.chop » of a client.</summary>
    const float ChopSendSeconds = 1f;

    float nextChopSend;

    static bool ClientSends => NetWorldRequests.CanSend;

    /// <summary>The owner id of a network client on the host.</summary>
    static string NetOwner(ulong clientId) => NetOwnerPrefix + clientId;

    uint NewBilletId() => NetSession.IsClientOnly ? LocalIdBit | nextBilletId++ : nextBilletId++;

    /// <summary>A billet of this client's own bucking, not known to the host (not taken: the host's state brings the real one).</summary>
    static bool NetLocalOnly(uint id) => (id & LocalIdBit) != 0 && NetSession.IsClientOnly;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests()
    {
        WorldRequests.Register(ReserveRequest, HostReserve);
        WorldRequests.Register(ChopRequest, HostChop);
        WorldRequests.Register(FellRequest, HostFell);
        WorldRequests.Register(BuckRequest, HostBuck);
        WorldRequests.Register(TakeRequest, HostTake);
        WorldRequests.Register(DropRequest, HostDrop);
        WorldRequests.Register(DeliverRequest, HostDeliver);
    }

    // ───────────────────────── Client: the player's steps ─────────────────────────

    /// <summary>Client: the player reserved a tree on his copy; the host reserves it with the same fall direction.</summary>
    void NetForwardReserve(Felled f)
    {
        if (!ClientSends) return;
        uint id = f.id;
        Vector3 d = f.fallDir;
        WorldRequests.Send(ReserveRequest, new RequestArgs().I((int)id).F(d.x).F(d.y).F(d.z), reply =>
        {
            if (reply.Ok || this == null) return;
            // Refused (another woodcutter, too far): our reservation goes, the work in progress stops (PlayerLumber).
            if (felled.TryGetValue(id, out Felled mine) && !mine.down && mine.owner == LumberConfig.PlayerOwner) felled.Remove(id);
            WorldRequests.Show(reply);
        });
    }

    /// <summary>Client: the axe work on the player's tree, at most once a second (the host keeps the larger value).</summary>
    void NetForwardChop(Felled f, bool now)
    {
        if (!ClientSends || !now && Time.unscaledTime < nextChopSend) return;
        nextChopSend = Time.unscaledTime + ChopSendSeconds;
        WorldRequests.Send(ChopRequest, new RequestArgs().I((int)f.id).F(f.chopWork), reply => { });
    }

    void NetForwardFell(Felled f)
    {
        if (!ClientSends) return;
        NetForwardChop(f, true);
        Vector3 d = f.fallDir;
        WorldRequests.Send(FellRequest, new RequestArgs().I((int)f.id).F(d.x).F(d.y).F(d.z), reply => { });
    }

    void NetForwardBuck(uint treeId)
    {
        if (ClientSends) WorldRequests.Send(BuckRequest, new RequestArgs().I((int)treeId), reply => { });
    }

    /// <summary>Client: the billet on the player's shoulder; refused by the host (taken by another, not yet known there): it goes.</summary>
    void NetForwardTake(uint id)
    {
        if (!ClientSends) return;
        WorldRequests.Send(TakeRequest, new RequestArgs().I((int)id), reply =>
        {
            if (reply.Ok || this == null) return;
            if (billets.TryGetValue(id, out Billet b) && b.carrier == LumberConfig.PlayerOwner)
            {
                billets.Remove(id);   // the player's shoulder empties (PlayerLumber sees it), the host's state shows the billet
                if (b.view != null) Destroy(b.view);
            }
            WorldRequests.Show(reply);
        });
    }

    void NetForwardDrop(uint id, Vector3 position, Vector3 forward)
    {
        if (ClientSends)
            WorldRequests.Send(DropRequest, new RequestArgs().I((int)id).F(position.x).F(position.y).F(position.z)
                .F(forward.x).F(forward.y).F(forward.z), reply => { });
    }

    /// <summary>
    /// Client: the billet leaves the shoulder for <paramref name="store"/>'s woodpile now (as in solo); the host stores
    /// the wood and answers with the toast (« +N bois pour ... »), or puts the billet on the ground where the player stands.
    /// </summary>
    void SendDeliver(uint id, HamletStores store)
    {
        if (billets.TryGetValue(id, out Billet b))
        {
            billets.Remove(id);
            if (b.view != null) Destroy(b.view);
            LumberAudio.Play(LumberAudio.Kind.BilletDrop, b.position);
        }
        WorldRequests.Send(DeliverRequest, new RequestArgs().I((int)id).S(store.ZoneId), WorldRequests.Show);
    }

    /// <summary>Client: the player still carries billet <paramref name="id"/> (false: the host gave it to another).</summary>
    public bool NetCarries(uint id) => billets.TryGetValue(id, out Billet b) && b.carrier == LumberConfig.PlayerOwner;

    // ───────────────────────── Host: a client's steps ─────────────────────────

    static bool Ready(out LumberWorld w, RequestReply reply)
    {
        w = Instance;
        if (w != null) return true;
        reply.Refuse(null);
        return false;
    }

    /// <summary>Args (tree id; fall direction x, y, z).</summary>
    static void HostReserve(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        if (!Ready(out LumberWorld w, reply)) return;
        uint id = (uint)args.Int(0);
        if (!w.treeById.TryGetValue(id, out int i)) { reply.Refuse("Cet arbre ne s'abat pas"); return; }
        Tree t = w.trees[i];
        if (!actor.Within(t.foot, t.Radius + LumberConfig.PlayerReach + RemoteSlack)) { reply.Refuse("Vous êtes trop loin de cet arbre."); return; }
        string owner = NetOwner(actor.ClientId);
        if (w.felled.TryGetValue(id, out Felled f))
        {
            if (f.down) { reply.Refuse("Il est déjà à terre"); return; }
            if (f.owner == owner) { f.reservedUntil = Now + LumberConfig.ReservationMinutes; reply.Done(); return; }
            if (!string.IsNullOrEmpty(f.owner)) { reply.Refuse("Quelqu'un a déjà entamé cet arbre"); return; }
        }
        string refusal = w.Refusal(t);
        if (refusal != null) { reply.Refuse(refusal); return; }
        var dir = new Vector3(args.Float(0), 0f, args.Float(2));
        w.felled[id] = new Felled
        {
            id = id, tree = i, owner = owner, hamlet = "", reservedUntil = Now + LumberConfig.ReservationMinutes,
            fallDir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward,
            chopNeeded = Mathf.Clamp(t.Radius * 20f * LumberConfig.ChopMinutesPerDm, LumberConfig.MinChopMinutes, LumberConfig.MaxChopMinutes),
        };
        reply.Done();
        NetWorldObjects.MarkDirty();
    }

    /// <summary>Args (tree id; chop work done, game minutes).</summary>
    static void HostChop(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        if (!Ready(out LumberWorld w, reply)) return;
        if (!w.felled.TryGetValue((uint)args.Int(0), out Felled f) || f.down || f.owner != NetOwner(actor.ClientId)) { reply.Refuse(null); return; }
        f.chopWork = Mathf.Max(f.chopWork, Mathf.Min(args.Float(0), f.chopNeeded));
        f.reservedUntil = Now + LumberConfig.ReservationMinutes;
        reply.Done();
    }

    /// <summary>Args (tree id; fall direction x, y, z). The client's tree falls (reserved again if its reservation ran out).</summary>
    static void HostFell(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        if (!Ready(out LumberWorld w, reply)) return;
        uint id = (uint)args.Int(0);
        if (!w.treeById.TryGetValue(id, out int i)) { reply.Refuse(null); return; }
        Tree t = w.trees[i];
        if (!actor.Within(t.foot, t.Radius + LumberConfig.PlayerReach + RemoteSlack)) { reply.Refuse(null); return; }
        string owner = NetOwner(actor.ClientId);
        var dir = new Vector3(args.Float(0), 0f, args.Float(2));
        if (!w.felled.TryGetValue(id, out Felled f))
        {
            if (w.Refusal(t) != null) { reply.Refuse(null); return; }
            f = new Felled { id = id, tree = i, owner = owner, hamlet = "" };
            w.felled[id] = f;
        }
        if (f.down || !string.IsNullOrEmpty(f.owner) && f.owner != owner) { reply.Refuse(null); return; }
        f.owner = owner;
        if (dir.sqrMagnitude > 0.01f) f.fallDir = dir.normalized;
        w.Fell(f, true);
        reply.Done();
        NetWorldObjects.MarkDirty();
    }

    /// <summary>Args (tree id): the client's trunk is all cut, its billets lie on the host's ground.</summary>
    static void HostBuck(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        if (!Ready(out LumberWorld w, reply)) return;
        if (!w.felled.TryGetValue((uint)args.Int(0), out Felled f) || !f.down || f.bucked) { reply.Refuse(null); return; }
        Tree t = w.trees[f.tree];
        if (!actor.Within(t.foot, t.Height + RemoteSlack)) { reply.Refuse(null); return; }
        string owner = NetOwner(actor.ClientId);
        if (!string.IsNullOrEmpty(f.owner) && f.owner != owner) { reply.Refuse(null); return; }
        w.Buck(f);
        reply.Done();
        NetWorldObjects.MarkDirty();
    }

    /// <summary>Args (billet id): on that client's shoulder (hidden on the host: it is carried elsewhere).</summary>
    static void HostTake(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        if (!Ready(out LumberWorld w, reply)) return;
        if (!w.billets.TryGetValue((uint)args.Int(0), out Billet b) || !string.IsNullOrEmpty(b.carrier))
        {
            reply.Refuse("Quelqu'un a déjà pris cette bille.", NotificationType.Info);
            return;
        }
        if (!actor.Within(b.position, LumberConfig.PlayerReach + b.length * 0.5f + RemoteSlack)) { reply.Refuse(null); return; }
        b.carrier = NetOwner(actor.ClientId);
        if (b.view != null) Destroy(b.view);
        b.view = null;
        LumberAudio.Play(LumberAudio.Kind.BilletPick, b.position);
        reply.Done();
        NetWorldObjects.MarkDirty();
    }

    /// <summary>Args (billet id; where x, y, z; forward x, y, z): that client put it down.</summary>
    static void HostDrop(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        if (!Ready(out LumberWorld w, reply)) return;
        uint id = (uint)args.Int(0);
        if (!w.billets.TryGetValue(id, out Billet b) || b.carrier != NetOwner(actor.ClientId)) { reply.Refuse(null); return; }
        var at = new Vector3(args.Float(0), args.Float(1), args.Float(2));
        if (!actor.TryGetPosition(out Vector3 p) || !actor.Within(at, RemoteSlack + 2f)) at = actor.TryGetPosition(out p) ? p : b.position;
        w.DropBillet(id, at, new Vector3(args.Float(3), args.Float(4), args.Float(5)));
        reply.Done();
        NetWorldObjects.MarkDirty();
    }

    /// <summary>Args (billet id; hamlet zone): the client's billet on that hamlet's woodpile.</summary>
    static void HostDeliver(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        if (!Ready(out LumberWorld w, reply)) return;
        uint id = (uint)args.Int(0);
        HamletStores store = HamletStores.Get(args.Str(0));
        if (!w.billets.TryGetValue(id, out Billet b) || b.carrier != NetOwner(actor.ClientId) || store == null) { reply.Refuse(null); return; }
        string refusal = null;
        if (!actor.TryGetPosition(out Vector3 p)
            || !w.TryNearestWoodpile(p, LumberConfig.PlayerDepositReach + RemoteSlack, out _, out HamletStores near) || near != store)
            refusal = "Vous êtes trop loin du tas de bois : la bille est posée là.";
        else if (store.Level01(HamletResource.Firewood) >= 0.999f)
            refusal = $"Le tas de bois de {store.DisplayName} est plein : la bille est posée là";
        if (refusal != null)
        {
            Vector3 at = actor.TryGetPosition(out p) ? p : b.position;
            w.DropBillet(id, at, Vector3.forward);
            reply.Refuse(refusal, NotificationType.Info);
            NetWorldObjects.MarkDirty();
            return;
        }
        float before = store.Level01(HamletResource.Firewood);
        int stored = w.DeliverBillet(id, store);
        if (stored > 0) ReputationSources.OnGiven(store, HamletResource.Firewood, stored, before, null);
        reply.Done($"+{stored} bois pour {store.DisplayName}");
        NetWorldObjects.MarkDirty();
    }

    /// <summary>Host: billets carried by clients gone (not in <paramref name="connected"/>) are on the ground again.</summary>
    internal static void NetDropGoneCarriers(ICollection<ulong> connected)
    {
        LumberWorld w = Instance;
        if (w == null) return;
        w.scratch.Clear();
        foreach (Billet b in w.billets.Values)
        {
            if (string.IsNullOrEmpty(b.carrier) || !b.carrier.StartsWith(NetOwnerPrefix)) continue;
            if (ulong.TryParse(b.carrier.Substring(NetOwnerPrefix.Length), out ulong cid) && connected != null && connected.Contains(cid)) continue;
            w.scratch.Add(b.id);
        }
        foreach (uint id in w.scratch)
            if (w.billets.TryGetValue(id, out Billet b)) w.DropBillet(id, b.position, b.rotation * Vector3.right);
    }

    // ───────────────────────── Mirror ─────────────────────────

    /// <summary>Host: the trees touched and the billets (the work in progress and the reservations' end left out).</summary>
    internal static LumberNetState NetCapture()
    {
        LumberWorld w = Instance;
        if (w == null) return null;
        var s = new LumberNetState();
        foreach (Felled f in w.felled.Values)
            s.trees.Add(new LumberNetState.TreeState
            {
                id = f.id, owner = f.owner ?? "", chopNeeded = f.chopNeeded, down = f.down, felledAt = f.felledAt,
                fallDir = f.fallDir, bucked = f.bucked, billets = f.billets,
            });
        foreach (Billet b in w.billets.Values)
            s.billets.Add(new LumberNetState.BilletState
            {
                id = b.id, tree = b.tree, owner = b.owner ?? "", hamlet = b.hamlet ?? "", carrier = b.carrier ?? "",
                position = b.position, rotation = b.rotation, radius = b.radius, length = b.length,
            });
        return s;
    }

    /// <summary>The host's owner or carrier as this client sees it: itself, the host's player, an NPC, nobody.</summary>
    static string MapOwner(string hostOwner, string self)
    {
        if (string.IsNullOrEmpty(hostOwner)) return "";
        if (hostOwner == self) return LumberConfig.PlayerOwner;
        if (hostOwner == LumberConfig.PlayerOwner) return HostPlayerOwner;
        return hostOwner;
    }

    /// <summary>
    /// Client: the host's woodcutting. The trees only move forward here (reserved, down, bucked; the regrowth runs on
    /// the game time on both sides); the player's own steps in flight are kept. The billets are the host's, but the one
    /// on the player's shoulder.
    /// </summary>
    internal static void NetApply(LumberNetState state, ulong localClientId)
    {
        LumberWorld w = Instance;
        if (w == null || state == null) return;
        string self = NetOwner(localClientId);
        float now = Now;
        var hostTrees = new HashSet<uint>();
        if (state.trees != null)
            foreach (LumberNetState.TreeState h in state.trees)
            {
                if (h == null || !w.treeById.TryGetValue(h.id, out int i)) continue;
                hostTrees.Add(h.id);
                string owner = MapOwner(h.owner, self);
                Vector3 dir = h.fallDir.sqrMagnitude > 0.01f ? h.fallDir.normalized : Vector3.forward;
                bool recent = now - h.felledAt < 3f;   // falling right now on the host: fall here too
                if (!w.felled.TryGetValue(h.id, out Felled f))
                {
                    f = new Felled { id = h.id, tree = i, owner = owner, hamlet = "", chopNeeded = h.chopNeeded, fallDir = dir };
                    w.felled[h.id] = f;
                }
                if (!f.down)
                {
                    if (f.owner != LumberConfig.PlayerOwner || owner == LumberConfig.PlayerOwner) f.owner = owner;
                    f.reservedUntil = now + LumberConfig.ReservationMinutes;
                    if (h.chopNeeded > 0f) f.chopNeeded = h.chopNeeded;
                    if (h.down)
                    {
                        f.fallDir = dir;
                        w.Fell(f, recent, null, !h.bucked);
                        f.felledAt = h.felledAt;
                        f.billets = h.billets;
                        f.bucked = h.bucked;
                        f.owner = h.bucked ? "" : owner;
                    }
                }
                else if (!f.bucked && h.bucked)
                {
                    f.bucked = true;
                    if (f.trunk != null) Destroy(f.trunk.gameObject);
                    f.trunk = null;
                    f.owner = "";
                }
            }
        // Reservations the host no longer has (an NPC gave up): gone; the player's own (maybe not there yet) stays.
        w.scratch.Clear();
        foreach (Felled f in w.felled.Values)
            if (!f.down && !hostTrees.Contains(f.id) && f.owner != LumberConfig.PlayerOwner) w.scratch.Add(f.id);
        foreach (uint id in w.scratch) w.felled.Remove(id);

        var hostBillets = new HashSet<uint>();
        if (state.billets != null)
            foreach (LumberNetState.BilletState h in state.billets)
            {
                if (h == null) continue;
                hostBillets.Add(h.id);
                string carrier = MapOwner(h.carrier, self);
                if (w.billets.TryGetValue(h.id, out Billet b))
                {
                    if (b.carrier == LumberConfig.PlayerOwner) continue;   // on our shoulder: ours to say (take, drop)
                    b.owner = h.owner;
                    b.hamlet = h.hamlet;
                    if (!string.IsNullOrEmpty(carrier))
                    {
                        b.carrier = carrier;   // on someone else's shoulder: not on the ground here
                        if (b.view != null) Destroy(b.view);
                        b.view = null;
                        continue;
                    }
                    bool moved = !string.IsNullOrEmpty(b.carrier) || b.view == null || (b.position - h.position).sqrMagnitude > 0.0025f;
                    b.carrier = "";
                    b.position = h.position;
                    b.rotation = h.rotation;
                    if (moved) w.PlaceBilletView(b);
                    continue;
                }
                if (carrier == LumberConfig.PlayerOwner) continue;   // ours on the host but not here any more: gone
                w.AddBillet(new Billet
                {
                    id = h.id, tree = h.tree, owner = h.owner, hamlet = h.hamlet, carrier = carrier,
                    position = h.position, rotation = h.rotation, radius = h.radius, length = h.length,
                });
            }
        w.scratch.Clear();
        foreach (Billet b in w.billets.Values)
            if (!hostBillets.Contains(b.id) && b.carrier != LumberConfig.PlayerOwner) w.scratch.Add(b.id);
        foreach (uint id in w.scratch)
        {
            if (w.billets.TryGetValue(id, out Billet b) && b.view != null) Destroy(b.view);
            w.billets.Remove(id);
        }
        w.Refresh();
    }
}
