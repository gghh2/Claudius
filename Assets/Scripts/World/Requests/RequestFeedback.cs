using UnityEngine;

/// <summary>
/// World requests (ADR 0003, ETUDE_MULTIJOUEUR step 0.4): every change of the world a player makes goes through ONE
/// request method that validates then applies, with the player who acts as a parameter (<see cref="PlayerIdentity"/>),
/// on the model of <see cref="HamletStores.Add"/> / <see cref="HamletStores.TryTake"/>. Solo: called locally.
/// Tomorrow (Netcode): a client sends an RPC, the host calls the very same method for that client's player.
///
/// The requests (see POSE of the lot mp_commandes for the full table, world vs character side):
///   - shop: <see cref="ShopRequests.TryBuy"/>, <see cref="ShopRequests.TrySell"/>, <see cref="ShopRequests.TryGive"/>;
///   - butchering: <see cref="CarcassInteraction.TryButcher"/>; gathering: <see cref="GatherNodes.TryGather"/>;
///   - ground items: <see cref="GroundItem.TryPickUp(PlayerIdentity)"/>, <see cref="GroundItem.TryDrop"/>;
///     arrows and spears: <see cref="WeaponProjectile.TryPickUp"/>; lore notes: <see cref="LoreNote.TryPickUp"/>;
///   - cooking and fagots: <see cref="CampfireCooking.TryCook"/>, <see cref="CampfireCooking.TryRelight"/>;
///   - craft: <see cref="CraftService.TryCraft"/> (inputs, credits, the hamlet's workshop fee, a campfire placed);
///   - NPC gifts: <see cref="NPCGifts.TryGive(PlayerIdentity, NPC, string, out string, out string)"/>,
///     <see cref="NPCFoodGift.TryGive(PlayerIdentity, string, out string, out string)"/>; the bandage:
///     <see cref="NPCInjuries.TryBandage"/>;
///   - wood: <see cref="LumberWorld.TryDeliverBillet"/>; fishing: <see cref="Fishing.TryLand"/>;
///   - already requests before this lot: <see cref="DomesticPen.TryBuyBeast"/>, <see cref="HamletStores.TryTake"/>,
///     quest turn-in (QuestNetSync, lot mp_quetes).
///
/// The feedback of a request (its toast) goes to the player who acted, through this class: shown here when that player
/// is the local one (solo: always). A remote player's toast travels back with the request's answer (lot mp_requetes_1,
/// <see cref="WorldRequests"/>): while the host runs a client's request, what is sent here is captured into the reply.
/// </summary>
public static class RequestFeedback
{
    static RequestReply capture;

    /// <summary>True when the feedback of <paramref name="who"/> is shown on this machine (solo, or a null actor: yes).</summary>
    public static bool ShowsHere(PlayerIdentity who) => who == null || who.IsLocal;

    /// <summary>Host, running a client's request: every toast until disposed goes into <paramref name="reply"/>.</summary>
    internal static System.IDisposable CaptureInto(RequestReply reply) => new CaptureScope(reply);

    sealed class CaptureScope : System.IDisposable
    {
        readonly RequestReply previous;
        public CaptureScope(RequestReply reply) { previous = capture; capture = reply; }
        public void Dispose() { capture = previous; }
    }

    public static void Success(PlayerIdentity who, string text) => Show(who, text, NotificationType.Success);
    public static void Info(PlayerIdentity who, string text) => Show(who, text, NotificationType.Info);
    public static void Warning(PlayerIdentity who, string text) => Show(who, text, NotificationType.Warning);

    public static void Show(PlayerIdentity who, string text, NotificationType type)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (capture != null)
        {
            capture.Message = string.IsNullOrEmpty(capture.Message) ? text : capture.Message + "\n" + text;
            capture.Type = type;
            return;
        }
        if (!ShowsHere(who) || NotificationManager.Instance == null) return;
        NotificationManager.Instance.ShowNotification(text, type);   // what ShowSuccess / ShowInfo / ShowWarning do
    }
}
