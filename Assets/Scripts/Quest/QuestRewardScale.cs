using UnityEngine;

/// <summary>
/// Barème de récompenses des quêtes. Le jeu fixe les montants — l'IA reste
/// vague et ne cite jamais de chiffre. À ajuster ici uniquement.
/// </summary>
public static class QuestRewardScale
{
    public const int FETCH_BASE = 30;
    public const int FETCH_PER_ITEM = 15;
    public const int DELIVERY = 75;
    public const int EXPLORE = 60;
    public const int TALK = 40;
    public const int INTERACT = 50;
    public const int ESCORT = 100;
    public const int TREASURE = 200;
    public const int OBSERVE = 70;
    /// <summary>Each step of the guided start (modest: the final gift is the mentor's spear).</summary>
    public const int GUIDED = 20;
    /// <summary>Killing the beast that prowls around a hamlet and bringing its proof (HuntQuestRules): dangerous work.</summary>
    public const int HUNT = 120;

    // Primes du carnet de faune (versées une seule fois : le carnet sait déjà
    // ce qui est noté). Pas de prime pour un nouveau lieu ni une meilleure esquisse.
    /// <summary>Première observation d'une espèce (à l'œil ou au scanner), comportements vus inclus.</summary>
    public const int FAUNA_NEW_SPECIES = 15;
    /// <summary>Comportement noté pour la première fois sur une espèce déjà connue.</summary>
    public const int FAUNA_NEW_BEHAVIOUR = 5;

    /// <summary>
    /// Calcule la récompense d'une quête terminée. Retourne un montant
    /// positif ; 0 si le type n'est pas reconnu.
    /// </summary>
    public static int GetReward(QuestType type, int quantity)
    {
        int q = Mathf.Max(1, quantity);
        switch (type)
        {
            case QuestType.FETCH:    return FETCH_BASE + FETCH_PER_ITEM * q;
            case QuestType.DELIVERY: return DELIVERY;
            case QuestType.EXPLORE:  return EXPLORE;
            case QuestType.TALK:     return TALK;
            case QuestType.INTERACT: return INTERACT;
            case QuestType.ESCORT:   return ESCORT;
            case QuestType.TREASURE: return TREASURE;
            case QuestType.OBSERVE:  return OBSERVE;
            case QuestType.GUIDED:   return GUIDED;
            case QuestType.HUNT:     return HUNT;
            default:                 return 0;
        }
    }
}
