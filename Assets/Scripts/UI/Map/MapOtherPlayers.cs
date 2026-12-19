using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>One other player drawn on the maps (multiplayer).</summary>
public struct OtherPlayerMark
{
    public ulong clientId;
    public Vector3 position;
    public Vector3 forward;
    public Color color;
    public string name;
}

/// <summary>
/// The other players of a network session, for the mini-map and the world map (F7 BUG-20261218-205051): where they
/// are, where they face, and a colour of their own. The colour is computed the same way on every machine from the
/// client ids (NGO hands them out in arrival order: host 0, then 1, 2, 3), so everyone sees a player in the same
/// colour: red, green, blue, purple; a slot already taken goes to the next free one. None is the local player's
/// gold arrow. Solo (no session): nothing, the maps stay as they were.
/// </summary>
public static class MapOtherPlayers
{
    public static readonly Color[] Palette =
    {
        new Color(0.93f, 0.27f, 0.25f),   // red
        new Color(0.30f, 0.82f, 0.36f),   // green
        new Color(0.30f, 0.56f, 1.00f),   // blue
        new Color(0.78f, 0.42f, 0.95f),   // purple
    };

    static readonly List<ulong> ids = new List<ulong>();
    static readonly bool[] taken = new bool[4];

    /// <summary>Fills <paramref name="into"/> (cleared first) with the other players whose position is known.</summary>
    public static void Collect(List<OtherPlayerMark> into)
    {
        into.Clear();
        if (!NetSession.IsActive) return;
        List<NetworkAvatar> all = NetworkAvatar.All;
        for (int i = 0; i < all.Count; i++)
        {
            NetworkAvatar a = all[i];
            if (a == null || !a.IsSpawned || a.IsOwner || !a.HasState) continue;
            Transform t = a.transform;
            into.Add(new OtherPlayerMark
            {
                clientId = a.OwnerClientId,
                position = t.position,
                forward = t.forward,
                color = ColorOf(a.OwnerClientId),
                name = a.PlayerName,
            });
        }
    }

    /// <summary>Colour of a player, the same on every machine (see the class summary).</summary>
    public static Color ColorOf(ulong clientId)
    {
        GatherIds();
        System.Array.Clear(taken, 0, taken.Length);
        int n = Palette.Length;
        for (int i = 0; i < ids.Count; i++)
        {
            int slot = (int)(ids[i] % (ulong)n);
            if (ids.Count <= n) while (taken[slot]) slot = (slot + 1) % n;
            taken[slot] = true;
            if (ids[i] == clientId) return Palette[slot];
        }
        return Palette[(int)(clientId % (ulong)n)];
    }

    /// <summary>Every player of the session (roster, plus avatars not listed yet), sorted by client id.</summary>
    static void GatherIds()
    {
        ids.Clear();
        NetRoster roster = NetRoster.Instance;
        if (roster != null)
            for (int i = 0; i < roster.Count; i++) AddId(roster.Get(i).ClientId);
        List<NetworkAvatar> all = NetworkAvatar.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null && all[i].IsSpawned) AddId(all[i].OwnerClientId);
        ids.Sort();
    }

    static void AddId(ulong id)
    {
        if (!ids.Contains(id)) ids.Add(id);
    }
}

/// <summary>
/// Pool of « other player » marks under a map layer: an arrow turned to a heading, and on the world map the
/// player's name next to it (the name does not turn).
/// </summary>
public sealed class MapPlayerArrows
{
    readonly Transform parent;
    readonly float size;
    readonly bool withNames;
    readonly List<RectTransform> roots = new List<RectTransform>();
    readonly List<Image> arrows = new List<Image>();
    readonly List<TextMeshProUGUI> names = new List<TextMeshProUGUI>();

    public MapPlayerArrows(Transform parent, float size, bool withNames)
    {
        this.parent = parent;
        this.size = size;
        this.withNames = withNames;
    }

    /// <summary>Shows mark <paramref name="index"/> at <paramref name="anchored"/> (parent space), arrow at <paramref name="angle"/> (UI Z).</summary>
    public void Show(int index, Vector2 anchored, float angle, Color color, string name, float scale, float alpha, float sizeFactor)
    {
        while (roots.Count <= index) Add();
        RectTransform root = roots[index];
        root.gameObject.SetActive(true);
        root.anchoredPosition = anchored;
        root.localScale = new Vector3(scale, scale, 1f);
        root.SetAsLastSibling();

        Image arrow = arrows[index];
        arrow.rectTransform.localEulerAngles = new Vector3(0f, 0f, angle);
        arrow.rectTransform.sizeDelta = new Vector2(size * sizeFactor, size * sizeFactor);
        color.a = alpha;
        arrow.color = color;

        if (!withNames) return;
        TextMeshProUGUI label = names[index];
        bool named = !string.IsNullOrEmpty(name);
        label.gameObject.SetActive(named);
        if (!named) return;
        if (label.text != name) label.text = name;
        label.color = Color.Lerp(color, Color.white, 0.35f);
        label.rectTransform.anchoredPosition = new Vector2(size * sizeFactor * 0.5f + 4f, 0f);
    }

    /// <summary>Hides the marks from <paramref name="count"/> on.</summary>
    public void HideFrom(int count)
    {
        for (int i = count; i < roots.Count; i++)
            if (roots[i] != null && roots[i].gameObject.activeSelf) roots[i].gameObject.SetActive(false);
    }

    void Add()
    {
        var go = new GameObject("OtherPlayer", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var root = (RectTransform)go.transform;
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = Vector2.zero;
        roots.Add(root);
        arrows.Add(MapIcons.Create(root, "Arrow", MapIcons.Arrow, Color.white, size));

        TextMeshProUGUI label = null;
        if (withNames)
        {
            label = UITheme.Current.CreateText(root, "Name", UITextRole.Small);
            label.fontSize = 15f;
            label.fontStyle = FontStyles.Bold;
            label.outlineWidth = 0.25f;
            label.outlineColor = new Color32(0, 0, 0, 220);
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            RectTransform lrt = label.rectTransform;
            lrt.anchorMin = lrt.anchorMax = new Vector2(0.5f, 0.5f);
            lrt.pivot = new Vector2(0f, 0.5f);
            lrt.sizeDelta = new Vector2(240f, 22f);
            label.gameObject.SetActive(false);
        }
        names.Add(label);
    }
}
