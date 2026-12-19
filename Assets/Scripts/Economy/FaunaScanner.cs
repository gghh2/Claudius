using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Everything a scan learned about one creature (payload of FaunaScanner.OnCreatureScanned).</summary>
public struct FaunaScanResult
{
    public CreatureBrain creature;
    public Transform transform;
    public CreatureSpeciesId species;
    /// <summary>Player-to-creature distance at scan time (m).</summary>
    public float distance;
    /// <summary>World position of the creature at scan time.</summary>
    public Vector3 position;
    /// <summary>The creature currently perceives the player (sees them, or saw them in the last few seconds).</summary>
    public bool awareOfPlayer;
    /// <summary>Hunting (alert, chase or attack), whatever the prey.</summary>
    public bool isHunting;
    /// <summary>Time.time of the scan.</summary>
    public float time;
}

/// <summary>
/// "guide_du_naturaliste" equipment, the « carnet du naturaliste » since 2026-12-18 (formerly scanner_faune): pressing the key identifies the creature closest
/// to the centre of the view (within range) and shows its name and distance
/// in a small HUD readout under the credits display.
///
/// Hook for a future fauna notebook: subscribe to <see cref="OnCreatureScanned"/>
/// (fired on every successful scan) instead of reading the HUD.
/// Installed on the player by EquipmentEffects; inactive unless owned.
/// </summary>
public class FaunaScanner : MonoBehaviour
{
    /// <summary>Raised on every successful scan (fauna notebook hook).</summary>
    public static event Action<FaunaScanResult> OnCreatureScanned;

    [Tooltip("A creature that saw the player less than this many seconds ago still counts as aware.")]
    public float awarenessMemory = 3f;

    public KeyCode scanKey = KeyCode.N;
    public float range = 120f;
    [Tooltip("Half-angle of the scan cone around the camera's view direction (degrees).")]
    public float coneHalfAngle = 30f;
    public float readoutDuration = 4f;
    public float cooldown = 0.5f;

    TextMeshProUGUI readout;
    CanvasGroup readoutGroup;
    float readoutTimer;
    float cooldownTimer;

    void Update()
    {
        cooldownTimer -= Time.unscaledDeltaTime;
        UpdateReadoutFade();

        if (!GameInput.Down(GameAction.Identify, scanKey) || cooldownTimer > 0f) return;
        if (PlayerRegistry.LocalEquipment == null || !PlayerRegistry.LocalEquipment.Has(EquipmentCatalog.NaturalistGuide)) return;
        if (UIInputUtils.IsTypingInInputField()) return;
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay()) return;
        if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) return;

        cooldownTimer = cooldown;
        Scan();
    }

    void Scan()
    {
        var cam = Camera.main;
        Vector3 origin = transform.position;
        Vector3 viewDir = cam != null ? cam.transform.forward : transform.forward;
        viewDir.y = 0f;
        if (viewDir.sqrMagnitude < 1e-4f) viewDir = transform.forward;
        viewDir.Normalize();

        CreatureBrain best = null;
        float bestScore = float.MaxValue, bestDistance = 0f;
        foreach (var creature in CreatureBrain.Active)
        {
            if (creature == null || !creature.isActiveAndEnabled) continue;
            if (creature.Life != null && creature.Life.IsDead) continue;
            Vector3 to = creature.transform.position - origin;
            float distance = to.magnitude;
            if (distance > range || distance < 0.01f) continue;
            Vector3 flat = new Vector3(to.x, 0f, to.z);
            float angle = flat.sqrMagnitude > 1e-4f ? Vector3.Angle(viewDir, flat) : 0f;
            if (angle > coneHalfAngle) continue;
            // Favour what the player is aiming at, then what is close.
            float score = angle / coneHalfAngle + distance / range;
            if (score < bestScore) { bestScore = score; best = creature; bestDistance = distance; }
        }

        if (best == null)
        {
            ShowReadout("<color=#8fa3b0>Carnet : aucune créature reconnue</color>");
            return;
        }

        var species = CreatureSpecies.Identify(best);
        string name = species == CreatureSpeciesId.Unknown ? "Créature inconnue" : Capitalize(CreatureSpecies.SingularName(species));
        bool aware = IsAwareOfPlayer(best);
        string mood = best.IsHunting ? "  <color=#ff7a6b>en chasse</color>"
                    : aware ? "  <color=#ffd36b>vous a repéré</color>" : "";
        string nameHex = ColorUtility.ToHtmlStringRGB(UITheme.Current.accentFauna);
        ShowReadout($"<color=#{nameHex}>{name}</color>  {Mathf.RoundToInt(bestDistance)} m{mood}");

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[FaunaScanner] {species} at {bestDistance:N0} m ({best.name})");
        OnCreatureScanned?.Invoke(new FaunaScanResult
        {
            creature = best,
            transform = best.transform,
            species = species,
            distance = bestDistance,
            position = best.transform.position,
            awareOfPlayer = aware,
            isHunting = best.IsHunting,
            time = Time.time
        });
    }

    bool IsAwareOfPlayer(CreatureBrain creature)
    {
        var perception = creature.GetComponent<CreaturePerception>();
        if (perception == null || perception.Target == null || !perception.Target.IsPlayer) return false;
        return perception.CanSeeTarget || perception.TimeSinceSeen < awarenessMemory;
    }

    static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1);

    // --- HUD readout (own sub-Canvas, under the credits HUD) ---

    void ShowReadout(string text)
    {
        if (readout == null) BuildReadout();
        readout.text = text;
        readoutTimer = readoutDuration;
        readoutGroup.alpha = 1f;
    }

    void UpdateReadoutFade()
    {
        if (readoutGroup == null || readoutTimer <= 0f) return;
        readoutTimer -= Time.unscaledDeltaTime;
        readoutGroup.alpha = Mathf.Clamp01(readoutTimer / 0.6f);
    }

    void BuildReadout()
    {
        var cgo = new GameObject("FaunaScannerCanvas");
        cgo.transform.SetParent(transform, false);
        var canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;
        cgo.AddComponent<CanvasScaler>();
        cgo.AddComponent<DedicatedCanvas>();

        var go = new GameObject("ScannerReadout");
        go.transform.SetParent(cgo.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-15f, CreditsHUD.BottomEdgeY - 34f); // below the floating credit delta
        rt.sizeDelta = new Vector2(320f, 28f);
        var bg = go.AddComponent<Image>();
        bg.raycastTarget = false;
        UITheme.Current.StyleCard(bg, UITheme.Current.hudColor, UIAccent.Fauna);
        readoutGroup = go.AddComponent<CanvasGroup>();
        readoutGroup.blocksRaycasts = false;
        readoutGroup.alpha = 0f;

        var tgo = new GameObject("Text");
        tgo.transform.SetParent(go.transform, false);
        var trt = tgo.AddComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(10f, 0f);
        trt.offsetMax = new Vector2(-10f, 0f);
        readout = tgo.AddComponent<TextMeshProUGUI>();
        UITheme.Current.StyleText(readout, UITextRole.Body);
        readout.fontSize = 17;
        readout.alignment = TextAlignmentOptions.MidlineRight;
        readout.color = new Color(0.92f, 0.95f, 0.97f);
        readout.raycastTarget = false;
    }
}
