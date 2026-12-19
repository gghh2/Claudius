using UnityEngine;

/// <summary>
/// Drinking (SPEC_survie §1.3), on the player (added by PlayerControllerCC):
///   - at the water's edge (feet in the water, or water within <see cref="ShoreReach"/>):
///     « Boire (E) ». Holding E drinks a sip of +25 every 1.5 s until full; once full, if the
///     flask is not, the same hold fills it (« Remplir la gourde (E) »);
///   - anywhere: X drinks a sip from the flask (equipment « gourde », 3 sips of +25).
/// Never steals E from an NPC in range (dialogue first).
/// The water must be looked at (BUG-20261214-140845): first person, the surface under the
/// reticle within reach (<see cref="InteractionAim.TryAimWater"/>); third person, the nearby
/// water in front of the view (<see cref="InteractionAim.IsFacing"/>). In the water, always.
/// Fishing (SPEC_peche) shares E at the water: drinking comes first while the player is thirsty or the
/// flask can be filled (<see cref="PlayerFishingAction.YieldsToDrinking"/>), else the fishing offer wins.
/// </summary>
public class WaterDrinkInteraction : MonoBehaviour
{
    public const KeyCode DrinkKey = KeyCode.E;
    public const KeyCode FlaskKey = KeyCode.X;
    const float ShoreReach = 1.5f;
    const float SipSeconds = 1.5f;
    const float SipAmount = 25f;
    const float ProbeInterval = 0.25f;
    const float MinDepth = 0.08f;

    PlayerVitals vitals;
    PlayerSwimming swimming;
    bool nearWater;
    float nextProbe;
    float sipTimer;
    string shownPrompt;

    /// <summary>Drinking or filling the flask is offered at the water (E): the rain catch (PlayerRainCatch) gives way.</summary>
    public bool Offering => shownPrompt != null;

    void Awake()
    {
        vitals = GetComponent<PlayerVitals>();
        swimming = GetComponent<PlayerSwimming>();
    }

    void OnDisable() { SetPrompt(null); }

    void Update()
    {
        if (vitals == null) vitals = PlayerIdentity.VitalsOf(this);
        bool blocked = vitals == null || vitals.IsDead || UnifiedUIManager.HudShouldHide(keepDuringDialogue: false)
                       || UIInputUtils.IsTypingInInputField() || TimeSkipDirector.IsBusy;
        if (blocked) { SetPrompt(null); sipTimer = 0f; return; }

        if (GameInput.Down(GameAction.Flask, FlaskKey)) SipFlask();

        // First person: every frame, the reticle moves fast. Third person: probed a few times a second.
        if (InteractionAim.FirstPerson) nearWater = InWater() || AimedWater();
        else if (Time.time >= nextProbe)
        {
            nextProbe = Time.time + ProbeInterval;
            nearWater = ProbeWater();
        }
        // E goes to an NPC in range, or to the treasure dig there (BUG-20261214-094503).
        // First person: something under the reticle (an object, a note) takes E before the water.
        if (!nearWater || NPCInteractionFocus.Any || QuestObject.PlayerAtDigSite || InteractionAim.HasTarget) { SetPrompt(null); sipTimer = 0f; return; }
        // A fishing offer or a cast running takes E (it is only offered when drinking has nothing urgent to do).
        if (PlayerFishingAction.Offered || PlayerFishingAction.Active) { SetPrompt(null); sipTimer = 0f; return; }

        bool thirsty = vitals.Needs.hydration < 99f;
        bool canFill = vitals.HasFlask && vitals.FlaskCharges < PlayerVitals.FlaskMaxCharges;
        string e = GameInput.Label(GameAction.Interact, "E");
        string prompt = thirsty ? $"Boire ({e})" : canFill ? $"Remplir la gourde ({e})" : null;
        // A rod in the bag and fishable water: the reminder on a second line, never hidden (BUG-20261215-224131).
        if (prompt != null && PlayerFishingAction.RodReminder) prompt += "\n<size=80%>" + PlayerFishingAction.RodReminderLine + "</size>";
        SetPrompt(prompt);
        if (!thirsty && !canFill) { sipTimer = 0f; return; }

        if (GameInput.Held(GameAction.Interact, DrinkKey))
        {
            // First sip at once, then one every SipSeconds while held.
            if (GameInput.Down(GameAction.Interact, DrinkKey)) sipTimer = SipSeconds;
            sipTimer += Time.deltaTime;
            if (sipTimer >= SipSeconds)
            {
                sipTimer = 0f;
                if (thirsty) { vitals.Drink(SipAmount); PlayerVitals.NotifyConsumed(PlayerVitals.WaterSipId); }
                else
                {
                    vitals.RefillFlask();
                    if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Gourde remplie.");
                }
            }
        }
        else sipTimer = 0f;
    }

    void SipFlask()
    {
        if (!vitals.HasFlask) return;
        if (vitals.SipFlask())
        {
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowInfo("Gorgée de la gourde (" + vitals.FlaskCharges + "/" + PlayerVitals.FlaskMaxCharges + ").");
        }
        else if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning("La gourde est vide.");
    }

    bool InWater() => WaterLevel.IsAvailable && swimming != null && swimming.IsInWater;

    LayerMask GroundLayers => swimming != null ? swimming.groundLayers : (LayerMask)Physics.DefaultRaycastLayers;

    bool AimedWater()
    {
        Vector3 point;
        return InteractionAim.TryAimWater(GroundLayers, transform, MinDepth, out point);
    }

    /// <summary>Third person: feet in the water, or water at arm's reach in front of the view.</summary>
    bool ProbeWater()
    {
        if (!WaterLevel.IsAvailable) return false;
        if (InWater()) return true;
        Vector3 p = transform.position;
        LayerMask ground = GroundLayers;
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI * 0.25f;
            Vector3 q = p + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * ShoreReach;
            if (!InteractionAim.IsFacing(q)) continue;
            if (WaterLevel.DepthAt(q, ground, transform) > MinDepth) return true;
        }
        return false;
    }

    void SetPrompt(string text)
    {
        if (text == shownPrompt) return;
        shownPrompt = text;
        if (text == null) InteractionPrompt.HideIfCaller(transform);
        else InteractionPrompt.Show(text, transform); // default offset: a custom one would stick for later callers
    }
}
