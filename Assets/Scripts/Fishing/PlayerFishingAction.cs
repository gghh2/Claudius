using UnityEngine;

/// <summary>
/// The player's fishing (SPEC_peche §4.2, user decisions 2026-12-15), the E action
/// <c>HuntInteraction.ActionKind.Fish</c> (offered after gathering, before the fire info):
///   - <b>line</b> (ligne de pêche or ligne renforcée, a hook mounted): on the bank, water in front
///     (first person: the water under the reticle). Hold E: cast (Fish_Cast), wait 6 to 20 s
///     (Fish_Cast_Idle_Loop; shorter with a well-stocked water, the right hour, bait), a nibble
///     (« Ça touche... »: releasing now is too early), then the bite: <b>release E within
///     <see cref="BiteWindow"/> s</b> to strike (Fish_Reel), too early or too late the fish escapes.
///     A simple line breaks on the grand dos-vert (70 %): the hook is lost, the next cast mounts one.
///     Bait (appât, optional): one per cast, the bite chance × 1.3;
///   - <b>spear</b> (foëne, or the hunting spear ×0.6): knee-deep in water (0.3 to 1.2 m). Hold E
///     <see cref="SpearWatchSeconds"/> s (crouched watch), then a thrust: caught with N/K × 0.5; still
///     holding E: the next watch;
///   - releasing E while waiting reels the line in; moving away (2.5 m) or being hurt cancels; a rifle
///     shot (any loud <see cref="FaunaAlarm"/>) within <see cref="ShotRadius"/> m scares the bite away;
///   - E goes to drinking first when the player is thirsty (hydration &lt; <see cref="DrinkFirstHydration"/>)
///     or the flask can be filled (<see cref="YieldsToDrinking"/>, read by WaterDrinkInteraction too).
/// The catch is a raw fish in the inventory, one fish out of the water's stock (<see cref="FishStocks"/>),
/// and the event <see cref="Fishing.FishCaught"/>. Sounds: <see cref="FishingAssets"/> (provisional).
/// Fatigue: fishing is light activity, the base drain only (no extra cost).
/// </summary>
public class PlayerFishingAction
{
    public const float BiteWindow = 1.2f;
    public const float MinWait = 6f, MaxWait = 20f;
    public const float SpearWatchSeconds = 3f;
    public const float ShotRadius = 50f;
    public const float DrinkFirstHydration = 70f;
    const float CastSeconds = 1.5f, CastPlop = 0.9f;
    const float ReelSeconds = 2f;
    const float StrikeSeconds = 0.8f;
    const float MaxFeetDepthForLine = 0.5f;
    const float SpearMinDepth = 0.3f, SpearMaxDepth = 1.2f;
    const float MinCastDepth = 0.3f, GoodCastDepth = 0.6f;
    const float CastMin = 4f, CastMax = 8f;

    enum Phase { None, Cast, Wait, Nibble, Bite, Reel, Watch, Strike }

    /// <summary>A cast or a spear watch is running (<see cref="Fishing.IsFishing"/>).</summary>
    public static bool Active { get; private set; }
    /// <summary>An E fishing action is offered: the drinking prompt gives way.</summary>
    public static bool Offered { get; private set; }
    /// <summary>
    /// Item in hand for the attempt, null between attempts: <see cref="FishCatalog.Line"/> (the rod),
    /// <see cref="FishCatalog.FishSpear"/> or <see cref="WeaponCatalog.Spear"/>. The back gear leaves it there (PlayerBackGear).
    /// </summary>
    public static string InHandItem { get; private set; }

    readonly Transform player;
    readonly PlayerVitals vitals;
    readonly PlayerSwimming swimming;
    Transform anchor;
    GameObject bobber, heldTool;
    Transform rodTip;
    LineRenderer castLine;
    static Material lineMaterial;
    static Material bobberMaterial;

    // The offer (last probe).
    bool spear, huntingSpear, baitReady;
    FishWater water;
    Vector3 castPoint;
    float castDepth;

