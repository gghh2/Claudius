using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The hand lanterns of the villagers, seen and lit (lanternes_crochet, user decision of 2026-12-16). Two things apart:
///   - the carried model: every villager holding its own lantern (taken from the hook by its door at dusk,
///     <see cref="NPCRoutine.LanternShown"/>; <see cref="LanternHooks"/>, <see cref="WorldTools"/>) has its lantern model,
///     hanging from its hand on a damped pendulum (<see cref="NPCRoutine.LanternInHand"/>), walking or at a stop (user
///     decision of 2026-12-17: never set down on the ground), never below its feet (kneeling, seated);
///     hidden indoors. No light of its own (the model's are off);
///   - the lights: a small warm point light (no shadows) at the flame, from a pool capped at <see cref="MaxLanterns"/>
///     for the URP budget: only the lit lanterns (<see cref="NPCRoutine.LanternLit"/>: dark enough) closest to the camera
///     get one; the others are dark until they come closer.
/// A travelling merchant on the road at night carries its own lantern (personal gear, no hook).
/// The pool also builds the tool registry once at start, so the hooks and their lanterns are by the doors from the first frame.
/// </summary>
public class NPCLanterns : MonoBehaviour
{
    public const int MaxLanterns = 6;
    const float ReassignInterval = 0.5f;
    const float MaxCameraDistance = 90f;
    // Plus petite que les lanternes sur poteau (12 m, 7) mais lisible à 15-20 m : le porteur éclaire
    // le sentier autour de lui (BACKLOG 960 : 7 m / 1,6 était presque invisible).
    const float LightRange = 10f;
    const float LightIntensity = 3.5f;
    const float FlickerAmount = 0.15f;
    static readonly Color LanternColor = new Color(1f, 0.72f, 0.4f);
    static readonly Vector3 FallbackHandOffset = new Vector3(0.3f, 0.9f, 0.25f);

    // Swing of the lantern hanging below the hand: a damped pendulum driven by the hand's motion.
    const float HangLength = 0.22f;
    const float SwingDamping = 5f;
    const float MaxSwing = 0.45f;     // rad (~26 deg): measured up to 52 deg while walking with 0.9
    const float MaxHandAccel = 10f;   // m/s2, clamps the walk's hand jerks, teleports, first frames

    class Carried
    {
        public GameObject Root;
        public Transform Hang;
        public Vector3 Flame;      // in the hanging space
        public float Bottom;       // from the handle down to the model's lowest point (m)
        public Light Light;
        public NPCRoutine Bearer;
        public float Seed;
        public Vector3 LastPos;
        public Vector3 LastVel;
        public Vector2 Swing;     // x: around world X (bob to -Z), y: around world Z (bob to +X)
        public Vector2 SwingVel;
        public bool Fresh;
        public bool InHand;
    }

    static NPCLanterns instance;
    readonly Dictionary<NPCRoutine, Carried> carried = new Dictionary<NPCRoutine, Carried>();
    readonly List<Carried> spare = new List<Carried>();
    readonly List<Light> freeLights = new List<Light>();
    readonly List<Carried> candidates = new List<Carried>();
    readonly List<NPCRoutine> gone = new List<NPCRoutine>();
    Material bulbMaterial;
    float nextAssign;
    bool registryReady;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    /// <summary>True while <paramref name="bearer"/> holds its lantern up in the hand (its arm is raised: NPCAnimator).</summary>
    public static bool IsCarrying(NPCRoutine bearer)
    {
        if (instance == null || bearer == null) return false;
        return instance.carried.TryGetValue(bearer, out Carried c) && c.Root != null && c.Root.activeSelf && c.InHand;
    }

    /// <summary>Makes sure the pool runs (called by the routines).</summary>
    public static void Ensure()
    {
        if (instance != null) return;
        var go = new GameObject("NPCLanterns");
        instance = go.AddComponent<NPCLanterns>();
    }

