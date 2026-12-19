using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Extension de ActiveQuest pour stocker la zone cible
/// </summary>
public static class ActiveQuestExtensions
{
    private static Dictionary<string, QuestZone> questZoneMapping = new Dictionary<string, QuestZone>();
    
    public static void SetTargetZone(this ActiveQuest quest, QuestZone zone)
    {
        if (zone != null)
        {
            questZoneMapping[quest.questId] = zone;
        }
    }
    
    public static QuestZone GetTargetZone(this ActiveQuest quest)
    {
        return questZoneMapping.ContainsKey(quest.questId) ? questZoneMapping[quest.questId] : null;
    }
    
    public static void ClearZoneMapping(string questId)
    {
        questZoneMapping.Remove(questId);
    }
}

/// <summary>
/// Système de marqueurs de quête - Pointe vers les zones de quête
/// </summary>
public class QuestMarkerSystem : MonoBehaviour
{
    [Header("Configuration")]
    [SerializeField] private float hideDistance = QuestSystemConfig.MarkerHideDistance;
    [SerializeField] private float edgeOffset = QuestSystemConfig.MarkerEdgeOffset;
    [SerializeField] private float markerSize = QuestSystemConfig.DefaultMarkerSize;
    [SerializeField] private Color markerColor = QuestSystemConfig.TrackedButtonColor;
    [SerializeField] private bool showDistance = true;
    [Tooltip("Arrow pinned to the screen edge (with distance) when the target is off screen. " +
             "Off by default: the top compass bar (CompassBar) shows off-screen targets.")]
    [SerializeField] private bool showOffscreenArrow = false;
    [Tooltip("The on-screen label (objective name + distance) only appears within this distance (m). " +
             "Farther away, the compass bar and the map show the objective.")]
    [SerializeField] private float labelShowDistance = 60f;
    [Tooltip("Distance (m) under which the label is fully visible; it fades in between this and labelShowDistance.")]
    [SerializeField] private float labelFullDistance = 40f;
    [Range(0f, 1f)]
    [SerializeField] private float labelMaxAlpha = 0.8f;
    [Tooltip("Radius (pixels at 1080p) kept clear around the screen centre: the label never sits on the reticle.")]
    [SerializeField] private float reticleClearRadius = 90f;
    [SerializeField] private bool enablePulse = true;
    [SerializeField] private float pulseSpeed = QuestSystemConfig.MarkerPulseSpeed;
    [SerializeField] private float pulseAmount = QuestSystemConfig.MarkerPulseAmount;
    
    [Header("Marker Visuals")]
    [SerializeField] private Sprite customMarkerSprite = null;
    [SerializeField] private bool useCustomSprite = true;
    [SerializeField] private Vector2 customSpriteSize = new Vector2(QuestSystemConfig.DefaultMarkerSize, QuestSystemConfig.DefaultMarkerSize);
    
    // Composants
    private Camera mainCamera;
    private Transform player;
    private Canvas markerCanvas;
    private Dictionary<string, QuestMarker> activeMarkers = new Dictionary<string, QuestMarker>();
    
