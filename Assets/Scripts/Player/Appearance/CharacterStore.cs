using System;
using System.IO;
using UnityEngine;

/// <summary>
/// The last character made in the creator on this machine (lot mp_perso): file
/// persistentDataPath/character.json, kept between launches. It is what a new game (solo, host or client)
/// starts with; a loaded game takes the character of its save instead (<see cref="PlayerLook"/>).
/// Machine state, not player state: the player's own look lives on its GameObject (<see cref="PlayerLook"/>).
/// </summary>
public static class CharacterStore
{
    const string FileName = "character.json";

    static CharacterAppearance last;
    static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        last = null;
        loaded = false;
    }

    static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

    /// <summary>Last confirmed character (a copy), or null if the creator was never used here.</summary>
    public static CharacterAppearance Last
    {
        get
        {
            if (!loaded) Load();
            return last != null ? last.Clone() : null;
        }
    }

    /// <summary>A named, valid character exists on this machine.</summary>
    public static bool HasCharacter
    {
        get
        {
            if (!loaded) Load();
            return last != null && last.IsValid && !string.IsNullOrWhiteSpace(last.name);
        }
    }

    /// <summary>Remembers the character confirmed in the creator; its name becomes the network name.</summary>
    public static void Save(CharacterAppearance look)
    {
        if (look == null) return;
        last = look.Clone();
        last.name = CharacterAppearance.CleanName(last.name);
        loaded = true;
        if (!string.IsNullOrEmpty(last.name)) NetSession.SetLocalName(last.name);
        Write();
    }

    /// <summary>The name changed elsewhere (multiplayer screen): the stored character follows.</summary>
    public static void Rename(string name)
    {
        if (!loaded) Load();
        name = CharacterAppearance.CleanName(name);
        if (last == null || string.IsNullOrEmpty(name) || last.name == name) return;
        last.name = name;
        Write();
    }

    static void Load()
    {
        loaded = true;
        last = null;
        try
        {
            if (!File.Exists(FilePath)) return;
            var look = JsonUtility.FromJson<CharacterAppearance>(File.ReadAllText(FilePath));
            if (look != null && look.IsValid) last = look;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Player] Personnage enregistré illisible ({FilePath}) : {e.Message}");
        }
    }

    static void Write()
    {
        try { File.WriteAllText(FilePath, JsonUtility.ToJson(last, true)); }
        catch (Exception e) { Debug.LogWarning($"[Player] Personnage non enregistré ({FilePath}) : {e.Message}"); }
    }
}
