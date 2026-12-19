using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Mémoire commune des PNJ sur le monde : nom de la planète, lieux notables,
/// etc. Le premier PNJ qui parle au joueur invente un nom de planète ; tous
/// les PNJ suivants se servent du même. Persisté via save/load.
/// </summary>
public class WorldLore : MonoBehaviour
{
    public static WorldLore Instance { get; private set; }

    // ───────────────────────── Setting (single source) ─────────────────────────
    // The game's framing, shared by every AI prompt (chat, quest analysis, world
    // population, shops, merchants, journal). Space opera, but for now the colony
    // lives rustically: describe a PRESENT state ("pour l'instant"), never a
    // "jamais", so a later stage of the progression can bring technology back by
    // changing this text only. See .claude-docs/specs/PLAN_retrait_scifi.md.
    // No planet name here: it is given by the first colonist who mentions it
    // (PlanetName, persisted in the save) and is never quite settled.

    /// <summary>Full framing (French, impersonal): put it in system prompts.</summary>
    public const string Setting =
        "Cadre : une colonie de pionniers, rude et réaliste. Les colons sont des humains venus des étoiles : le vaisseau de " +
        "leurs ancêtres gît en épave sur la rive est, et la Terre n'est plus qu'un souvenir lointain. " +
        "Ils vivent sur une planète alien sauvage peuplée de dinosaures et de plantes alien lumineuses. " +
        "Le nom de cette planète n'a jamais été bien fixé : les colons l'appellent par un nom qui " +
        "flotte encore, hésitent parfois, emploient un surnom ou se chamaillent gentiment à son sujet. " +
        "Pour l'instant, la colonie vit de façon rustique : bois, pierre, fer, cuir, outils à main, " +
        "chariots, bêtes de somme, torches et lanternes à huile. Elle n'a pas (encore) de technologie " +
        "ni de matériaux avancés : pas d'écran, pas d'arme à énergie, pas de scanner, pas de vaisseau " +
        "en état de voler. Il n'y a aucune arme à feu dans la colonie : on chasse à l'arc, à la lance et au couteau. Les colons peuvent évoquer le voyage, l'épave et la Terre comme des " +
        "souvenirs ou des récits.";

    /// <summary>One-line framing for short generator prompts.</summary>
    public const string ShortSetting =
        "colonie de pionniers, rude et réaliste : des colons humains venus des étoiles sur une planète sauvage " +
        "(dinosaures, plantes lumineuses), qui vivent pour l'instant de façon rustique, sans " +
        "technologie ni matériaux avancés, sans arme à feu (arc, lance, couteau)";

    /// <summary>Default of AIDialogueManager.gameContext (also written into the scene by the migration menu).</summary>
    public const string DefaultGameContext =
        "Vous êtes un colon d'une planète alien sauvage où des humains venus des étoiles vivent pour " +
        "l'instant de façon rustique, parmi les dinosaures. Le joueur est un voyageur qui parcourt la " +
        "colonie et ses environs. Répondez en français et gardez vos réponses courtes (1-3 phrases maximum).";

    // NB : pas de [SerializeField] sur ces champs — sinon une valeur fixée à
    // un Play précédent pourrait fuiter dans le fichier de scène (et l'éditeur
    // recharger 'Khael Tor' à chaque nouvelle partie). On veut explicitement
    // que les données ne survivent QUE via le save/load.
    string planetName = "";
    public string PlanetName => planetName;
    public bool HasPlanetName => !string.IsNullOrWhiteSpace(planetName);

    List<string> namedLocations = new List<string>();
    public IReadOnlyList<string> NamedLocations => namedLocations;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        // Reset explicite. Au cas où 'Enter Play Mode > Reload Domain' soit
        // désactivé dans Project Settings : les statiques ne se reset pas
        // automatiquement, on force ici.
        planetName = "";
        namedLocations.Clear();
        if (transform.parent != null) transform.SetParent(null);
        DontDestroyOnLoad(gameObject);
    }

    /// <summary>
    /// Réinitialise explicitement (appelé lors d'un 'Nouvelle Partie' depuis
    /// le menu pour repartir d'un monde vierge même si la singleton avait
    /// survécu à une partie précédente).
    /// </summary>
    public void ClearForNewGame()
    {
        planetName = "";
        namedLocations.Clear();
        Debug.Log("[WorldLore] Reset (Nouvelle Partie).");
    }

    /// <summary>Fixe le nom de la planète. No-op si déjà défini.</summary>
    public void SetPlanetName(string name)
    {
        if (HasPlanetName) return;
        if (string.IsNullOrWhiteSpace(name)) return;
        planetName = name.Trim();
        Debug.Log($"[WorldLore] Planète nommée : {planetName}");
    }

    public WorldLoreSaveData GetSaveData() => new WorldLoreSaveData
    {
        planetName = planetName,
        namedLocations = new List<string>(namedLocations)
    };

    public void LoadSaveData(WorldLoreSaveData data)
    {
        if (data == null) return;
        planetName = data.planetName ?? "";
        namedLocations.Clear();
        if (data.namedLocations != null) namedLocations.AddRange(data.namedLocations);
    }
}

[System.Serializable]
public class WorldLoreSaveData
{
    public string planetName;
    public List<string> namedLocations = new List<string>();
}