    void Update()
    {
        if (!registryReady)
        {
            registryReady = true;
            WorldTools.Prepare();   // the hooks and their lanterns by the doors (lanternes_crochet)
        }
        if (Time.time >= nextAssign)
        {
            nextAssign = Time.time + ReassignInterval;
            Refresh();
            AssignLights();
        }
        foreach (Carried c in carried.Values)
        {
            if (c.Light == null) continue;
            float n = Mathf.PerlinNoise(c.Seed, Time.time * 6f);
            c.Light.intensity = LightIntensity * (1f - FlickerAmount + 2f * FlickerAmount * n);
        }
    }

    /// <summary>A model for every lantern shown, none for the others.</summary>
    void Refresh()
    {
        gone.Clear();
        foreach (KeyValuePair<NPCRoutine, Carried> kv in carried)
            if (kv.Key == null || kv.Value.Root == null || !kv.Key.LanternShown) gone.Add(kv.Key);
        foreach (NPCRoutine r in gone)
        {
            Carried c = carried[r];
            carried.Remove(r);
            Retire(c);
        }
        foreach (NPCRoutine r in NPCRoutine.LanternCandidates)   // the running routines, and the host's bearers on a network client
        {
            if (r == null || !r.LanternShown || carried.ContainsKey(r)) continue;
            Carried c = Take();
            c.Bearer = r;
            c.Fresh = true;
            c.Root.SetActive(true);
            carried[r] = c;
        }
    }

    /// <summary>The lights go to the lit lanterns closest to the camera, <see cref="MaxLanterns"/> at most.</summary>
    void AssignLights()
    {
        Camera cam = Camera.main;
        Vector3 eye = cam != null ? cam.transform.position : Vector3.zero;
        candidates.Clear();
        foreach (Carried c in carried.Values)
        {
            if (!c.Bearer.LanternLit) continue;
            if (cam != null && (c.Root.transform.position - eye).sqrMagnitude > MaxCameraDistance * MaxCameraDistance) continue;
            candidates.Add(c);
        }
        candidates.Sort((a, b) => (a.Root.transform.position - eye).sqrMagnitude.CompareTo((b.Root.transform.position - eye).sqrMagnitude));
        if (candidates.Count > MaxLanterns) candidates.RemoveRange(MaxLanterns, candidates.Count - MaxLanterns);
        foreach (Carried c in carried.Values)
            if (c.Light != null && !candidates.Contains(c)) ReleaseLight(c);
        foreach (Carried c in candidates)
        {
            if (c.Light != null) continue;
            c.Light = FreeLight();
            c.Light.transform.SetParent(c.Hang, false);
            c.Light.transform.localPosition = c.Flame;
            c.Light.gameObject.SetActive(true);
        }
    }

