using UnityEngine;

/// <summary>
/// The traveller sleeps on a berth of a passers' tent he looks at (BUG-20261217-224553: « no prompt to sleep on the
/// beds of the tent »). Every berth within <see cref="Reach"/> is offered to the reticle (<see cref="InteractionAim"/>,
/// aimed at its mattress: <see cref="PassersTentBerth"/>); on the aimed one, « [E] Dormir (gratuit | N cr la nuit) »,
/// or why it is not given (<see cref="PassersTent.CanOffer(GameObject, int, out int, out string)"/>: taken, no credits).
/// E opens the « Passer le temps » panel on « Dormir » for that berth (<see cref="TimeSkipPanel.OpenToSleep"/>): the
/// berth is taken and paid when the sleep starts, through the tent's one request (<see cref="PassersTent.RequestBerth(GameObject, int, out int, out int, out string)"/>).
/// The player stays where he stands (no lying pose for the player yet).
/// On the player's GameObject (added by <see cref="PlayerFireSeat"/>), rules « prêt pour le multi ».
/// </summary>
public class PlayerTentBerth : MonoBehaviour
{
    /// <summary>Flat distance player - berth point (centre of the mattress) to offer it (m).</summary>
    const float Reach = 2.8f;
    const float PromptHeight = 0.7f;

    PlayerControllerCC player;
    CharacterController cc;
    PassersTentBerth shown;
    string shownText;

    void Awake()
    {
        player = GetComponent<PlayerControllerCC>();
        cc = GetComponent<CharacterController>();
    }

    void OnDisable() => HidePrompt();

    void Update()
    {
        PassersTentBerth aimed = CanOffer() ? AimedBerth() : null;
        string text = null;
        bool usable = false;
        if (aimed != null) text = PromptFor(aimed, false, out usable);

        // Third person: the prompt over the berth (first person: the line under the reticle, given with the offer).
        string worldText = aimed != null && !InteractionAim.FirstPerson ? text : null;
        if (aimed != shown || worldText != shownText)
        {
            HidePrompt();
            shown = worldText != null ? aimed : null;
            shownText = worldText;
            if (shown != null) InteractionPrompt.Show(shownText, shown.transform, new Vector3(0f, PromptHeight, 0f));
        }

        if (aimed != null && usable && GameInput.Down(GameAction.Interact, KeyCode.E) && !UIInputUtils.IsTypingInInputField())
        {
            TimeSkipPanel panel = TimeSkipDirector.Instance != null ? TimeSkipDirector.Instance.Panel : null;
            if (panel != null)
            {
                HidePrompt();
                panel.OpenToSleep(aimed.Tent, aimed.Index);
            }
        }
    }

    bool CanOffer()
    {
        if (player == null || PlayerIdentity.FireSeatOf(this)?.IsSeated == true) return false;
        if (GamePause.IsPaused || TimeSkipDirector.IsBusy) return false;
        UnifiedUIManager ui = UnifiedUIManager.Instance;
        if (ui != null && ui.IsShowingPanel) return false;
        if (DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOpen()) return false;
        if (cc != null && !cc.isGrounded) return false;
        if (player.IsSwimming() || PlayerIdentity.StealthOf(this)?.IsActive == true) return false;
        if (PlayerIdentity.VitalsOf(this) != null && PlayerIdentity.VitalsOf(this).IsDead) return false;
        return true;
    }

    /// <summary>
    /// Offers the berths in reach to the reticle and returns the aimed one (or null). When the aim ray crosses a
    /// mattress itself, only that one is offered (two berths of a turned tent overlap as axis-aligned boxes).
    /// </summary>
    PassersTentBerth AimedBerth()
    {
        Camera cam = Camera.main;
        Ray aim = cam != null ? InteractionAim.AimRay(cam) : default(Ray);
        PassersTentBerth hit = null;
        float hitDist = float.MaxValue;
        int inReach = 0;
        foreach (PassersTent tent in PassersTent.All)
        {
            if (tent == null || tent.Capacity == 0) continue;
            if (WorldRouteGraph.FlatDistance(transform.position, tent.transform.position) > PassersTent.UseRadius + Reach) continue;
            for (int i = 0; i < tent.Capacity; i++)
            {
                PassersTentBerth b = BerthOf(tent, i);
                if (b == null || !InReach(b)) continue;
                inReach++;
                if (cam != null && b.RayHits(aim, out float d) && d < hitDist) { hitDist = d; hit = b; }
            }
        }
        if (inReach == 0) return null;

        if (hit != null) Offer(hit);
        else
            foreach (PassersTent tent in PassersTent.All)
            {
                if (tent == null || tent.Capacity == 0) continue;
                for (int i = 0; i < tent.Capacity; i++)
                {
                    PassersTentBerth b = BerthOf(tent, i);
                    if (b != null && InReach(b)) Offer(b);
                }
            }
        return InteractionAim.Target as PassersTentBerth;
    }

    bool InReach(PassersTentBerth b)
    {
        if (WorldRouteGraph.FlatDistance(transform.position, b.transform.position) > Reach) return false;
        return Mathf.Abs(b.transform.position.y - transform.position.y) <= 2f;   // another storey
    }

    void Offer(PassersTentBerth b)
    {
        string line = InteractionAim.FirstPerson ? PromptFor(b, true, out _) : null;
        InteractionAim.Offer(b, line);
    }

    static PassersTentBerth BerthOf(PassersTent tent, int i)
    {
        Transform t = tent.BerthTransform(i);
        return t != null ? t.GetComponent<PassersTentBerth>() : null;
    }

    /// <summary>
    /// « [E] Dormir (gratuit) », « [E] Dormir (3 cr la nuit) », « [E] Dormir (votre couchage) »; refused:
    /// « Couchage : ce couchage est pris ». <paramref name="reticleLine"/>: the first-person form, « Dormir · gratuit (E) ».
    /// </summary>
    string PromptFor(PassersTentBerth b, bool reticleLine, out bool usable)
    {
        PassersTent tent = b.Tent;
        usable = false;
        if (tent == null) return null;
        if (!tent.CanOffer(gameObject, b.Index, out int fee, out string refusal))
            return "Couchage : " + (refusal ?? "pas de place");
        usable = true;
        string what;
        if (tent.Holds(gameObject, out int held)) what = held == b.Index ? "votre couchage" : "déjà payé";
        else what = fee > 0 ? fee + " cr la nuit" : "gratuit";
        return reticleLine ? "Dormir · " + what + " (" + GameInput.Label(GameAction.Interact, "E") + ")"
                           : GameInput.Bracket(GameAction.Interact) + " Dormir (" + what + ")";
    }

    void HidePrompt()
    {
        if (shown != null) InteractionPrompt.HideIfCaller(shown.transform);
        shown = null;
        shownText = null;
    }
}
