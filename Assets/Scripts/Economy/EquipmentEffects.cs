using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Applies the passive effects of owned equipment to the player: stamina
/// (ceinture_de_portage), swimming (combinaison_etanche) and torch light
/// (lanterne_a_huile). Active items (jumelles, guide_du_naturaliste) are their own
/// components (Binoculars, FaunaScanner), installed here too.
///
/// Base values are captured once, then multipliers are re-applied on every
/// PlayerEquipment change (purchase or save load): applying twice never stacks.
/// Installs itself on the player in any scene that has one: nothing to place.
/// </summary>
public class EquipmentEffects : MonoBehaviour
{
    [Header("Ceinture de portage")]
    public float staminaMaxMultiplier = 1.5f;
    public float staminaRegenMultiplier = 1.3f;

    [Header("Tenue de nage")]
    public float swimDrainMultiplier = 0.4f;
    public float swimSpeedMultiplier = 1.25f;

    [Header("Lanterne à huile")]
    public float torchRangeMultiplier = 1.7f;
    public float torchIntensityMultiplier = 1.4f;

    PlayerControllerCC controller;
    PlayerSwimming swimming;
    HandTorch torch;
    PlayerEquipment subscribedTo;

    float baseMaxStamina, baseRegen;
    float baseTreadDrain, baseSwimDrain, baseSprintSwimDrain, baseKickCost;
    float baseSwimSpeed, baseSprintSwimSpeed;
    bool torchBoosted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        var player = FindFirstObjectByType<PlayerControllerCC>();
        if (player == null || player.GetComponent<EquipmentEffects>() != null) return;
        player.gameObject.AddComponent<EquipmentEffects>();
        if (player.GetComponent<Binoculars>() == null) player.gameObject.AddComponent<Binoculars>();
        if (player.GetComponent<FaunaScanner>() == null) player.gameObject.AddComponent<FaunaScanner>();
    }

    void Awake()
    {
        controller = GetComponent<PlayerControllerCC>();
        swimming = GetComponent<PlayerSwimming>();
        if (controller != null)
        {
            baseMaxStamina = controller.maxStamina;
            baseRegen = controller.staminaRegenRate;
        }
        if (swimming != null)
        {
            baseTreadDrain = swimming.treadStaminaDrain;
            baseSwimDrain = swimming.swimStaminaDrain;
            baseSprintSwimDrain = swimming.sprintSwimStaminaDrain;
            baseKickCost = swimming.kickStaminaCost;
            baseSwimSpeed = swimming.swimSpeedFactor;
            baseSprintSwimSpeed = swimming.sprintSwimSpeedFactor;
        }
    }

    void OnDestroy()
    {
        if (subscribedTo != null) subscribedTo.OnEquipmentChanged -= OnEquipmentChanged;
    }

    void Update()
    {
        // Late subscription: PlayerEquipment and the torch prop may appear after us.
        if (subscribedTo == null && PlayerEquipment.Instance != null)
        {
            subscribedTo = PlayerEquipment.Instance;
            subscribedTo.OnEquipmentChanged += OnEquipmentChanged;
            ApplyAll();
        }
        if (torch == null && subscribedTo != null && Time.frameCount % 30 == 0)
        {
            torch = GetComponentInChildren<HandTorch>(true);
            if (torch != null) ApplyTorch();
        }
    }

    void OnEquipmentChanged(string id) => ApplyAll();

    static bool Owns(string id) => PlayerEquipment.Instance != null && PlayerEquipment.Instance.Has(id);

    void ApplyAll()
    {
        ApplyStamina();
        ApplySwimming();
        ApplyTorch();
    }

    void ApplyStamina()
    {
        if (controller == null) return;
        bool on = Owns(EquipmentCatalog.CarryBelt);
        float newMax = baseMaxStamina * (on ? staminaMaxMultiplier : 1f);
        // Keep the bar's fill ratio when the maximum changes.
        float ratio = controller.maxStamina > 0f ? controller.currentStamina / controller.maxStamina : 1f;
        controller.maxStamina = newMax;
        controller.currentStamina = Mathf.Clamp(ratio * newMax, 0f, newMax);
        controller.staminaRegenRate = baseRegen * (on ? staminaRegenMultiplier : 1f);
    }

    void ApplySwimming()
    {
        if (swimming == null) return;
        bool on = Owns(EquipmentCatalog.Wetsuit);
        float drain = on ? swimDrainMultiplier : 1f;
        float speed = on ? swimSpeedMultiplier : 1f;
        swimming.treadStaminaDrain = baseTreadDrain * drain;
        swimming.swimStaminaDrain = baseSwimDrain * drain;
        swimming.sprintSwimStaminaDrain = baseSprintSwimDrain * drain;
        swimming.kickStaminaCost = baseKickCost * drain;
        swimming.swimSpeedFactor = baseSwimSpeed * speed;
        swimming.sprintSwimSpeedFactor = baseSprintSwimSpeed * speed;
    }

    void ApplyTorch()
    {
        if (torch == null) torch = GetComponentInChildren<HandTorch>(true);
        if (torch == null) return;
        bool on = Owns(EquipmentCatalog.OilLantern);
        if (!on && !torchBoosted) return; // never touched: leave authored values alone
        torch.SetLightBoost(on ? torchRangeMultiplier : 1f, on ? torchIntensityMultiplier : 1f);
        torchBoosted = on;
    }
}
