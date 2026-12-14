/// <summary>
/// Settings of the travelling merchants (<see cref="TravellingMerchantManager"/>,
/// <see cref="TravellingMerchant"/>). Static: the manager bootstraps itself,
/// there is no scene object to tune.
/// </summary>
public static class TravellingMerchantConfig
{
    /// <summary>Merchants spawned on a new game (0 disables them). Capped by the number of linked villages.</summary>
    public static int MerchantCount = 2;

    /// <summary>Villages in a merchant's circuit (visited in order, in a loop).</summary>
    public static int RouteVillageCount = 3;

    /// <summary>Walking speed on the paths (m/s).</summary>
    public static float WalkSpeed = 2.4f;

    /// <summary>Stop in each village, in game hours (random between min and max).</summary>
    public static float RestHoursMin = 1.5f;
    public static float RestHoursMax = 3f;

    /// <summary>First stop after a new game, in game hours (spreads the departures).</summary>
    public static float FirstRestHoursMax = 1f;

    /// <summary>Distance (m) at which a path point counts as reached.</summary>
    public static float WaypointReachedDistance = 1.5f;

    /// <summary>Seconds without real progress before the merchant is considered stuck.</summary>
    public static float StuckSeconds = 6f;

    /// <summary>Stuck merchants are teleported further along only if the camera cannot see them, or beyond this distance (m) from the player.</summary>
    public static float TeleportMinPlayerDistance = 70f;

    /// <summary>Creatures within this radius (m) of a travelling merchant become road news.</summary>
    public static float SightingRadius = 30f;

    /// <summary>Road news kept per merchant (most recent).</summary>
    public static int MaxRoadNews = 5;

    /// <summary>Villagers of each village named to the AI (delivery recipients).</summary>
    public static int KnownVillagersPerVillage = 3;

    /// <summary>Radius (m) around a village zone where NPCs count as its villagers.</summary>
    public static float VillagerRadius = 70f;

    public const string DefaultRole = "Marchand itinérant";
}
