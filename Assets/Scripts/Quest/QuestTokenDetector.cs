using UnityEngine;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Linq;

[System.Serializable]
public enum QuestType
{
    FETCH,      // Ramasser des objets
    DELIVERY,   // Livrer quelque chose à quelqu'un
    EXPLORE,    // Explorer une zone
    TALK,       // Parler à un NPC
    INTERACT,   // Interagir avec un objet
    ESCORT,     // Escorter quelqu'un
    TREASURE,   // Déterrer un trésor à un emplacement aléatoire
    OBSERVE,    // Observer une espèce animale (carnet de faune), cf. ObserveQuestRules
    GUIDED,     // Début de partie guidé : mission scriptée du mentor (GuidedStartDirector), jamais émise par l'IA
    HUNT        // Abattre la bête qui rôde près d'un hameau et rapporter une preuve, cf. HuntQuestRules (sérialisé par index : ajouter à la fin)
}

[System.Serializable]
public class QuestToken
{
    public QuestType questType;
    public string questId;
    public string objectName;
    public string targetName;
    public string zoneName;
    public QuestZoneType? zoneType;
    public QuestObjectType? objectType;
    public int quantity = 1;
    public string description;
    
    // Constructeur
    public QuestToken(QuestType type, string id)
    {
        questType = type;
        questId = id;
    }
}

public class QuestTokenDetector : MonoBehaviour
{
    public static QuestTokenDetector Instance { get; private set; }
    
    [Header("Token Detection")]
    public bool debugMode = true;
    
    // Patterns regex pour détecter les tokens
    private readonly Dictionary<QuestType, string> tokenPatterns = new Dictionary<QuestType, string>
    {
        { QuestType.FETCH, @"\[QUEST:FETCH:([^:]+):([^:]+):?([^\]]*)\]" },
        { QuestType.DELIVERY, @"\[QUEST:DELIVERY:([^:]+):([^:]+):([^:]+):?([^\]]*)\]" },
        { QuestType.EXPLORE, @"\[QUEST:EXPLORE:([^:]+):?([^\]]*)\]" },
        { QuestType.TALK, @"\[QUEST:TALK:([^:]+):([^:]+):?([^\]]*)\]" },
        { QuestType.INTERACT, @"\[QUEST:INTERACT:([^:]+):([^:]+):?([^\]]*)\]" },
        { QuestType.ESCORT, @"\[QUEST:ESCORT:([^:]+):([^:]+):([^:]+):?([^\]]*)\]" },
        // TREASURE n'a pas de zone : emplacement aléatoire sur la carte.
        // The name stops at the first colon: a trailing « :zone » hint from the model is dropped.
        { QuestType.TREASURE, @"\[QUEST:TREASURE:([^:\]]+)(?::[^\]]*)?\]" },
        // OBSERVE : espèce, zone ou wilderness, comportement facultatif.
        { QuestType.OBSERVE, ObserveQuestRules.TokenPattern },
        // HUNT : espèce, hameau où elle rôde. Résolu sur un vrai territoire proche (HuntQuestRules.Resolve).
        { QuestType.HUNT, HuntQuestRules.TokenPattern }
    };

    // Identifiants de zone canoniques (cf. AIDialogueManager / CLAUDE.md).
    // Sert à la validation sémantique : une zone hors de cette liste, ou un
    // destinataire de quête égal à l'un de ces identifiants, est rejeté.
    // Rustic words first (de-sci-fi pass); the old type words stay accepted as aliases.
    private static readonly HashSet<string> KnownZoneIds = new HashSet<string>
    {
        "grange", "forge", "poste_de_garde", "herboristerie", "guerisseur", "maison_du_guerisseur",
        "grenier", "market", "residential", "ruins", "wilderness",
        "laboratory", "hangar", "security", "engineering", "medical", "storage"
    };

    // Words of a natural landmark (accent-free, see NormalizeForMatch) -> Wilderness.
    private static readonly string[] WildernessKeywords =
    {
        "wilderness", "wild", "nature", "sauvage", "cascade", "chute", "lac", "etang",
        "riviere", "fleuve", "gue", "foret", "jungle", "clairiere", "crete", "belvedere",
        "falaise", "ravin", "combe", "gorge", "grotte", "ossement", "squelette", "carcasse",
        "prairie", "plateau", "tyran", "raptor",
        // Woods (BUG-20261218-145345: « woodland », « woodcutting_hut » for fresh branches were unknown zones, the
        // mission silently dropped).
        "wood", "forest", "bois", "lisiere", "bosquet", "taillis", "fourre", "marais", "swamp", "lake", "river", "meadow"
    };

    // Quantité maximale plausible pour une quête FETCH (garde-fou anti-absurde).
    private const int MaxFetchQuantity = 10;

