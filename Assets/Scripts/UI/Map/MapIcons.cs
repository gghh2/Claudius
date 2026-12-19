using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Icon set shared by the mini-map and the world map (key M), so a symbol
/// means the same thing on both: diamond = discovered place, target = quest,
/// dot = NPC (blue) or animal (green), arrow = the player (or, on the
/// mini-map edge, the direction of an off-screen quest).
/// Sprites are generated once in code (white shape with a dark rim, tinted by
/// the Image colour); colours come from <see cref="UITheme"/>. House = hamlet,
/// cross = point of interest (wreck...).
/// </summary>
public static class MapIcons
{
    const int TextureSize = 64;
    const float RimWidth = 0.13f; // in shape units (shape spans -1..1)

    static Sprite circle, target, diamond, arrow, house, cross, ring;

    /// <summary>Thin ring: the edge of an approximate area (EXPLORE quest by clues).</summary>
    public static Sprite Ring => ring != null ? ring : (ring = Build("MapIcon_Ring", p => Mathf.Abs(p.magnitude - 0.9f) - 0.05f));

    public static Sprite Circle => circle != null ? circle : (circle = Build("MapIcon_Circle", p => p.magnitude - 0.8f));

    public static Sprite Target => target != null ? target : (target = Build("MapIcon_Target",
        p => Mathf.Min(Mathf.Abs(p.magnitude - 0.64f) - 0.25f, p.magnitude - 0.24f)));

    public static Sprite Diamond => diamond != null ? diamond : (diamond = Build("MapIcon_Diamond",
        p => (Mathf.Abs(p.x) + Mathf.Abs(p.y) - 0.88f) * 0.7071f));

    /// <summary>House outline (pitched roof): a hamlet.</summary>
    public static Sprite House => house != null ? house : (house = Build("MapIcon_House", p => PolygonDistance(p, HouseShape)));

    /// <summary>Saltire cross: a point of interest.</summary>
    public static Sprite Cross => cross != null ? cross : (cross = Build("MapIcon_Cross", p =>
    {
        var q = new Vector2(Mathf.Abs(p.x + p.y), Mathf.Abs(p.x - p.y)) * 0.7071f;
        float bar1 = Mathf.Max(q.x - 0.24f, q.y - 0.78f);
        float bar2 = Mathf.Max(q.y - 0.24f, q.x - 0.78f);
        return Mathf.Min(bar1, bar2);
    }));

    static readonly Vector2[] HouseShape =
    {
        new Vector2(0f, 0.9f), new Vector2(0.85f, 0.1f), new Vector2(0.62f, 0.1f), new Vector2(0.62f, -0.8f),
        new Vector2(-0.62f, -0.8f), new Vector2(-0.62f, 0.1f), new Vector2(-0.85f, 0.1f),
    };

    /// <summary>Arrow head pointing up (+Y): rotate it to the heading.</summary>
    public static Sprite Arrow => arrow != null ? arrow : (arrow = Build("MapIcon_Arrow", p => PolygonDistance(p, ArrowShape)));

    static readonly Vector2[] ArrowShape =
    {
        new Vector2(0f, 0.92f), new Vector2(0.72f, -0.78f), new Vector2(0f, -0.38f), new Vector2(-0.72f, -0.78f),
    };

    public static Sprite SpriteFor(MapPointKind kind)
    {
        switch (kind)
        {
            case MapPointKind.Place: return Diamond;
            case MapPointKind.Quest: return Target;
            case MapPointKind.Hamlet: return House;
            case MapPointKind.Landmark: return Cross;
            default:                 return Circle;
        }
    }

    public static Color ColorFor(MapPointKind kind)
    {
        UITheme theme = UITheme.Current;
        switch (kind)
        {
            case MapPointKind.Place: return theme.accentZone;
            case MapPointKind.Quest: return theme.accentQuest;
            case MapPointKind.Npc:   return theme.accentInfo;
            case MapPointKind.Hamlet: return theme.textPrimary;
            case MapPointKind.Landmark: return theme.accentWarning;
            default:                 return theme.accentFauna;
        }
    }

    /// <summary>Player arrow colour (same as the old mini-map player dot).</summary>
    public static Color PlayerColor => UITheme.Current.accentCredits;

    /// <summary>Icon size relative to <paramref name="baseSize"/> (an animal reads smaller than a place).</summary>
    public static float SizeFor(MapPointKind kind, float baseSize)
    {
        switch (kind)
        {
            case MapPointKind.Place: return baseSize * 1.15f;
            case MapPointKind.Quest: return baseSize * 1.4f;
            case MapPointKind.Npc:   return baseSize * 0.85f;
            case MapPointKind.Hamlet: return baseSize * 1.2f;
            case MapPointKind.Landmark: return baseSize * 1.2f;
            default:                 return baseSize * 0.75f;
        }
    }

    /// <summary>New centred icon (no raycast) under <paramref name="parent"/>.</summary>
    public static Image Create(Transform parent, string name, Sprite sprite, Color color, float size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(size, size);
        var img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        img.preserveAspect = true;
        return img;
    }

    public static Image Create(Transform parent, MapPointKind kind, float baseSize)
    {
        return Create(parent, kind.ToString(), SpriteFor(kind), ColorFor(kind), SizeFor(kind, baseSize));
    }

    /// <summary>Rotation (degrees, UI Z) that points an up-facing arrow along a world heading on a north-up map.</summary>
    public static float HeadingToUiAngle(Vector3 worldForward)
    {
        return -Mathf.Atan2(worldForward.x, worldForward.z) * Mathf.Rad2Deg;
    }

    // ---------- Sprite generation ----------

    delegate float Shape(Vector2 p);

    static Sprite Build(string name, Shape shape)
    {
        var tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, true);
        tex.name = name;
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        float pixel = 2f / TextureSize;
        var pixels = new Color32[TextureSize * TextureSize];
        for (int y = 0; y < TextureSize; y++)
        {
            for (int x = 0; x < TextureSize; x++)
            {
                var p = new Vector2((x + 0.5f) * pixel - 1f, (y + 0.5f) * pixel - 1f);
                float d = shape(p);
                float coverage = Mathf.Clamp01(0.5f - d / pixel);
                float inner = Mathf.Clamp01(0.5f - (d + RimWidth) / pixel);
                float shade = Mathf.Lerp(0.08f, 1f, inner);       // dark rim, white body
                float alpha = coverage * Mathf.Lerp(0.85f, 1f, inner);
                pixels[y * TextureSize + x] = new Color(shade, shade, shade, alpha);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        var sprite = Sprite.Create(tex, new Rect(0, 0, TextureSize, TextureSize), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = name;
        return sprite;
    }

    /// <summary>Signed distance to a convex or concave polygon (negative inside).</summary>
    static float PolygonDistance(Vector2 p, Vector2[] poly)
    {
        float best = float.MaxValue;
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            Vector2 a = poly[j], b = poly[i];
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            best = Mathf.Min(best, (p - (a + ab * t)).magnitude);
            if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside ? -best : best;
    }
}
