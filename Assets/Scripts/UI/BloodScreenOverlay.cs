using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Blood in the screen corners, owned by <see cref="SurvivalHUD"/> (own canvas under every HUD canvas,
/// hidden with the HUD when a panel is open). The centre of the screen always stays clear.
///
///   Hit       : a fresh splatter bursts in 1-2 corners (towards the biter when known), fast in,
///               slow out (<see cref="Hit"/>).
///   Wound     : below <see cref="WoundBelow"/> HP, lasting splatters grow in the corners as health
///               drops (bottom corners first); under <see cref="CriticalBelow"/> they beat slowly.
///   Hunger / thirst : below the critical threshold, dark dried stains, subtler, no pulse.
///
/// Textures: drawn PNGs when present (Resources/UI/Blood/Blood_Splatter_0..3, Blood_Stain_0..1,
/// a bottom-left corner cluster on transparency, see IMAGE_REQUESTS), else procedural ones made
/// once at runtime (<see cref="BloodSplatterTextures"/>).
/// </summary>
public class BloodScreenOverlay
{
    public const float WoundBelow = 60f;
    public const float CriticalBelow = 25f;

    // Corner size, as a fraction of the screen height (the cluster fades towards the centre).
    const float HitSize = 0.62f;
    const float WoundSizeMin = 0.34f, WoundSizeMax = 0.62f;
    const float StainSize = 0.58f;
    // Hit timeline (seconds, unscaled).
    const float HitIn = 0.08f, HitHold = 0.45f, HitOut = 2.6f;

    static readonly Color FreshBlood = new Color(1f, 1f, 1f, 1f);                 // the texture carries the red
    static readonly Color DriedStain = new Color(0.80f, 0.62f, 0.50f, 1f);        // multiplies the dark red: dull brown

    // Corners: 0 bottom-left, 1 bottom-right, 2 top-left, 3 top-right.
    static readonly Vector2[] CornerAnchor = { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
    // Bottom corners come first as the wound worsens, then the top ones.
    static readonly float[] WoundCornerStart = { 0f, 0.12f, 0.38f, 0.5f };

    class Layer
    {
        public Image image;
        public RectTransform rect;
        public float size;      // fraction of screen height
        public float alpha;
    }

    class HitSplat
    {
        public Layer layer;
        public float age = 99f;
        public float peak;
    }

    readonly Layer[] stains = new Layer[4];
    readonly Layer[] wounds = new Layer[4];
    readonly HitSplat[] hits = new HitSplat[4];
    readonly CanvasGroup group;

    /// <summary>Own overlay canvas under every HUD canvas (minimap, clock, gauges stay readable over the blood).</summary>
    const int SortingOrder = -50;

    public BloodScreenOverlay(Transform owner)
    {
        var cgo = new GameObject("BloodOverlayCanvas");
        cgo.transform.SetParent(owner, false);
        Canvas canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        cgo.AddComponent<CanvasScaler>();
        cgo.AddComponent<DedicatedCanvas>();

        var go = new GameObject("BloodOverlay", typeof(RectTransform));
        go.transform.SetParent(cgo.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        group = go.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        for (int c = 0; c < 4; c++)
        {
            stains[c] = NewLayer(go.transform, "Stain_" + c, c, BloodSplatterTextures.Stain(c), DriedStain);
            wounds[c] = NewLayer(go.transform, "Wound_" + c, c, BloodSplatterTextures.Splatter(c + 1), FreshBlood);
            hits[c] = new HitSplat { layer = NewLayer(go.transform, "Hit_" + c, c, BloodSplatterTextures.Splatter(c), FreshBlood) };
        }
    }

    static Layer NewLayer(Transform parent, string name, int corner, Sprite sprite, Color tint)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.raycastTarget = false;
        img.sprite = sprite;
        img.color = new Color(tint.r, tint.g, tint.b, 0f);
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = CornerAnchor[corner];
        // Textures are drawn for the bottom-left corner: mirror them for the others.
        rt.localScale = new Vector3(corner % 2 == 1 ? -1f : 1f, corner >= 2 ? -1f : 1f, 1f);
        rt.pivot = new Vector2(0f, 0f);   // pivot at the screen corner once mirrored
        rt.anchoredPosition = Vector2.zero;
        go.SetActive(false);
        return new Layer { image = img, rect = rt };
    }

    // ───────────────────────── Events ─────────────────────────

    /// <summary>
    /// A blow (bite, fall, other): a splatter in the corner facing <paramref name="fromScreen"/>
    /// (x: -1 left .. 1 right, y: -1 behind/below .. 1 ahead/above; null = random), sometimes the next one too.
    /// </summary>
    public void Hit(float amount, Vector2? fromScreen)
    {
        float peak = Mathf.Clamp(amount / 35f, 0.5f, 1f);
        int first;
        if (fromScreen.HasValue)
        {
            Vector2 d = fromScreen.Value;
            bool right = Mathf.Abs(d.x) < 0.15f ? Random.value < 0.5f : d.x > 0f;
            bool top = Mathf.Abs(d.y) < 0.15f ? Random.value < 0.5f : d.y > 0f;
            first = (right ? 1 : 0) + (top ? 2 : 0);
        }
        else first = Random.Range(0, 4);
        Burst(first, peak);
        // A second corner on the same side, now and then (strong blows more often).
        if (Random.value < 0.35f + 0.4f * peak) Burst(first ^ 2, peak * 0.7f);
    }

    void Burst(int corner, float peak)
    {
        HitSplat h = hits[corner];
        h.layer.image.sprite = BloodSplatterTextures.Splatter(Random.Range(0, BloodSplatterTextures.SplatterCount));
        h.layer.rect.localRotation = Quaternion.Euler(0f, 0f, Random.Range(-8f, 8f));
        h.layer.size = HitSize * Random.Range(0.85f, 1.1f);
        h.peak = Mathf.Max(peak, h.age < HitIn + HitHold ? h.peak : 0f);
        h.age = 0f;
    }

    // ───────────────────────── Per frame ─────────────────────────

    public void Tick(float dt, PlayerVitals vitals, bool visible)
    {
        group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, dt * 4f);
        float px = Screen.height;
        float now = Time.unscaledTime;
        bool alive = vitals != null && !vitals.IsDead;

        // Wound: coverage 0..1 from WoundBelow down to 8 HP.
        float hp = vitals != null ? vitals.Health : 100f;
        float wound = alive ? Mathf.InverseLerp(WoundBelow, 8f, hp) : 0f;
        float beat = alive && hp < CriticalBelow ? 0.5f + 0.5f * Mathf.Sin(now * 2.6f) : 0f;
        for (int c = 0; c < 4; c++)
        {
            float k = Mathf.Clamp01((wound - WoundCornerStart[c]) / (1f - WoundCornerStart[c]));
            Layer w = wounds[c];
            w.size = Mathf.Lerp(WoundSizeMin, WoundSizeMax, k);
            float target = k <= 0f ? 0f : Mathf.Lerp(0.30f, 0.80f, k) - 0.12f * beat * k;
            w.alpha = Mathf.MoveTowards(w.alpha, target, dt * 0.8f);
            Apply(w, px);
        }

        // Hunger / thirst: the worse of the two, below the critical threshold.
        float stain = 0f;
        if (alive)
        {
            NeedsProfile p = vitals.Profile;
            NeedsState n = vitals.Needs;
            float worst = Mathf.Min(n.satiety, n.hydration);
            stain = Mathf.InverseLerp(p.criticalThreshold, 0f, worst);
        }
        for (int c = 0; c < 4; c++)
        {
            Layer s = stains[c];
            s.size = StainSize * Mathf.Lerp(0.8f, 1.05f, stain);
            s.alpha = Mathf.MoveTowards(s.alpha, stain <= 0f ? 0f : Mathf.Lerp(0.35f, 0.8f, stain), dt * 0.4f);
            Apply(s, px);
        }

        // Hits.
        for (int c = 0; c < 4; c++)
        {
            HitSplat h = hits[c];
            h.age += dt;
            float a;
            if (h.age < HitIn) a = h.age / HitIn;
            else if (h.age < HitIn + HitHold) a = 1f;
            else a = 1f - Mathf.Clamp01((h.age - HitIn - HitHold) / HitOut);
            h.layer.alpha = alive || h.age < HitIn + HitHold + HitOut ? a * h.peak : 0f;
            Apply(h.layer, px);
        }
    }

    static void Apply(Layer l, float screenHeight)
    {
        bool on = l.alpha > 0.003f;
        if (l.image.gameObject.activeSelf != on) l.image.gameObject.SetActive(on);
        if (!on) return;
        float side = l.size * screenHeight;
        l.rect.sizeDelta = new Vector2(side, side);
        Color c = l.image.color;
        c.a = l.alpha;
        l.image.color = c;
    }

    // ───────────────────────── Direction of a bite ─────────────────────────

    /// <summary>
    /// Where the nearest creature stands relative to the camera (x right, y ahead), or null.
    /// Used for bites: PlayerVitals reports no source, the biter is the closest beast.
    /// </summary>
    public static Vector2? NearestCreatureDirection(Vector3 player, float maxDistance = 6f)
    {
        Camera cam = Camera.main;
        if (cam == null) return null;
        CreatureBrain best = null;
        float bestD = maxDistance * maxDistance;
        foreach (CreatureBrain b in Object.FindObjectsByType<CreatureBrain>(FindObjectsSortMode.None))
        {
            float d = (b.transform.position - player).sqrMagnitude;
            if (d < bestD) { bestD = d; best = b; }
        }
        if (best == null) return null;
        Vector3 local = cam.transform.InverseTransformDirection(best.transform.position - player);
        var flat = new Vector2(local.x, local.z);
        return flat.sqrMagnitude < 0.0001f ? (Vector2?)null : flat.normalized;
    }
}

/// <summary>
/// Blood textures for <see cref="BloodScreenOverlay"/>: a cluster in the bottom-left corner of a
/// square, thinning towards the opposite corner. Drawn PNGs in Resources/UI/Blood win; otherwise
/// procedural ones: big blots with ragged rims at the corner, drops thrown along rays, specks and
/// a few elongated streaks; dried stains are rounder, flatter and softer.
/// </summary>
public static class BloodSplatterTextures
{
    public const int SplatterCount = 4;
    const int StainCount = 2;
    const int Size = 512;

    static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

    public static Sprite Splatter(int i) => Get("Blood_Splatter_" + (((i % SplatterCount) + SplatterCount) % SplatterCount), false);
    public static Sprite Stain(int i) => Get("Blood_Stain_" + (((i % StainCount) + StainCount) % StainCount), true);

    static Sprite Get(string name, bool dried)
    {
        if (cache.TryGetValue(name, out Sprite s) && s != null) return s;
        Texture2D tex = Resources.Load<Texture2D>("UI/Blood/" + name);
        if (tex == null) tex = Make(name, dried, 1000 + name.GetHashCode() % 997);
        s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), Vector2.zero);
        s.name = name;
        cache[name] = s;
        return s;
    }

    static Texture2D Make(string name, bool dried, int seed)
    {
        var rng = new System.Random(seed);
        float R() => (float)rng.NextDouble();
        var alpha = new float[Size * Size];
        var depth = new float[Size * Size];   // 0 rim .. 1 core of a blot (darker where thick)

        // Big blots hugging the corner (some centred off-screen so they read as cut by the edge).
        int blots = dried ? 4 : 5;
        for (int i = 0; i < blots; i++)
        {
            float ang = R() * 90f * Mathf.Deg2Rad;
            float dist = Size * (0.02f + R() * (dried ? 0.30f : 0.26f));
            float r = Size * (dried ? 0.07f + R() * 0.09f : 0.05f + R() * 0.08f);
            Blot(alpha, depth, Mathf.Cos(ang) * dist, Mathf.Sin(ang) * dist, r, r, 0f, dried ? 0.12f : 0.28f, rng);
        }
        if (dried)
        {
            // A few smaller rounded stains further out.
            for (int i = 0; i < 9; i++)
            {
                float ang = R() * 90f * Mathf.Deg2Rad, dist = Size * (0.2f + R() * 0.45f), r = Size * (0.012f + R() * 0.03f);
                Blot(alpha, depth, Mathf.Cos(ang) * dist, Mathf.Sin(ang) * dist, r, r, 0f, 0.1f, rng);
            }
        }
        else
        {
            // Drops along rays fanning out of the corner, smaller and sparser with distance.
            int rays = 7 + rng.Next(5);
            for (int k = 0; k < rays; k++)
            {
                float ang = (0.05f + R() * 0.9f) * 90f * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                int drops = 6 + rng.Next(10);
                for (int d = 0; d < drops; d++)
                {
                    float t = Mathf.Pow(R(), 0.8f);
                    float dist = Size * (0.12f + t * 0.78f);
                    float r = Size * Mathf.Lerp(0.028f, 0.004f, t) * (0.5f + R());
                    Vector2 p = dir * dist + new Vector2(-dir.y, dir.x) * (R() - 0.5f) * Size * 0.06f;
                    if (R() < 0.18f)   // streak: stretched along the ray
                    {
                        float stretch = 2.2f + R() * 2.5f;
                        Blot(alpha, depth, p.x, p.y, r * stretch, r * 0.7f, ang, 0.15f, rng);
                    }
                    else Blot(alpha, depth, p.x, p.y, r, r, 0f, 0.25f, rng);
                }
            }
            // Fine mist near the corner.
            for (int i = 0; i < 140; i++)
            {
                float ang = R() * 90f * Mathf.Deg2Rad, dist = Size * (0.1f + Mathf.Pow(R(), 1.6f) * 0.6f);
                float r = Size * (0.002f + R() * 0.004f);
                Blot(alpha, depth, Mathf.Cos(ang) * dist, Mathf.Sin(ang) * dist, r, r, 0f, 0.1f, rng);
            }
        }

        var px = new Color32[Size * Size];
        Color rim = dried ? new Color(0.36f, 0.10f, 0.07f) : new Color(0.62f, 0.03f, 0.03f);
        Color core = dried ? new Color(0.20f, 0.06f, 0.05f) : new Color(0.36f, 0.01f, 0.01f);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                int i = y * Size + x;
                float a = alpha[i];
                if (a <= 0f) { px[i] = new Color32(0, 0, 0, 0); continue; }
                // The whole cluster thins out towards the centre of the screen (opposite corner).
                float r01 = Mathf.Sqrt(x * x + y * y) / (Size * 1.2f);
                a *= Mathf.Clamp01(1.15f - r01 * r01 * 1.3f);
                Color c = Color.Lerp(rim, core, depth[i]);
                if (dried) c = Color.Lerp(c, new Color(0.25f, 0.18f, 0.15f), 0.25f * (1f - depth[i]));
                c.a = a * (dried ? 0.85f : 0.96f);
                px[i] = c;
            }
        }
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false, false)
        {
            name = name + "_proc",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return tex;
    }

    /// <summary>
    /// A blot: an ellipse (radii rx, ry, rotated by rot) with a ragged rim (noise on its radius),
    /// anti-aliased; alpha max-combined, depth = how far inside.
    /// </summary>
    static void Blot(float[] alpha, float[] depth, float cx, float cy, float rx, float ry, float rot, float ragged, System.Random rng)
    {
        float reach = Mathf.Max(rx, ry) * (1f + ragged) + 2f;
        int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - reach)), x1 = Mathf.Min(Size - 1, Mathf.CeilToInt(cx + reach));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - reach)), y1 = Mathf.Min(Size - 1, Mathf.CeilToInt(cy + reach));
        if (x0 > x1 || y0 > y1) return;
        float cs = Mathf.Cos(rot), sn = Mathf.Sin(rot);
        float seed = (float)rng.NextDouble() * 100f;
        int lobes = 3 + rng.Next(5);
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                float dx = x - cx, dy = y - cy;
                float u = (dx * cs + dy * sn) / rx, v = (-dx * sn + dy * cs) / ry;
                float d = Mathf.Sqrt(u * u + v * v);
                float ang = Mathf.Atan2(v, u);
                float edge = 1f + ragged * (0.6f * Mathf.Sin(ang * lobes + seed)
                                            + 0.4f * (Mathf.PerlinNoise(seed + Mathf.Cos(ang) * 1.5f, seed + Mathf.Sin(ang) * 1.5f) - 0.5f) * 2f);
                float pxScale = Mathf.Max(rx, ry);
                float a = Mathf.Clamp01((edge - d) * pxScale / 1.2f);   // ~1 px soft edge
                if (a <= 0f) continue;
                int i = y * Size + x;
                if (a > alpha[i]) alpha[i] = a;
                float dep = Mathf.Clamp01(1f - d / edge) * 1.6f;
                if (dep > depth[i]) depth[i] = Mathf.Min(1f, dep);
            }
        }
    }
}
