using UnityEngine;

/// <summary>Where the player would sleep right now, and what sleeping there does.</summary>
public struct RestSpotInfo
{
    public SleepQuality quality;
    /// <summary>French, for the panel: « Lit à l'auberge (Brann) », « Votre campement »...</summary>
    public string label;
    /// <summary>A camp will be pitched here when the sleep starts.</summary>
    public bool pitchCamp;
    /// <summary>The inn night (inventory item) is used by this sleep.</summary>
    public bool usesInnNight;
}

/// <summary>
/// Sleep quality of a place (SPEC_survie §1.10), from the best to the worst:
///   - Shelter 100 %: an inn bed, i.e. a « nuit_a_l_auberge » bought from an innkeeper
///     and used within <see cref="InnRadius"/> of him;
///   - Camp 90 %: the player's camp (<see cref="PlayerCamp"/>), or tent + bedroll owned and
///     a place fit for pitching (the camp is pitched when the sleep starts);
///   - Campfire 80 %: within <see cref="FireRadius"/> of a fire (hamlet fire, P3: the player's);
///   - Outdoors 55 %: anywhere else.
/// After a sleep of <see cref="RestPointMinHours"/> or more the place becomes the rest point
/// (respawn after a death) and the game is saved in the « autosave » slot.
/// </summary>
public static class RestSpot
{
    public const float InnRadius = 30f;
    public const float FireRadius = 6f;
    public const float RestPointMinHours = 4f;
    public const string AutosaveSlot = "autosave";

    public static RestSpotInfo Evaluate(Vector3 position)
    {
        var info = new RestSpotInfo { quality = SleepQuality.Outdoors, label = "À même le sol" };

        PlayerInventory inv = PlayerInventory.Instance;
        if (inv != null && inv.GetItemQuantity(ConsumableCatalog.InnNight) > 0)
        {
            NPC keeper = ConsumableStock.NearestSeller(ConsumableCatalog.InnNight, position, InnRadius);
            if (keeper != null)
            {
                info.quality = SleepQuality.Shelter;
                info.label = "Lit à l'auberge (" + keeper.npcName + ")";
                info.usesInnNight = true;
                return info;
            }
        }

        if (PlayerCamp.IsNear(position))
        {
            info.quality = SleepQuality.Camp;
            info.label = "Votre campement";
            return info;
        }
        string why;
        if (PlayerCamp.CanPitchAt(position, out why))
        {
            info.quality = SleepQuality.Camp;
            info.label = "Monter le campement ici";
            info.pitchCamp = true;
            return info;
        }

        if (NearFire(position))
        {
            info.quality = SleepQuality.Campfire;
            info.label = "Près du feu";
        }
        return info;
    }

    static bool NearFire(Vector3 position)
    {
        foreach (Campfire f in Object.FindObjectsByType<Campfire>(FindObjectsSortMode.None))
        {
            Vector3 d = f.transform.position - position;
            d.y = 0f;
            if (d.sqrMagnitude <= FireRadius * FireRadius) return true;
        }
        return false;
    }

    /// <summary>« Lit à l'auberge (Brann) : récupération 100 % ».</summary>
    public static string Describe(RestSpotInfo info)
    {
        return info.label + " : récupération " + Mathf.RoundToInt(NeedsModel.SleepEfficiency(info.quality) * 100f) + " %";
    }

    /// <summary>Called when a sleep starts: pitches the camp if needed.</summary>
    public static void BeforeSleep(RestSpotInfo info, Transform player)
    {
        if (!info.pitchCamp || player == null) return;
        PlayerCamp.PitchAt(player.position + player.forward * 1.5f, player.eulerAngles.y + 180f);
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Campement monté.");
    }

    /// <summary>
    /// Called after a sleep: the inn night is used, the place becomes the rest point and the
    /// game is saved (≥ 4 h of sleep).
    /// </summary>
    public static void AfterSleep(RestSpotInfo info, float hoursSlept, Transform player)
    {
        if (player == null || hoursSlept < RestPointMinHours) return;
        if (info.usesInnNight && PlayerInventory.Instance != null)
            PlayerInventory.Instance.RemoveItem(ConsumableCatalog.InnNight, 1, "");

        PlayerVitals v = PlayerVitals.Instance;
        if (v != null) v.SetRestPoint(player.position, player.eulerAngles.y, info.quality);

        if (SaveGameManager.Instance != null)
        {
            SaveGameManager.Instance.SaveGame(AutosaveSlot);
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowSuccess("Partie sauvegardée (lieu de repos).");
        }
    }
}
