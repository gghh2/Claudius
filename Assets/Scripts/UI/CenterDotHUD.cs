using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Aim dot (BUG-20261215-230442): a small white dot with a light dark outline on the aim point
/// (<see cref="InteractionAim.AimViewport">: screen centre in first person, above it in third person), to aim at what is picked up, gathered or talked to. Hidden under panels (and the
/// shop, the reading page), while dead, and while a weapon is in hand (the <see cref="WeaponHUD"/>
/// reticle takes its place). Option « Point de visée au centre » (<see cref="GameSettings.ShowCenterDot"/>).
/// Self-bootstrapped in the Game scene; own constant-pixel canvas, no raycasts.
/// </summary>
public class CenterDotHUD : MonoBehaviour
{
    const float DotSize = 3f;
    const float OutlineSize = 5f;

    public static CenterDotHUD Instance { get; private set; }

    CanvasGroup root;
    RectTransform[] marks;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Instance != null || scene.name != SceneNames.Game) return;
        new GameObject("CenterDotHUD").AddComponent<CenterDotHUD>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Build();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void LateUpdate()
    {
        root.alpha = Visible() ? 1f : 0f;
        // On the aim point (InteractionAim.AimViewport), never elsewhere: the dot does not lie.
        Vector2 v = InteractionAim.AimViewport;
        foreach (RectTransform m in marks) { m.anchorMin = v; m.anchorMax = v; }
    }

    static bool Visible()
    {
        if (!GameSettings.ShowCenterDot) return false;
        if (Camera.main == null) return false;
        if (UnifiedUIManager.HudShouldHide(false)) return false;
        if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) return false;
        if (ReaderPanel.Instance != null && ReaderPanel.Instance.IsOpen) return false;
        if (PlayerRegistry.LocalVitals != null && PlayerRegistry.LocalVitals.IsDead) return false;
        // A weapon in hand: the weapon reticle is shown instead (no double mark).
        if (PlayerRegistry.LocalWeapon != null && PlayerRegistry.LocalWeapon.Equipped != null) return false;
        return true;
    }

    void Build()
    {
        var cgo = new GameObject("CenterDotCanvas");
        cgo.transform.SetParent(transform, false);
        Canvas canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 89; // under the weapon HUD and the survival HUD
        cgo.AddComponent<CanvasScaler>(); // constant pixel size
        cgo.AddComponent<DedicatedCanvas>();
        root = cgo.AddComponent<CanvasGroup>();
        root.blocksRaycasts = false;
        root.interactable = false;
        root.alpha = 0f;

        marks = new[]
        {
            Square(cgo.transform, "DotOutline", OutlineSize, new Color(0f, 0f, 0f, 0.45f)),
            Square(cgo.transform, "Dot", DotSize, new Color(1f, 1f, 1f, 0.9f)),
        };
    }

    static RectTransform Square(Transform parent, string name, float size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.raycastTarget = false;
        img.color = color;
        Vector2 centre = new Vector2(0.5f, 0.5f);
        UIThemeApplier.Place(img.rectTransform, centre, centre, centre, Vector2.zero, new Vector2(size, size));
        return img.rectTransform;
    }
}