    // Mots-placeholders interdits comme nom d'objet de quete FETCH : l'IA
    // ne doit pas fabriquer une quete "rapporte 1 objet" — il faut un vrai
    // nom (ex. racine_de_braise, colis_de_vivres). Sinon l'objet a chercher
    // dans le monde est introuvable / generique.
    private static readonly HashSet<string> GenericObjectNames = new HashSet<string>
    {
        "objet", "objets", "chose", "choses", "truc", "trucs",
        "item", "items", "thing", "things", "machin", "bidule",
        "ressource", "ressources", "marchandise", "marchandises",
        "produit", "produits"
    };
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }
    
    // Méthode principale pour analyser un message IA
    public List<QuestToken> DetectQuestTokens(string aiMessage)
    {
        return DetectQuestTokens(aiMessage, null, null);
    }

    /// <summary>
    /// Analyse un message IA et résout chaque token vers une QuestZone RÉELLE
    /// de la scène. L'IA n'émet qu'un identifiant de type (« ruins ») ou un
    /// nom approximatif : on choisit la zone concrète ICI, avant l'affichage
    /// du résumé, pour que le joueur voie le vrai lieu et que la quête créée
    /// à l'acceptation pointe exactement vers ce lieu.
    /// </summary>
    /// <param name="giverPosition">Position du PNJ donneur (départage par proximité).</param>
    /// <param name="conversationContext">Dernier échange (zone citée par le PNJ prioritaire).</param>
    public List<QuestToken> DetectQuestTokens(string aiMessage, Vector3? giverPosition, string conversationContext)
    {
        List<QuestToken> detectedQuests = new List<QuestToken>();
        
        if (string.IsNullOrEmpty(aiMessage))
            return detectedQuests;
        
        if (debugMode)
            Debug.Log($"=== ANALYSE MESSAGE IA ===\n{aiMessage}");
        
        // Vérifie chaque type de quête
        foreach (var kvp in tokenPatterns)
        {
            QuestType questType = kvp.Key;
            string pattern = kvp.Value;
            
            MatchCollection matches = Regex.Matches(aiMessage, pattern, RegexOptions.IgnoreCase);
            
            foreach (Match match in matches)
            {
                QuestToken token = ParseQuestToken(questType, match, aiMessage);
                if (token != null)
                {
                    ResolveTargetZone(token, giverPosition, conversationContext);

                    // Validate that the quest can actually be created (HUNT: a real beast near the giver's hamlet)
                    bool valid = questType == QuestType.HUNT
                        ? HuntQuestRules.Resolve(token, giverPosition)
                        : IsQuestTokenValid(token);
                    if (valid)
                    {
                        detectedQuests.Add(token);
                        
                        if (debugMode)
                            Debug.Log($"Token détecté et validé: {token.questType} - {token.description}");
                    }
                    else
                    {
                        // Always logged, like the analysis output: a proposal lost without a word is undiagnosable (BUG-20261218-145345).
                        Debug.LogWarning($"[QuestAnalysis] Token rejeté : {token.questType} - {token.description} (zone « {token.zoneName} », objet « {token.objectName} »)");
                    }
                }
            }
        }
        
        return detectedQuests;
    }
    
    QuestToken ParseQuestToken(QuestType questType, Match match, string originalMessage)
    {
        try
        {
            string questId = System.Guid.NewGuid().ToString().Substring(0, 8);
            QuestToken token = new QuestToken(questType, questId);
            
            switch (questType)
            {
                case QuestType.FETCH:
                    // [QUEST:FETCH:racine_de_braise:herboristerie:3]
                    token.objectName = match.Groups[1].Value;
                    token.zoneName = match.Groups[2].Value;
                    
                    // Parse the quantity if provided
                    if (match.Groups[3].Success && !string.IsNullOrWhiteSpace(match.Groups[3].Value))
                    {
                        if (int.TryParse(match.Groups[3].Value, out int qty))
                        {
                            token.quantity = qty;
                            if (debugMode)
                                Debug.Log($"[QUEST] Quantity parsed from token: {qty}");
                        }
                        else
                        {
                            // Default to 1 if parsing fails
                            token.quantity = 1;
                            if (debugMode)
                                Debug.LogWarning($"[QUEST] Failed to parse quantity '{match.Groups[3].Value}', defaulting to 1");
                        }
                    }
                    else
                    {
                        // Default to 1 if no quantity specified
                        token.quantity = 1;
                        if (debugMode)
                            Debug.Log("[QUEST] No quantity specified in token, defaulting to 1");
                    }
                    
                    // IMPORTANT FIX: Override quantity if the NPC specifically mentions "UN" or "UNE"
                    // Check the entire AI message context to ensure correct quantity
                    string fullMessage = match.Value;
                    string contextBefore = GetContextAroundMatch(originalMessage, match.Index, 200); // Increased context size
                    string contextAfter = GetContextAfterMatch(originalMessage, match.Index + match.Length, 50);
                    
                    if (debugMode)
                    {
                        Debug.Log($"[QUEST] Token match: '{fullMessage}'");
                        Debug.Log($"[QUEST] Context before: '{contextBefore}'");
                        Debug.Log($"[QUEST] Context after: '{contextAfter}'");
                    }
                    
                    // Pattern to detect singular item requests in French
                    // Check both before and after the token for quantity indicators
                    string fullContext = contextBefore + " " + fullMessage + " " + contextAfter;
                    
                    // More comprehensive singular detection patterns
                    bool hasSingularIndicator = Regex.IsMatch(fullContext, 
                        @"\b(un|une|1|single|one|seul|seule|unique)\s+" + Regex.Escape(token.objectName), 
                        RegexOptions.IgnoreCase);
                    
                    bool hasPluralIndicator = Regex.IsMatch(fullContext, 
                        @"\b(deux|trois|quatre|cinq|plusieurs|multiple|many|some|des|\d{2,})\b", 
                        RegexOptions.IgnoreCase);
                    
                    if (hasSingularIndicator && !hasPluralIndicator)
                    {
                        if (token.quantity != 1)
                        {
                            if (debugMode)
                                Debug.Log($"[QUEST] Overriding quantity from {token.quantity} to 1 for {token.objectName} based on context analysis");
                            token.quantity = 1;
                        }
                    }
                    else if (debugMode)
                    {
                        Debug.Log($"[QUEST] Keeping quantity as {token.quantity} (singular: {hasSingularIndicator}, plural: {hasPluralIndicator})");
                    }
                    
                    token.zoneType = ParseZoneType(token.zoneName);
                    token.objectType = QuestObjectType.Item;
                    token.quantity = Mathf.Clamp(token.quantity, 1, MaxFetchQuantity);
                    break;
                
                case QuestType.DELIVERY:
                    // [QUEST:DELIVERY:message_secret:chef_de_la_garde:grange]
                    token.objectName = match.Groups[1].Value;
                    token.targetName = match.Groups[2].Value;
                    token.zoneName = match.Groups[3].Value;
                    token.zoneType = ParseZoneType(token.zoneName);
                    token.objectType = QuestObjectType.NPC;
                    break;
                
                case QuestType.EXPLORE:
                    // [QUEST:EXPLORE:ruines_anciennes]
                    token.zoneName = match.Groups[1].Value;
                    token.zoneType = ParseZoneType(token.zoneName);
                    token.objectType = QuestObjectType.Marker;
                    break;
                
                case QuestType.TALK:
                    // [QUEST:TALK:herboriste_egaree:herboristerie]
                    token.targetName = match.Groups[1].Value;
                    token.zoneName = match.Groups[2].Value;
                    token.zoneType = ParseZoneType(token.zoneName);
                    token.objectType = QuestObjectType.NPC;
                    break;
                
                case QuestType.INTERACT:
                    // [QUEST:INTERACT:cloche_d_alarme:poste_de_garde]
                    token.objectName = match.Groups[1].Value;
                    token.zoneName = match.Groups[2].Value;
                    token.zoneType = ParseZoneType(token.zoneName);
                    token.objectType = QuestObjectType.InteractableObject;
                    break;
                
                case QuestType.ESCORT:
                    // [QUEST:ESCORT:refugie:zone_securisee:residential]
                    token.targetName = match.Groups[1].Value;
                    token.zoneName = match.Groups[2].Value;
                    if (match.Groups[3].Success)
                        token.zoneName = match.Groups[3].Value;
                    token.zoneType = ParseZoneType(token.zoneName);
                    token.objectType = QuestObjectType.NPC;
                    break;

                case QuestType.TREASURE:
                    // [QUEST:TREASURE:fragment_etoile] — pas de zone, emplacement aléatoire.
                    token.objectName = match.Groups[1].Value;
                    token.zoneName = null;
                    token.zoneType = null;
                    token.objectType = QuestObjectType.Marker;
                    break;

                case QuestType.OBSERVE:
                    // [QUEST:OBSERVE:velociraptor:gue_riviere:boit] — résolu dans IsQuestTokenValid.
                    ObserveQuestRules.Parse(token, match);
                    break;

                case QuestType.HUNT:
                    // [QUEST:HUNT:bear:poste_de_garde] — territoire choisi dans HuntQuestRules.Resolve.
                    HuntQuestRules.Parse(token, match);
                    break;
            }

            // Description provisoire (zone brute de l'IA) ; réécrite par
            // ResolveTargetZone une fois la zone réelle choisie.
            token.description = BuildDescription(token);
            return token;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Erreur parsing token {questType}: {e.Message}");
            return null;
        }
    }
    
    // Helper method to get context around a regex match
    string GetContextAroundMatch(string fullText, int matchIndex, int contextLength)
    {
        int startIndex = Mathf.Max(0, matchIndex - contextLength);
        int length = Mathf.Min(contextLength, matchIndex - startIndex);
        
        if (startIndex >= 0 && startIndex < fullText.Length && length > 0)
        {
            return fullText.Substring(startIndex, length);
        }
        
        return "";
    }
    
    // Helper method to get context after a regex match
    string GetContextAfterMatch(string fullText, int startIndex, int contextLength)
    {
        if (startIndex >= 0 && startIndex < fullText.Length)
        {
            int remainingLength = fullText.Length - startIndex;
            int length = Mathf.Min(contextLength, remainingLength);
            
            if (length > 0)
            {
                return fullText.Substring(startIndex, length);
            }
        }
        
        return "";
    }
    
    public QuestZoneType? ParseZoneType(string zoneName)
	{
	    // Accent-insensitive (the LLM may write "médical" or "medical"); separators kept as '_'.
	    string zoneNameLower = NormalizeForMatch(zoneName).Replace(' ', '_');

	    // Rustic vocabulary of the renamed zones (grange, forge, maison_du_guerisseur...).
	    QuestZoneType? rustic = ZoneIdAliases.TypeForRusticWord(NormalizeForMatch(zoneName));
	    if (rustic != null) return rustic;

	    // Fallback keyword lists below: they also hold the older space-opera words
	    // (vaisseau, reacteur, informatique...) as matching aliases only — saves and
	    // model habits still produce them. Never shown to the player nor the AI.

	    // LABORATORY - Laboratoire
	    if (zoneNameLower.Contains("lab") || zoneNameLower.Contains("scientif") || 
	        zoneNameLower.Contains("recherche") || zoneNameLower.Contains("experience") ||
	        zoneNameLower.Contains("test") || zoneNameLower.Contains("analyse") ||
	        zoneNameLower.Contains("chimie") || zoneNameLower.Contains("biologie") ||
	        zoneNameLower.Contains("physique") || zoneNameLower.Contains("etude") ||
	        zoneNameLower.Contains("sample") || zoneNameLower.Contains("echantillon"))
	        return QuestZoneType.Laboratory;
	    
	    // HANGAR - Zones techniques et vaisseaux
	    if (zoneNameLower.Contains("hangar") || zoneNameLower.Contains("vaisseau") ||
	        zoneNameLower.Contains("ship") || zoneNameLower.Contains("navire") ||
	        zoneNameLower.Contains("dock") || zoneNameLower.Contains("garage") ||
	        zoneNameLower.Contains("reparation") || zoneNameLower.Contains("maintenance") ||
	        zoneNameLower.Contains("moteur") || zoneNameLower.Contains("cargo") ||
	        zoneNameLower.Contains("transport") || zoneNameLower.Contains("vehicule"))
	        return QuestZoneType.Hangar;
	    
	    // MARKET - Commerce et échanges
	    if (zoneNameLower.Contains("marche") || zoneNameLower.Contains("commerce") ||
	        zoneNameLower.Contains("boutique") || zoneNameLower.Contains("magasin") ||
	        zoneNameLower.Contains("vente") || zoneNameLower.Contains("achat") ||
	        zoneNameLower.Contains("echange") || zoneNameLower.Contains("trade") ||
	        zoneNameLower.Contains("vendeur") || zoneNameLower.Contains("marchand") ||
	        zoneNameLower.Contains("bazaar") || zoneNameLower.Contains("market"))
	        return QuestZoneType.Market;
	    
	    // RUINS - Ruines et sites anciens
	    if (zoneNameLower.Contains("ruine") || zoneNameLower.Contains("ancien") || 
	        zoneNameLower.Contains("ruins") || zoneNameLower.Contains("vestige") ||
	        zoneNameLower.Contains("archeologie") || zoneNameLower.Contains("temple") ||
	        zoneNameLower.Contains("monument") || zoneNameLower.Contains("relique") ||
	        zoneNameLower.Contains("artifact") || zoneNameLower.Contains("site") ||
	        zoneNameLower.Contains("prehistoire") || zoneNameLower.Contains("fouille"))
	        return QuestZoneType.Ruins;
	    
	    // SECURITY - Sécurité et contrôle
	    if (zoneNameLower.Contains("secur") || zoneNameLower.Contains("garde") ||
	        zoneNameLower.Contains("police") || zoneNameLower.Contains("patrol") ||
	        zoneNameLower.Contains("surveillance") || zoneNameLower.Contains("controle") ||
	        zoneNameLower.Contains("checkpoint") || zoneNameLower.Contains("prison") ||
	        zoneNameLower.Contains("detention") || zoneNameLower.Contains("defense") ||
	        zoneNameLower.Contains("armurerie") || zoneNameLower.Contains("militaire"))
	        return QuestZoneType.SecurityArea;
	    
	    // STORAGE - Stockage et entrepôts
	    if (zoneNameLower.Contains("stock") || zoneNameLower.Contains("entrepot") || 
	        zoneNameLower.Contains("storage") || zoneNameLower.Contains("depot") ||
	        zoneNameLower.Contains("reserve") || zoneNameLower.Contains("magasin") ||
	        zoneNameLower.Contains("warehouse") || zoneNameLower.Contains("cave") ||
	        zoneNameLower.Contains("container") || zoneNameLower.Contains("cargaison") ||
	        zoneNameLower.Contains("provisions") || zoneNameLower.Contains("ressource"))
	        return QuestZoneType.Storage;
	    
	    // RESIDENTIAL - Zones d'habitation
	    if (zoneNameLower.Contains("resident") || zoneNameLower.Contains("habitation") ||
	        zoneNameLower.Contains("maison") || zoneNameLower.Contains("appartement") ||
	        zoneNameLower.Contains("logement") || zoneNameLower.Contains("quartier") ||
	        zoneNameLower.Contains("domicile") || zoneNameLower.Contains("foyer") ||
	        zoneNameLower.Contains("chambre") || zoneNameLower.Contains("dortoir") ||
	        zoneNameLower.Contains("famille") || zoneNameLower.Contains("civil"))
	        return QuestZoneType.Residential;
	    
	    // ENGINEERING - Ingénierie et machines
	    if (zoneNameLower.Contains("engine") || zoneNameLower.Contains("machine") ||
	        zoneNameLower.Contains("reacteur") || zoneNameLower.Contains("generateur") ||
	        zoneNameLower.Contains("energie") || zoneNameLower.Contains("power") ||
	        zoneNameLower.Contains("turbine") || zoneNameLower.Contains("propulsion") ||
	        zoneNameLower.Contains("technique") || zoneNameLower.Contains("mecanique") ||
	        zoneNameLower.Contains("systeme") || zoneNameLower.Contains("informatique"))
	        return QuestZoneType.Engineering;
	    
	    // BRIDGE - Commandement et contrôle
	    if (zoneNameLower.Contains("pont") || zoneNameLower.Contains("command") ||
	        zoneNameLower.Contains("controle") || zoneNameLower.Contains("bridge") ||
	        zoneNameLower.Contains("capitaine") || zoneNameLower.Contains("navigation") ||
	        zoneNameLower.Contains("pilotage") || zoneNameLower.Contains("operation") ||
	        zoneNameLower.Contains("central") || zoneNameLower.Contains("direction") ||
	        zoneNameLower.Contains("quartier_general") || zoneNameLower.Contains("bureau"))
	        return QuestZoneType.Bridge;
	    
	    // MEDICAL - Soins et médical
	    if (zoneNameLower.Contains("medical") || zoneNameLower.Contains("soin") ||
	        zoneNameLower.Contains("hopital") || zoneNameLower.Contains("infirmerie") ||
	        zoneNameLower.Contains("docteur") || zoneNameLower.Contains("medecin") ||
	        zoneNameLower.Contains("chirurgie") || zoneNameLower.Contains("traitement") ||
	        zoneNameLower.Contains("pharmacie") || zoneNameLower.Contains("guerison") ||
	        zoneNameLower.Contains("urgence") || zoneNameLower.Contains("sante"))
	        return QuestZoneType.MedicalBay;

	    // WILDERNESS - natural landmarks (checked last: the most generic words).
	    string plain = NormalizeForMatch(zoneName);
	    foreach (string word in WildernessKeywords)
	        if (plain.Contains(word))
	            return QuestZoneType.Wilderness;

	    return null;
	}
    
    // ───────────────────────── Résolution de zone ─────────────────────────

    // Mots trop génériques pour identifier une zone citée dans le dialogue.
    private static readonly HashSet<string> ZoneMentionStopWords = new HashSet<string>
    {
        "le", "la", "les", "l", "du", "de", "des", "d", "un", "une", "et",
        "zone", "area", "secteur", "ancien", "ancienne", "anciens", "anciennes",
        "grand", "grande", "petit", "petite", "principal", "principale", "vieux", "vieille"
    };

    /// <summary>
    /// Remplace la zone brute du token (type canonique « ruins », nom
    /// approximatif…) par une QuestZone réelle qui supporte l'objet de quête.
    /// Ordre : 1) nom exact d'une zone ; 2) cible TALK/DELIVERY déjà présente
    /// en scène → sa zone (comme QuestManager) ; 3) zone du bon type citée
    /// dans le dernier échange ; 4) zone du bon type la plus proche du PNJ ;
    /// 5) zone la plus proche supportant l'objet (ancien fallback de
    /// QuestManagerHelper.GetQuestZone). Si le type de zone est inconnu et
    /// aucun nom exact ne correspond, rien n'est résolu : la validation rejette.
    /// </summary>
    void ResolveTargetZone(QuestToken token, Vector3? giverPos, string context)
    {
        if (token.questType == QuestType.TREASURE || !token.objectType.HasValue) return;
        if (QuestZoneManager.Instance == null) return;

        string rawZone = token.zoneName;
        List<QuestZone> candidates = QuestZoneManager.Instance
            .GetZonesSupportingObjectType(token.objectType.Value)
            .Where(z => z != null).ToList();

        // A FETCH asks for a walk: never a zone around the giver, whose spawn points can sit at his feet
        // (BUG-20261215-143706: « ferrures » at La Forge, picked up 2 m from the forger). Kept only if no other zone.
        if (token.questType == QuestType.FETCH && giverPos.HasValue)
        {
            List<QuestZone> far = candidates.Where(z => FlatDistance(z.transform.position, giverPos.Value) >= MinFetchZoneDistance).ToList();
            if (far.Count > 0) candidates = far;
            else if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
                Debug.LogWarning($"[QUEST] FETCH : aucune zone à plus de {MinFetchZoneDistance:F0} m du donneur, zone proche gardée");
        }

        // An EXPLORE sends the player somewhere new (F7 BUG-20261218-115441: « Explorez l'Ancien labyrinthe », a hamlet
        // where he stood): never a place people live in, never one next to the giver. None left: the token is rejected.
        bool explore = token.questType == QuestType.EXPLORE;
        if (explore)
        {
            candidates = candidates.Where(z => !IsInhabited(z)
                && (!giverPos.HasValue || FlatDistance(z.transform.position, giverPos.Value) >= MinExploreZoneDistance)).ToList();
            if (candidates.Count == 0)
            {
                RejectExplore(token, rawZone, "aucun lieu inhabité assez loin du donneur");
                return;
            }
        }

        QuestZone chosen = null;
        string reason = null;

        // 1. Nom exact (accents / casse / underscores ignorés).
        string key = NormalizeForMatch(rawZone);
        if (!string.IsNullOrEmpty(key))
        {
            chosen = candidates.FirstOrDefault(z => NormalizeForMatch(z.zoneName) == key);
            if (chosen != null) reason = "nom exact";
        }

        // 2. Cible TALK/DELIVERY existante : QuestManager la réutilise et
        //    prend la zone la plus proche d'elle — le résumé doit dire pareil.
        if (chosen == null && (token.questType == QuestType.TALK || token.questType == QuestType.DELIVERY))
        {
            GameObject existing = QuestManagerHelper.FindExistingNPCByName(token.targetName);
            if (existing != null)
            {
                chosen = QuestManagerHelper.FindClosestZoneTo(existing.transform.position);
                if (chosen != null) reason = "zone du PNJ cible existant";
            }
        }

        if (chosen == null && token.zoneType.HasValue && candidates.Count > 0)
        {
            List<QuestZone> typed = candidates.Where(z => z.zoneType == token.zoneType.Value).ToList();

            // 3. Zone du bon type citée par le PNJ / le joueur.
            chosen = FindMentionedZone(typed, context, giverPos);
            if (chosen != null) reason = "citée dans le dialogue";

            // 4. Zone du bon type la plus proche du donneur.
            if (chosen == null)
            {
                chosen = ClosestZone(typed, giverPos);
                if (chosen != null) reason = "type " + token.zoneType.Value + ", la plus proche";
            }

            // 5. Aucune zone de ce type ne supporte l'objet : ancien fallback (pas pour EXPLORE : « les ruines »
            //    ne deviennent pas un lieu sauvage au hasard).
            if (chosen == null && explore)
            {
                RejectExplore(token, rawZone, "aucun lieu de ce type inhabité et assez loin");
                return;
            }
            if (chosen == null)
            {
                chosen = ClosestZone(candidates, giverPos);
                if (chosen != null) reason = "aucune zone " + token.zoneType.Value + " ne supporte " + token.objectType.Value + " — fallback";
            }
        }

        // A FETCH whose place the AI made up (no known word): the zone named in the talk, else the nearest one that
        // holds such things (away from the giver), rather than a mission silently lost (BUG-20261218-145345).
        if (chosen == null && !token.zoneType.HasValue && token.questType == QuestType.FETCH && candidates.Count > 0)
        {
            chosen = FindMentionedZone(candidates, context, giverPos) ?? ClosestZone(candidates, giverPos);
            if (chosen != null) reason = "zone inconnue « " + rawZone + " », repli";
        }

        if (chosen == null) return;

        token.zoneName = chosen.zoneName;
        token.zoneType = chosen.zoneType;
        token.description = BuildDescription(token);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log($"[QUEST] Zone résolue : '{rawZone}' → '{chosen.zoneName}' ({chosen.zoneType}) [{reason}]");
    }

    /// <summary>Minimum distance (m, flat) between an EXPLORE giver and the place to explore.</summary>
    const float MinExploreZoneDistance = 80f;
    /// <summary>A hamlet gathering point this close to a zone makes it a lived-in place (m, flat).</summary>
    const float InhabitedZoneReach = 60f;

    /// <summary>People live there: a hamlet bears its id, or a hamlet's fire stands within reach of it.</summary>
    static bool IsInhabited(QuestZone zone)
    {
        if (zone == null) return false;
        string key = NormalizeForMatch(zone.zoneName);
        float reach = Mathf.Max(InhabitedZoneReach, zone.spawnRadius + 20f);
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null) continue;
            if (key.Length > 0 && NormalizeForMatch(HamletStores.KeyOf(h)) == key) return true;
            if (FlatDistance(h.GatheringPoint, zone.transform.position) <= reach) return true;
        }
        return false;
    }

    /// <summary>No zone for this EXPLORE: the zone type is cleared, so <see cref="IsQuestTokenValid"/> rejects it.</summary>
    void RejectExplore(QuestToken token, string rawZone, string why)
    {
        token.zoneType = null;
        if (debugMode || GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log($"[QUEST] EXPLORE '{rawZone}' rejeté : {why}");
    }

    static QuestZone FindMentionedZone(List<QuestZone> zones, string context, Vector3? giverPos)
    {
        if (zones.Count == 0 || string.IsNullOrWhiteSpace(context)) return null;
        string ctx = " " + NormalizeForMatch(context) + " ";

        QuestZone best = null;
        int bestScore = 0;
        float bestDist = float.MaxValue;
        foreach (QuestZone z in zones)
        {
            string name = NormalizeForMatch(z.zoneName);
            if (string.IsNullOrEmpty(name)) continue;

            int score;
            if (ctx.Contains(" " + name + " "))
                score = 100 + name.Length;              // nom complet cité
            else
                score = name.Split(' ').Count(w => w.Length >= 4
                        && !ZoneMentionStopWords.Contains(w)
                        && ctx.Contains(" " + w + " ")); // mot distinctif cité

            if (score <= 0) continue;
            float dist = giverPos.HasValue ? (z.transform.position - giverPos.Value).sqrMagnitude : 0f;
            if (score > bestScore || (score == bestScore && dist < bestDist))
            {
                best = z; bestScore = score; bestDist = dist;
            }
        }
        return best;
    }

    /// <summary>Minimum distance (m, flat) between a FETCH quest-giver and the zone where the items appear.</summary>
    const float MinFetchZoneDistance = 80f;

    static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f; b.y = 0f;
        return Vector3.Distance(a, b);
    }

    static QuestZone ClosestZone(List<QuestZone> zones, Vector3? pos)
    {
        if (zones.Count == 0) return null;
        if (!pos.HasValue) return zones[Random.Range(0, zones.Count)];
        return zones.OrderBy(z => (z.transform.position - pos.Value).sqrMagnitude).First();
    }

    /// <summary>Minuscules, sans accents, ponctuation/underscores → espaces.</summary>
    public static string NormalizeForMatch(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        string decomposed = s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    // ───────────────────────── Description de quête ─────────────────────────

    /// <summary>
    /// Description stockée (donnée) : noms bruts snake_case, zone réelle.
    /// FETCH garde le format « Trouvez N objet dans … » attendu par
    /// NPCQuestTurnIn.ExtractObjectNameFromDescription / SaveGameManager.
    /// </summary>
    public static string BuildDescription(QuestToken token)
    {
        return ComposeSentence(token, false);
    }

    /// <summary>
    /// Phrase affichée au joueur (résumé « MISSION PROPOSÉE ») : noms formatés
    /// par TextFormatter.FormatName, accord singulier/pluriel de la quantité.
    /// </summary>
    public static string BuildDisplaySummary(QuestToken token)
    {
        return ComposeSentence(token, true);
    }

    static string ComposeSentence(QuestToken t, bool display)
    {
        string obj = display ? TextFormatter.FormatName(t.objectName) : t.objectName;
        string target = display ? TextFormatter.FormatName(t.targetName) : t.targetName;
        string zone = display ? QuestZone.DisplayNameFor(t.zoneName) : t.zoneName;
        // « la zone X » : formulation neutre en genre, valable pour tout nom de zone.
        string inZone = string.IsNullOrEmpty(t.zoneName) ? "" : " dans la zone " + zone;

        switch (t.questType)
        {
            case QuestType.FETCH:
                // Agreement in the stored description too (journal title: « Trouvez 1 ferrure », not « 1 ferrures »).
                return $"Trouvez {t.quantity} {InflectFrenchNoun(display ? obj : obj?.Replace('_', ' '), t.quantity)}{inZone}";
            case QuestType.DELIVERY:
                return $"Livrez {obj} à {target}{inZone}";
            case QuestType.EXPLORE:
                return $"Explorez la zone {zone}";
            case QuestType.TALK:
                return $"Parlez à {target}{inZone}";
            case QuestType.INTERACT:
                return $"Interagissez avec {obj}{inZone}";
            case QuestType.ESCORT:
                return $"Escortez {target} jusqu'à la zone {zone}";
            case QuestType.TREASURE:
                string planet = (WorldLore.Instance != null && WorldLore.Instance.HasPlanetName)
                    ? WorldLore.Instance.PlanetName
                    : "la planète";
                return $"Déterrez {obj} quelque part sur {planet}";
            case QuestType.OBSERVE:
                return ObserveQuestRules.Sentence(t, display);
            case QuestType.GUIDED:
                return t.description ?? string.Empty; // scripted text (GuidedStartSteps)
            case QuestType.HUNT:
                return HuntQuestRules.Sentence(t);
            default:
                return obj ?? target ?? zone ?? string.Empty;
        }
    }

    // Noms singuliers terminés par s/x/z (invariables).
    private static readonly HashSet<string> InvariantNouns = new HashSet<string>
    {
        "corps", "virus", "fils", "jus", "bras", "os", "tas", "pas", "mois", "poids",
        "repas", "ananas", "cactus", "lotus", "humus", "silex", "onyx", "index",
        "phenix", "phénix", "prix", "croix", "voix", "noix", "choix", "paix", "flux",
        "gaz", "quartz", "nez", "riz", "colis", "radis", "tapis", "puits", "relais",
        "bois", "verglas", "matelas", "plexus", "fracas", "lilas", "souris", "avis"
    };

    /// <summary>
    /// Accorde le nom (tête = premier mot) avec la quantité. Heuristique
    /// française simple : « Inscriptions » ×1 → « Inscription »,
    /// « Cheval de trait » ×3 → « Chevaux de trait ».
    /// </summary>
    public static string InflectFrenchNoun(string noun, int quantity)
    {
        if (string.IsNullOrEmpty(noun)) return noun;
        int sp = noun.IndexOf(' ');
        string head = sp < 0 ? noun : noun.Substring(0, sp);
        string tail = sp < 0 ? "" : noun.Substring(sp);
        string lower = head.ToLowerInvariant();
        if (InvariantNouns.Contains(lower) || head.Length < 3) return noun;

        if (quantity <= 1)
        {
            if (lower.EndsWith("eaux") || lower.EndsWith("eux") || lower.EndsWith("oux") || lower.EndsWith("yaux"))
                head = head.Substring(0, head.Length - 1);
            else if (lower.EndsWith("aux"))
                head = head.Substring(0, head.Length - 3) + "al";
            else if (lower.EndsWith("s") && !lower.EndsWith("ss") && head.Length > 3)
                head = head.Substring(0, head.Length - 1);
        }
        else
        {
            if (lower.EndsWith("s") || lower.EndsWith("x") || lower.EndsWith("z")) { }
            else if (lower.EndsWith("al") && lower != "bal" && lower != "festival" && lower != "carnaval" && lower != "chacal" && lower != "recital" && lower != "regal")
                head = head.Substring(0, head.Length - 2) + "aux";
            else if ((lower.EndsWith("au") || lower.EndsWith("eu")) && lower != "pneu" && lower != "bleu")
                head += "x";
            else
                head += "s";
        }
        return head + tail;
    }

    // Validation sémantique d'un token de quête. Empêche un token bien formé
    // mais absurde de devenir une vraie quête : le parsing contraint la FORME,
    // cette validation contraint le SENS. Filet de sécurité déterministe,
    // indépendant du modèle d'IA (cf. SPEC_LLM_local.md).
    bool IsQuestTokenValid(QuestToken token)
    {
        // OBSERVE : règles propres (espèce présente sur la planète, zone où
        // elle vit sinon n'importe où, comportement faisable sinon aucun).
        if (token.questType == QuestType.OBSERVE)
            return ObserveQuestRules.Resolve(token);

        // 1. La zone doit être reconnue. ParseZoneType est volontairement
        //    généreux : un résultat null signale une zone réellement inconnue.
        //    TREASURE est exempté : son emplacement est aléatoire, sans zone.
        if (token.questType != QuestType.TREASURE && token.zoneType == null)
        {
            if (debugMode)
                Debug.LogWarning($"[QuestTokenDetector] Token rejeté — zone inconnue : '{token.zoneName}' ({token.questType})");
            return false;
        }

        // 1bis. FETCH : refuser les noms d'objet generiques de type "objet",
        //       "chose"... (l'IA doit nommer un vrai item, sinon la quete
        //       devient "Trouvez 1 objet dans market" et le joueur ne sait
        //       pas quoi chercher).
        if (token.questType == QuestType.FETCH)
        {
            string objName = NormalizeName(token.objectName);
            if (string.IsNullOrEmpty(objName))
            {
                if (debugMode)
                    Debug.LogWarning("[QuestTokenDetector] Token FETCH rejete — objectName vide");
                return false;
            }
            if (GenericObjectNames.Contains(objName))
            {
                if (debugMode)
                    Debug.LogWarning($"[QuestTokenDetector] Token FETCH rejete — objectName generique '{token.objectName}' (placeholder, pas un vrai nom)");
                return false;
            }
        }

        // 2. Le destinataire d'une DELIVERY / TALK / ESCORT doit être un
        //    personnage, pas un lieu. On rejette si le nom de cible est
        //    exactement un identifiant de zone : c'est le cas du token foireux
        //    [QUEST:DELIVERY:baleines:hangar:market], où « hangar » atterrit en
        //    destinataire et fait spawner un PNJ nommé « hangar ».
        if (token.questType == QuestType.DELIVERY
            || token.questType == QuestType.TALK
            || token.questType == QuestType.ESCORT)
        {
            string target = (token.targetName ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(target))
            {
                if (debugMode)
                    Debug.LogWarning($"[QuestTokenDetector] Token rejeté — destinataire vide ({token.questType})");
                return false;
            }

            if (KnownZoneIds.Contains(target.ToLowerInvariant()))
            {
                if (debugMode)
                    Debug.LogWarning($"[QuestTokenDetector] Token rejeté — le destinataire '{token.targetName}' est un lieu, pas un personnage ({token.questType})");
                return false;
            }

            // 3. Un destinataire qui porte le nom d'un PNJ déjà présent dans la
            //    scène est désormais accepté : QuestManager.CreateTalkQuest /
            //    CreateDeliveryQuest le réutilisent comme cible au lieu de
            //    spawner un doublon. On garde juste un log informatif.
            if (debugMode && MatchesExistingNPC(target))
            {
                Debug.Log($"[QuestTokenDetector] '{token.targetName}' existe déjà — sera réutilisé comme cible ({token.questType})");
            }
        }

        return true;
    }

    // Vrai si un PNJ portant ce nom existe déjà dans la scène. Empêche les
    // quêtes TALK/DELIVERY de spawner un doublon d'un PNJ déjà présent.
    // Delegue a FindExistingNPCByName pour partager le matching fuzzy
    // (exact + last-name) avec le code de reuse cote QuestManager.
    static bool MatchesExistingNPC(string name)
    {
        return QuestManagerHelper.FindExistingNPCByName(name) != null;
    }

    static string NormalizeName(string s)
    {
        return (s ?? string.Empty).Trim().ToLowerInvariant().Replace('_', ' ');
    }
    
    // Nettoie le message en retirant les tokens (pour l'affichage au joueur)
    public string CleanMessageFromTokens(string aiMessage)
    {
        string cleanedMessage = aiMessage;
        
        foreach (var pattern in tokenPatterns.Values)
        {
            cleanedMessage = Regex.Replace(cleanedMessage, pattern, "", RegexOptions.IgnoreCase);
        }
        
        // Nettoie les espaces multiples
        cleanedMessage = Regex.Replace(cleanedMessage, @"\s+", " ").Trim();
        
        return cleanedMessage;
    }
    
    // Méthode pour tester le système
    [ContextMenu("Test Token Detection")]
    public void TestTokenDetection()
    {
        string testMessage = @"Ah, parfait timing ! J'ai justement besoin d'aide. 
        [QUEST:FETCH:racine_de_braise:herboristerie:2] 
        Pourriez-vous me rapporter ces racines ? Elles sont essentielles pour mes remèdes.
        [QUEST:TALK:apprentie_herboriste:herboristerie]
        Aussi, mon apprentie a des informations importantes à vous transmettre.";
        
        List<QuestToken> tokens = DetectQuestTokens(testMessage);
        string cleanMessage = CleanMessageFromTokens(testMessage);
        
        Debug.Log($"Message nettoyé: {cleanMessage}");
        Debug.Log($"Quêtes détectées: {tokens.Count}");
    }
}
