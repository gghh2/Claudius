using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Signs of the fauna around its territories (piste « traces et pistes de bêtes », 2026-12-18): trails of
/// footprints that lead to the den, droppings, the bones of old prey around the predators, nests with eggs. The
/// live animals already leave fresh prints (CreatureFootprints); these signs exist even when no animal is around,
/// so the player can read the country and follow a trail to a territory (HUNT quests, the naturalist's notebook).
///
/// Generated, never placed: from the ecosystem territories (centre, radius, species) and the terrain (read only),
/// deterministic per territory id, so nothing is saved. Built when the local player comes within
/// <see cref="BuildRange"/> of a territory, removed beyond <see cref="ReleaseRange"/>. The prints reuse the shared
/// footprint pool and the species' own print material and size (from its prefab), so they look like the live ones
/// and the stealth highlight shows them too.
///
/// Reading: walking up to a sign (a few metres) tells, once in a while, what it is and where the trail goes. The
/// species is named only if the notebook knows it (FaunaNotebook), otherwise the print is described.
/// Multi: the signs are world decoration, the same for all; the reading is local to the player who walks there.
/// </summary>
public class FaunaSignField : MonoBehaviour
{
    const float BuildRange = 240f;
    const float ReleaseRange = 320f;
    const float CheckInterval = 1f;
    const float ReadInterval = 0.5f;
    const float ReadDistance = 3f;
    const float ReadCooldown = 75f;        // s before the same group of signs speaks again
    const int TrailsPerTerritory = 2;
    const float TrailOutside = 70f;        // the trail starts this far beyond the territory edge
    const int MaxPrintsPerTerritory = 160; // the footprint pool is shared with the live animals (FootprintPool.GlobalCap)
    const float PrintLifetime = 3600f;     // pool lifetime (s): long, the trail is rebuilt when the player comes back
    const float PrintFade = 600f;
    const float MaxSlope = 40f;

    enum SignKind { Prints, Droppings, Bones, Nest }

    struct SignPoint
    {
        public Vector3 position;
        public SignKind kind;
        public int group;          // signs of one group speak once per cooldown
        public Vector3 towardDen;  // prints: where the trail goes
    }

    class TerritorySigns
    {
        public readonly List<FootprintPool.Handle> prints = new List<FootprintPool.Handle>();
        public readonly List<GameObject> props = new List<GameObject>();
        public readonly List<SignPoint> points = new List<SignPoint>();
        public CreatureSpeciesId species;
    }

    struct PrintStyle
    {
        public bool valid;
        public Material material;
        public Material manusMaterial;
        public Vector2 size;
        public Vector2 manusSize;
        public float halfGauge;
        public float stride;
    }

    static bool hooked;

