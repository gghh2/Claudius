using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Weapon HUD (SPEC_survie §1.9), shown only with a weapon in hand: a small reticle at the
/// screen centre (the aim of <see cref="PlayerWeapon"/>), a draw / wind-up bar under it while
/// charging the bow or the spear, and bottom right the weapon's icon, name and ammunition.
/// Self-bootstrapped in the Game scene; own constant-pixel canvas, no raycasts; hidden under
/// full-screen panels (<see cref="UnifiedUIManager.HudShouldHide"/>). Placeholder layout,
/// to be restyled by the UI agent.
/// </summary>
public class WeaponHUD : MonoBehaviour
{
    const float ReticleSize = 18f;
    const float ChargeWidth = 46f;
    static readonly Vector2 PanelOffset = new Vector2(-14f, 14f);

    public static WeaponHUD Instance { get; private set; }

    CanvasGroup root;
    Image reticle;
    RectTransform chargeFill;
    RectTransform chargeTrack;
    CanvasGroup chargeGroup;
    Image icon;
    TextMeshProUGUI label;
    WeaponDefinition shownWeapon;
    int shownAmmo = int.MinValue;
    bool shownThrown;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Instance != null || scene.name != SceneNames.Game) return;
        new GameObject("WeaponHUD").AddComponent<WeaponHUD>();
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

    // LateUpdate, after CameraFollow placed the camera (its order is -50): the aim point was computed
    // in PlayerWeapon.Update with last frame's camera, so projecting it with this frame's camera slid
    // the reticle sideways while strafing (Q/D), by one frame of motion (BUG-20261215-222641).
    void LateUpdate()
    {
        PlayerWeapon w = PlayerRegistry.LocalWeapon;
        WeaponDefinition def = w != null ? w.Equipped : null;
        bool visible = def != null && !UnifiedUIManager.HudShouldHide(false)
                       && (PlayerRegistry.LocalVitals == null || !PlayerRegistry.LocalVitals.IsDead);
        root.alpha = Mathf.MoveTowards(root.alpha, visible ? 1f : 0f, Time.unscaledDeltaTime * 6f);
        if (def == null) { shownWeapon = null; return; }

        int ammo = w.AmmoCount(def);
        if (def != shownWeapon || ammo != shownAmmo || w.SpearThrown != shownThrown)
        {
            shownWeapon = def;
            shownAmmo = ammo;
            shownThrown = w.SpearThrown;
            UIIcons.SetSprite(icon, UIIcons.ForItem(def.id));
            string extra = ammo >= 0 ? "  <size=80%>" + ammo + " " + AmmoLabel(def, ammo) + "</size>"
                         : def.kind == WeaponKind.Spear && w.SpearThrown ? "  <size=80%>(lancée)</size>" : "";
            label.text = def.displayName + extra;
        }

        // Reticle on the aim point (the high follow camera does not aim through the screen centre).
        // In first person the eye is the aim origin: the reticle stays at the screen centre
        // (projecting the aim point, computed before the camera moves, made it lag and jump).
        Camera cam = Camera.main;
        CameraFollow follow = cam != null ? cam.GetComponent<CameraFollow>() : null;
        bool centred = cam == null || (follow != null && follow.IsFirstPerson);
        if (!centred) w.RefreshAimPoint(); // same camera pose as the projection below
        Vector2 aimVp = InteractionAim.AimViewport;
        Vector3 sp = centred ? new Vector3(Screen.width * aimVp.x, Screen.height * aimVp.y, 1f) : cam.WorldToScreenPoint(w.AimPoint);
        bool front = sp.z > 0f;
        if (front)
        {
            Vector2 offset = new Vector2(sp.x - Screen.width * 0.5f, sp.y - Screen.height * 0.5f);
            reticle.rectTransform.anchoredPosition = offset;
            chargeTrack.anchoredPosition = offset + new Vector2(0f, -22f);
        }
        reticle.gameObject.SetActive(front);

        float c = w.Charge;
        chargeGroup.alpha = c > 0.01f ? 1f : 0f;
        chargeFill.anchorMax = new Vector2(c, 1f);
        // The reticle tightens as the bow is drawn.
        reticle.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.15f, 0.75f, c);
    }

    static string AmmoLabel(WeaponDefinition def, int n)
    {
        string name = ConsumableCatalog.DisplayName(def.ammoId).ToLowerInvariant();
        return n > 1 && !name.EndsWith("s") ? name + "s" : name;
    }

    // ===== Build =====

    void Build()
    {
        UITheme theme = UITheme.Current;
        var cgo = new GameObject("WeaponHUDCanvas");
        cgo.transform.SetParent(transform, false);
        Canvas canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;
        cgo.AddComponent<CanvasScaler>();
        cgo.AddComponent<DedicatedCanvas>();
        root = cgo.AddComponent<CanvasGroup>();
        root.blocksRaycasts = false;
        root.interactable = false;
        root.alpha = 0f;

        // Reticle: a thin ring made of four ticks around a dot.
        var rgo = new GameObject("Reticle", typeof(RectTransform));
        rgo.transform.SetParent(cgo.transform, false);
        reticle = rgo.AddComponent<Image>();
        reticle.raycastTarget = false;
        reticle.color = new Color(1f, 1f, 1f, 0f); // container only
        Vector2 centre = new Vector2(0.5f, 0.5f);
        UIThemeApplier.Place(reticle.rectTransform, centre, centre, centre, Vector2.zero, new Vector2(ReticleSize, ReticleSize));
        Tick(rgo.transform, new Vector2(0f, 0f), new Vector2(3f, 3f));
        Tick(rgo.transform, new Vector2(0f, ReticleSize * 0.5f), new Vector2(2f, 5f));
        Tick(rgo.transform, new Vector2(0f, -ReticleSize * 0.5f), new Vector2(2f, 5f));
        Tick(rgo.transform, new Vector2(ReticleSize * 0.5f, 0f), new Vector2(5f, 2f));
        Tick(rgo.transform, new Vector2(-ReticleSize * 0.5f, 0f), new Vector2(5f, 2f));

        // Charge bar under the reticle.
        var bar = new GameObject("Charge", typeof(RectTransform));
        bar.transform.SetParent(cgo.transform, false);
        Image track = bar.AddComponent<Image>();
        track.raycastTarget = false;
        track.color = new Color(1f, 1f, 1f, 0.18f);
        UIThemeApplier.Place(track.rectTransform, centre, centre, centre, new Vector2(0f, -22f), new Vector2(ChargeWidth, 4f));
        chargeTrack = track.rectTransform;
        chargeGroup = bar.AddComponent<CanvasGroup>();
        chargeGroup.alpha = 0f;
        var fill = new GameObject("Fill", typeof(RectTransform));
        fill.transform.SetParent(bar.transform, false);
        Image fimg = fill.AddComponent<Image>();
        fimg.raycastTarget = false;
        fimg.color = theme.accentWarning;
        chargeFill = fimg.rectTransform;
        UIThemeApplier.Stretch(chargeFill);
        chargeFill.anchorMax = new Vector2(0f, 1f);

        // Weapon card, bottom right.
        var card = new GameObject("WeaponCard", typeof(RectTransform));
        card.transform.SetParent(cgo.transform, false);
        Image bg = card.AddComponent<Image>();
        bg.raycastTarget = false;
        theme.StyleCard(bg, theme.hudColor);
        Vector2 br = new Vector2(1f, 0f);
        UIThemeApplier.Place(bg.rectTransform, br, br, br, PanelOffset, new Vector2(320f, 40f));
        icon = UIIcons.CreateImage(card.transform, null, 30f, "Icon");
        UIThemeApplier.Place(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(6f, 0f), new Vector2(30f, 30f));
        label = theme.CreateText(card.transform, "Label", UITextRole.Body);
        label.raycastTarget = false;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        UIThemeApplier.Place(label.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f),
            new Vector2(44f, 0f), new Vector2(-50f, 0f));
    }

    static void Tick(Transform parent, Vector2 position, Vector2 size)
    {
        var go = new GameObject("Tick", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.raycastTarget = false;
        img.color = new Color(1f, 1f, 1f, 0.85f);
        Vector2 c = new Vector2(0.5f, 0.5f);
        UIThemeApplier.Place(img.rectTransform, c, c, c, position, size);
    }
}
