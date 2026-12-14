using UnityEngine;

/// <summary>
/// Utilitaires partages par les composants de creature (os du squelette,
/// echelle du corps, filtrage de ses propres colliders).
/// </summary>
public static class CreatureRig
{
    /// <summary>Cherche un os par son nom exact dans toute la hierarchie (null si absent).</summary>
    public static Transform FindBone(Transform root, string boneName)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == boneName) return t;
        return null;
    }

    /// <summary>
    /// Echelle du corps : les vitesses et portees des creatures sont exprimees
    /// a l'echelle 1 (vitesse des clips) puis multipliees par cette valeur.
    /// </summary>
    public static float BodyScale(Transform root) => Mathf.Max(0.01f, root.lossyScale.y);
}
