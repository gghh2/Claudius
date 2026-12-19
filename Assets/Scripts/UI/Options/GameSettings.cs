using UnityEngine;

/// <summary>
/// Player settings shown in the options screen (pause menu and main menu):
/// one place for keys, defaults, persistence and how each value is applied.
/// Values live in PlayerPrefs; the audio managers and the camera read the same
/// keys on their own start.
/// </summary>
public static class GameSettings
{
    // Audio: keys shared with MusicManager / SoundEffectsManager / AmbienceSoundscape.
    public const string MusicVolumeKey = "MusicVolume";
    public const string SfxVolumeKey = "SFXVolume";
    public const float DefaultMusicVolume = 0.7f;
    public const float DefaultSfxVolume = 1f;

    // ---- Audio

    public static float MusicVolume
    {
        get => PlayerPrefs.GetFloat(MusicVolumeKey, DefaultMusicVolume);
        set
        {
            value = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(MusicVolumeKey, value);
            PlayerPrefs.Save();
            ApplyMusicVolume(value);
        }
    }

    public static float SfxVolume
    {
        get => PlayerPrefs.GetFloat(SfxVolumeKey, DefaultSfxVolume);
        set
        {
            value = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(SfxVolumeKey, value);
            PlayerPrefs.Save();
            ApplySfxVolume(value);
        }
    }

    /// <summary>Pushes the saved volumes to the audio managers of the current scene.</summary>
    public static void ApplySavedVolumes()
    {
        ApplyMusicVolume(MusicVolume);
        ApplySfxVolume(SfxVolume);
    }

    static void ApplyMusicVolume(float volume)
    {
        MusicManager music = Object.FindFirstObjectByType<MusicManager>();
        if (music != null) music.SetMasterVolume(volume);
    }

    static void ApplySfxVolume(float volume)
    {
        SoundEffectsManager sfx = Object.FindFirstObjectByType<SoundEffectsManager>();
        if (sfx != null) sfx.SetMasterVolume(volume);
        FootstepSystem footsteps = Object.FindFirstObjectByType<FootstepSystem>();
        if (footsteps != null) footsteps.SetFootstepVolume(volume * 0.7f);
    }

    // ---- Display

    /// <summary>
    /// First-person camera field of view, in degrees (third person is fixed). Owned by the camera
    /// (<see cref="CameraFollow"/> bounds, persists and applies it, any scene).
    /// </summary>
    public static float FieldOfView
    {
        get => CameraFollow.BaseFov;
        set => CameraFollow.SetBaseFov(value);
    }

    public static float MinFieldOfView => CameraFollow.MinFov;
    public static float MaxFieldOfView => CameraFollow.MaxFov;
    public const float DefaultFieldOfView = 80f;

    /// <summary>12-hour clock display (persisted by <see cref="GameClock"/>).</summary>
    public static bool Use12HourClock
    {
        get => GameClock.Use12HourFormat;
        set => GameClock.CurrentFormat = value ? GameClock.TimeFormat.Hours12 : GameClock.TimeFormat.Hours24;
    }

    public const string ShowCompassKey = "Hud.ShowCompass";

    /// <summary>Compass bar at the top of the screen (<see cref="CompassBar"/>), on by default.</summary>
    public static bool ShowCompass
    {
        get => PlayerPrefs.GetInt(ShowCompassKey, 1) == 1;
        set { PlayerPrefs.SetInt(ShowCompassKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    public const string ShowCenterDotKey = "Hud.ShowCenterDot";

    /// <summary>Small white dot at the screen centre (<see cref="CenterDotHUD"/>), on by default. Machine setting.</summary>
    public static bool ShowCenterDot
    {
        get => PlayerPrefs.GetInt(ShowCenterDotKey, 1) == 1;
        set { PlayerPrefs.SetInt(ShowCenterDotKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    // ---- NPC chatter

    /// <summary>
    /// How NPCs talking to each other near the player get their lines (speech bubbles):
    /// Auto = AI with the local model, templates with the paid cloud model.
    /// Resolved by <see cref="NPCChatterSettings.UseAI"/>.
    /// </summary>
    public static NPCChatterMode NpcChatter
    {
        get => (NPCChatterMode)PlayerPrefs.GetInt(NPCChatterSettings.ModeKey, (int)NPCChatterMode.Auto);
        set { PlayerPrefs.SetInt(NPCChatterSettings.ModeKey, (int)value); PlayerPrefs.Save(); }
    }

    // ---- Debug

    public const string DebugFaunaKey = "Debug.ShowFauna";
    public const string DebugFloraKey = "Debug.ShowFlora";

    /// <summary>
    /// Debug: every animal on the maps whatever the distance (and through the fog),
    /// plus a world label (species, state, distance) on the nearby ones.
    /// </summary>
    public static bool DebugShowFauna
    {
        get => PlayerPrefs.GetInt(DebugFaunaKey, 0) == 1;
        set { PlayerPrefs.SetInt(DebugFaunaKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    /// <summary>Debug: labels with the prototype name on the nearby terrain trees / plants.</summary>
    public static bool DebugShowFlora
    {
        get => PlayerPrefs.GetInt(DebugFloraKey, 0) == 1;
        set { PlayerPrefs.SetInt(DebugFloraKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    /// <summary>
    /// Survival difficulty (Détente / Normal / Rude). Stored by <see cref="SurvivalSettings"/>
    /// (same PlayerPrefs key as the console command « difficulty »): one source, no copy.
    /// </summary>
    public static SurvivalDifficulty Difficulty
    {
        get => SurvivalSettings.Difficulty;
        set => SurvivalSettings.Difficulty = value;
    }

    /// <summary>Audio, display and difficulty back to their defaults (the clock format is a preference, kept).</summary>
    public static void ResetToDefaults()
    {
        Difficulty = SurvivalDifficulty.Normal;
        MusicVolume = DefaultMusicVolume;
        SfxVolume = DefaultSfxVolume;
        FieldOfView = DefaultFieldOfView;
    }
}
