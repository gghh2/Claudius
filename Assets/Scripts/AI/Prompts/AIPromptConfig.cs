using UnityEngine;

[CreateAssetMenu(fileName = "AIPromptConfig", menuName = "AI/Prompt Configuration")]
public class AIPromptConfig : ScriptableObject
{
    [Header("🎭 Personnalité du PNJ")]  // ← Changé !
    [TextArea(3, 6)]
    public string npcPersonality = "Description de la personnalité spécifique de ce PNJ";
    
    [Header("📜 Instructions Globales")]  // ← Pour TOUS les PNJs
    [TextArea(5, 10)]
    public string globalInstructions = @"INSTRUCTIONS IMPORTANTES:
- Incarnez ce personnage de manière cohérente
- Répondez TOUJOURS en français
- Gardez vos réponses courtes (1-3 phrases maximum)";
    
    [Header("🎯 Système de Quêtes")]
    [Tooltip("NON UTILISÉ (architecture B2) : les quêtes sont décidées par l'appel d'analyse de AIDialogueManager, jamais par le PNJ.")]
    [TextArea(10, 20)]
    public string questInstructions = "...";
    
    [Header("💬 Dialogues et Exemples Spécifiques")]  // ← Plus clair !
    [Tooltip("Envoyé au modèle dans le prompt de chat (exemples de ton du rôle). Jamais de token [QUEST:...] : s'il y en a un, le bloc est ignoré.")]
    [TextArea(10, 20)]
    public string roleSpecificExamples = "Exemples de dialogues pour CE rôle particulier";
}