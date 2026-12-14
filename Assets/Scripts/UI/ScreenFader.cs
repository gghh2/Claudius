using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Fondu plein ecran (noir par defaut) au-dessus de toute l'UI. Se cree tout
/// seul au premier appel (Canvas overlay a sortingOrder tres haut, persistant
/// entre les scenes) : rien a placer dans la scene.
///
/// Utilise le temps non mis a l'echelle : fonctionne meme si Time.timeScale = 0.
/// Le fondu tourne sur ce composant persistant : il n'est pas interrompu si
/// l'appelant est detruit, et un chargement de scene remet l'ecran a nu.
/// Usage : <c>yield return ScreenFader.Instance.FadeOut(0.5f);</c>
/// </summary>
public class ScreenFader : MonoBehaviour
{
    const int SortingOrder = 32000;

    static ScreenFader instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    /// <summary>Instance unique, creee a la demande.</summary>
    public static ScreenFader Instance
    {
        get
        {
            if (instance == null) instance = Create();
            return instance;
        }
    }

    CanvasGroup group;
    Image overlay;

    /// <summary>Opacite courante du voile (0 = transparent, 1 = ecran noir).</summary>
    public float Alpha => group != null ? group.alpha : 0f;

    static ScreenFader Create()
    {
        var go = new GameObject("ScreenFader");
        DontDestroyOnLoad(go);

        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;

        var fader = go.AddComponent<ScreenFader>();
        fader.group = go.AddComponent<CanvasGroup>();
        fader.group.alpha = 0f;
        fader.group.interactable = false;
        fader.group.blocksRaycasts = false;

        var imageGo = new GameObject("Overlay", typeof(RectTransform));
        imageGo.transform.SetParent(go.transform, false);
        var rect = (RectTransform)imageGo.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        fader.overlay = imageGo.AddComponent<Image>();
        fader.overlay.color = Color.black;
        fader.overlay.raycastTarget = true;
        return fader;
    }

    void OnEnable()  { SceneManager.sceneLoaded += OnSceneLoaded; }
    void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    // Filet de securite : un fondu interrompu par un changement de scene
    // (retour au menu pendant un respawn...) ne doit pas laisser l'ecran noir.
    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        StopAllCoroutines();
        group.alpha = 0f;
        group.blocksRaycasts = false;
    }

    /// <summary>Assombrit l'ecran jusqu'au noir complet (couleur noire par defaut).</summary>
    public Coroutine FadeOut(float duration, Color? color = null)
    {
        overlay.color = color ?? Color.black;
        return StartFade(1f, duration);
    }

    /// <summary>Revele l'ecran.</summary>
    public Coroutine FadeIn(float duration)
    {
        return StartFade(0f, duration);
    }

    Coroutine StartFade(float target, float duration)
    {
        StopAllCoroutines(); // un nouveau fondu remplace le precedent
        return StartCoroutine(FadeTo(target, duration));
    }

    IEnumerator FadeTo(float target, float duration)
    {
        // Bloque les clics pendant le fondu et tant que l'ecran est voile.
        group.blocksRaycasts = true;
        float start = group.alpha;
        float elapsed = 0f;
        while (elapsed < duration && duration > 0f)
        {
            elapsed += Time.unscaledDeltaTime;
            group.alpha = Mathf.Lerp(start, target, Mathf.SmoothStep(0f, 1f, elapsed / duration));
            yield return null;
        }
        group.alpha = target;
        group.blocksRaycasts = target > 0f;
    }
}
