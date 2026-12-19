using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The craft screen content (Lot C2) of <see cref="CraftPanel"/> (key P, also the « Fabriquer » tab of the
/// panel tab bar; the inventory's own « Fabriquer » tab is gone since 2026-12-18):
/// - left: the recipes as an icon grid (<see cref="ItemGridView"/>), grouped by station (à la main,
///   au feu, au séchoir à peaux, à la forge); each section says whether its station is near;
///   a recipe that cannot be made here and now is greyed;
/// - right: the selected recipe (<see cref="ItemDetailPane"/>): station, product, duration, cost,
///   description, each input with have / need (missing in red), the flask water, then
///   « Fabriquer » (greyed with the reason in French) or, while it is being made, the progress
///   bar and « Arrêter ».
/// Presentation only: every rule is <see cref="CraftService"/>'s. The host calls
/// <see cref="SetVisible"/> when its tab or panel shows / hides and <see cref="Tick"/> every frame.
/// </summary>
public class CraftView
{
    const float RefreshSeconds = 0.5f;

    readonly GameObject listRoot;
    readonly ItemGridView grid;
    readonly ItemDetailPane details;

    bool visible;
    bool dirty;
    float nextRefresh;
    string stateKey;
    CraftRecipe shown;
    CraftRecipe cancelledRecipe;
    string cancelledWhy;
    float cancelledUntil;
    int lastPercent = -1;

    /// <summary>Recipes that can be made here and now (after the last rebuild), for the host's header.</summary>
    public int ReadyCount { get; private set; }

    /// <summary>Header line for the host: the work in progress, else how many recipes can be made here.</summary>
    public string Summary =>
        CraftService.IsCrafting ? "Fabrication en cours : " + CraftService.Current.displayName
        : ReadyCount == 0 ? "Rien à fabriquer ici pour l'instant"
        : ReadyCount == 1 ? "1 recette possible ici" : ReadyCount + " recettes possibles ici";

    /// <summary>The grid was rebuilt (<see cref="ReadyCount"/> may have changed).</summary>
    public event System.Action Rebuilt;

    /// <summary>
    /// Builds the grid (scrolling, between <paramref name="listMin"/> / <paramref name="listMax"/>,
    /// anchored on the left like the inventory's) and the pane (stretched between
    /// <paramref name="paneMin"/> / <paramref name="paneMax"/>) in <paramref name="parent"/>. Hidden until shown.
    /// </summary>
    public CraftView(RectTransform parent, Vector2 listMin, Vector2 listMax, Vector2 paneMin, Vector2 paneMax,
                     ItemTooltip tooltip, float listWidth)
    {
        var theme = UITheme.Current;
        ScrollRect scroll = UIThemeApplier.CreateScrollList(parent, "CraftGrid", out RectTransform content, theme.spacing);
        var rt = (RectTransform)scroll.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.offsetMin = listMin;
        rt.offsetMax = listMax;
        content.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(2, 0, 0, 8);
        listRoot = scroll.gameObject;

        details = ItemDetailPane.Build(parent, paneMin, paneMax, "Choisissez une recette.");
        grid = new ItemGridView(content, tooltip, listWidth);
        grid.Selected += cell => ShowDetails(cell.payload as CraftRecipe);

        listRoot.SetActive(false);
        details.Pane.SetActive(false);
    }

    // ───────────────────────── Host API ─────────────────────────

    public void SetVisible(bool on)
    {
        if (listRoot == null) return;   // host destroyed with its scene
        listRoot.SetActive(on);
        details.Pane.SetActive(on);
        if (on && !visible) Subscribe();
        if (!on && visible) Unsubscribe();
        visible = on;
        if (on) Rebuild();
    }

    /// <summary>Every frame while shown: rebuild after a change, re-check the stations twice a second.</summary>
    public void Tick()
    {
        if (!visible) return;
        if (dirty) { Rebuild(); return; }
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + RefreshSeconds;
        if (StateKey() != stateKey) Rebuild();
        else if (shown != null && !CraftService.IsCrafting) ShowDetails(shown);
    }

    /// <summary>The host is going away (scene unload): drop the static event handlers.</summary>
    public void Release()
    {
        if (visible) Unsubscribe();
        visible = false;
    }

    void Subscribe()
    {
        CraftService.OnProgress += OnProgress;
        CraftService.OnCrafted += OnCrafted;
        CraftService.OnCancelled += OnCancelled;
        if (PlayerRegistry.LocalInventory != null) PlayerRegistry.LocalInventory.OnItemsChanged += MarkDirty;
        if (PlayerRegistry.LocalWallet != null) PlayerRegistry.LocalWallet.OnCreditsChanged += OnCredits;
    }

    void Unsubscribe()
    {
        CraftService.OnProgress -= OnProgress;
        CraftService.OnCrafted -= OnCrafted;
        CraftService.OnCancelled -= OnCancelled;
        if (PlayerRegistry.LocalInventory != null) PlayerRegistry.LocalInventory.OnItemsChanged -= MarkDirty;
        if (PlayerRegistry.LocalWallet != null) PlayerRegistry.LocalWallet.OnCreditsChanged -= OnCredits;
    }

    void MarkDirty() => dirty = true;
    void OnCredits(int amount) => dirty = true;
    void OnCrafted(CraftRecipe r) => dirty = true;

    void OnCancelled(CraftRecipe r, string why)
    {
        cancelledRecipe = r;
        cancelledWhy = why;
        cancelledUntil = Time.unscaledTime + 5f;
        dirty = true;
    }

    void OnProgress(CraftRecipe r, float t)
    {
        if (r != shown) return;
        details.SetProgress(t);
        int percent = Mathf.FloorToInt(t * 100f);
        if (percent == lastPercent) return;
        lastPercent = percent;
        details.SetNote($"Fabrication en cours… {percent} %", UITheme.Current.accentSuccess);
    }

    // ───────────────────────── Grid ─────────────────────────

    /// <summary>Station groups, in display order (station, workbench).</summary>
    static readonly KeyValuePair<CraftStation, CraftWorkbench>[] Groups =
    {
        new KeyValuePair<CraftStation, CraftWorkbench>(CraftStation.Hand, CraftWorkbench.None),
        new KeyValuePair<CraftStation, CraftWorkbench>(CraftStation.Fire, CraftWorkbench.None),
        new KeyValuePair<CraftStation, CraftWorkbench>(CraftStation.Workbench, CraftWorkbench.HideRack),
        new KeyValuePair<CraftStation, CraftWorkbench>(CraftStation.Workbench, CraftWorkbench.Forge),
    };

    void Rebuild()
    {
        dirty = false;
        nextRefresh = Time.unscaledTime + RefreshSeconds;
        stateKey = StateKey();
        grid.Clear();

        ItemCellData selected = null, firstReady = null, first = null;
        int ready = 0;
        foreach (KeyValuePair<CraftStation, CraftWorkbench> g in Groups)
        {
            var cells = new List<ItemCellData>();
            CraftRecipe sample = null;
            foreach (CraftRecipe r in CraftService.Recipes)
            {
                if (r.station != g.Key || (r.station == CraftStation.Workbench && r.workbench != g.Value)) continue;
                sample = sample ?? r;
                ItemCellData cell = Cell(r, out bool ok);
                cells.Add(cell);
                if (ok) { ready++; if (firstReady == null) firstReady = cell; }
                if (first == null) first = cell;
                if (cell.key == grid.SelectedKey) selected = cell;
            }
            if (sample == null) continue;
            grid.SectionTitle(SectionTitle(sample));
            grid.Grid("Recipes_" + g.Key + "_" + g.Value, cells);
        }
        if (first == null) grid.EmptyLine("Aucune recette connue.");

        ReadyCount = ready;
        grid.Select(selected ?? firstReady ?? first);
        if (grid.SelectedKey == null) { shown = null; details.ShowEmpty(null); }
        Rebuilt?.Invoke();
    }

    static ItemCellData Cell(CraftRecipe r, out bool ok)
    {
        var theme = UITheme.Current;
        ok = CraftService.CanCraft(r, out _);
        bool working = CraftService.IsCrafting && CraftService.Current == r;
        Color muted = theme.textMuted;
        CraftRecipe captured = r;
        return new ItemCellData
        {
            key = "cr:" + r.id,
            id = r.outputId ?? r.id,
            name = r.displayName,
            icon = Icon(r),
            accent = ok || working ? theme.accentSuccess : new Color(muted.r, muted.g, muted.b, 0.6f),
            topRight = working ? "en cours" : CraftService.IsKnown(r) ? null : "à apprendre",
            bottomRight = r.outputQuantity > 1 ? "×" + r.outputQuantity : null,
            dimmed = !ok && !working,
            category = "Fabrication · " + CraftingCatalog.StationLabel(r),
            tooltipBody = () => TooltipBody(captured),
            payload = r,
        };
    }

    /// <summary>« Au feu · aucun feu allumé à proximité » : the station, and whether it is near.</summary>
    static string SectionTitle(CraftRecipe sample)
    {
        string label = Capitalize(CraftingCatalog.StationLabel(sample));
        if (sample.station == CraftStation.Hand) return label;
        if (CraftService.HasStation(sample)) return label + " · à portée";
        switch (sample.station)
        {
            case CraftStation.Fire: return label + " · aucun feu allumé à proximité";
            default:
                return sample.workbench == CraftWorkbench.Forge
                    ? label + " · loin de la forge, ou rétameur absent"
                    : label + " · aucun séchoir à proximité";
        }
    }

    /// <summary>One flag per recipe (can make it, station near): a change rebuilds the grid.</summary>
    static string StateKey()
    {
        var sb = new System.Text.StringBuilder();
        foreach (CraftRecipe r in CraftService.Recipes)
        {
            sb.Append(CraftService.CanCraft(r, out _) ? '1' : '0');
            sb.Append(r.station == CraftStation.Hand || CraftService.HasStation(r) ? '1' : '0');
        }
        sb.Append(CraftService.IsCrafting ? CraftService.Current.id : "-");
        return sb.ToString();
    }

    // ───────────────────────── Details ─────────────────────────

    void ShowDetails(CraftRecipe r)
    {
        shown = r;
        lastPercent = -1;
        if (r == null) { details.ShowEmpty(null); return; }
        var theme = UITheme.Current;

        bool ok = CraftService.CanCraft(r, out string reason);
        bool working = CraftService.IsCrafting && CraftService.Current == r;
        bool near = r.station == CraftStation.Hand || CraftService.HasStation(r);

        details.Show(Icon(r), "Fabrication · " + CraftingCatalog.StationLabel(r),
            ok || working ? theme.accentSuccess : theme.accentInfo, r.displayName);
        details.SetRow(0, "Poste", Capitalize(CraftingCatalog.StationLabel(r)) + (near ? "" : " (pas ici)"),
            near ? theme.textPrimary : theme.accentError);
        details.SetRow(1, "Produit", Product(r));
        details.SetRow(2, "Durée", Seconds(r.seconds) + ", à genoux");
        string cost = Cost(r);
        if (cost != null)
        {
            int credits = CraftService.CreditCost(r);
            bool canPay = credits <= 0 || (PlayerRegistry.LocalWallet != null && PlayerRegistry.LocalWallet.Credits >= credits);
            details.SetRow(3, "Coût", cost, canPay ? theme.textPrimary : theme.accentError);
        }
        details.SetDescription(r.description);
        details.SetSpecs(near ? NeedLines(r) : WhereLines(r));

        if (working)
        {
            details.SetProgress(CraftService.Progress);
            int percent = Mathf.FloorToInt(CraftService.Progress * 100f);
            lastPercent = percent;
            details.SetNote($"Fabrication en cours… {percent} %", theme.accentSuccess);
            ItemDetailPane.SetButton(details.Primary, "Arrêter", UIButtonKind.Secondary, CraftService.Cancel);
            return;
        }

        details.SetProgress(null);
        if (cancelledRecipe == r && !string.IsNullOrEmpty(cancelledWhy) && Time.unscaledTime < cancelledUntil)
            details.SetNote(cancelledWhy, theme.accentWarning);
        else if (ok) details.SetNote("Bouger ou être blessé interrompt ; rien n'est perdu.");
        else details.SetNote(reason, theme.accentWarning);

        CraftRecipe captured = r;
        ItemDetailPane.SetButton(details.Primary, "Fabriquer", ok ? UIButtonKind.Primary : UIButtonKind.Disabled,
            ok ? () => Begin(captured) : (System.Action)null);
        SetGoalButton(r);
    }

    /// <summary>
    /// Second button: « Suivre » (user decision of 2026-12-18, was « Suivre la récolte ») when inputs are missing (a gathering goal, <see cref="PlayerCraftGoal"/>,
    /// F7 BUG-20261217-221815), « Ne plus suivre » on the recipe already followed.
    /// </summary>
    void SetGoalButton(CraftRecipe r)
    {
        PlayerCraftGoal goal = PlayerCraftGoal.Local;
        if (goal == null || r == null) return;
        if (goal.Follows(r))
        {
            ItemDetailPane.SetButton(details.Secondary, "Ne plus suivre", UIButtonKind.Secondary, () =>
            {
                goal.Abandon();
                if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Objectif de récolte abandonné : " + r.displayName);
                dirty = true;
            });
            return;
        }
        if (!PlayerCraftGoal.HasMissingInputs(r)) return;
        ItemDetailPane.SetButton(details.Secondary, "Suivre", UIButtonKind.Secondary, () =>
        {
            bool started = goal.TryFollow(r.id, out string toast);
            if (NotificationManager.Instance != null && !string.IsNullOrEmpty(toast))
            {
                if (started) NotificationManager.Instance.ShowInfo(toast);
                else NotificationManager.Instance.ShowWarning(toast);
            }
            dirty = true;
        });
    }

    void Begin(CraftRecipe r)
    {
        if (!CraftService.Craft(r, out string reason))
        {
            if (NotificationManager.Instance != null && !string.IsNullOrEmpty(reason)) NotificationManager.Instance.ShowWarning(reason);
            dirty = true;
            return;
        }
        Rebuild();
    }

    /// <summary>Each input as « Branche   1 / 4 », red while missing; then the flask water.</summary>
    static List<string> NeedLines(CraftRecipe r)
    {
        var theme = UITheme.Current;
        string ok = UIThemeApplier.Hex(theme.accentSuccess);
        string missing = UIThemeApplier.Hex(theme.accentError);
        var lines = new List<string> { "<b>Il faut</b>" };
        foreach (CraftNeed n in CraftService.Needs(r))
        {
            string color = n.Missing ? missing : ok;
            lines.Add($"{n.label}   <color=#{color}>{n.have} / {n.need}</color>" +
                      (n.Missing ? $"<color=#{missing}>  (manque {n.need - n.have})</color>" : ""));
        }
        if (r.needsFlaskCharge)
        {
            PlayerVitals v = PlayerRegistry.LocalVitals;
            bool water = v != null && v.HasFlask && v.FlaskCharges > 0;
            lines.Add($"Eau de la gourde   <color=#{(water ? ok : missing)}>{(water ? "oui" : "vide")}</color>");
        }
        if (r.options.Count > 1)
            lines.Add($"<color=#{UIThemeApplier.Hex(theme.textMuted)}><i>Autre variante possible : voir la description.</i></color>");
        return lines;
    }

    /// <summary>
    /// Station away (F7 BUG-20261218-105102): « Où » — which station, the nearest one (hamlet, distance, direction,
    /// why it does not count), another way — then « Il faut » with what is owned and what is missing.
    /// </summary>
    static List<string> WhereLines(CraftRecipe r)
    {
        var lines = new List<string>();
        List<string> hints = CraftService.StationHints(r);
        if (hints.Count > 0)
        {
            lines.Add("<b>Où</b>");
            lines.AddRange(hints);
            lines.Add("");
        }
        lines.AddRange(NeedLines(r));
        return lines;
    }

    static string TooltipBody(CraftRecipe r)
    {
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(r.description)) lines.Add(r.description);
        lines.Add("");
        lines.AddRange(NeedLines(r));
        if (!CraftService.CanCraft(r, out string reason) && !string.IsNullOrEmpty(reason))
            lines.Add($"<color=#{UIThemeApplier.Hex(UITheme.Current.accentWarning)}>{reason}</color>");
        return string.Join("\n", lines);
    }

    // ───────────────────────── Formatting ─────────────────────────

    /// <summary>The product's icon (same as in the bag), else the recipe's own (the campfire).</summary>
    static Sprite Icon(CraftRecipe r) =>
        !string.IsNullOrEmpty(r.outputId) ? UIIcons.ForItem(r.outputId) : UIIcons.Shown(r.iconName);

    static string Product(CraftRecipe r)
    {
        if (r.effect == CraftEffect.PlaceCampfire) return "Un feu de camp, devant vous";
        if (string.IsNullOrEmpty(r.outputId)) return r.displayName;
        string name = ConsumableCatalog.DisplayName(r.outputId);
        return r.outputQuantity > 1 ? r.outputQuantity + " × " + name : name;
    }

    static string Cost(CraftRecipe r)
    {
        var parts = new List<string>();
        int credits = CraftService.CreditCost(r);   // with the standing in the workshop's hamlet
        if (credits > 0) parts.Add(credits + (r.creditCost > 0 ? " crédits pour l'artisan" : " crédits pour le hameau"));
        if (r.storeFeeUnits > 0) parts.Add(r.storeFeeUnits + " " + HamletStores.Label(r.storeFee) + " du hameau");
        return parts.Count > 0 ? string.Join(", ", parts) : null;
    }

    static string Seconds(float s) =>
        (Mathf.Approximately(s, Mathf.Round(s)) ? Mathf.RoundToInt(s).ToString() : s.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))) + " s";

    static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
}