    /// <summary>After the animation moved the hands: the lanterns follow them (swinging).</summary>
    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        float omega2 = 9.81f / HangLength;
        foreach (Carried c in carried.Values)
        {
            NPCRoutine b = c.Bearer;
            if (b == null || c.Root == null) continue;
            if (!b.LanternInHand) { c.InHand = false; continue; }   // not shown any more: retired at the next Refresh
            if (!c.InHand) c.Fresh = true;
            c.InHand = true;
            Transform hand = b.LanternHand;
            Vector3 pos = hand != null ? hand.position : b.transform.TransformPoint(FallbackHandOffset);
            // Kneeling at the fire, seated low: the lantern rests on the ground under the hand, never sinks into it.
            pos.y = Mathf.Max(pos.y, b.transform.position.y + c.Bottom);
            c.Root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, b.transform.eulerAngles.y, 0f));
            if (c.Fresh) { c.LastPos = pos; c.LastVel = Vector3.zero; c.Swing = c.SwingVel = Vector2.zero; c.Fresh = false; }
            Vector3 vel = (pos - c.LastPos) / dt;
            Vector3 acc = Vector3.ClampMagnitude((vel - c.LastVel) / dt, MaxHandAccel);
            c.LastPos = pos;
            c.LastVel = vel;

            Vector2 drive = new Vector2(acc.z, -acc.x) / HangLength;
            Vector2 a = -omega2 * c.Swing - SwingDamping * c.SwingVel + drive;
            c.SwingVel += a * dt;
            c.Swing += c.SwingVel * dt;
            c.Swing = Vector2.ClampMagnitude(c.Swing, MaxSwing);
            c.Hang.rotation = Quaternion.Euler(c.Swing.x * Mathf.Rad2Deg, 0f, c.Swing.y * Mathf.Rad2Deg) * c.Root.transform.rotation;
        }
    }

    // ───────── Models ─────────

    Carried Take()
    {
        if (spare.Count > 0)
        {
            Carried c = spare[spare.Count - 1];
            spare.RemoveAt(spare.Count - 1);
            if (c.Root != null) return c;
        }
        return Build();
    }

    void Retire(Carried c)
    {
        ReleaseLight(c);
        c.Bearer = null;
        if (c.Root == null) return;
        c.Root.SetActive(false);
        spare.Add(c);
    }

    Carried Build()
    {
        var c = new Carried { Root = new GameObject("NPCLantern"), Seed = Random.value * 50f };
        c.Root.transform.SetParent(transform, false);
        c.Hang = new GameObject("Hang").transform;
        c.Hang.SetParent(c.Root.transform, false);

        // Model of the lantern, hanging with the pendulum; without it, the glowing bulb.
        NPCToolProps props = NPCToolProps.Load();
        GameObject model = props != null ? NPCChoreTools.Model("Model", props.lantern) : null;
        c.Flame = model != null ? props.lanternFlame : Vector3.down * HangLength;
        c.Bottom = HangLength + 0.05f;
        if (model != null)
        {
            model.transform.SetParent(c.Hang, false);
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // lit from inside: its shadow would flicker on the bearer
            foreach (Light own in model.GetComponentsInChildren<Light>(true)) own.enabled = false;   // the pool owns the light budget
            model.SetActive(true);
            Renderer[] rs = model.GetComponentsInChildren<Renderer>();
            if (rs.Length > 0)
            {
                Bounds bb = rs[0].bounds;
                foreach (Renderer r in rs) bb.Encapsulate(r.bounds);
                c.Bottom = Mathf.Clamp(c.Root.transform.position.y - bb.min.y, 0.05f, 0.8f);
            }
        }
        else
        {
            var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(bulb.GetComponent<Collider>());
            bulb.name = "Bulb";
            bulb.transform.SetParent(c.Hang, false);
            bulb.transform.localPosition = Vector3.down * HangLength;
            bulb.transform.localScale = Vector3.one * 0.09f;
            Renderer bulbRenderer = bulb.GetComponent<Renderer>();
            bulbRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (BulbMaterial() != null) bulbRenderer.sharedMaterial = BulbMaterial();
        }
        c.Root.SetActive(false);
        return c;
    }

    Light FreeLight()
    {
        if (freeLights.Count > 0)
        {
            Light l = freeLights[freeLights.Count - 1];
            freeLights.RemoveAt(freeLights.Count - 1);
            if (l != null) return l;
        }
        var lightGo = new GameObject("Light");
        lightGo.transform.SetParent(transform, false);
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = LanternColor;
        light.range = LightRange;
        light.intensity = LightIntensity;
        light.shadows = LightShadows.None;
        lightGo.SetActive(false);
        return light;
    }

    void ReleaseLight(Carried c)
    {
        if (c.Light == null) return;
        c.Light.gameObject.SetActive(false);
        c.Light.transform.SetParent(transform, false);
        freeLights.Add(c.Light);
        c.Light = null;
    }

    Material BulbMaterial()
    {
        if (bulbMaterial != null) return bulbMaterial;
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) return null;
        bulbMaterial = new Material(shader) { name = "NPCLanternBulb" };
        bulbMaterial.SetColor("_BaseColor", LanternColor * 2f);
        return bulbMaterial;
    }

    void OnDestroy()
    {
        if (bulbMaterial != null) Destroy(bulbMaterial);
    }
}
