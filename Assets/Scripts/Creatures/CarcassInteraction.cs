using UnityEngine;

/// <summary>
/// Butchering a carcass (SPEC_survie §1.4), driven by the player's <see cref="HuntInteraction"/>:
/// hold E for <see cref="ButcherSeconds"/> next to a carcass worth it (<see cref="Carcass.CanButcher"/>);
/// raw meat (viande_crue_*) and, for an animal killed by a human, a trophy go to the inventory.
/// </summary>
public static class CarcassInteraction
{
    public const float ButcherSeconds = 3f;
    /// <summary>Reach beyond the body's collider (m).</summary>
    const float Reach = 1.6f;

    /// <summary>Nearest carcass within reach of <paramref name="position"/> that can be butchered, or null.</summary>
    public static Carcass FindButcherable(Vector3 position)
    {
        Carcass best = null;
        float bestDist = float.MaxValue;
        var all = Carcass.Active;
        for (int i = 0; i < all.Count; i++)
        {
            Carcass c = all[i];
            if (c == null || !c.CanButcher) continue;
            float d = DistanceToBody(c, position);
            if (d <= Reach && d < bestDist) { bestDist = d; best = c; }
        }
        return best;
    }

    /// <summary>Distance to the body (its renderers' bounds: dead bodies have no collider left).</summary>
    static float DistanceToBody(Carcass c, Vector3 position)
    {
        Renderer r = c.GetComponentInChildren<Renderer>();
        if (r == null) return Vector3.Distance(c.Position, position);
        Bounds b = r.bounds;
        Vector3 p = position;
        p.y = Mathf.Clamp(p.y, b.min.y, b.max.y);
        return Mathf.Sqrt(b.SqrDistance(p));
    }

    public static string Prompt(Carcass c)
    {
        return "Dépecer " + CreatureSpecies.WithArticle(c.Species) + " (maintenir " + GameInput.Label(GameAction.Interact, "E") + ")";
    }

    /// <summary>Butchers <paramref name="c"/> for <paramref name="who"/>: the yield in that player's bag, a toast for him.</summary>
    public static void Butcher(Carcass c, PlayerIdentity who)
    {
        if (!TryButcher(who, c, out ButcherYield y) || y == null) return;   // a network client: the host answers later
        RequestFeedback.Success(who, YieldToast(y));
    }

    static string YieldToast(ButcherYield y)
    {
        var parts = new System.Collections.Generic.List<string>();
        foreach (var it in y.items) parts.Add(it.Value + " × " + ConsumableCatalog.DisplayName(it.Key));
        return "Dépecé : " + string.Join(", ", parts.ToArray()) + ".";
    }

    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): <paramref name="who"/> butchers <paramref name="c"/>.
    /// World: the carcass (its meat, hide and trophy taken, <see cref="Carcass.Butcher"/>). Character: the bag of the
    /// butcher. False when there is no bag or nothing left on the body. No toast here (see <see cref="Butcher(Carcass, PlayerIdentity)"/>).
    /// </summary>
    public static bool TryButcher(PlayerIdentity who, Carcass c, out ButcherYield yield)
    {
        yield = null;
        PlayerInventory inv = who != null ? who.Inventory : null;
        if (c == null || inv == null) return false;
        // Network client (lot mp_requetes_2): the carcass is the host's; the yield comes with its answer (yield null here).
        if (c.NetCopy) return WorldRequests.Routes(who) && SendButcher(c, inv);
        yield = c.Butcher();
        if (yield.IsEmpty) return false;
        foreach (var it in yield.items) inv.AddItem(it.Key, it.Value, "");
        return true;
    }

    // ───────────────────────── Network (lot mp_requetes_2) ─────────────────────────

    const string ButcherRequest = "carcass.butcher";
    /// <summary>Slack over <see cref="Reach"/> for a client's avatar (interpolated on the host) (m).</summary>
    const float RemoteSlack = 2.5f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests() => WorldRequests.Register(ButcherRequest, HostButcher);

    /// <summary>Client: no second butchering of this copy meanwhile; the meat and the trophy come with the answer.</summary>
    static bool SendButcher(Carcass copy, PlayerInventory inv)
    {
        if (copy.Butchered) return false;
        copy.NetMarkButchered();
        WorldRequests.Send(ButcherRequest, new RequestArgs().I(copy.NetId), reply =>
        {
            if (reply.Ok && inv != null)
                for (int i = 0; i < reply.Result.Strings.Count; i++) inv.AddItem(reply.Result.Str(i), reply.Result.Int(i), "");
            WorldRequests.Show(reply);
        });
        return true;
    }

    /// <summary>Host: args (creature network id). Result: item ids (strings) and their quantities (ints), same order.</summary>
    static void HostButcher(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        CreatureBrain brain = NetPuppets.HostKeyOf((ushort)args.Int(0)) as CreatureBrain;
        Carcass c = brain != null ? brain.GetComponent<Carcass>() : null;
        if (c == null || !c.CanButcher) { reply.Refuse("Cette carcasse a déjà été dépecée.", NotificationType.Info); return; }
        if (!actor.TryGetPosition(out Vector3 p) || DistanceToBody(c, p) > Reach + RemoteSlack)
        {
            reply.Refuse("Vous êtes trop loin de la carcasse.");
            return;
        }
        ButcherYield y = c.Butcher();
        if (y.IsEmpty) { reply.Refuse("Il n'y a plus rien à prendre sur cette carcasse.", NotificationType.Info); return; }
        foreach (var it in y.items) reply.Result.S(it.Key).I(it.Value);
        reply.Done(YieldToast(y));
    }
}
