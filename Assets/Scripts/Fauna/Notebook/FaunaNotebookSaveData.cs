using System;
using System.Collections.Generic;

/// <summary>One species page of the fauna notebook (data only, saved as JSON).</summary>
[Serializable]
public class FaunaNotebookEntry
{
    /// <summary>Species id (<see cref="FaunaSpeciesRegistry.Id"/>, « velociraptor »).</summary>
    public string species;
    public int sightings;
    /// <summary>Game time (<see cref="GameClock.TotalMinutes"/>) of the first / last sighting.</summary>
    public float firstSeenMinutes;
    public float lastSeenMinutes;
    /// <summary>Behaviour keys (<see cref="FaunaBehaviourReader"/>), in discovery order.</summary>
    public List<string> behaviours = new List<string>();
    /// <summary>Place ids: QuestZone.zoneName, or <see cref="FaunaNotebook.WildPlaceId"/>.</summary>
    public List<string> places = new List<string>();
    public float heightM;
    public float lengthM;
    /// <summary>Size measured by the scanner (exact) rather than estimated by eye.</summary>
    public bool measured;
    /// <summary>Sightings during which the creature noticed the player.</summary>
    public int noticedCount;
    /// <summary>Runtime sketch as base64 PNG (empty: baked fallback per species).</summary>
    public string sketchPng = "";
    /// <summary>Quality score of the stored sketch (0-1): a better observation replaces it.</summary>
    public float sketchQuality;
    /// <summary>Game time of the stored sketch.</summary>
    public float sketchMinutes;
}

[Serializable]
public class FaunaNotebookSaveData
{
    public List<FaunaNotebookEntry> entries = new List<FaunaNotebookEntry>();
}
