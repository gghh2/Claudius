using System.Text;

/// <summary>
/// « Listen » view of a busy NPC (lot mp_dialogue2): a player who presses E on an NPC another player is talking to
/// sees, in the dialogue panel, that conversation as it goes (lines of the speaking player with its name, the NPC's
/// replies, missions proposed to that player as plain text), read only, input disabled, updated at each new line
/// (<see cref="NetTalkBoard"/>). When the conversation ends, the existing retry (<see cref="NetDialogueClient"/>,
/// <see cref="NetDialogue"/> for the host's player) gives the NPC to this player at once and its own welcome replaces
/// this view. Host's player and clients alike. Solo: never shown (the board is empty).
/// </summary>
public static class NetDialogueListen
{
    // Every line the board keeps is shown; the panel scrolls down by itself at each new one, unless the player
    // scrolled up (DialogueUI, F7 BUG-20261218-205230, lot mp_dialogue3). The 8-line cap is gone.

    static string npc;     // NPC listened to, null when not listening

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { npc = null; savedPlaceholder = null; }

    public static bool Active => npc != null;

    static DialogueUI UI => DialogueUI.Instance;
    static bool PanelOpen => UI != null && UI.IsDialogueOngoing();   // covered (history, F7) is not closed (lot mp_dialogue3)

    /// <summary>Shows the ongoing conversation of <paramref name="npcName"/>; false when the board does not know it.</summary>
    internal static bool Show(string npcName)
    {
        NetTalkBoard.Talk talk = NetTalkBoard.Get(npcName);
        if (talk == null || !PanelOpen) return false;
        npc = npcName;
        Render(talk);
        LockInput(true);
        return true;
    }

    /// <summary>Our own conversation starts (or the panel closed): back to the normal panel.</summary>
    internal static void Stop(bool enableInput)
    {
        if (npc == null) return;
        npc = null;
        LockInput(false);
        if (enableInput && PanelOpen) UI.ShowLoadingState(false);
    }

    internal static void Tick()
    {
        if (npc == null) return;
        if (!PanelOpen) { npc = null; LockInput(false); return; }
        LockInput(true);   // re-asserted each frame: a panel refresh (welcome, loading state) re-enables them
    }

    // ───────────── Input row while listening: greyed, not clickable, placeholder « Vous écoutez… » (F7 203800) ─────────────

    const float LockedAlpha = 0.35f;
    const string ListeningPlaceholder = "Vous écoutez… vous pourrez parler quand ils auront fini.";
    static string savedPlaceholder;

    static void LockInput(bool locked)
    {
        DialogueUI ui = UI;
        if (ui == null) return;
        if (ui.playerInputField != null)
        {
            if (locked && ui.playerInputField.isFocused) ui.playerInputField.DeactivateInputField();
            if (locked && ui.playerInputField.text.Length > 0) ui.playerInputField.text = "";
            ui.playerInputField.interactable = !locked;
            SetAlpha(ui.playerInputField.gameObject, locked ? LockedAlpha : 1f);
            if (ui.playerInputField.placeholder is TMPro.TMP_Text ph)
            {
                if (locked && ph.text != ListeningPlaceholder) { savedPlaceholder ??= ph.text; ph.text = ListeningPlaceholder; }
                else if (!locked && savedPlaceholder != null) { ph.text = savedPlaceholder; savedPlaceholder = null; }
            }
        }
        if (ui.sendButton != null)
        {
            ui.sendButton.interactable = !locked;
            SetAlpha(ui.sendButton.gameObject, locked ? LockedAlpha : 1f);
        }
    }

    static void SetAlpha(UnityEngine.GameObject go, float alpha)
    {
        var group = go.GetComponent<UnityEngine.CanvasGroup>();
        if (group == null) { if (alpha >= 1f) return; group = go.AddComponent<UnityEngine.CanvasGroup>(); }
        if (!UnityEngine.Mathf.Approximately(group.alpha, alpha)) group.alpha = alpha;
    }

    internal static void OnBoardChanged(string npcName, bool talkEnded)
    {
        if (npc == null || npc != npcName) return;
        if (!PanelOpen) { npc = null; LockInput(false); return; }
        if (talkEnded)
        {
            string who = TextFormatter.FormatName(npcName);
            Display($"<i><color=#{Muted}>La conversation est finie. {who} se tourne vers vous…</color></i>");
            return;
        }
        NetTalkBoard.Talk talk = NetTalkBoard.Get(npcName);
        if (talk == null) return;
        if (NetTalkBoard.IsMine(talk))
        {
            // The NPC is ours now (the retry took it): our own welcome is on its way, not « X parle avec <me> ».
            string who = TextFormatter.FormatName(npcName);
            Display($"<i><color=#{Muted}>{who} se tourne vers vous…</color></i>");
            return;
        }
        Render(talk);
    }

    static string Muted => UIThemeApplier.Hex(UITheme.Current.textMuted);

    static void Render(NetTalkBoard.Talk talk)
    {
        string who = TextFormatter.FormatName(talk.Npc);
        string muted = Muted;
        var sb = new StringBuilder();
        sb.Append($"<i><color=#{muted}>{who} parle avec {talk.Player} — vous écoutez. Vous pourrez parler quand ils auront fini.</color></i>");
        int dropped = talk.Dropped;   // only past NetTalkBoard.MaxLines
        if (dropped > 0) sb.Append($"\n<size=85%><color=#{muted}>… {dropped} réplique{(dropped > 1 ? "s" : "")} plus tôt</color></size>");
        if (talk.Lines.Count == 0) sb.Append($"\n\n<color=#{muted}>…</color>");
        string quest = UIThemeApplier.Hex(UITheme.Current.accentQuest);
        for (int i = 0; i < talk.Lines.Count; i++)
        {
            NetTalkBoard.Line line = talk.Lines[i];
            sb.Append("\n\n");
            switch (line.Kind)
            {
                case NetTalkBoard.LineKind.Player:
                    sb.Append($"<color=#{muted}><b>{talk.Player} :</b></color> {line.Text}");
                    break;
                case NetTalkBoard.LineKind.Npc:
                    // « Name: » coloured by the panel like the NPC's own replies.
                    sb.Append($"{talk.Npc}: {StripName(line.Text, talk.Npc)}");
                    break;
                default:
                    sb.Append($"<color=#{quest}>Mission proposée à {talk.Player} : {line.Text}</color>");
                    break;
            }
        }
        Display(sb.ToString());
    }

    static string StripName(string text, string npcName)
    {
        string t = (text ?? "").TrimStart();
        foreach (string prefix in new[] { npcName + ":", TextFormatter.FormatName(npcName) + ":" })
            if (t.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)) return t.Substring(prefix.Length).TrimStart();
        return t;
    }

    static void Display(string text)
    {
        DialogueUI ui = UI;
        if (ui == null) return;
        if (ui.loadingIndicator != null) ui.loadingIndicator.SetActive(false);
        ui.ShowText(text);
        LockInput(true);
    }
}