    public static QuestMarkerSystem Instance { get; private set; }
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
            InitializeSystem();
        }
        else
        {
            Destroy(gameObject);
        }
    }
    
    void Update()
    {
        // World-space hints must not draw over the UI: hidden while a blocking
        // panel (journal, pause, save menu...) or the dialogue is open.
        if (markerCanvas != null)
            markerCanvas.enabled = !UnifiedUIManager.HudShouldHide(keepDuringDialogue: false);

        if (!IsSystemReady()) return;
        
        UpdateMarkers();
        
        if (enablePulse)
            AnimateMarkers();
    }
    
    private void InitializeSystem()
    {
        mainCamera = Camera.main;
        player = GameObject.FindGameObjectWithTag(QuestSystemConfig.PlayerTag)?.transform;
        
        CreateMarkerCanvas();
        
        // Le joueur peut être initialisé plus tard
    }
    
    private void CreateMarkerCanvas()
    {
        GameObject canvasObj = new GameObject("QuestMarkerCanvas");
        canvasObj.transform.SetParent(transform);
        
        markerCanvas = canvasObj.AddComponent<Canvas>();
        markerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        markerCanvas.sortingOrder = 100;
        
        CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        
        canvasObj.AddComponent<GraphicRaycaster>();
    }
    
    private bool IsSystemReady()
    {
        return player != null && mainCamera != null && markerCanvas != null;
    }
    
    private void UpdateMarkers()
    {
        Dictionary<string, MarkerTarget> currentTargets = GetActiveQuestTargets();
        
        foreach (var kvp in currentTargets)
        {
            UpdateOrCreateMarker(kvp.Key, kvp.Value);
        }
        
        CleanupInactiveMarkers(currentTargets.Keys);
    }
    
    private Dictionary<string, MarkerTarget> GetActiveQuestTargets()
    {
        var targets = new Dictionary<string, MarkerTarget>();

        // Gathering goal of a recipe (PlayerCraftGoal, F7 BUG-20261217-221815): beside the tracked quest.
        PlayerCraftGoal craftGoal = PlayerCraftGoal.LocalActive;
        if (craftGoal != null && craftGoal.TryGetTarget(out Vector3 gatherAt, out string gatherLabel))
            targets[PlayerCraftGoal.MapId] = new MarkerTarget { position = gatherAt, displayName = gatherLabel, questType = QuestType.FETCH };
        
        if (QuestManager.Instance == null || QuestJournal.Instance == null) return targets;
        
        // Récupérer la quête suivie
        JournalQuest trackedQuest = QuestJournal.Instance.GetTrackedQuest();
        if (trackedQuest == null) return targets;
        
        // Trouver la quête active correspondante
        ActiveQuest activeQuest = QuestManager.Instance.activeQuests.FirstOrDefault(q => q.questId == trackedQuest.questId);
        if (activeQuest == null) return targets;
        
        // Quête complétée mais pas rendue : pointer vers le NPC donneur
        if (activeQuest.currentProgress >= activeQuest.questData.quantity && !activeQuest.isCompleted)
        {
            AddReturnTarget(targets, activeQuest);
            return targets;
        }
        
        // HUNT: the beast's territory, approximately (never the animal itself, never the hamlet in zoneName).
        if (activeQuest.questData.questType == QuestType.HUNT)
        {
            if (HuntQuestRules.TryGetArea(activeQuest, out Vector3 huntAt, out string huntLabel))
                targets["hunt_" + activeQuest.questId] = new MarkerTarget { position = huntAt, displayName = huntLabel, questType = QuestType.HUNT };
            return targets;
        }

        // EXPLORE by clues: the approximate area while the place is unknown (ExploreQuestArea), never the place.
        if (ExploreQuestArea.TryGet(activeQuest, player.position, out Vector3 exploreAt, out _, out QuestZone exploreZone))
        {
            targets["explore_" + activeQuest.questId] = new MarkerTarget
            {
                position = exploreAt,
                displayName = $"Explorer : {exploreZone.DisplayName} (secteur approximatif)",
                questType = QuestType.EXPLORE
            };
            return targets;
        }

        // Trouver la zone de la quête
        QuestZone zone = FindQuestZone(activeQuest);
        
        if (zone != null)
        {
            // Vérifier qu'il y a des objectifs actifs
            bool hasActiveObjectives = HasActiveObjectives(activeQuest);
            
            if (hasActiveObjectives)
            {
                string zoneKey = $"zone_{zone.GetInstanceID()}";
                targets[zoneKey] = new MarkerTarget
                {
                    position = zone.transform.position,
                    displayName = GetZoneDisplayName(zone, activeQuest),
                    questType = activeQuest.questData.questType
                };
            }
        }
        else if (ObserveQuestTarget.TryGet(activeQuest, player.position, out Vector3 observePos, out string place))
        {
            // OBSERVE « n'importe où » : point to where the species is now.
            string species = FaunaSpeciesRegistry.TryParse(activeQuest.questData.objectName, out CreatureSpeciesId id)
                ? FaunaSpeciesRegistry.DisplayName(id)
                : TextFormatter.FormatName(activeQuest.questData.objectName);
            targets["observe_" + activeQuest.questId] = new MarkerTarget
            {
                position = observePos,
                displayName = place != null ? $"Observer : {species} ({place})" : $"Observer : {species}",
                questType = activeQuest.questData.questType
            };
        }

        
        return targets;
    }
    
    private QuestZone FindQuestZone(ActiveQuest quest)
    {
        // 1. Essayer avec l'extension
        QuestZone zone = quest.GetTargetZone();
        if (zone != null) return zone;
        
        // 2. Trouver depuis les objets spawnés
        foreach (var obj in quest.spawnedObjects)
        {
            if (obj != null)
            {
                // Chercher la zone parent
                zone = obj.GetComponentInParent<QuestZone>();
                if (zone != null) return zone;
                
                // Chercher la zone la plus proche
                float minDistance = float.MaxValue;
                QuestZone[] allZones = FindObjectsByType<QuestZone>(FindObjectsSortMode.None);
                foreach (var z in allZones)
                {
                    float dist = Vector3.Distance(obj.transform.position, z.transform.position);
                    if (dist < minDistance && dist <= z.spawnRadius * 1.5f) // Marge de sécurité
                    {
                        minDistance = dist;
                        zone = z;
                    }
                }
                
                if (zone != null) return zone;
            }
        }
        
        // 3. Dernier recours : chercher par nom
        if (!string.IsNullOrEmpty(quest.questData.zoneName))
        {
            return FindQuestZoneByName(quest.questData.zoneName);
        }
        
        return null;
    }
    
    private bool HasActiveObjectives(ActiveQuest quest)
    {
        // OBSERVE : aucun objet, la zone demandee reste l'objectif tant que
        // l'observation n'est pas faite.
        if (quest.questData.questType == QuestType.OBSERVE)
            return quest.currentProgress < quest.questData.quantity;

        foreach (var obj in quest.spawnedObjects)
        {
            if (obj != null && obj.activeInHierarchy)
            {
                QuestObject questObj = obj.GetComponent<QuestObject>();
                if (questObj != null && !questObj.isCollected)
                {
                    return true;
                }
            }
        }
        return false;
    }
    
    private QuestZone FindQuestZoneByName(string zoneName)
    {
        QuestZone[] allZones = FindObjectsByType<QuestZone>(FindObjectsSortMode.None);
        
        // Recherche exacte d'abord
        foreach (var zone in allZones)
        {
            if (zone.MatchesId(zoneName)) // case-, accent- and separator-insensitive
                return zone;
        }
        
        // Recherche partielle si pas de correspondance exacte
        string normalizedSearch = QuestTokenDetector.NormalizeForMatch(zoneName);
        if (normalizedSearch.Length == 0) return null;
        foreach (var zone in allZones)
        {
            string normalizedZone = QuestTokenDetector.NormalizeForMatch(zone.zoneName);
            if (normalizedZone.Length == 0) continue;
            if (normalizedZone.Contains(normalizedSearch) || normalizedSearch.Contains(normalizedZone))
                return zone;
        }
        
        return null;
    }
    
    private string GetZoneDisplayName(QuestZone zone, ActiveQuest quest)
    {
        switch (quest.questData.questType)
        {
            case QuestType.FETCH:
                return $"Collecter dans {zone.DisplayName}";
            case QuestType.DELIVERY:
                return $"Livraison dans {zone.DisplayName}";
            case QuestType.EXPLORE:
                return $"Explorer {zone.DisplayName}";
            case QuestType.TALK:
                return $"Discussion dans {zone.DisplayName}";
            case QuestType.INTERACT:
                return $"Interaction dans {zone.DisplayName}";
            case QuestType.OBSERVE:
                return $"Observer : {zone.DisplayName}";
            default:
                return zone.DisplayName;
        }
    }
    
    private void AddReturnTarget(Dictionary<string, MarkerTarget> targets, ActiveQuest quest)
    {
        GameObject[] npcs = GameObject.FindGameObjectsWithTag(QuestSystemConfig.NPCTag);
        foreach (var npc in npcs)
        {
            NPC npcComponent = npc.GetComponent<NPC>();
            if (npcComponent != null && npcComponent.npcName == quest.giverNPCName)
            {
                string key = $"{quest.questId}_return";
                targets[key] = new MarkerTarget
                {
                    position = npc.transform.position,
                    displayName = quest.questData.questType == QuestType.EXPLORE
                        ? $"Rendre compte à {TextFormatter.FormatName(quest.giverNPCName)}"   // BUG-20261218-105415
                        : $"Retourner voir {TextFormatter.FormatName(quest.giverNPCName)}",
                    questType = quest.questData.questType
                };
                break;
            }
        }
    }

    
    private void UpdateOrCreateMarker(string markerId, MarkerTarget target)
    {
        float distance = Vector3.Distance(player.position, target.position);
        
        if (distance < hideDistance)
        {
            if (activeMarkers.ContainsKey(markerId))
                activeMarkers[markerId].gameObject.SetActive(false);
            return;
        }
        
        QuestMarker marker = GetOrCreateMarker(markerId);
        marker.gameObject.SetActive(true);
        
        UpdateMarkerPosition(marker, target, distance);
    }
    
    private QuestMarker GetOrCreateMarker(string markerId)
    {
        if (!activeMarkers.ContainsKey(markerId))
        {
            GameObject markerObj = CreateMarkerGameObject(markerId);
            QuestMarker marker = new QuestMarker
            {
                gameObject = markerObj,
                image = markerObj.GetComponent<Image>(),
                distanceText = markerObj.GetComponentInChildren<TextMeshProUGUI>(),
                rectTransform = markerObj.GetComponent<RectTransform>(),
                canvasGroup = markerObj.GetComponent<CanvasGroup>()
            };
            activeMarkers[markerId] = marker;
        }
        
        return activeMarkers[markerId];
    }
    
    private GameObject CreateMarkerGameObject(string markerId)
    {
        GameObject marker = new GameObject($"Marker_{markerId}");
        marker.transform.SetParent(markerCanvas.transform);
        
        RectTransform rect = marker.AddComponent<RectTransform>();
        
        Image img = marker.AddComponent<Image>();
        img.raycastTarget = false;
        CanvasGroup group = marker.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        
        // Utiliser le sprite custom si disponible
        if (useCustomSprite && customMarkerSprite != null)
        {
            img.sprite = customMarkerSprite;
            img.type = Image.Type.Simple;
            img.preserveAspect = true;
            img.color = Color.white; // Pas de teinte pour le sprite custom
            rect.sizeDelta = customSpriteSize;
        }
        else
        {
            // Fallback : utiliser un carré coloré
            img.sprite = null; // Sprite blanc par défaut d'Unity
            img.color = markerColor;
            rect.sizeDelta = new Vector2(markerSize, markerSize);
            
            // Ajouter un outline seulement pour le carré par défaut
            Outline outline = marker.AddComponent<Outline>();
            outline.effectColor = Color.black;
            outline.effectDistance = new Vector2(2, 2);
        }
        
        if (showDistance)
        {
            GameObject textObj = new GameObject("Distance");
            textObj.transform.SetParent(marker.transform);
            
            RectTransform textRect = textObj.AddComponent<RectTransform>();
            textRect.anchoredPosition = new Vector2(0, -markerSize * 0.6f);
            textRect.sizeDelta = new Vector2(320, 60);   // wide enough: zone names on one line
            
            TextMeshProUGUI text = textObj.AddComponent<TextMeshProUGUI>();
            text.text = "0m";
            text.fontSize = 13;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.outlineWidth = 0.2f;
            text.outlineColor = Color.black;
        }
        
        return marker;
    }
    
    private void UpdateMarkerPosition(QuestMarker marker, MarkerTarget target, float distance)
    {
        if (mainCamera.orthographic)
        {
            UpdateMarkerPositionOrthographic(marker, target, distance);
        }
        else
        {
            UpdateMarkerPositionPerspective(marker, target, distance);
        }
    }
    
    private void UpdateMarkerPositionOrthographic(QuestMarker marker, MarkerTarget target, float distance)
    {
        Vector3 screenPos = mainCamera.WorldToScreenPoint(target.position);
        
        bool isOnScreen = screenPos.x > edgeOffset && screenPos.x < Screen.width - edgeOffset &&
                         screenPos.y > edgeOffset && screenPos.y < Screen.height - edgeOffset &&
                         screenPos.z > 0;
        
        if (isOnScreen || !showOffscreenArrow)
        {
            marker.gameObject.SetActive(false);
            return;
        }
        
        Vector2 screenCenter = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        Vector2 direction = ((Vector2)screenPos - screenCenter).normalized;
        
        float halfWidth = Screen.width * 0.5f - edgeOffset;
        float halfHeight = Screen.height * 0.5f - edgeOffset;
        
        float tX = Mathf.Abs(direction.x) > 0.001f ? halfWidth / Mathf.Abs(direction.x) : float.MaxValue;
        float tY = Mathf.Abs(direction.y) > 0.001f ? halfHeight / Mathf.Abs(direction.y) : float.MaxValue;
        float t = Mathf.Min(tX, tY);
        
        Vector2 edgePos = screenCenter + direction * t;
        
        marker.gameObject.transform.position = edgePos;
        
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        marker.gameObject.transform.rotation = Quaternion.Euler(0, 0, angle - 90);
        
        if (marker.distanceText != null)
            marker.distanceText.text = $"{Mathf.RoundToInt(distance)}m";
    }
    
    private void UpdateMarkerPositionPerspective(QuestMarker marker, MarkerTarget target, float distance)
    {
        Vector3 screenPos = mainCamera.WorldToViewportPoint(target.position);

        if (screenPos.z < 0)
        {
            screenPos.x = 1 - screenPos.x;
            screenPos.y = 1 - screenPos.y;
            screenPos.z = 0;
        }

        bool isVisible = screenPos.x > 0.1f && screenPos.x < 0.9f &&
                        screenPos.y > 0.1f && screenPos.y < 0.9f &&
                        screenPos.z > 0;

        if (isVisible)
        {
            // Far away, a distant target projects near the horizon in the view
            // direction, i.e. close to the reticle (F7 BUG-20261217-215655):
            // the compass bar and the map already show it, no label then.
            if (distance > labelShowDistance)
            {
                marker.gameObject.SetActive(false);
                return;
            }

            // Cible a l'ecran : on place le label au-dessus de la cible
            // (projection 3D -> ecran + offset vertical). On masque la
            // fleche (inutile quand la cible est visible) et on affiche
            // juste le nom de la quete + la distance. Sans rotation.
            Vector3 worldAbove = target.position + Vector3.up * 2.5f;
            Vector3 abovePixel = mainCamera.WorldToScreenPoint(worldAbove);
            marker.gameObject.transform.position = KeepOffReticle(abovePixel);
            marker.gameObject.transform.rotation = Quaternion.identity;
            if (marker.canvasGroup != null)
            {
                // Fades in between labelShowDistance and labelFullDistance.
                float fade = Mathf.InverseLerp(labelShowDistance, Mathf.Min(labelFullDistance, labelShowDistance - 0.01f), distance);
                marker.canvasGroup.alpha = labelMaxAlpha * Mathf.SmoothStep(0f, 1f, fade);
            }
            if (marker.image != null) marker.image.enabled = false;
            if (marker.distanceText != null)
                marker.distanceText.text = $"{target.displayName}\n{Mathf.RoundToInt(distance)}m";
            marker.gameObject.SetActive(true);
            return;
        }

        // Off-screen target: the compass bar takes over unless the edge arrow is enabled.
        if (!showOffscreenArrow)
        {
            marker.gameObject.SetActive(false);
            return;
        }

        // Cible hors-ecran : on reactive la fleche au cas ou elle aurait
        // ete masquee a la frame precedente.
        if (marker.image != null) marker.image.enabled = true;
        if (marker.canvasGroup != null) marker.canvasGroup.alpha = 1f;
        
        Vector2 screenCenter = new Vector2(0.5f, 0.5f);
        Vector2 direction = new Vector2(screenPos.x - 0.5f, screenPos.y - 0.5f).normalized;
        
        float marginX = edgeOffset / Screen.width;
        float marginY = edgeOffset / Screen.height;
        
        float tX = Mathf.Abs(direction.x) > 0.001f ? (0.5f - marginX) / Mathf.Abs(direction.x) : float.MaxValue;
        float tY = Mathf.Abs(direction.y) > 0.001f ? (0.5f - marginY) / Mathf.Abs(direction.y) : float.MaxValue;
        float t = Mathf.Min(tX, tY);
        
        Vector2 edgePos = screenCenter + direction * t;
        Vector2 screenPosition = new Vector2(edgePos.x * Screen.width, edgePos.y * Screen.height);
        
        marker.gameObject.transform.position = screenPosition;
        
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        marker.gameObject.transform.rotation = Quaternion.Euler(0, 0, angle - 90);
        
        if (marker.distanceText != null)
            marker.distanceText.text = $"{Mathf.RoundToInt(distance)}m";
    }
    
    /// <summary>
    /// Pushes a screen point out of the circle kept clear around the screen
    /// centre (reticle), upward: the label never covers what the player aims at.
    /// </summary>
    private Vector3 KeepOffReticle(Vector3 pixel)
    {
        float radius = reticleClearRadius * Screen.height / 1080f;
        if (radius <= 0f) return pixel;
        Vector2 centre = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        float dx = pixel.x - centre.x;
        float dy = pixel.y - centre.y;
        if (dx * dx + dy * dy >= radius * radius) return pixel;
        pixel.y = centre.y + Mathf.Sqrt(Mathf.Max(0f, radius * radius - dx * dx));
        return pixel;
    }

    private void AnimateMarkers()
    {
        float scale = 1f + Mathf.Sin(Time.time * pulseSpeed) * pulseAmount;
        
        foreach (var marker in activeMarkers.Values)
        {
            if (marker.gameObject.activeSelf)
            {
                // The text label (arrow image hidden) stays still: discreet.
                bool labelOnly = marker.image != null && !marker.image.enabled;
                marker.rectTransform.localScale = labelOnly ? Vector3.one : Vector3.one * scale;
            }
        }
    }
    
    private void CleanupInactiveMarkers(IEnumerable<string> activeIds)
    {
        HashSet<string> activeSet = new HashSet<string>(activeIds);
        List<string> toRemove = new List<string>();
        
        foreach (var kvp in activeMarkers)
        {
            if (!activeSet.Contains(kvp.Key))
            {
                toRemove.Add(kvp.Key);
            }
        }
        
        foreach (string key in toRemove)
        {
            if (activeMarkers[key].gameObject != null)
            {
                Destroy(activeMarkers[key].gameObject);
            }
            activeMarkers.Remove(key);
        }
    }
    
    public void RefreshMarkers()
    {
        foreach (var marker in activeMarkers.Values)
        {
            if (marker.gameObject != null)
                Destroy(marker.gameObject);
        }
        activeMarkers.Clear();
    }
    

    
    private class MarkerTarget
    {
        public Vector3 position;
        public string displayName;
        public QuestType questType;
    }
    
    private class QuestMarker
    {
        public GameObject gameObject;
        public Image image;
        public TextMeshProUGUI distanceText;
        public RectTransform rectTransform;
        public CanvasGroup canvasGroup;
    }
}
