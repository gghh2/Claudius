using System;
using System.Globalization;
using UnityEngine;

/// <summary>
/// Display summary of a save slot (save menu, main-menu load page, loading
/// screen): slot naming and the few facts worth showing, read from the save
/// file without applying it. Presentation only: slot names are the ones the
/// save system already uses (« quicksave », « save_N »).
/// </summary>
public class SaveSlotInfo
{
    public const string QuicksaveName = "quicksave";
    public const int SlotCount = 5;

    static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public string saveName;   // file id: « quicksave », « save_N »
    public string customName; // name given by the player, or null
    public bool exists;
    public DateTime savedAt;
    public string gameTime;   // « Jour 2, 05h27 » or null
    public string place;      // last discovered place, or null
    public int? credits;
    public int activeQuests;
    // Multiplayer game (save metadata); false / empty in solo.
    public bool isMultiplayer;
    public string hostName;
    public int playerCount;
    public System.Collections.Generic.List<string> playerNames;

    public static string SaveNameForSlot(int slot) => slot == 0 ? QuicksaveName : $"save_{slot}";

    public static string DisplayName(string saveName)
    {
        if (saveName == QuicksaveName) return "Sauvegarde rapide";
        if (saveName != null && saveName.StartsWith("save_") && int.TryParse(saveName.Substring(5), out int n))
            return $"Emplacement {n}";
        return TextFormatter.FormatName(saveName);
    }

    /// <summary>The player's name for the save if any, else the slot name.</summary>
    public string Title => string.IsNullOrEmpty(customName) ? DisplayName(saveName) : customName;

    /// <summary>Longest name accepted in the save menu.</summary>
    public const int MaxNameLength = 40;

    /// <summary>Reads the slot (never throws). A missing or unreadable file gives exists = false.</summary>
    public static SaveSlotInfo Read(string saveName)
    {
        var info = new SaveSlotInfo { saveName = saveName };
        SaveGameManager manager = SaveGameManager.Instance;
        if (manager == null || !manager.SaveExists(saveName)) return info;

        info.exists = true;
        info.savedAt = manager.GetSaveDateTime(saveName);
        SaveFile file = manager.ReadSaveFile(saveName);
        SaveData data = SaveFileFormat.ToSaveData(file);
        if (data == null) return info;

        if (file.isMultiplayer)
        {
            info.isMultiplayer = true;
            info.hostName = string.IsNullOrWhiteSpace(file.hostName) ? null : file.hostName.Trim();
            info.playerCount = file.playerCount;
            info.playerNames = file.playerNames;
        }
#if UNITY_EDITOR
        else if (PreviewMultiplayer)
        {
            info.isMultiplayer = true;
            info.hostName = "Aperçu";
            info.playerCount = 3;
        }
#endif

        if (!string.IsNullOrWhiteSpace(data.displayName)) info.customName = data.displayName.Trim();
        if (data.clockData != null) info.gameTime = FormatGameTime(data.clockData.totalMinutes);
        if (data.walletData != null) info.credits = data.walletData.credits;
        if (data.discoveryData != null && data.discoveryData.places != null && data.discoveryData.places.Count > 0)
            info.place = TextFormatter.FormatName(data.discoveryData.places[data.discoveryData.places.Count - 1]);
        if (data.questData != null && data.questData.activeQuests != null)
            foreach (QuestSaveInfo q in data.questData.activeQuests)
                if (q != null && q.status == QuestStatus.InProgress) info.activeQuests++;
        return info;
    }

    /// <summary>« 13/12/2026 à 16:42 » (real date of the save).</summary>
    public string SavedAtText => savedAt == DateTime.MinValue ? null : savedAt.ToString("dd/MM/yyyy 'à' HH:mm", French);

    /// <summary>One line for lists: real date · game time · place (· multiplayer).</summary>
    public string DetailsLine()
    {
        if (!exists) return "Emplacement libre";
        var parts = new System.Collections.Generic.List<string>();
        if (SavedAtText != null) parts.Add(SavedAtText);
        if (gameTime != null) parts.Add(gameTime);
        if (place != null) parts.Add(place);
        if (activeQuests > 0) parts.Add(activeQuests > 1 ? $"{activeQuests} quêtes en cours" : "1 quête en cours");
        if (MultiplayerLine != null) parts.Add(MultiplayerLine);
        return string.Join("   ·   ", parts);
    }

#if UNITY_EDITOR
    /// <summary>Editor preview (Tools/Claudius/Save): every filled solo slot shows a sample multiplayer line.</summary>
    public static bool PreviewMultiplayer
    {
        get => UnityEditor.SessionState.GetBool("Claudius.SavePreviewMultiplayer", false);
        set => UnityEditor.SessionState.SetBool("Claudius.SavePreviewMultiplayer", value);
    }
#endif

    /// <summary>« Multijoueur · 3 joueurs · hôte : Ana » for a multiplayer game; null in solo.</summary>
    public string MultiplayerLine
    {
        get
        {
            if (!exists || !isMultiplayer) return null;
            var parts = new System.Collections.Generic.List<string> { "Multijoueur" };
            if (playerCount > 0) parts.Add(playerCount > 1 ? $"{playerCount} joueurs" : "1 joueur");
            if (!string.IsNullOrEmpty(hostName)) parts.Add("hôte : " + hostName);
            return string.Join(" · ", parts);
        }
    }

    static string FormatGameTime(float totalMinutes)
    {
        int day = 1 + Mathf.FloorToInt(totalMinutes / (24f * 60f));
        int hour = Mathf.FloorToInt(totalMinutes % (24f * 60f) / 60f);
        int minute = Mathf.FloorToInt(totalMinutes % 60f);
        return $"Jour {day}, {hour:00}h{minute:00}";
    }
}