    /// <summary>The prompt line of the offer (null: no offer).</summary>
    public string OfferText { get; private set; }
    /// <summary>The offer is an explanation only (no hook left): E stays free.</summary>
    public bool InfoOnly { get; private set; }
    /// <summary>Where the prompt and the bobber are: over the water.</summary>
    public Transform Anchor => anchor;

    // The running attempt.
    Phase phase;
    float timer, waitTime, nibbleAt;
    bool willBite, baitUsed;
    FishSpecies hooked;
    string status;

    public PlayerFishingAction(Transform player)
    {
        this.player = player;
        vitals = player.GetComponent<PlayerVitals>();
        swimming = player.GetComponent<PlayerSwimming>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Active = false; Offered = false; InHandItem = null; bobberMaterial = null; lineMaterial = null; }

    LayerMask Ground => swimming != null ? swimming.groundLayers : (LayerMask)Physics.DefaultRaycastLayers;

    static float Hour => GameClock.Instance != null ? GameClock.Instance.HourOfDay : 12f;

    /// <summary>Drinking takes E first: thirsty, or the flask can be filled at this water.</summary>
    public static bool YieldsToDrinking(PlayerVitals v)
    {
        if (v == null) return false;
        if (v.Needs.hydration < DrinkFirstHydration) return true;
        return v.HasFlask && v.FlaskCharges < PlayerVitals.FlaskMaxCharges;
    }

    // ───────────────────────── Offer ─────────────────────────

    /// <summary>Probes the water around the player for a fishing offer (HuntInteraction.Probe). False: none.</summary>
    public bool TryOffer()
    {
        OfferText = null;
        InfoOnly = false;
        water = null;
        Offered = false;
        if (!WaterLevel.IsAvailable || !Fishing.HasFishingGear() || YieldsToDrinking(vitals)) return false;
        if (swimming != null && swimming.IsSwimming) return false;

        Vector3 p = player.position;
        float feet = WaterLevel.DepthAt(p, Ground, player);
        float surface = WaterLevel.Height;

        // Spear: knee-deep in the water.
        bool hasFishSpear = Fishing.HasFishSpear();
        bool hasSpear = hasFishSpear || PlayerEquipment.Instance != null && PlayerEquipment.Instance.Has(WeaponCatalog.Spear);
        if (hasSpear && feet >= SpearMinDepth && feet <= SpearMaxDepth)
        {
            FishWater w = FishWaters.At(p, 12f);
            if (w != null)
            {
                spear = true;
                huntingSpear = !hasFishSpear;
                water = w;
                Vector3 fwd = Forward();
                castPoint = new Vector3(p.x + fwd.x * 1.2f, surface, p.z + fwd.z * 1.2f);
                castDepth = feet;
                return Offer(FishStocks.SpeciesIn(w).Count == 0 ? null
                    : "Pêcher " + (huntingSpear ? "à la lance" : "à la foëne") + " (maintenir E)");
            }
        }

        // Line: from the bank, water in front.
        if (!Fishing.HasRod() || feet > MaxFeetDepthForLine) return false;
        if (!TryCastPoint(p, out castPoint, out castDepth)) return false;
        FishWater cw = FishWaters.At(castPoint, 12f);
        if (cw == null) return false;
        spear = false;
        huntingSpear = false;
        water = cw;
        if (FishStocks.HookLost && HookCount() == 0)
        {
            if (vitals != null && vitals.Needs.hydration < 99f) return false;   // the drinking prompt is up: no second line
            InfoOnly = true;
            return Offer("Votre ligne n'a plus d'hameçon : fabriquez des hameçons (griffe, ou silex et résine)");
        }
        baitReady = BaitCount() > 0;
        return Offer(FishStocks.SpeciesIn(cw).Count == 0 ? null
            : "Pêcher à la ligne (maintenir E, relâcher à la touche)" + (baitReady ? " — avec appât" : ""));
    }

