using UnityEngine;

/// <summary>
/// The beasts of burden a character owns (bought from a pen keeper, DomesticPen.Trade.cs), on the player's own
/// GameObject (ADR 0003: no singleton; the ownership itself is saved on the world side, with the pen):
///   - by one of its beasts (<see cref="Reach"/>), a tap on E gets him into the saddle (<see cref="PlayerRiding"/>, user
///     decision of 2026-12-16 « monture »); holding E (<see cref="HoldSeconds"/>) « Mener » : it follows him
///     (<see cref="CreatureBrain.FollowLeader"/>), one at a time; held again « Renvoyer à l'enclos » : it walks home to
///     its pen and lives there en pension. Ridden, it is led too: off the saddle, it follows him;
///   - too far behind (<see cref="MaxLeadDistance"/>: a fast travel, a long swim), it goes home by itself;
///   - saved while led, it is led again after the load (DomesticBeastState.ownerLed);
///   - it carries for him in its own baskets (DomesticAnimal.Pack.cs, user decision of 2026-12-16, in place of the
///     former +40 kg to his bag): the inventory (I) by its side shows the « Bête » tab to load and unload them.
/// The hunt and woodcutting E actions come first (HuntInteraction.HasOffer, PlayerLumber.Busy).
/// </summary>
[DisallowMultipleComponent]
public class PlayerBeasts : MonoBehaviour
{
    const float Reach = 3.5f;
    /// <summary>E held this long (s) leads it or sends it home; a shorter press mounts.</summary>
    const float HoldSeconds = 0.6f;
    const float MaxLeadDistance = 150f;
    const float ProbeInterval = 0.25f;

    DomesticAnimal led;
    DomesticAnimal near;
    float nextProbe;
    Transform promptOwner;
    string promptText;
    PlayerVitals vitals;
    PlayerLumber lumber;
    PlayerRiding riding;
    DomesticAnimal pressTarget;
    float pressStart;
    bool pressing;

    /// <summary>The beasts of <paramref name="player"/> (the component is added on first use).</summary>
    public static PlayerBeasts Of(GameObject player)
    {
        if (player == null) return null;
        PlayerBeasts b = player.GetComponent<PlayerBeasts>();
        return b != null ? b : player.AddComponent<PlayerBeasts>();
    }

    /// <summary>
    /// The local player's (single access point until the player registry, ADR 0003: the character carrying the
    /// vitals, as <see cref="PlayerRecipes.Local"/>).
    /// </summary>
    public static PlayerBeasts Local => PlayerRegistry.LocalVitals != null ? Of(PlayerRegistry.LocalVitals.gameObject) : null;

    /// <summary>Makes sure the local player can lead its beasts (a load with owned beasts).</summary>
    public static void EnsureLocal() { _ = Local; }

    /// <summary>Owner id of this character (<see cref="DomesticPen.OwnerIdOf"/>).</summary>
    public string OwnerId => DomesticPen.OwnerIdOf(gameObject);

    /// <summary>The beast that follows him now, or null.</summary>
    public DomesticAnimal Led => IsLeading(led) ? led : null;

    bool IsLeading(DomesticAnimal a) =>
        a != null && a.isActiveAndEnabled && a.Life != null && !a.Life.IsDead && a.Brain != null && a.Brain.Leader == transform;

    /// <summary>Leads <paramref name="beast"/> (his own), sending back the one led before.</summary>
    public void Lead(DomesticAnimal beast)
    {
        if (beast == null || beast.Brain == null || !beast.OwnedBy(OwnerId)) return;
        if (led != null && led != beast) SendHome();
        led = beast;
        beast.Brain.FollowLeader(transform);
    }

