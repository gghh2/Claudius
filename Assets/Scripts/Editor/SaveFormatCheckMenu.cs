using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Checks of the save format 2 (world + characters, SaveFileFormat). READ ONLY on the player's saves:
/// every file of persistentDataPath/saves is parsed (format 1 migrated in memory), rewritten in memory
/// as the game would, parsed again and compared with the original. Nothing is written in saves/.
/// </summary>
static class SaveFormatCheckMenu
{
    const string MenuRoot = "Tools/Claudius/Save/";

    [MenuItem(MenuRoot + "Vérifier le format des sauvegardes (lecture seule)")]
    static void CheckAll()
    {
        var report = new StringBuilder("[SaveFormat] Vérification du format des sauvegardes\n");
        List<string> unmapped = SaveFileFormat.UnmappedFields();
        report.AppendLine(unmapped.Count == 0
            ? "  Champs de SaveData : tous rangés (monde / personnage / métadonnées)."
            : "  ERREUR : champs de SaveData rangés nulle part (perdus à la sauvegarde) : " + string.Join(", ", unmapped));

        string dir = Path.Combine(Application.persistentDataPath, "saves");
        int ok = 0, failed = unmapped.Count > 0 ? 1 : 0;
        if (Directory.Exists(dir))
        {
            foreach (string path in Directory.GetFiles(dir, "*.json"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                string error = CheckFile(File.ReadAllText(path), out string summary);
                report.AppendLine($"  {name} : {(error == null ? "OK" : "ÉCART")}  {summary}{(error == null ? "" : "\n      " + error)}");
                if (error == null) ok++; else failed++;
            }
        }
        else report.AppendLine("  Aucun dossier de sauvegardes : " + dir);

        string multi = CheckSyntheticMultiplayer();
        report.AppendLine("  Partie multijoueur fictive (en mémoire) : " + (multi ?? "OK"));
        if (multi != null) failed++;

        report.AppendLine($"  Bilan : {ok} fichier(s) OK, {failed} écart(s).");
        if (failed == 0) Debug.Log(report.ToString()); else Debug.LogError(report.ToString());
    }

    /// <summary>Null if the file survives parse → rewrite → parse unchanged; else the first difference.</summary>
    static string CheckFile(string json, out string summary)
    {
        summary = "";
        SaveFile file = SaveFileFormat.Parse(json);
        if (file == null) return "illisible";
        CharacterSaveData seat = SaveFileFormat.PickCharacter(file, SaveSession.SoloPlayerId);
        summary = $"(format {file.loadedFromVersion}, {file.characters.Count} personnage(s){(file.isMultiplayer ? ", multijoueur" : "")}, {json.Length / 1024} Ko)";

        SaveData view = SaveFileFormat.ToSaveData(file, SaveSession.SoloPlayerId);
        string reference = file.loadedFromVersion == 1
            ? JsonUtility.ToJson(JsonUtility.FromJson<SaveData>(json))   // what the old code applied
            : JsonUtility.ToJson(view);
        string viewJson = JsonUtility.ToJson(view);
        if (viewJson != reference) return "vue migrée ≠ fichier : " + FirstDifference(reference, viewJson);

        // Rewrite as SaveGame would (same seat, every other character kept), then read back.
        SaveFile rewritten = SaveFileFormat.Build(view, seat != null ? seat.playerId : SaveSession.SoloPlayerId,
            seat?.playerName, file.isMultiplayer, file.hostName, file.hostPlayerId, null, file);
        SaveFile reread = SaveFileFormat.Parse(SaveFileFormat.ToJson(rewritten));
        if (reread == null || reread.loadedFromVersion != SaveFileFormat.CurrentVersion) return "réécriture illisible";
        if (reread.characters.Count != file.characters.Count) return $"personnages : {file.characters.Count} → {reread.characters.Count}";
        string after = JsonUtility.ToJson(SaveFileFormat.ToSaveData(reread, SaveSession.SoloPlayerId));
        if (after != reference) return "après réécriture : " + FirstDifference(reference, after);
        return null;
    }

    /// <summary>Three characters, host « Hôte test »: metadata, seats and per-player views.</summary>
    static string CheckSyntheticMultiplayer()
    {
        var solo = new SaveData { saveTime = "2026-12-18 12:00:00", walletData = new WalletSaveData { credits = 10 } };
        var p2 = new CharacterSaveData { playerId = "p2", playerName = "Bea", walletData = new WalletSaveData { credits = 20 } };
        var p3 = new CharacterSaveData { playerId = "p3", playerName = "Caro", walletData = new WalletSaveData { credits = 30 } };
        SaveFile file = SaveFileFormat.Build(solo, "host", "Ana", true, "Ana", "host", new[] { p2, p3 });
        SaveFile back = SaveFileFormat.Parse(SaveFileFormat.ToJson(file));
        if (back == null || !back.isMultiplayer || back.playerCount != 3 || back.hostName != "Ana") return "métadonnées";
        if (string.Join(",", back.playerNames) != "Ana,Bea,Caro") return "noms : " + string.Join(",", back.playerNames);
        if (SaveFileFormat.ToSaveData(back, "p2").walletData.credits != 20) return "vue du joueur p2";
        if (SaveFileFormat.ToSaveData(back, "local").walletData.credits != 10) return "le solo devrait prendre la place de l'hôte";
        return null;
    }

    static string FirstDifference(string a, string b)
    {
        int i = 0, n = Mathf.Min(a.Length, b.Length);
        while (i < n && a[i] == b[i]) i++;
        int from = Mathf.Max(0, i - 80);
        return $"position {i} : « …{a.Substring(from, Mathf.Min(160, a.Length - from))} » / « …{b.Substring(from, Mathf.Min(160, b.Length - from))} »";
    }

    // ── Preview of the multiplayer line in the save / load lists (nothing written) ──

    [MenuItem(MenuRoot + "Aperçu multijoueur dans la liste des sauvegardes")]
    static void TogglePreview() => SaveSlotInfo.PreviewMultiplayer = !SaveSlotInfo.PreviewMultiplayer;

    [MenuItem(MenuRoot + "Aperçu multijoueur dans la liste des sauvegardes", true)]
    static bool TogglePreviewCheck()
    {
        Menu.SetChecked(MenuRoot + "Aperçu multijoueur dans la liste des sauvegardes", SaveSlotInfo.PreviewMultiplayer);
        return true;
    }
}
