using System;
using UnityEngine;

/// <summary>
/// Look and name of a player character (lot mp_perso), carried by the player's GameObject (ADR 0003: no
/// singleton). Added at runtime when the player registers (<see cref="PlayerRegistry.Registered"/>): no scene
/// change. The model the scene ships with is read first (default look of older saves).
///
/// - New game (solo, host or client): the local player wears the character of the creator (<see cref="CharacterStore"/>).
/// - Loaded game: <see cref="LoadSaveData"/> (SaveGameManager) puts back the saved look; an older save without
///   one gets the scene's default look and no name (« Voyageur »).
/// - Character side of the save (<see cref="GetSaveData"/>); the network avatar shows it to the others
///   (<see cref="NetCode"/>), the NPCs read it (<see cref="PlayerAppearance"/>).
/// </summary>
[DisallowMultipleComponent]
public class PlayerLook : MonoBehaviour
{
    CharacterAppearance current;
    CharacterAppearance sceneDefault;
    bool restoredFromSave;
    string netCode;

    /// <summary>Look or name changed (network avatar, UI).</summary>
    public event Action Changed;

    /// <summary>Current look (never null; copy before changing it).</summary>
    public CharacterAppearance Current => current;

    /// <summary>Name given to the NPCs and shown: « Voyageur » when none.</summary>
    public string DisplayName => current.DisplayName;

    /// <summary>Name typed in the creator (empty for older saves).</summary>
    public string CharacterName => current.name ?? "";

    /// <summary>Look as a short code for the network (empty when the model is not a GanzSe body).</summary>
    public string NetCode => netCode ?? "";

    // ───────── Access ─────────

    /// <summary>The look of <paramref name="player"/> (the component is added on first use).</summary>
    public static PlayerLook Of(GameObject player)
    {
        if (player == null) return null;
        PlayerLook look = player.GetComponent<PlayerLook>();
        return look != null ? look : player.AddComponent<PlayerLook>();
    }

    /// <summary>The look of this machine's player (null outside the game scene).</summary>
    public static PlayerLook Local
    {
        get
        {
            PlayerControllerCC p = PlayerRegistry.Local;
            return p != null ? Of(p.gameObject) : null;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookRegistry()
    {
        // After PlayerRegistry's own reset (SubsystemRegistration), before the scene's players wake up.
        PlayerRegistry.Registered -= OnPlayerRegistered;
        PlayerRegistry.Registered += OnPlayerRegistered;
    }

    static void OnPlayerRegistered(PlayerControllerCC player)
    {
        if (player != null && Application.isPlaying) Of(player.gameObject);
    }

    // ───────── Life cycle ─────────

    void Awake()
    {
        sceneDefault = CharacterAppearanceApplier.Read(transform);
        current = sceneDefault != null ? sceneDefault.Clone() : new CharacterAppearance();
        netCode = sceneDefault != null ? sceneDefault.ToCode() : "";
    }

    void Start()
    {
        if (restoredFromSave) return;
        PlayerIdentity id = GetComponent<PlayerIdentity>();
        if (id != null && !id.IsLocal) return;
        CharacterAppearance chosen = CharacterStore.Last;
        if (chosen != null) Apply(chosen);
        else PublishName();
    }

    // ───────── Change ─────────

    /// <summary>Dresses the player's model and takes the name. A look the body cannot wear keeps the body, takes the name.</summary>
    public void Apply(CharacterAppearance look)
    {
        if (look == null) return;
        CharacterAppearance next = look.Clone();
        next.name = CharacterAppearance.CleanName(next.name);
        if (next.IsValid && CharacterAppearanceApplier.Apply(transform, next))
        {
            current = next;
            netCode = next.ToCode();
            FirstPersonBody firstPerson = GetComponent<FirstPersonBody>();
            if (firstPerson != null) firstPerson.RefreshParts(); // head parts changed: first-person view hides the new ones
        }
        else
        {
            current = current.Clone();
            current.name = next.name;
        }
        PublishName();
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Player] Personnage « {current.DisplayName} » : {netCode}");
        Changed?.Invoke();
    }

    /// <summary>Solo: the save's character name (the network layer sets it itself in a session).</summary>
    void PublishName()
    {
        PlayerIdentity id = GetComponent<PlayerIdentity>();
        if (id != null && !id.IsLocal) return;
        if (!SaveSession.IsMultiplayer) SaveSession.LocalPlayerName = current.name;
    }

    // ───────── Save (character side) ─────────

    public CharacterAppearance GetSaveData() => current.Clone();

    /// <summary>Older saves (null or empty look): the scene's default look, no name (« Voyageur »).</summary>
    public void LoadSaveData(CharacterAppearance data)
    {
        restoredFromSave = true;
        if (data != null && data.IsValid) { Apply(data); return; }
        CharacterAppearance fallback = sceneDefault != null ? sceneDefault.Clone() : current.Clone();
        fallback.name = data != null ? data.name : "";
        Apply(fallback);
    }
}
