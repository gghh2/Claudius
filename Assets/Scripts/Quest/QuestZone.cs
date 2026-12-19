using UnityEngine;
using System.Collections.Generic;

[System.Serializable]
public enum QuestZoneType
{
    Laboratory,
    Hangar,
    Market,
    Ruins,
    SecurityArea,
    Storage,
    Residential,
    Engineering,
    Bridge,
    MedicalBay,
    // Natural landmark (waterfall, lake, ridge, creature grounds...). Feeds quest
    // generation but is not a settlement: no AI-populated NPCs, no clearing of the
    // vegetation, no paths, predators may live there. Appended last: the enum is
    // serialized by index.
    Wilderness
}

[System.Serializable]
public enum QuestObjectType
{
    Item,
    NPC,
    InteractableObject,
    Marker
}

public class QuestZone : MonoBehaviour
{
    [Header("Zone Identity")]
    public string zoneName = "Zone Sans Nom";
    [Tooltip("Nom affiché (accents, casse française). Vide = TextFormatter.FormatName(zoneName).")]
    public string displayName = "";
    public QuestZoneType zoneType = QuestZoneType.Laboratory;
    
    [Header("Discovery")]
    [Tooltip("Lieu majeur (village, grand site) : toast « Vous découvrez ... » à la première visite.")]
    public bool isMajorPlace = false;
    [Tooltip("Lieu abandonné (ruine sauvage) : garde son type mais est traité comme un lieu sauvage (personne n'y vit, pas de sentier, végétation gardée).")]
    public bool abandoned = false;

    [Header("Zone Description")]
    [TextArea(3, 5)]
    public string description = "Description de la zone";
    
    [Header("Supported Quest Objects")]
    public List<QuestObjectType> supportedObjects = new List<QuestObjectType>();
    
    [Header("Spawn Settings")]
    [Range(1f, 20f)]
    public float spawnRadius = 5f;
    [Tooltip("Rayon central (m) laissé libre au spawn (feu de camp, monument...).")]
    [Range(0f, 15f)]
    public float spawnInnerRadius = 0f;
    [Range(1, 10)]
    public int maxSpawnPoints = 5;
    public LayerMask obstacleLayer = 0;
    
    [Header("Visual")]
    public Color zoneColor = Color.cyan;
    public bool showSpawnArea = true;
    
    // Private
    private List<Vector3> spawnPoints = new List<Vector3>();

    /// <summary>Generated spawn points (ground + 0.5 m), all on dry land. Read by NPCRoutine for visits.</summary>
    public IReadOnlyList<Vector3> SpawnPoints => spawnPoints;
    private List<GameObject> spawnedObjects = new List<GameObject>();
    private bool zoneDiscovered = false;
    private bool playerInside = false;

    /// <summary>
    /// True une fois que le joueur est entre dans la zone au moins une fois.
    /// Lu par l'autocompletion de dialogue pour proposer ce nom de zone.
    /// </summary>
    public bool IsDiscovered => zoneDiscovered || PlaceDiscovery.IsDiscovered(zoneName);

    /// <summary>
    /// Natural landmark (<see cref="QuestZoneType.Wilderness"/>) or abandoned place (wild ruins, <see cref="abandoned"/>):
    /// not a settlement. WorldNPCPopulator, the ecosystem and the world-building tools skip it.
    /// </summary>
    public bool IsWild => zoneType == QuestZoneType.Wilderness || abandoned;

    /// <summary>Text shown to the player / the chat AI for this zone.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? TextFormatter.FormatName(zoneName) : displayName;

    /// <summary>
    /// True if <paramref name="text"/> designates this zone id, ignoring case,
    /// accents and separators (an LLM may write "gué_de_la_rivière" or "gue de la riviere").
    /// Renamed zones also match their old id ("Hangar" = "grange", see ZoneIdAliases).
    /// </summary>
    public bool MatchesId(string text)
    {
        return ZoneIdAliases.Same(text, zoneName);
    }

