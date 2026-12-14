using System.Collections.Generic;
using UnityEngine;

/// <summary>Kind of a happening worth a walk for the NPCs around.</summary>
public enum NPCWorldEventKind
{
    /// <summary>A predator was seen near people (creature incident).</summary>
    DangerousAnimal
}

/// <summary>A recent happening NPCs may go and look at (see <see cref="NPCRoutine"/>).</summary>
public class NPCWorldEvent
{
    public int Id;
    public NPCWorldEventKind Kind;
    public Vector3 Position;
    /// <summary>What is looked at (creature); may be destroyed meanwhile.</summary>
    public Transform Subject;
    /// <summary>French phrase with article: « un T-rex », « la navette ».</summary>
    public string Label;
    public float Time;
    /// <summary>NPCs that went to see it (bounded by <see cref="NPCWorldEvents.MaxWatchers"/>).</summary>
    public int Watchers;

    /// <summary>Current position of the subject, else where it happened.</summary>
    public Vector3 CurrentPosition => Subject != null ? Subject.position : Position;
}

/// <summary>
/// Collects the happenings of the world that make NPCs move: predators seen near
/// people (<see cref="CreatureEvents"/>). No component to place:
/// subscribes at launch, polled by the routines (once per frame).
/// </summary>
public static class NPCWorldEvents
{
    public const int MaxWatchers = 6;
    const float LifetimeSeconds = 120f;
    const float SameEventRadius = 60f; // a new incident close to a live one is the same happening

    static readonly List<NPCWorldEvent> recent = new List<NPCWorldEvent>();
    static readonly CreatureSpeciesId[] Predators =
    {
        CreatureSpeciesId.TRex, CreatureSpeciesId.Velociraptor, CreatureSpeciesId.Bear
    };
    static int nextId;
    static int lastPollFrame = -1;

    /// <summary>Happenings of the last <see cref="LifetimeSeconds"/> seconds.</summary>
    public static IReadOnlyList<NPCWorldEvent> Recent => recent;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        recent.Clear();
        nextId = 0;
        lastPollFrame = -1;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        CreatureEvents.IncidentOccurred -= OnIncident;
        CreatureEvents.IncidentOccurred += OnIncident;
    }

    /// <summary>Updates the list (expiry). Cheap; runs once per frame whoever calls it.</summary>
    public static void Poll()
    {
        if (lastPollFrame == Time.frameCount) return;
        lastPollFrame = Time.frameCount;

        float now = Time.time;
        recent.RemoveAll(e => now - e.Time > LifetimeSeconds);
    }

    static void OnIncident(CreatureIncident incident)
    {
        if (incident.Creature == null) return;
        CreatureSpeciesId species = CreatureSpecies.Identify(incident.Creature);
        if (System.Array.IndexOf(Predators, species) < 0) return;
        Raise(NPCWorldEventKind.DangerousAnimal, incident.Creature.transform.position, incident.Creature.transform,
              CreatureSpecies.WithArticle(species));
    }

    static void Raise(NPCWorldEventKind kind, Vector3 position, Transform subject, string label)
    {
        foreach (NPCWorldEvent e in recent)
        {
            if (e.Kind != kind || WorldRouteGraph.FlatDistance(e.Position, position) > SameEventRadius) continue;
            e.Position = position; // same happening: refresh it
            e.Subject = subject;
            e.Time = Time.time;
            return;
        }
        recent.Add(new NPCWorldEvent
        {
            Id = ++nextId, Kind = kind, Position = position, Subject = subject, Label = label, Time = Time.time
        });
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] Evenement : {kind} ({label}) en {position}");
    }
}