    bool Offer(string text)
    {
        if (text == null) { water = null; return false; }
        OfferText = text;
        EnsureAnchor();
        anchor.position = castPoint;
        Offered = !InfoOnly;
        return true;
    }

    /// <summary>The offer still holds between two probes (the player did not swim away).</summary>
    public bool StillValid() => water != null && (swimming == null || !swimming.IsSwimming);

    /// <summary>Clears the offer (another action won, or blocked).</summary>
    public void ClearOffer()
    {
        OfferText = null;
        water = null;
        Offered = false;
    }

    Vector3 Forward()
    {
        Camera cam = Camera.main;
        Vector3 f = cam != null ? cam.transform.forward : player.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 0.0001f) f = player.forward;
        return f.normalized;
    }

    /// <summary>
    /// Where the bobber lands: first person, the water under the reticle (pushed out to the cast
    /// distance); third person, water within 3 m in front of the view (3 probes), then the first point
    /// <see cref="GoodCastDepth"/> deep between <see cref="CastMin"/> and <see cref="CastMax"/> m.
    /// </summary>
    bool TryCastPoint(Vector3 p, out Vector3 point, out float depth)
    {
        point = Vector3.zero;
        depth = 0f;
        Vector3 dir;
        if (InteractionAim.FirstPerson)
        {
            if (!InteractionAim.TryAimWater(Ground, player, MinCastDepth, out Vector3 aimed)) return false;
            dir = aimed - p;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return false;
            dir.Normalize();
        }
        else
        {
            dir = Forward();
            bool near = false;
            for (int i = 1; i <= 3 && !near; i++)
                near = WaterLevel.DepthAt(p + dir * i, Ground, player) >= MinCastDepth;
            if (!near) return false;
        }

        float surface = WaterLevel.Height;
        float bestDepth = 0f;
        Vector3 best = Vector3.zero;
        for (float d = CastMin; d <= CastMax; d += 1f)
        {
            Vector3 q = p + dir * d;
            float dq = WaterLevel.DepthAt(q, Ground, player);
            if (dq < MinCastDepth) break;   // the bank again (a narrow channel): stop at the last water
            if (dq > bestDepth) { bestDepth = dq; best = q; }
            if (dq >= GoodCastDepth && d >= CastMin + 1f) break;
        }
        if (bestDepth < MinCastDepth)
        {
            // Water too close for a full cast: drop the bobber 3 m out.
            Vector3 q = p + dir * 3f;
            bestDepth = WaterLevel.DepthAt(q, Ground, player);
            if (bestDepth < MinCastDepth) return false;
            best = q;
        }
        point = new Vector3(best.x, surface, best.z);
        depth = bestDepth;
        return true;
    }

    void EnsureAnchor()
    {
        if (anchor != null) return;
        var go = new GameObject("FishingSpot") { hideFlags = HideFlags.DontSave };
        anchor = go.transform;
    }

    static int HookCount() => PlayerInventory.Instance != null ? PlayerInventory.Instance.GetItemQuantity(FishCatalog.Hooks, "") : 0;
    static int BaitCount() => PlayerInventory.Instance != null ? PlayerInventory.Instance.GetItemQuantity(FishCatalog.Bait, "") : 0;

    // ───────────────────────── Action ─────────────────────────

    /// <summary>Starts the cast or the watch (E pressed on the offer).</summary>
    public void Begin(PlayerWeaponAnimator anim)
    {
        if (water == null || InfoOnly) return;
        Active = true;
        timer = 0f;
        hooked = null;
        baitUsed = false;
        FaunaAlarm.Raised -= OnAlarm;
        FaunaAlarm.Raised += OnAlarm;
        HoldTool();
        if (spear) { StartWatch(anim); return; }

        if (FishStocks.HookLost && HookCount() > 0 && PlayerInventory.Instance.RemoveItem(FishCatalog.Hooks, 1, ""))
        {
            FishStocks.HookLost = false;
            Toast("Vous montez un hameçon neuf.", false);
        }
        phase = Phase.Cast;
        status = "Lancer...";
        if (anim != null) anim.PlayBody("Fish_Cast", CastSeconds + 0.2f);
    }

    void StartWatch(PlayerWeaponAnimator anim)
    {
        phase = Phase.Watch;
        timer = 0f;
        status = "À l'affût...";
        if (anim != null) anim.PlayBody("Fixing_Kneeling", SpearWatchSeconds + StrikeSeconds + 0.3f);
    }

    /// <summary>
    /// One frame of the attempt. <paramref name="held"/>: E is down. False when the attempt is over
    /// (the caller stops the action). <see cref="Status"/>: the prompt line.
    /// </summary>
    public bool Tick(bool held, PlayerWeaponAnimator anim)
    {
        timer += Time.deltaTime;
        AnimateBobber();
        switch (phase)
        {
            case Phase.Cast:
                if (!held) return Finish("Vous ramenez votre ligne.", false);
                if (bobber == null && timer >= CastPlop)
                {
                    ShowBobber();
                    FishingAssets.Play(a => a.cast, castPoint, 0.7f, 18f);
                }
                if (timer < CastSeconds) return true;
                StartWait(anim);
                return true;

            case Phase.Wait:
                if (!held) return Finish("Vous ramenez votre ligne.", false);
                if (timer >= nibbleAt)
                {
                    if (!willBite) return Finish("Rien ne mord pour l'instant.", true);
                    phase = Phase.Nibble;
                    status = "Ça touche... attendez !";
                    FishingAssets.Play(a => a.bite, castPoint, 0.3f, 12f);
                }
                else status = "On attend que ça morde...";
                return true;

            case Phase.Nibble:
                if (!held) return Lost("Trop tôt ! Le poisson s'est sauvé.");
                if (timer < waitTime) return true;
                phase = Phase.Bite;
                timer = 0f;
                status = "Relâchez E !";
                FishingAssets.Play(a => a.bite, castPoint, 0.9f, 15f);
                return true;

            case Phase.Bite:
                if (!held)
                {
                    phase = Phase.Reel;
                    timer = 0f;
                    status = "Ferré ! On remonte...";
                    hooked = FishStocks.PickSpecies(water, false, castDepth, Hour);
                    if (anim != null) anim.PlayBody("Fish_Reel", ReelSeconds + 0.2f);
                    FishingAssets.Play(a => a.reel, castPoint, 0.7f, 15f);
                    return true;
                }
                if (timer >= BiteWindow) return Lost("Trop tard, le poisson a filé.");
                return true;

            case Phase.Reel:
                if (timer < ReelSeconds) return true;
                return Land(false);

            case Phase.Watch:
                if (!held) return Finish(null, false);
                status = "À l'affût... " + Mathf.RoundToInt(100f * Mathf.Clamp01(timer / SpearWatchSeconds)) + " %";
                if (timer < SpearWatchSeconds) return true;
                phase = Phase.Strike;
                timer = 0f;
                status = "Coup de " + (huntingSpear ? "lance" : "foëne") + " !";
                if (anim != null) anim.PlayBody("PickUp_Kneeling", StrikeSeconds + 0.2f);
                FishingAssets.Play(a => a.spear, castPoint, 0.8f, 15f);
                return true;

            case Phase.Strike:
                if (timer < StrikeSeconds) return true;
                float chance = FishStocks.Quality(water, true, -1f) * FishCatalog.SpearChance * (huntingSpear ? FishCatalog.HuntingSpearFactor : 1f);
                if (Random.value < chance)
                {
                    hooked = FishStocks.PickSpecies(water, true, castDepth, Hour);
                    if (hooked != null) { Land(true); }
                    else Toast("Manqué !", true);
                }
                else Toast("Manqué !", true);
                if (!held) return Finish(null, false);
                StartWatch(anim);   // still holding E: watch again
                return true;
        }
        return false;
    }

    /// <summary>The prompt line while acting.</summary>
    public string Status => status;

    void StartWait(PlayerWeaponAnimator anim)
    {
        phase = Phase.Wait;
        timer = 0f;
        if (anim != null) anim.PlayBody("Fish_Cast_Idle_Loop", MaxWait + 10f);
        // Bait: one per cast, used once the line is in the water.
        if (baitReady && BaitCount() > 0 && PlayerInventory.Instance.RemoveItem(FishCatalog.Bait, 1, "")) baitUsed = true;
        float hour = Hour;
        float q = FishStocks.Quality(water, false, hour) * (baitUsed ? FishCatalog.BaitFactor : 1f);
        float chance = Mathf.Clamp(0.2f + 0.7f * q, 0.1f, 0.95f);
        willBite = Random.value < chance;
        // A better water (and the bait, the right hour) bites sooner.
        waitTime = Mathf.Clamp(Mathf.Lerp(MaxWait, MinWait, Mathf.Clamp01(q)) * Random.Range(0.8f, 1.2f), MinWait, MaxWait);
        nibbleAt = willBite ? Mathf.Max(MinWait * 0.6f, waitTime - Random.Range(0.8f, 1.4f)) : MaxWait;
        status = "On attend que ça morde...";
    }

    bool Land(bool bySpear)
    {
        FishSpecies s = hooked;
        hooked = null;
        if (s == null) return bySpear || Finish("Le poisson s'est décroché.", true);

        if (!bySpear && s.breaksWeakLine && !Fishing.HasStrongLine() && Random.value < FishCatalog.SimpleLineBreakChance)
        {
            FishStocks.HookLost = true;
            FishingAssets.Play(a => a.snap, castPoint, 0.9f, 15f);
            return Lost($"La ligne casse : le {s.displayName.ToLowerInvariant()} emporte l'hameçon. Une ligne renforcée tiendrait.");
        }

        FishStocks.Take(water, s, 1f);
        if (PlayerInventory.Instance != null) PlayerInventory.Instance.AddItem(s.RawId, 1, "");
        FishingAssets.Play(a => a.flap, player.position, 0.7f, 10f);
        Toast(s.id == FishCatalog.GreenBack ? "Un grand dos-vert ! Quelle prise." : $"Vous attrapez : {s.displayName.ToLowerInvariant()}.", false);
        Fishing.RaiseCaught(new FishCatch
        {
            speciesId = s.id, itemId = s.RawId, waterId = water != null ? water.id : null,
            method = bySpear ? FishingMethod.Spear : FishingMethod.Line, position = player.position,
        });
        return bySpear || Finish(null, false);
    }

    bool Lost(string reason)
    {
        Fishing.RaiseLost(reason);
        return Finish(reason, true);
    }

    /// <summary>Ends the attempt with an optional toast. Always false (the action is over).</summary>
    bool Finish(string toast, bool warning)
    {
        if (toast != null) Toast(toast, warning);
        End();
        return false;
    }

    /// <summary>Stops everything (cancel, blocked, damage, the end of an attempt).</summary>
    public void End()
    {
        Active = false;
        phase = Phase.None;
        FaunaAlarm.Raised -= OnAlarm;
        if (bobber != null) Object.Destroy(bobber);
        bobber = null;
        if (heldTool != null) Object.Destroy(heldTool);
        heldTool = null;
        rodTip = null;
        castLine = null;
        InHandItem = null;
    }

    void OnAlarm(Vector3 at, float radius)
    {
        if (phase != Phase.Wait && phase != Phase.Nibble && phase != Phase.Bite) return;
        Vector3 d = at - castPoint;
        d.y = 0f;
        if (d.sqrMagnitude > ShotRadius * ShotRadius) return;
        willBite = false;
        nibbleAt = 0f;
        phase = Phase.Wait;
        Lost("Le bruit a fait fuir le poisson.");
    }

    static void Toast(string text, bool warning)
    {
        if (NotificationManager.Instance == null || string.IsNullOrEmpty(text)) return;
        if (warning) NotificationManager.Instance.ShowWarning(text);
        else NotificationManager.Instance.ShowSuccess(text);
    }

    // ───────────────────────── Visuals ─────────────────────────

    void HoldTool()
    {
        var pc = player.GetComponent<PlayerControllerCC>();
        Animator body = pc != null && pc.animator != null ? pc.animator : player.GetComponentInChildren<Animator>();
        GameObject tool = spear ? NPCChoreTools.BuildSpear() : NPCChoreTools.Build(ChoreKind.Fish);
        if (tool == null) return;
        if (!NPCChoreTools.Attach(tool, body, HumanBodyBones.RightHand)) { Object.Destroy(tool); return; }
        tool.SetActive(true);
        heldTool = tool;
        InHandItem = !spear ? FishCatalog.Line : huntingSpear ? WeaponCatalog.Spear : FishCatalog.FishSpear;
        rodTip = null;
        foreach (Transform t in tool.GetComponentsInChildren<Transform>(true))
            if (t.name == "Tip") { rodTip = t; break; }
    }

    void ShowBobber()
    {
        bobber = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bobber.name = "FishingBobber";
        bobber.hideFlags = HideFlags.DontSave;
        Object.Destroy(bobber.GetComponent<Collider>());
        bobber.transform.localScale = Vector3.one * 0.09f;
        bobber.transform.position = castPoint;
        if (bobberMaterial == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh != null)
            {
                bobberMaterial = new Material(sh) { name = "FishingBobber" };
                bobberMaterial.SetColor("_BaseColor", new Color(0.75f, 0.18f, 0.12f));
                bobberMaterial.SetFloat("_Smoothness", 0.4f);
            }
        }
        if (bobberMaterial != null) bobber.GetComponent<Renderer>().sharedMaterial = bobberMaterial;
        ShowCastLine();
    }

    /// <summary>The line from the rod tip to the bobber (the rod's hanging thread is hidden while it is out).</summary>
    void ShowCastLine()
    {
        if (rodTip == null || bobber == null) return;
        foreach (Transform c in rodTip) c.gameObject.SetActive(false);
        if (lineMaterial == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh != null)
            {
                lineMaterial = new Material(sh) { name = "FishingLine" };
                lineMaterial.SetColor("_BaseColor", new Color(0.12f, 0.11f, 0.1f));
            }
        }
        castLine = bobber.AddComponent<LineRenderer>();
        castLine.positionCount = 2;
        castLine.widthMultiplier = 0.006f;
        castLine.useWorldSpace = true;
        castLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        castLine.receiveShadows = false;
        if (lineMaterial != null) castLine.sharedMaterial = lineMaterial;
        UpdateCastLine();
    }

    void UpdateCastLine()
    {
        if (castLine == null || rodTip == null || bobber == null) return;
        castLine.SetPosition(0, rodTip.position);
        castLine.SetPosition(1, bobber.transform.position);
    }

    void AnimateBobber()
    {
        if (bobber == null) return;
        float t = Time.time;
        Vector3 p = castPoint;
        switch (phase)
        {
            case Phase.Nibble: p += new Vector3(Mathf.Sin(t * 31f), 0f, Mathf.Cos(t * 27f)) * 0.03f + Vector3.down * 0.03f * Mathf.Abs(Mathf.Sin(t * 19f)); break;
            case Phase.Bite: p += Vector3.down * 0.14f; break;
            case Phase.Reel:
                p = Vector3.Lerp(castPoint, player.position + Vector3.up * 0.3f, Mathf.Clamp01(timer / ReelSeconds));
                break;
            default: p += Vector3.up * 0.015f * Mathf.Sin(t * 2.2f); break;
        }
        bobber.transform.position = p;
        UpdateCastLine();
    }
}
