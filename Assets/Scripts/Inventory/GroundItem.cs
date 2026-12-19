using System.Collections.Generic;
using UnityEngine;

/// <summary>One stack inside a ground bag (<see cref="GroundItemSave.bag"/>).</summary>
[System.Serializable]
public class GroundItemStack
{
    public string itemId;
    public int quantity;
    public string readableContent;
}

/// <summary>One item lying on the ground, in the save (world side: it is in the shared world, not on a character).</summary>
[System.Serializable]
public class GroundItemSave
{
    public string itemId;
    public int quantity;
    public string questId;
    public string readableContent;
    public Vector3 position;
    /// <summary>GameClock total minutes when it was set down (the expiry counts from there).</summary>
    public float droppedAtMinute;
    /// <summary>A bag of several stacks (a dead pack beast's baskets): its content; then itemId is empty. Null or empty: one item.</summary>
    public List<GroundItemStack> bag;
    /// <summary>Never rots nor is taken away (a dead pack beast's bag).</summary>
    public bool permanent;
}

/// <summary>What lies on the ground (F7 230645), in the save (null in older saves: nothing).</summary>
[System.Serializable]
public class GroundItemsSaveData
{
    public List<GroundItemSave> items = new List<GroundItemSave>();
}

/// <summary>
/// Items put on the ground (F7 230645, weight of the bag): set down from the inventory (« Poser au sol »), or what
/// the player could not carry (over 130 %, <see cref="InventoryWeight"/>: a gift, a butchered portion, a craft).
/// A small sack where they lie; walking onto it (<see cref="PickupRadius"/>) takes back what fits — but only once the
/// player has stepped away from it (<see cref="ArmDistance"/>), so what was just set down does not jump back in the bag.
/// Too heavy: « Trop lourd », the rest stays.
/// Saved with the world (<see cref="Capture"/> / <see cref="Apply"/>): id, quantity, position, quest, note text.
/// So that the save does not swell, an ordinary item left <see cref="LifetimeDays"/> game days rots or is taken
/// away; a quest item never goes.
/// A bag (<see cref="DropBag"/>, user decision of 2026-12-17): the load of a dead pack beast falls in ONE big sack (the
/// look of the player's <see cref="DeathBag"/>), several stacks, permanent; walking onto it takes back what fits,
/// stack by stack, the rest stays in it.
/// Pick-up is one request (<see cref="TryPickUp"/>): it checks the weight, then gives.
/// </summary>
public class GroundItem : MonoBehaviour
{
    const float PickupRadius = 0.9f;
    const float BagPickupRadius = 1.4f;
    const float ArmDistance = 2.2f;
    /// <summary>Game days an ordinary item stays on the ground (quest items and bags: forever).</summary>
    public const float LifetimeDays = 7f;

    static readonly List<GroundItem> all = new List<GroundItem>();
    static Material sackMaterial;

    /// <summary>The content: one stack for an ordinary item, several for a bag.</summary>
    readonly List<GroundItemStack> stacks = new List<GroundItemStack>();
    string questId;
    bool isBag;
    bool permanent;
    float droppedAt;
    bool armed;
    bool warned;
    /// <summary>Network id (lot mp_requetes_2): given by the machine that owns the world (solo, host), copied by the clients.</summary>
    uint netId;
    /// <summary>A network client's copy of a host item (<see cref="NetApply"/>): taken through the host.</summary>
    bool netCopy;
    /// <summary>Client: a take of this copy waits for the host (or for its next state), no other one until then.</summary>
    float takeBlockedUntil;
    static uint nextNetId = 1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { all.Clear(); sackMaterial = null; nextNetId = 1; }

    static float Now => GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;

    bool Quest => !string.IsNullOrEmpty(questId);
    bool Expires => !Quest && !permanent;

