using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Who talks to which NPC right now, and what has been said in each of these conversations (lot mp_dialogue2), on
/// every machine of a session. The host fills it from its lock « one player per NPC » (<see cref="NetDialogue"/>, its
/// own player included) and from the lines its dialogue pipeline produces (player line, NPC reply, mission proposed);
/// it sends each change to the clients, and the whole board to a client that arrives late.
/// Read by: the name above another player's avatar (<see cref="NetworkAvatar"/>), the NPC's name label
/// (<see cref="NPCNameDisplay"/>) and the read-only « listen » view of a busy NPC (<see cref="NetDialogueListen"/>).
/// No AI call: only what the host already produced is relayed. Solo: always empty, <see cref="Version"/> stays 0.
/// </summary>
public static class NetTalkBoard
{
    /// <summary>Lines kept per conversation (the oldest go first). The « listen » view shows them all (lot mp_dialogue3).</summary>
    public const int MaxLines = 60;
    /// <summary>A line longer than this is cut (one network message per line stays small).</summary>
    public const int MaxLineChars = 1200;

    public enum LineKind : byte { Player = 0, Npc = 1, Mission = 2 }

    public struct Line
    {
        public LineKind Kind;
        public string Text;
    }

    public sealed class Talk
    {
        public string Npc;
        public ulong Client;
        public string Player;
        public readonly List<Line> Lines = new List<Line>();
        /// <summary>Oldest lines dropped past <see cref="MaxLines"/> (this machine's count).</summary>
        public int Dropped;
    }

    static readonly Dictionary<string, Talk> talks = new Dictionary<string, Talk>();

    /// <summary>Bumped at each change (labels refresh when it moves). 0 in solo.</summary>
    public static int Version { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        talks.Clear();
        Version = 0;
    }

    public static IEnumerable<Talk> All => talks.Values;

    public static Talk Get(string npc) => !string.IsNullOrEmpty(npc) && talks.TryGetValue(npc, out Talk t) ? t : null;

    public static Talk OfClient(ulong client)
    {
        foreach (Talk t in talks.Values) if (t.Client == client) return t;
        return null;
    }

    static ulong LocalId => NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

    /// <summary>This machine's player holds that conversation.</summary>
    public static bool IsMine(Talk talk) => talk != null && talk.Client == LocalId;

    public static string Cap(string text)
    {
        text = (text ?? "").Trim();
        return text.Length > MaxLineChars ? text.Substring(0, MaxLineChars) + "…" : text;
    }

    // ───────────────────────── Changes (host directly, clients from the host's messages) ─────────────────────────

    internal static void Begin(string npc, ulong client, string player)
    {
        if (string.IsNullOrEmpty(npc)) return;
        talks[npc] = new Talk { Npc = npc, Client = client, Player = string.IsNullOrEmpty(player) ? "un voyageur" : player };
        Version++;
        NetDialogueListen.OnBoardChanged(npc, false);
    }

    internal static void End(string npc)
    {
        if (string.IsNullOrEmpty(npc) || !talks.Remove(npc)) return;
        Version++;
        NetDialogueListen.OnBoardChanged(npc, true);
        NetDialogueClient.OnTalkEnded(npc);
    }

    internal static void Add(string npc, LineKind kind, string text)
    {
        Talk t = Get(npc);
        if (t == null || string.IsNullOrWhiteSpace(text)) return;
        t.Lines.Add(new Line { Kind = kind, Text = text });
        if (t.Lines.Count > MaxLines)
        {
            t.Dropped += t.Lines.Count - MaxLines;
            t.Lines.RemoveRange(0, t.Lines.Count - MaxLines);
        }
        Version++;
        NetDialogueListen.OnBoardChanged(npc, false);
    }

    internal static void Clear()
    {
        if (talks.Count == 0) return;
        talks.Clear();
        Version++;
    }

    // ───────────────────────── Labels ─────────────────────────

    /// <summary>Small line under another player's name: « en conversation avec Kif » (null: not talking, or solo).</summary>
    public static string AvatarLine(ulong client)
    {
        if (talks.Count == 0) return null;
        Talk t = OfClient(client);
        return t == null ? null : $"en conversation avec {TextFormatter.FormatName(t.Npc)}";
    }

    /// <summary>Line under an NPC's name when another player talks to it (null: free, talking to me, or solo).</summary>
    public static string NpcLine(string npcName)
    {
        if (talks.Count == 0) return null;
        Talk t = Get(npcName);
        return t == null || t.Client == LocalId ? null : $"en conversation avec {t.Player}";
    }
}
