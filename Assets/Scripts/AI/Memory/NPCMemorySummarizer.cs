// Assets/Scripts/AI/Memory/NPCMemorySummarizer.cs
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Folds the exchanges older than the verbatim window (and the notes the NPC
/// already heard) into the NPC's rolling summary, with ONE cheap AI call.
/// On failure nothing is lost: the raw turns stay (bounded) and the next
/// conversation close retries.
/// </summary>
public static class NPCMemorySummarizer
{
    const float Temperature = 0.3f;
    const int MaxOutputTokens = 160;
    const int MinSummaryChars = 20;

    static readonly Regex Brackets = new Regex(@"\[[^\]]*\]");
    static readonly Regex Cjk = new Regex(@"[぀-ヿ㐀-䶿一-鿿가-힯]");
    static readonly Regex Spaces = new Regex(@"\s+");
    static readonly Regex Label = new Regex(@"^(nouveau\s+)?r[ée]sum[ée]\s*:\s*", RegexOptions.IgnoreCase);

    /// <summary>Run with StartCoroutine. <paramref name="done"/> receives true if the summary was updated.</summary>
    public static IEnumerator Summarize(NPCMemoryEntry entry, string npcRole, Action<bool> done)
    {
        if (entry == null || AIService.Provider == null || !AIService.Provider.IsConfigured)
        {
            done?.Invoke(false);
            yield break;
        }

        int foldCount = Mathf.Max(0, entry.turns.Count - NPCMemoryStore.VerbatimTurns);
        var folded = entry.turns.GetRange(0, foldCount);
        var notes = new List<string>(entry.seenNotes);
        if (folded.Count == 0 && notes.Count == 0)
        {
            done?.Invoke(false);
            yield break;
        }

        var request = new AIRequest(BuildMessages(entry, npcRole, folded, notes), Temperature, MaxOutputTokens);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        AIResponse response = null;
        yield return AIService.Provider.Complete(request, r => response = r);
        stopwatch.Stop();

        if (response == null || !response.success)
        {
            Debug.LogWarning($"[AI] Mémoire de {entry.npcName} : résumé échoué ({response?.error ?? "pas de réponse"}), nouvel essai à la prochaine fermeture.");
            done?.Invoke(false);
            yield break;
        }

        string summary = Sanitize(response.text);
        if (summary == null)
        {
            Debug.LogWarning($"[AI] Mémoire de {entry.npcName} : résumé rejeté : « {response.text} »");
            done?.Invoke(false);
            yield break;
        }

        entry.summary = summary;
        // Remove by reference: turns may have been appended (or capped) meanwhile.
        foreach (var m in folded) entry.turns.Remove(m);
        foreach (var n in notes) entry.seenNotes.Remove(n);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[AI] Mémoire de {entry.npcName} résumée en {stopwatch.Elapsed.TotalSeconds:N1} s " +
                      $"({folded.Count} répliques, {notes.Count} notes) : {summary}");
        done?.Invoke(true);
    }

    static List<OpenAIMessage> BuildMessages(NPCMemoryEntry entry, string npcRole,
                                             List<OpenAIMessage> folded, List<string> notes)
    {
        string system =
            "Tu tiens le carnet de mémoire d'un personnage (PNJ) d'un jeu d'aventure. " +
            "Tu écris EXCLUSIVEMENT en français, du point de vue du PNJ, en le vouvoyant " +
            "(« Vous avez rencontré le voyageur... »). 3 phrases maximum, " +
            $"{NPCMemoryStore.MaxSummaryChars} caractères maximum. Conserve l'essentiel du résumé " +
            "précédent et ajoute le nouveau : ce que le voyageur a dit de lui (nom, origine, projets), " +
            "ce qui a été demandé, promis ou accompli, le ton de votre relation. N'invente RIEN. " +
            "Pas de liste, pas de crochets, pas de commentaire : uniquement le résumé.";

        var sb = new StringBuilder();
        sb.Append("PNJ : ").Append(entry.npcName);
        if (!string.IsNullOrEmpty(npcRole)) sb.Append(" (").Append(npcRole).Append(')');
        sb.AppendLine().AppendLine();
        sb.Append("Résumé précédent : ")
          .AppendLine(string.IsNullOrWhiteSpace(entry.summary) ? "(aucun)" : entry.summary);
        if (notes.Count > 0)
        {
            sb.AppendLine().AppendLine("Faits récents :");
            foreach (string n in notes) sb.Append("- ").AppendLine(n);
        }
        if (folded.Count > 0)
        {
            sb.AppendLine().AppendLine("Échanges à intégrer :");
            foreach (var m in folded)
                sb.Append(m.role == "user" ? "Voyageur" : entry.npcName).Append(" : ")
                  .AppendLine(NPCMemoryStore.Truncate(m.content, NPCMemoryStore.MaxTurnChars));
        }
        sb.AppendLine().Append("Nouveau résumé :");

        return new List<OpenAIMessage>
        {
            new OpenAIMessage("system", system),
            new OpenAIMessage("user", sb.ToString())
        };
    }

    /// <summary>Cleans the model output; null if unusable (empty, foreign script, too short).</summary>
    public static string Sanitize(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (Cjk.IsMatch(raw)) return null;
        string s = Brackets.Replace(raw, " ");
        s = Spaces.Replace(s, " ").Trim().Trim('"', '«', '»', ' ');
        s = Label.Replace(s, "");
        if (s.Length < MinSummaryChars) return null;
        if (s.Length > NPCMemoryStore.MaxSummaryChars)
        {
            // Cut at the last sentence end that fits, else hard cut.
            int cut = s.LastIndexOf('.', NPCMemoryStore.MaxSummaryChars - 1);
            s = cut >= MinSummaryChars ? s.Substring(0, cut + 1) : NPCMemoryStore.Truncate(s, NPCMemoryStore.MaxSummaryChars);
        }
        return s;
    }
}
