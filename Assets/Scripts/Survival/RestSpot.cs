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
    /// <summary>A berth of this hamlet's passers' tent is taken (and paid, <see cref="tentFee"/>) when the sleep starts.</summary>
    public PassersTent passersTent;
    public int tentFee;
    /// <summary>The berth chosen (E on it, BUG-20261217-224553), else −1: any free one.</summary>
    public int tentBerth;
}

/// <summary>
/// Sleep quality of a place (SPEC_survie §1.10), from the best to the worst:
///   - Shelter 100 %: an inn bed, i.e. a « nuit_a_l_auberge » bought from an innkeeper
///     and used within <see cref="InnRadius"/> of him;
///   - Camp 90 %: a berth of a hamlet's passers' tent (<see cref="PassersTent"/>, free or a few credits by the reputation);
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

    /// <summary>Distance (flat, m) within which a berth chosen by E still counts (the panel pauses the game).</summary>
    const float ChosenBerthSlack = 3.5f;

    public static RestSpotInfo Evaluate(Vector3 position) => Evaluate(position, null, null, -1);

    /// <summary>
    /// Where <paramref name="sleeper"/> (null: the traveller) would sleep. <paramref name="chosenTent"/> /
    /// <paramref name="chosenBerth"/>: the berth he chose with E (BUG-20261217-224553): it comes first, even before an
    /// inn night, when it is still given; otherwise the place is found as usual.
    /// </summary>
    public static RestSpotInfo Evaluate(Vector3 position, GameObject sleeper, PassersTent chosenTent, int chosenBerth)
    {
        var info = new RestSpotInfo { quality = SleepQuality.Outdoors, label = "À même le sol", tentBerth = -1 };

        if (chosenTent != null && chosenBerth >= 0 && chosenBerth < chosenTent.Capacity)
        {
            Vector3 d = chosenTent.BerthPoint(chosenBerth) - position;
            d.y = 0f;
            if (d.sqrMagnitude <= ChosenBerthSlack * ChosenBerthSlack
                && chosenTent.CanOffer(sleeper, chosenBerth, out int chosenFee, out _))
            {
                info.quality = SleepQuality.Camp;
                info.label = "Tente des passants (" + (chosenFee > 0 ? chosenFee + " cr la nuit" : "gratuit") + ")";
                info.passersTent = chosenTent;
                info.tentFee = chosenFee;
                info.tentBerth = chosenBerth;
                return info;
            }
        }

        PlayerInventory inv = PlayerIdentity.InventoryOf(sleeper != null ? sleeper.transform : null) ?? PlayerRegistry.LocalInventory;   // the sleeper's bag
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

        // The hamlet's passers' tent: a berth lent for the night (BUG-20261217-213437).
        string tentNote = null;
        PassersTent tent = PassersTent.Nearest(position, PassersTent.UseRadius);
        if (tent != null)
        {
            if (tent.CanOffer(sleeper, out int fee, out string refusal))
            {
                info.quality = SleepQuality.Camp;
                info.label = "Tente des passants (" + (fee > 0 ? fee + " cr la nuit" : "gratuit") + ")";
                info.passersTent = tent;
                info.tentFee = fee;
                return info;
            }
            tentNote = " (tente des passants : " + refusal + ")";
        }

        Component camper = sleeper != null ? (Component)sleeper.transform : PlayerRegistry.LocalTransform;   // null sleeper: this machine's player
        if (PlayerCamp.IsNear(camper, position))
        {
            info.quality = SleepQuality.Camp;
            info.label = "Votre campement";
            return info;
        }
        string why;
        if (PlayerCamp.CanPitchAt(camper, position, out why))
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
        if (tentNote != null) info.label += tentNote;
        return info;
    }

    static bool NearFire(Vector3 position)
    {
        foreach (Campfire f in Object.FindObjectsByType<Campfire>(FindObjectsSortMode.None))
        {
            // A fire put out (no wood, covered, the player's burnt out) warms nobody (BACKLOG, antérieur au craft).
            if (f == null || !f.isActiveAndEnabled || f.ForceLit == false) continue;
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
        if (info.passersTent != null && player != null)
        {
            // The one request (PassersTent): the berth is his until the morning, the fee taken now.
            bool ok = info.passersTent.RequestBerth(player.gameObject, info.tentBerth, out _, out int paid, out string refusal);
            if (NotificationManager.Instance != null)
            {
                if (!ok) NotificationManager.Instance.ShowWarning("Tente des passants : " + refusal + ".");
                else if (paid > 0) NotificationManager.Instance.ShowInfo("Couchage à la tente des passants : " + paid + " crédits.");
            }
        }
        if (!info.pitchCamp || player == null) return;
        PlayerCamp.PitchAt(player, player.position + player.forward * 1.5f, player.eulerAngles.y + 180f);
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Campement monté.");
    }

    /// <summary>
    /// Called after a sleep: the inn night is used, the place becomes the rest point and the
    /// game is saved (≥ 4 h of sleep).
    /// </summary>
    public static void AfterSleep(RestSpotInfo info, float hoursSlept, Transform player)
    {
        if (player == null || hoursSlept < RestPointMinHours) return;
        PlayerInventory inv = PlayerIdentity.InventoryOf(player) ?? PlayerRegistry.LocalInventory;   // the sleeper's bag
        if (info.usesInnNight && inv != null)
            inv.RemoveItem(ConsumableCatalog.InnNight, 1, "");

        PlayerVitals v = PlayerIdentity.VitalsOf(player) ?? PlayerRegistry.LocalVitals;
        if (v != null) v.SetRestPoint(player.position, player.eulerAngles.y, info.quality);

        if (SaveGameManager.Instance != null)
        {
            SaveGameManager.Instance.SaveGame(AutosaveSlot);
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowSuccess("Partie sauvegardée (lieu de repos).");
        }
    }
}