    /// <summary>Puts <paramref name="qty"/> × <paramref name="id"/> on the ground about 1 m in front of <paramref name="from"/>.</summary>
    public static GroundItem Drop(string id, int qty, Transform from, string quest = "", string readableContent = null)
    {
        if (string.IsNullOrEmpty(id) || qty <= 0) return null;
        Vector3 at = from != null ? from.position + from.forward * 1.1f : Vector3.zero;
        Vector3 feet;
        if (!GroundSnap.FindSpot(at, 0.3f, 0.4f, null, 1.5f, null, out feet)) feet = at;
        if (ClientRoutes) { SendDrop(One(id, qty, readableContent), quest, false, feet); return null; }
        return Spawn(One(id, qty, readableContent), quest, false, false, feet, Now);
    }

    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): <paramref name="who"/> puts <paramref name="qty"/> ×
    /// <paramref name="id"/> of his bag on the ground in front of him. Character: out of the bag. World: a new item on the
    /// ground (anyone may take it). False when the bag does not hold them. No toast here.
    /// </summary>
    public static bool TryDrop(PlayerIdentity who, string id, int qty, string readableContent = null)
    {
        PlayerInventory inv = who != null ? who.Inventory : null;
        if (inv == null || string.IsNullOrEmpty(id) || qty <= 0 || !inv.RemoveItem(id, qty, "")) return false;
        Drop(id, qty, who.Vitals != null ? who.Vitals.transform : who.transform, "", readableContent);
        return true;
    }

    /// <summary>Puts <paramref name="qty"/> × <paramref name="id"/> on the ground near <paramref name="position"/>.</summary>
    public static GroundItem DropAt(string id, int qty, Vector3 position, string readableContent = null)
    {
        if (string.IsNullOrEmpty(id) || qty <= 0) return null;
        Vector3 feet;
        if (!GroundSnap.FindSpot(position, 0.3f, 0.4f, null, 1.5f, null, out feet)) feet = position;
        if (ClientRoutes) { SendDrop(One(id, qty, readableContent), "", false, feet); return null; }
        return Spawn(One(id, qty, readableContent), "", false, false, feet, Now);
    }

    /// <summary>
    /// One big permanent sack holding all of <paramref name="content"/> near <paramref name="position"/> (a dead pack
    /// beast's baskets). Null when there is nothing to put in it.
    /// </summary>
    public static GroundItem DropBag(List<GroundItemStack> content, Vector3 position)
    {
        var list = new List<GroundItemStack>();
        if (content != null)
            foreach (GroundItemStack s in content)
                if (s != null && !string.IsNullOrEmpty(s.itemId) && s.quantity > 0)
                    list.Add(new GroundItemStack { itemId = s.itemId, quantity = s.quantity, readableContent = s.readableContent });
        if (list.Count == 0) return null;
        Vector3 feet;
        if (!GroundSnap.FindSpot(position, 0.3f, 0.4f, null, 1.5f, null, out feet)) feet = position;
        if (ClientRoutes) { SendDrop(list, "", true, feet); return null; }
        return Spawn(list, "", true, true, feet, Now);
    }

    static List<GroundItemStack> One(string id, int qty, string readableContent) =>
        new List<GroundItemStack> { new GroundItemStack { itemId = id, quantity = qty, readableContent = readableContent } };

    static GroundItem Spawn(List<GroundItemStack> content, string quest, bool bag, bool permanentBag, Vector3 feet, float droppedAtMinute)
    {
        GameObject go = bag ? DeathBag.BuildSackVisual(feet) : BuildSack(feet);
        go.name = bag ? "GroundBag" : "GroundItem_" + content[0].itemId;
        var g = go.AddComponent<GroundItem>();
        g.stacks.AddRange(content);
        g.questId = quest ?? "";
        g.isBag = bag;
        g.permanent = permanentBag;
        g.droppedAt = droppedAtMinute;
        g.netId = nextNetId++;
        all.Add(g);
        return g;
    }

    int TotalQuantity()
    {
        int n = 0;
        foreach (GroundItemStack s in stacks) if (s != null && s.quantity > 0) n += s.quantity;
        return n;
    }

    void OnDestroy() => all.Remove(this);

    void Update()
    {
        if (Expires && Now > droppedAt + LifetimeDays * 24f * 60f) { Destroy(gameObject); return; }
        // Single player today: the player's vitals carry the transform (one access point, PlayerRegistry later).
        Transform player = PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.transform : null;
        if (player == null) return;
        Vector3 d = player.position - transform.position;
        d.y = 0f;
        float dist = d.magnitude;
        if (!armed) { if (dist > ArmDistance) armed = true; return; }
        if (dist > (isBag ? BagPickupRadius : PickupRadius)) { warned = false; return; }
        TryPickUp(PlayerRegistry.LocalIdentity);   // stepping on it: the local player (tomorrow the host checks every player near)
    }

    /// <summary>The request « pick it up » for player <paramref name="who"/> (see <see cref="TryPickUp(PlayerInventory)"/>).</summary>
    public bool TryPickUp(PlayerIdentity who) => TryPickUp(who != null ? who.Inventory : null);

    /// <summary>
    /// The request « pick it up » for <paramref name="inventory"/>: what fits under 130 % (a quest item always), the
    /// rest stays (a bag: stack by stack). True if anything was taken. World request (ADR 0003, <see cref="RequestFeedback"/>):
    /// world = this item on the ground (less, or gone); character = the bag; the toast goes to the bag's player.
    /// </summary>
    public bool TryPickUp(PlayerInventory inventory)
    {
        if (inventory == null || TotalQuantity() <= 0) return false;
        PlayerIdentity who = PlayerIdentity.Of(inventory);
        if (netCopy) return WorldRequests.Routes(who) && SendTake(who, inventory);   // a client: the host's item
        int taken = 0;
        string lastId = null;
        foreach (GroundItemStack s in stacks)
        {
            if (s == null || s.quantity <= 0) continue;
            if (ItemIdMigration.IsRetired(s.itemId)) { s.quantity = 0; continue; }   // no firearm left
            int take = Quest ? s.quantity : InventoryWeight.Fits(inventory, s.itemId, s.quantity);
            if (take <= 0) continue;
            s.quantity -= take;
            inventory.AddItem(s.itemId, take, questId, s.readableContent);
            taken += take;
            lastId = s.itemId;
        }
        stacks.RemoveAll(s => s == null || s.quantity <= 0);
        bool rest = stacks.Count > 0;
        if (taken <= 0)
        {
            if (!warned) RequestFeedback.Warning(who, InventoryWeight.TooHeavyMessage);
            warned = true;
            return false;
        }
        if (isBag)
            RequestFeedback.Success(who, $"Sac des paniers : {taken} objet{(taken > 1 ? "s" : "")} repris"
                                         + (rest ? " — le reste est trop lourd, il reste dans le sac." : "."));
        else
            RequestFeedback.Success(who, $"Ramassé : {ConsumableCatalog.DisplayName(lastId)}" + (taken > 1 ? $" ×{taken}" : ""));
        if (!rest) Destroy(gameObject);
        else warned = true;   // the rest is too heavy: no second toast until the player steps off
        return true;
    }

    // ───────── Save (world side) ─────────

    public static GroundItemsSaveData Capture()
    {
        var data = new GroundItemsSaveData();
        float now = Now;
        foreach (GroundItem g in all)
        {
            if (g == null || g.TotalQuantity() <= 0) continue;
            if (g.Expires && now > g.droppedAt + LifetimeDays * 24f * 60f) continue;   // expired, not yet ticked
            data.items.Add(g.ToSave());
        }
        return data;
    }

    GroundItemSave ToSave()
    {
        var save = new GroundItemSave
        {
            questId = questId, position = transform.position, droppedAtMinute = droppedAt, permanent = permanent,
        };
        if (isBag)
        {
            save.itemId = "";
            save.bag = new List<GroundItemStack>();
            foreach (GroundItemStack s in stacks)
                if (s != null && s.quantity > 0)
                    save.bag.Add(new GroundItemStack { itemId = s.itemId, quantity = s.quantity, readableContent = s.readableContent });
        }
        else
        {
            GroundItemStack s = stacks[0];
            save.itemId = s.itemId;
            save.quantity = s.quantity;
            save.readableContent = s.readableContent;
        }
        return save;
    }

    /// <summary>Replaces what lies on the ground (load). Null (older save): nothing.</summary>
    public static void Apply(GroundItemsSaveData data)
    {
        for (int i = all.Count - 1; i >= 0; i--)
            if (all[i] != null) Destroy(all[i].gameObject);
        all.Clear();
        if (data == null || data.items == null) return;
        foreach (GroundItemSave s in data.items)
        {
            if (s == null) continue;
            if (s.bag != null && s.bag.Count > 0)
            {
                var content = new List<GroundItemStack>();
                foreach (GroundItemStack b in s.bag)
                    if (b != null && !string.IsNullOrEmpty(b.itemId) && b.quantity > 0 && !ItemIdMigration.IsRetired(b.itemId))
                        content.Add(b);
                if (content.Count > 0) Spawn(content, s.questId, true, s.permanent, s.position, s.droppedAtMinute);
            }
            else if (!string.IsNullOrEmpty(s.itemId) && s.quantity > 0 && !ItemIdMigration.IsRetired(s.itemId))   // no firearm left
                Spawn(One(s.itemId, s.quantity, s.readableContent), s.questId, false, s.permanent, s.position, s.droppedAtMinute);
        }
    }

    // ───────── Network (lot mp_requetes_2) ─────────
    // What lies on the ground is world: the host's items are mirrored to the clients (NetWorldObjects: id, content,
    // place), a client's drop and take are requests to the host. Solo and host: nothing here runs.

    const string DropRequest = "ground.drop", TakeRequest = "ground.take";
    /// <summary>A client's drop lands this close to his avatar at most (m).</summary>
    const float RemoteDropReach = 10f;
    /// <summary>A client takes an item this close to his avatar at most (m: the bag's radius and the avatar's lag).</summary>
    const float RemoteTakeReach = 4f;
    /// <summary>Seconds a client's copy waits for the host's answer (or its next state) before another take.</summary>
    const float TakeWaitSeconds = 3f, TakeRetrySeconds = 1.5f;

    /// <summary>This machine is a network client: what it puts on the ground goes to the host's world.</summary>
    static bool ClientRoutes => NetWorldRequests.CanSend && !NetWorldObjects.Applying;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests()
    {
        WorldRequests.Register(DropRequest, HostDrop);
        WorldRequests.Register(TakeRequest, HostTake);
    }

    static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>Client: the stacks already left the bag; the host lays them, or they come back to this machine's player.</summary>
    static void SendDrop(List<GroundItemStack> content, string quest, bool bag, Vector3 feet)
    {
        var args = new RequestArgs().S(quest ?? "").I(bag ? 1 : 0).I(content.Count).F(feet.x).F(feet.y).F(feet.z);
        foreach (GroundItemStack s in content) args.S(s.itemId).S(s.readableContent ?? "").I(s.quantity);
        WorldRequests.Send(DropRequest, args, reply =>
        {
            if (reply.Ok) return;   // it shows with the host's next state
            PlayerInventory inv = PlayerRegistry.LocalInventory;   // refused or lost: back in the bag (too heavy: falls again)
            if (inv != null)
                foreach (GroundItemStack s in content) inv.AddItem(s.itemId, s.quantity, quest ?? "", s.readableContent);
            WorldRequests.Show(reply);
        });
    }

    /// <summary>Host: args (quest; bag 0/1, stack count; feet x, y, z; per stack: item id, note text, quantity).</summary>
    static void HostDrop(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        string quest = args.Str(0);
        bool bag = args.Int(0) != 0;
        int n = args.Int(1);
        var feet = new Vector3(args.Float(0), args.Float(1), args.Float(2));
        if (!actor.Within(feet, RemoteDropReach)) { reply.Refuse("Trop loin pour poser cela ici."); return; }
        var content = new List<GroundItemStack>();
        for (int i = 0; i < n; i++)
        {
            string id = args.Str(1 + i * 2);
            int qty = args.Int(2 + i);
            if (!string.IsNullOrEmpty(id) && qty > 0)
                content.Add(new GroundItemStack { itemId = id, quantity = qty, readableContent = NullIfEmpty(args.Str(2 + i * 2)) });
        }
        if (content.Count == 0) { reply.Refuse(null); return; }
        Spawn(content, quest, bag, bag, feet, Now);
        reply.Done();
        NetWorldObjects.MarkDirty();
    }

    /// <summary>
    /// Client, on the host's item: the first stack that fits (a quest item always) is asked for; it comes with the
    /// answer. One stack per request: the weight of the bag is checked for each.
    /// </summary>
    bool SendTake(PlayerIdentity who, PlayerInventory inventory)
    {
        if (Time.unscaledTime < takeBlockedUntil) return false;
        GroundItemStack pick = null;
        int take = 0;
        foreach (GroundItemStack s in stacks)
        {
            if (s == null || s.quantity <= 0 || ItemIdMigration.IsRetired(s.itemId)) continue;
            take = Quest ? s.quantity : InventoryWeight.Fits(inventory, s.itemId, s.quantity);
            if (take > 0) { pick = s; break; }
        }
        if (pick == null)
        {
            if (!warned) RequestFeedback.Warning(who, InventoryWeight.TooHeavyMessage);
            warned = true;
            return false;
        }
        takeBlockedUntil = Time.unscaledTime + TakeWaitSeconds;
        WorldRequests.Send(TakeRequest, new RequestArgs().S(pick.itemId).I((int)netId).I(take), reply =>
        {
            if (reply.Ok && inventory != null && reply.Result.Int(0) > 0)
                inventory.AddItem(reply.Result.Str(0), reply.Result.Int(0), reply.Result.Str(1), NullIfEmpty(reply.Result.Str(2)));
            if (this != null)
            {
                if (reply.Ok && reply.Result.Int(1) <= 0) Destroy(gameObject);   // all taken: gone at once here too
                else if (!reply.Ok) takeBlockedUntil = Time.unscaledTime + TakeRetrySeconds;
            }
            WorldRequests.Show(reply);
        });
        return true;
    }

    /// <summary>Host: args (item id; network id, quantity). Result: item id, quest, note text; quantity taken, quantity left.</summary>
    static void HostTake(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        uint id = (uint)args.Int(0);
        GroundItem g = all.Find(x => x != null && x.netId == id);
        if (g == null || g.TotalQuantity() <= 0) { reply.Refuse("Quelqu'un l'a déjà ramassé.", NotificationType.Info); return; }
        if (!actor.Within(g.transform.position, RemoteTakeReach)) { reply.Refuse(null); return; }
        string itemId = args.Str(0);
        GroundItemStack s = g.stacks.Find(x => x != null && x.quantity > 0 && x.itemId == itemId);
        if (s == null) { reply.Refuse("Quelqu'un l'a déjà ramassé.", NotificationType.Info); return; }
        int take = g.Quest ? s.quantity : Mathf.Clamp(args.Int(1), 1, s.quantity);
        s.quantity -= take;
        g.stacks.RemoveAll(x => x == null || x.quantity <= 0);
        int rest = g.TotalQuantity();
        reply.Result.S(itemId).S(g.questId ?? "").S(s.readableContent ?? "").I(take).I(rest);
        if (g.isBag)
            reply.Done($"Sac des paniers : {take} objet{(take > 1 ? "s" : "")} repris" + (rest > 0 ? " — le reste est dans le sac." : "."));
        else
            reply.Done($"Ramassé : {ConsumableCatalog.DisplayName(itemId)}" + (take > 1 ? $" ×{take}" : ""));
        if (rest <= 0) Destroy(g.gameObject);
        NetWorldObjects.MarkDirty();
    }

    /// <summary>One item of the host's world in its state (<see cref="NetWorldObjects"/>).</summary>
    [System.Serializable]
    public class NetEntry
    {
        public uint id;
        public GroundItemSave item;
    }

    /// <summary>Host: what lies on the ground now, with the network ids.</summary>
    internal static List<NetEntry> NetCapture()
    {
        var list = new List<NetEntry>();
        float now = Now;
        foreach (GroundItem g in all)
        {
            if (g == null || g.TotalQuantity() <= 0) continue;
            if (g.Expires && now > g.droppedAt + LifetimeDays * 24f * 60f) continue;
            list.Add(new NetEntry { id = g.netId, item = g.ToSave() });
        }
        return list;
    }

    static List<GroundItemStack> ContentOf(GroundItemSave s)
    {
        var content = new List<GroundItemStack>();
        if (s.bag != null && s.bag.Count > 0)
        {
            foreach (GroundItemStack b in s.bag)
                if (b != null && !string.IsNullOrEmpty(b.itemId) && b.quantity > 0 && !ItemIdMigration.IsRetired(b.itemId))
                    content.Add(new GroundItemStack { itemId = b.itemId, quantity = b.quantity, readableContent = b.readableContent });
        }
        else if (!string.IsNullOrEmpty(s.itemId) && s.quantity > 0 && !ItemIdMigration.IsRetired(s.itemId))
            content.Add(new GroundItemStack { itemId = s.itemId, quantity = s.quantity, readableContent = s.readableContent });
        return content;
    }

    /// <summary>
    /// Client: what lies on the ground becomes the host's (copies kept by network id: an item under the player's feet
    /// stays « not armed » across states). Anything else on the ground here goes.
    /// </summary>
    internal static void NetApply(List<NetEntry> list)
    {
        var byId = new Dictionary<uint, GroundItem>();
        foreach (GroundItem g in all) if (g != null && g.netCopy) byId[g.netId] = g;
        var seen = new HashSet<uint>();
        if (list != null)
            foreach (NetEntry e in list)
            {
                if (e == null || e.item == null) continue;
                List<GroundItemStack> content = ContentOf(e.item);
                if (content.Count == 0) continue;
                seen.Add(e.id);
                if (byId.TryGetValue(e.id, out GroundItem g))
                {
                    int before = g.TotalQuantity();
                    g.stacks.Clear();
                    g.stacks.AddRange(content);
                    g.questId = e.item.questId ?? "";
                    g.droppedAt = e.item.droppedAtMinute;
                    if (g.TotalQuantity() != before) g.takeBlockedUntil = 0f;   // our take (or another's) is in
                    if ((g.transform.position - e.item.position).sqrMagnitude > 0.01f) g.transform.position = e.item.position;
                    continue;
                }
                bool bag = e.item.bag != null && e.item.bag.Count > 0;
                GroundItem copy = Spawn(content, e.item.questId, bag, e.item.permanent, e.item.position, e.item.droppedAtMinute);
                copy.netId = e.id;
                copy.netCopy = true;
            }
        for (int i = all.Count - 1; i >= 0; i--)
        {
            GroundItem g = all[i];
            if (g != null && g.netCopy && seen.Contains(g.netId)) continue;
            all.RemoveAt(i);
            if (g != null) Destroy(g.gameObject);
        }
    }

    static GameObject BuildSack(Vector3 feet)
    {
        var root = new GameObject("GroundItem");
        root.transform.SetPositionAndRotation(feet, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        GameObject sack = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sack.name = "Sack";
        Destroy(sack.GetComponent<Collider>());
        sack.transform.SetParent(root.transform, false);
        sack.transform.localPosition = new Vector3(0f, 0.12f, 0f);
        sack.transform.localScale = new Vector3(0.34f, 0.24f, 0.28f);
        Renderer r = sack.GetComponent<Renderer>();
        if (sackMaterial == null)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit != null)
            {
                sackMaterial = new Material(lit) { name = "GroundItemSack" };
                sackMaterial.SetColor("_BaseColor", new Color(0.45f, 0.36f, 0.24f));
                sackMaterial.SetFloat("_Smoothness", 0.1f);
            }
        }
        if (r != null && sackMaterial != null) r.sharedMaterial = sackMaterial;
        return root;
    }
}