    /// <summary>The beast led walks back to its pen.</summary>
    public void SendHome()
    {
        if (led != null && led.Brain != null && led.Brain.Leader == transform) led.Brain.FollowLeader(null);
        led = null;
    }

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
    }

    void OnDisable()
    {
        Prompt(null, null);
    }

    void Update()
    {
        if (led != null && !IsLeading(led)) led = null;   // dead, or taken back (a load)
        if (led != null && (led.transform.position - transform.position).sqrMagnitude > MaxLeadDistance * MaxLeadDistance)
        {
            SendHome();
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Votre bête de bât est restée loin derrière : elle rentre à l'enclos.");
        }

        if (Time.time >= nextProbe)
        {
            nextProbe = Time.time + ProbeInterval;
            Probe();
        }

        if (lumber == null) lumber = GetComponent<PlayerLumber>();
        if (riding == null) riding = PlayerRiding.Of(gameObject);
        // In the saddle: PlayerRiding takes E (get off).
        bool blocked = riding.IsMounted || vitals != null && vitals.IsDead || UnifiedUIManager.HudShouldHide(false) || UIInputUtils.IsTypingInInputField()
                       || TimeSkipDirector.IsBusy || NPCInteractionFocus.Any || PlayerIdentity.HuntOf(this)?.HasOffer == true || lumber != null && lumber.Busy;
        if (blocked || near == null) { Prompt(null, null); pressing = false; return; }

        InteractionAim.Offer(near, null);
        if (!InteractionAim.IsTarget(near) || !InteractionAim.IsFacing(near.transform.position)) { Prompt(null, null); pressing = false; return; }
        bool isLed = near == Led;
        string e = GameInput.Label(GameAction.Interact, "E"), bags = GameInput.Label(GameAction.Inventory, "I");
        Prompt(near.transform, isLed ? $"Monter en selle ({e}) · Renvoyer à l'enclos (maintenir {e}) · Paniers ({bags})"
                                     : $"Monter en selle ({e}) · Mener (maintenir {e}) · Paniers ({bags})");

        // A tap mounts, a hold leads / sends home (the press that got him off the saddle does not count).
        if (GameInput.Down(GameAction.Interact, HuntInteraction.Key) && !riding.TookKeyThisFrame)
        {
            pressing = true;
            pressStart = Time.time;
            pressTarget = near;
        }
        if (!pressing) return;
        if (pressTarget != near) { pressing = false; return; }
        if (GameInput.Held(GameAction.Interact, HuntInteraction.Key))
        {
            if (Time.time - pressStart < HoldSeconds) return;
            pressing = false;
            if (isLed)
            {
                SendHome();
                if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Votre bête de bât rentre à l'enclos.");
            }
            else
            {
                Lead(near);
                if (NotificationManager.Instance != null)
                    NotificationManager.Instance.ShowInfo($"Votre bête de bât vous suit. Ses paniers portent {DomesticAnimal.PackCapacityKg:0} kg : {GameInput.Label(GameAction.Inventory, "I")} près d'elle pour les charger.");
            }
            nextProbe = 0f;
            return;
        }
        // Released before the hold: into the saddle (the beast's request, PlayerRiding).
        pressing = false;
        DomesticAnimal beast = near;
        if (riding.TryRide(beast))
        {
            Prompt(null, null);
            if (led != null && led != beast) SendHome();
            led = beast;   // ridden is led: off the saddle, it follows him
        }
        nextProbe = 0f;
    }

    /// <summary>His nearest beast within reach; a beast saved while led is led again.</summary>
    void Probe()
    {
        near = null;
        string id = OwnerId;
        float best = float.MaxValue;
        foreach (DomesticAnimal a in DomesticPen.OwnedBy(id))
        {
            if (a.TakeResumeOwnerLead() && Led == null) Lead(a);
            Vector3 d = a.transform.position - transform.position;
            d.y = 0f;
            float reach = Reach * Mathf.Max(1f, CreatureRig.BodyScale(a.transform));   // a big beast: from its flank
            if (d.sqrMagnitude <= reach * reach && d.sqrMagnitude < best) { best = d.sqrMagnitude; near = a; }
        }
    }

    void Prompt(Transform owner, string text)
    {
        if (owner == promptOwner && text == promptText) return;
        if (promptOwner != null && promptOwner != owner) InteractionPrompt.HideIfCaller(promptOwner);
        promptOwner = owner;
        promptText = text;
        if (owner != null && text != null) InteractionPrompt.Show(text, owner);
        else if (owner != null) InteractionPrompt.HideIfCaller(owner);
    }
}