    /// <summary>Registered zone whose id matches <paramref name="zoneId"/> (accent-insensitive), or null.</summary>
    public static QuestZone FindById(string zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId)) return null;
        foreach (QuestZone z in Object.FindObjectsByType<QuestZone>(FindObjectsSortMode.None))
            if (z.MatchesId(zoneId)) return z;
        return null;
    }

    /// <summary>Display name of a zone id; falls back to the formatted id when no zone matches.</summary>
    public static string DisplayNameFor(string zoneId)
    {
        QuestZone zone = FindById(zoneId);
        return zone != null ? zone.DisplayName : TextFormatter.FormatName(zoneId);
    }

    void Start()
    {
        GenerateSpawnPoints();
        QuestZoneManager.Instance?.RegisterZone(this);
    }

    void OnTriggerEnter(Collider other)
    {
        // Le mesh enfant du Player est parfois taggé "Player" aussi — on filtre
        // par le rootGameObject pour ne fire qu'une fois par entrée réelle.
        if (!other.transform.root.CompareTag("Player")) return;
        if (playerInside) return;
        playerInside = true;
        PlayerWhereabouts.NoteZoneEntered(this); // NPCs: « vous revenez de la cascade »

        string formattedName = DisplayName;

        if (!IsDiscovered)
        {
            zoneDiscovered = true;
            PlaceDiscovery.MarkDiscovered(zoneName);
            AdventureJournalExtensions.LogZoneDiscovered(zoneName);
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowSuccess(isMajorPlace
                    ? $"Vous découvrez {formattedName}"
                    : $"Nouvelle zone : {formattedName}");
            if (RumorPool.Instance != null)
                RumorPool.Instance.AddRumor("zone_" + zoneName,
                    $"Le voyageur a découvert {formattedName}.");
        }
        else
        {
            zoneDiscovered = true; // decouverte restauree depuis la sauvegarde
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowInfo(formattedName);
        }
    }

    void OnTriggerExit(Collider other)
    {
        if (!other.transform.root.CompareTag("Player")) return;
        playerInside = false;
    }
    
    void GenerateSpawnPoints()
    {
        spawnPoints.Clear();
        
        int attempts = 0;
        int maxAttempts = maxSpawnPoints * 3;
        
        while (spawnPoints.Count < maxSpawnPoints && attempts < maxAttempts)
        {
            Vector3 randomPoint = GetRandomPointInZone();
            
            if (IsPointValid(randomPoint))
            {
                // Vérifie la distance avec les autres points
                bool tooClose = false;
                foreach (Vector3 existingPoint in spawnPoints)
                {
                    if (Vector3.Distance(randomPoint, existingPoint) < 1.5f)
                    {
                        tooClose = true;
                        break;
                    }
                }
                
                if (!tooClose)
                {
                    spawnPoints.Add(randomPoint);
                }
            }
            
            attempts++;
        }
    }
    
    Vector3 GetRandomPointInZone()
    {
        // Point aléatoire dans un anneau horizontal (centre laissé libre si spawnInnerRadius > 0)
        float inner = Mathf.Clamp(spawnInnerRadius, 0f, spawnRadius * 0.9f);
        float angle = Random.value * Mathf.PI * 2f;
        float radius = Mathf.Sqrt(Random.Range(inner * inner, spawnRadius * spawnRadius));
        Vector2 randomCircle = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
        Vector3 randomPoint = transform.position + new Vector3(randomCircle.x, 0, randomCircle.y);
        
        return FindGroundPosition(randomPoint);
    }
    
    Vector3 FindGroundPosition(Vector3 position)
    {
        // Désactive temporairement le collider de la zone
        Collider zoneCollider = GetComponent<Collider>();
        if (zoneCollider != null)
            zoneCollider.enabled = false;
        
        Vector3 resultPosition = position;
        
        // Sol le plus haut sans dépasser la hauteur de la zone + une marche : un toit ou une
        // branche au-dessus est ignoré (avant : premier impact depuis 50 m, des PNJ posés sur un toit).
        if (GroundSnap.TryGroundHeight(new Vector3(position.x, transform.position.y, position.z), null, out float groundY))
        {
            resultPosition = new Vector3(position.x, groundY + 0.5f, position.z);
        }
        else
        {
            // Fallback : utilise la position Y de la zone
            resultPosition = new Vector3(position.x, transform.position.y + 0.5f, position.z);
        }
        
        // Réactive le collider
        if (zoneCollider != null)
            zoneCollider.enabled = true;
        
        return resultPosition;
    }
    
    bool IsPointValid(Vector3 point)
    {
        // Vérifie que le point est dans la zone de spawn (distance horizontale)
        float distance = Vector3.Distance(
            new Vector3(transform.position.x, 0, transform.position.z), 
            new Vector3(point.x, 0, point.z)
        );
        
        if (distance > spawnRadius)
            return false;

        // No spawn in shallow water: spawn points sit 0.5 m above the ground.
        if (!NPCMovement.IsDryPoint(point - Vector3.up * 0.5f))
            return false;
        
        // Vérifie les obstacles si un layer est défini
        if (obstacleLayer.value != 0)
        {
            Collider[] overlaps = Physics.OverlapSphere(point, 0.5f, obstacleLayer);
            if (overlaps.Length > 0)
                return false;
        }
        
        return true;
    }
    
    /// <summary>
    /// Un point de spawn valide de la zone, tire au hasard. Retombe sur le
    /// centre de la zone si aucun point n'a pu etre genere (zone encombree,
    /// ou appel avant Start).
    /// </summary>
    public Vector3 GetRandomSpawnPoint()
    {
        if (spawnPoints.Count == 0)
            return transform.position;
        return spawnPoints[Random.Range(0, spawnPoints.Count)];
    }

    public GameObject SpawnQuestObject(GameObject prefab, QuestObjectType objectType)
    {
        if (!supportedObjects.Contains(objectType))
        {
            Debug.LogWarning($"Zone {zoneName} ne supporte pas le type {objectType}");
            return null;
        }
        
        if (spawnPoints.Count == 0)
        {
            GenerateSpawnPoints();
            if (spawnPoints.Count == 0)
                return null;
        }

        GameObject spawnedObject = Instantiate(prefab, GetRandomSpawnPoint(), Quaternion.identity);
        spawnedObjects.Add(spawnedObject);
        
        return spawnedObject;
    }
    
    public void ClearQuestObjects()
    {
        foreach (GameObject obj in spawnedObjects)
        {
            if (obj != null)
                Destroy(obj);
        }
        spawnedObjects.Clear();
    }
    
    void OnDrawGizmosSelected()
    {
        if (showSpawnArea)
        {
            Gizmos.color = zoneColor;
            Gizmos.DrawWireSphere(transform.position, spawnRadius);
            
            Gizmos.color = Color.red;
            Gizmos.DrawWireCube(transform.position, Vector3.one * 0.5f);
            
            if (Application.isPlaying && spawnPoints.Count > 0)
            {
                Gizmos.color = Color.green;
                foreach (Vector3 point in spawnPoints)
                {
                    Gizmos.DrawWireSphere(point, 0.3f);
                }
            }
        }
    }
    
    void OnDestroy()
    {
        QuestZoneManager.Instance?.UnregisterZone(this);
        ClearQuestObjects();
    }
}