    readonly Dictionary<int, TerritorySigns> built = new Dictionary<int, TerritorySigns>();
    readonly Dictionary<CreatureSpeciesId, PrintStyle> styles = new Dictionary<CreatureSpeciesId, PrintStyle>();
    readonly Dictionary<int, float> lastRead = new Dictionary<int, float>();
    readonly List<int> toRelease = new List<int>();
    FaunaSignSet set;
    bool setLoaded;
    Material droppingsMaterial, eggMaterial;
    float nextCheck, nextRead;
    int nextGroup;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => hooked = false;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        SceneManager.sceneLoaded += (scene, mode) =>
        {
            if (scene.name == SceneNames.Game) new GameObject("FaunaSignField").AddComponent<FaunaSignField>();
        };
    }

    void Update()
    {
        PlayerVitals local = PlayerRegistry.LocalVitals;   // the local player (single access point)
        if (local == null) return;
        Vector3 player = local.transform.position;

        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + CheckInterval;
            Stream(player);
        }
        if (Time.unscaledTime >= nextRead)
        {
            nextRead = Time.unscaledTime + ReadInterval;
            ReadNearby(player);
        }
    }

    void OnDestroy()
    {
        foreach (TerritorySigns signs in built.Values) Release(signs);
        built.Clear();
        if (droppingsMaterial != null) Destroy(droppingsMaterial);
        if (eggMaterial != null) Destroy(eggMaterial);
    }

    // ───────────────────────── Streaming ─────────────────────────

    void Stream(Vector3 player)
    {
        EcosystemManager eco = EcosystemManager.Instance;
        EcosystemModel model = eco != null ? eco.Model : null;
        if (model == null) return;

        var present = new HashSet<int>();
        foreach (EcosystemTerritory t in model.Territories)
        {
            if (t == null || !HasSigns(t.species)) continue;
            present.Add(t.id);
            float d = Flat(player, t.center) - t.radius;
            if (!built.ContainsKey(t.id) && d < BuildRange) built[t.id] = Build(t, eco.Config);
            else if (built.ContainsKey(t.id) && d > ReleaseRange) toRelease.Add(t.id);
        }
        foreach (int id in built.Keys) if (!present.Contains(id) && !toRelease.Contains(id)) toRelease.Add(id);   // territory gone
        foreach (int id in toRelease)
        {
            Release(built[id]);
            built.Remove(id);
        }
        toRelease.Clear();
    }

    static bool HasSigns(CreatureSpeciesId s) =>
        s == CreatureSpeciesId.Velociraptor || s == CreatureSpeciesId.TRex || s == CreatureSpeciesId.Bear
        || s == CreatureSpeciesId.Brachiosaurus || s == CreatureSpeciesId.Triceratops
        || s == CreatureSpeciesId.Ankylosaurus || s == CreatureSpeciesId.Protoceratops;

    void Release(TerritorySigns signs)
    {
        FootprintPool pool = FootprintPool.Get(FootprintRenderMode.Quad);
        if (pool != null) foreach (FootprintPool.Handle h in signs.prints) pool.Release(h);
        foreach (GameObject go in signs.props) if (go != null) Destroy(go);
        signs.prints.Clear();
        signs.props.Clear();
        signs.points.Clear();
    }

    TerritorySigns Build(EcosystemTerritory t, EcosystemConfig config)
    {
        var signs = new TerritorySigns { species = t.species };
        var rng = new System.Random(t.id * 7919 + (int)t.species * 104729);
        bool predator = FaunaSpeciesRegistry.IsPredator(t.species);
        PrintStyle style = StyleOf(t.species, config);

        if (style.valid)
            for (int i = 0; i < TrailsPerTerritory; i++) LayTrail(t, style, rng, i, predator, signs);

        // Droppings: a few heaps inside the territory.
        int heaps = 2 + rng.Next(2);
        for (int i = 0; i < heaps; i++)
            AddDroppings(PointIn(t, rng, 0.75f), t.species, rng, signs);

        if (predator)
        {
            int remains = 1 + rng.Next(2);
            for (int i = 0; i < remains; i++) AddBones(PointIn(t, rng, 0.6f), rng, signs);
        }
        if (t.species == CreatureSpeciesId.Velociraptor || t.species == CreatureSpeciesId.TRex || t.species == CreatureSpeciesId.Protoceratops)
            AddNest(t, rng, signs);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna))
            Debug.Log($"[Fauna] Traces du territoire {t.id} ({t.species}) : {signs.prints.Count} empreintes, {signs.props.Count} objets");
        return signs;
    }

    // ───────────────────────── Trails ─────────────────────────

    /// <summary>The species' print, read from its prefab (same material and size as the live animal's prints).</summary>
    PrintStyle StyleOf(CreatureSpeciesId species, EcosystemConfig config)
    {
        if (styles.TryGetValue(species, out PrintStyle cached)) return cached;
        var style = new PrintStyle();
        if (config != null && config.species != null)
        {
            foreach (EcosystemSpeciesProfile p in config.species)
            {
                if (p == null || p.species != species || p.prefab == null) continue;
                CreatureFootprints prints = p.prefab.GetComponentInChildren<CreatureFootprints>(true);
                if (prints == null || prints.quadMaterial == null) break;
                float scale = CreatureRig.BodyScale(p.prefab.transform);
                style.valid = true;
                style.material = prints.quadMaterial;
                style.manusMaterial = prints.manusQuadMaterial;
                style.size = prints.printSize * scale;
                style.manusSize = prints.manusPrintSize * scale;
                style.halfGauge = Mathf.Max(0.08f, prints.fallbackHalfGauge * scale * Mathf.Lerp(0.5f, 1f, prints.trackwayGauge));
                style.stride = Mathf.Clamp(style.size.y * 3.5f, 0.7f, 3.8f);
                break;
            }
        }
        styles[species] = style;
        return style;
    }

    /// <summary>A meandering trail from well outside the territory to its heart; the toes point to the den.</summary>
    void LayTrail(EcosystemTerritory t, PrintStyle style, System.Random rng, int index, bool predator, TerritorySigns signs)
    {
        FootprintPool pool = FootprintPool.Get(FootprintRenderMode.Quad);
        if (pool == null) return;
        float angle = (float)(rng.NextDouble() * Mathf.PI * 2.0) + index * Mathf.PI * 0.9f;
        Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        Vector3 from = t.center + dir * (t.radius + TrailOutside);
        Vector3 to = t.center + dir * (t.radius * 0.35f);
        float length = Flat(from, to);
        float wave = 25f + (float)rng.NextDouble() * 25f, amplitude = 3f + (float)rng.NextDouble() * 5f;
        float phase = (float)rng.NextDouble() * 10f;
        int group = nextGroup++;
        int budget = signs.prints.Count + MaxPrintsPerTerritory / TrailsPerTerritory;
        bool left = true;
        int step = 0;
        for (float s = 0f; s <= length; s += style.stride * 0.5f, step++)
        {
            // Position along the trail, swaying; heading = local tangent toward the den.
            Vector3 along = Vector3.Lerp(from, to, s / length);
            Vector3 at = along + side * (Mathf.Sin(s / wave + phase) * amplitude);
            Vector3 ahead = Vector3.Lerp(from, to, Mathf.Min(1f, (s + 1f) / length)) + side * (Mathf.Sin((s + 1f) / wave + phase) * amplitude);
            Vector3 heading = ahead - at;
            heading.y = 0f;
            if (heading.sqrMagnitude < 1e-4f) continue;
            heading.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, heading);
            Vector3 foot = at + right * (left ? -style.halfGauge : style.halfGauge);
            left = !left;
            // Prints only show on soft ground: the trail comes and goes (and stays within the pool budget).
            if (Mathf.PerlinNoise(s * 0.06f + phase, index * 3.7f) < 0.42f) continue;
            if (signs.prints.Count >= budget) break;
            if (Place(pool, style.material, foot, heading, style.size, left, t.species, predator, rng, signs)
                && step % 6 == 0)
                signs.points.Add(new SignPoint { position = foot, kind = SignKind.Prints, group = group, towardDen = (t.center - foot) });
            if (style.manusMaterial != null)
                Place(pool, style.manusMaterial, foot + heading * style.stride * 0.35f, heading, style.manusSize, left, t.species, predator, rng, signs);
        }
    }

    bool Place(FootprintPool pool, Material material, Vector3 at, Vector3 heading, Vector2 size, bool mirror,
               CreatureSpeciesId species, bool predator, System.Random rng, TerritorySigns signs)
    {
        if (!TryGround(at.x, at.z, out Vector3 point, out Vector3 normal)) return false;
        if (Vector3.Angle(normal, Vector3.up) > MaxSlope) return false;
        Vector3 toes = Vector3.ProjectOnPlane(heading, normal);
        if (toes.sqrMagnitude < 1e-4f) return false;
        Quaternion rotation = Quaternion.LookRotation(-normal, toes.normalized) * Quaternion.Euler(0f, 0f, (float)(rng.NextDouble() * 12.0 - 6.0));
        float jitter = 1f + (float)(rng.NextDouble() * 0.1 - 0.05);
        signs.prints.Add(pool.Spawn(material, point, rotation, size * jitter, 0.4f, mirror, PrintLifetime, PrintFade, species, predator));
        return true;
    }

    // ───────────────────────── Props ─────────────────────────

    void AddDroppings(Vector3 around, CreatureSpeciesId species, System.Random rng, TerritorySigns signs)
    {
        if (!TryGround(around.x, around.z, out Vector3 ground, out _)) return;
        float size = DroppingSize(species);
        var heap = new GameObject("FaunaSign_Droppings");
        heap.transform.position = ground;
        int lumps = 3 + rng.Next(4);
        for (int i = 0; i < lumps; i++)
        {
            Vector2 o = Random2(rng) * size * 1.6f;
            Vector3 p = ground + new Vector3(o.x, size * 0.25f, o.y);
            if (TryGround(p.x, p.z, out Vector3 g, out _)) p.y = g.y + size * 0.25f;
            GameObject lump = Sphere(heap.transform, p, new Vector3(size, size * 0.55f, size * 1.3f) * (0.75f + (float)rng.NextDouble() * 0.5f),
                                     Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), DroppingsMaterial);
            lump.name = "Lump";
        }
        signs.props.Add(heap);
        signs.points.Add(new SignPoint { position = ground, kind = SignKind.Droppings, group = nextGroup++ });
    }

    void AddBones(Vector3 around, System.Random rng, TerritorySigns signs)
    {
        FaunaSignSet s = Set;
        if (s == null || s.bones == null || s.bones.Length == 0) return;
        GameObject prefab = s.bones[rng.Next(s.bones.Length)];
        if (prefab == null || !TryGround(around.x, around.z, out Vector3 ground, out Vector3 normal)) return;
        Quaternion rot = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
        GameObject bones = Instantiate(prefab, ground, rot);
        bones.name = "FaunaSign_Bones";
        signs.props.Add(bones);
        signs.points.Add(new SignPoint { position = ground, kind = SignKind.Bones, group = nextGroup++ });
    }

    void AddNest(EcosystemTerritory t, System.Random rng, TerritorySigns signs)
    {
        // At the heart of the territory (HiddenDiscoveries puts the den / laying ground there too).
        if (!TryGround(t.center.x, t.center.z, out Vector3 ground, out _)) return;
        float egg = t.species == CreatureSpeciesId.TRex ? 0.22f : t.species == CreatureSpeciesId.Velociraptor ? 0.12f : 0.1f;
        var nest = new GameObject("FaunaSign_Nest");
        nest.transform.position = ground;
        FaunaSignSet s = Set;
        if (s != null && s.nestSticks != null)
        {
            GameObject sticks = Instantiate(s.nestSticks, ground, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), nest.transform);
            sticks.name = "Sticks";
        }
        int eggs = 3 + rng.Next(4);
        for (int i = 0; i < eggs; i++)
        {
            float a = i * Mathf.PI * 2f / eggs + (float)rng.NextDouble() * 0.4f;
            Vector3 p = ground + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * egg * 1.3f + Vector3.up * egg * 0.55f;
            Quaternion r = Quaternion.Euler(70f + (float)rng.NextDouble() * 20f, a * Mathf.Rad2Deg, 0f);
            Sphere(nest.transform, p, new Vector3(egg, egg, egg * 1.45f), r, EggMaterial).name = "Egg";
        }
        signs.props.Add(nest);
        signs.points.Add(new SignPoint { position = ground, kind = SignKind.Nest, group = nextGroup++ });
    }

    static float DroppingSize(CreatureSpeciesId s)
    {
        switch (s)
        {
            case CreatureSpeciesId.TRex: return 0.22f;
            case CreatureSpeciesId.Brachiosaurus: return 0.3f;
            case CreatureSpeciesId.Triceratops:
            case CreatureSpeciesId.Ankylosaurus: return 0.2f;
            case CreatureSpeciesId.Bear: return 0.09f;
            case CreatureSpeciesId.Protoceratops: return 0.07f;
            default: return 0.06f;
        }
    }

    static GameObject Sphere(Transform parent, Vector3 position, Vector3 scale, Quaternion rotation, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Collider c = go.GetComponent<Collider>();
        if (c != null) Destroy(c);
        go.transform.SetParent(parent, true);
        go.transform.SetPositionAndRotation(position, rotation);
        go.transform.localScale = scale;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    FaunaSignSet Set
    {
        get
        {
            if (!setLoaded) { setLoaded = true; set = Resources.Load<FaunaSignSet>(FaunaSignSet.ResourcePath); }
            return set;
        }
    }

    Material DroppingsMaterial => droppingsMaterial != null ? droppingsMaterial
        : (droppingsMaterial = LitMaterial("FaunaSign_Droppings", new Color(0.19f, 0.14f, 0.09f), 0.45f));

    Material EggMaterial => eggMaterial != null ? eggMaterial
        : (eggMaterial = LitMaterial("FaunaSign_Egg", new Color(0.86f, 0.82f, 0.72f), 0.25f));

    static Material LitMaterial(string name, Color color, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var m = new Material(shader) { name = name };
        m.SetColor("_BaseColor", color);
        m.color = color;
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        return m;
    }

    // ───────────────────────── Reading ─────────────────────────

    void ReadNearby(Vector3 player)
    {
        float sqr = ReadDistance * ReadDistance;
        foreach (TerritorySigns signs in built.Values)
        {
            foreach (SignPoint p in signs.points)
            {
                float dx = p.position.x - player.x, dz = p.position.z - player.z;
                if (dx * dx + dz * dz > sqr || Mathf.Abs(p.position.y - player.y) > 3f) continue;
                if (lastRead.TryGetValue(p.group, out float when) && Time.unscaledTime - when < ReadCooldown) continue;
                lastRead[p.group] = Time.unscaledTime;
                Tell(Describe(p, signs.species));
                return;
            }
        }
    }

    static void Tell(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo(text);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Fauna)) Debug.Log("[Fauna] Trace lue : " + text);
    }

    static string Describe(SignPoint p, CreatureSpeciesId species)
    {
        bool known = FaunaNotebook.Instance != null && FaunaNotebook.Instance.Knows(species);
        string who = known ? FaunaSpeciesRegistry.DisplayName(species).ToLowerInvariant() : null;
        string hunted = IsHunted(species) ? " C'est peut-être la bête que vous chassez." : "";
        switch (p.kind)
        {
            case SignKind.Prints:
                string where = $"la piste file vers le {Direction(p.towardDen)}";
                return known
                    ? $"Empreintes de {who} : {where}.{hunted}"
                    : $"Empreintes d'une bête inconnue ({PrintShape(species)}) : {where}.";
            case SignKind.Droppings:
                return known
                    ? $"Déjections de {who} : son territoire est tout proche.{hunted}"
                    : "Déjections d'une bête que vous ne connaissez pas : son territoire est tout proche.";
            case SignKind.Bones:
                return "Restes d'une proie, os rongés : un prédateur chasse par ici.";
            case SignKind.Nest:
                return known
                    ? $"Un nid d'œufs de {who}. Les adultes ne sont jamais loin."
                    : "Un nid, des œufs d'une bête inconnue. Les adultes ne sont jamais loin.";
        }
        return null;
    }

    /// <summary>What the print looks like when the species is not in the notebook yet.</summary>
    static string PrintShape(CreatureSpeciesId s)
    {
        switch (s)
        {
            case CreatureSpeciesId.Velociraptor: return "trois doigts fins, longs comme une main";
            case CreatureSpeciesId.TRex: return "trois doigts énormes, longs comme un bras";
            case CreatureSpeciesId.Brachiosaurus: return "ronds, larges comme un tonneau";
            case CreatureSpeciesId.Triceratops:
            case CreatureSpeciesId.Ankylosaurus: return "larges, à gros doigts arrondis";
            case CreatureSpeciesId.Protoceratops: return "petits, à quatre doigts";
            case CreatureSpeciesId.Bear: return "cinq griffes";
            default: return "des marques confuses";
        }
    }

    /// <summary>An active HUNT quest of the local player is after this species.</summary>
    static bool IsHunted(CreatureSpeciesId species)
    {
        QuestManager qm = QuestManager.Instance;
        if (qm == null || qm.activeQuests == null) return false;
        foreach (ActiveQuest q in qm.activeQuests)
        {
            if (q == null || q.isCompleted || q.questData == null || q.questData.questType != QuestType.HUNT) continue;
            if (FaunaSpeciesRegistry.TryParse(q.questData.objectName, out CreatureSpeciesId s) && s == species) return true;
        }
        return false;
    }

    static readonly string[] Directions = { "nord", "nord-est", "est", "sud-est", "sud", "sud-ouest", "ouest", "nord-ouest" };

    static string Direction(Vector3 v)
    {
        float angle = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;   // +Z = north
        return Directions[Mathf.RoundToInt(Mathf.Repeat(angle, 360f) / 45f) % 8];
    }

    // ───────────────────────── Ground ─────────────────────────

    static Vector3 PointIn(EcosystemTerritory t, System.Random rng, float fraction)
    {
        Vector2 o = Random2(rng) * t.radius * fraction;
        return t.center + new Vector3(o.x, 0f, o.y);
    }

    /// <summary>Uniform point in the unit disc.</summary>
    static Vector2 Random2(System.Random rng)
    {
        float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
        float r = Mathf.Sqrt((float)rng.NextDouble());
        return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
    }

    /// <summary>Terrain surface (never a roof or a rock), above the water.</summary>
    static bool TryGround(float x, float z, out Vector3 point, out Vector3 normal)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            Vector3 o = t.GetPosition();
            Vector3 size = t.terrainData.size;
            if (x < o.x || z < o.z || x > o.x + size.x || z > o.z + size.z) continue;
            float y = t.SampleHeight(new Vector3(x, 0f, z)) + o.y;
            if (WaterLevel.IsAvailable && y < WaterLevel.Height + 0.05f) break;
            point = new Vector3(x, y, z);
            normal = t.terrainData.GetInterpolatedNormal((x - o.x) / size.x, (z - o.z) / size.z);
            return true;
        }
        point = Vector3.zero;
        normal = Vector3.up;
        return false;
    }

    static float Flat(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
