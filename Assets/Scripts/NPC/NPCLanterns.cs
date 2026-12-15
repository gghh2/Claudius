using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lanterns carried by NPCs walking at night: a small warm point light (no shadows) at the flame
/// of a lantern model hanging from the hand (<see cref="NPCToolProps.lantern"/>), or a tiny glowing
/// bulb when that model is missing. A pool caps the number of lights for the URP budget:
/// only the <see cref="MaxLanterns"/> bearers closest to the camera get one; the others
/// walk in the dark until they come closer. Bearers ask through
/// <see cref="NPCRoutine.WantsLantern"/>; no component to place.
/// </summary>
public class NPCLanterns : MonoBehaviour
{
    public const int MaxLanterns = 6;
    const float ReassignInterval = 0.5f;
    const float MaxCameraDistance = 90f;
    const float LightRange = 7f;
    const float LightIntensity = 1.6f;
    const float FlickerAmount = 0.15f;
    static readonly Color LanternColor = new Color(1f, 0.72f, 0.4f);
    static readonly Vector3 FallbackHandOffset = new Vector3(0.3f, 0.9f, 0.25f);

    // Swing of the lantern hanging below the hand: a damped pendulum driven by the hand's motion.
    const float HangLength = 0.22f;
    const float SwingDamping = 5f;
    const float MaxSwing = 0.45f;     // rad (~26 deg): measured up to 52 deg while walking with 0.9
    const float MaxHandAccel = 10f;   // m/s2, clamps the walk's hand jerks, teleports, first frames

    class Lantern
    {
        public GameObject Root;
        public Transform Hang;
        public Light Light;
        public NPCRoutine Bearer;
        public float Seed;
        public Vector3 LastPos;
        public Vector3 LastVel;
        public Vector2 Swing;     // x: around world X (bob to -Z), y: around world Z (bob to +X)
        public Vector2 SwingVel;
        public bool Fresh;
    }

    static NPCLanterns instance;
    readonly List<Lantern> pool = new List<Lantern>();
    readonly List<NPCRoutine> candidates = new List<NPCRoutine>();
    Material bulbMaterial;
    float nextAssign;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    /// <summary>True while <paramref name="bearer"/> holds one of the pool's lanterns (its arm is raised).</summary>
    public static bool IsCarrying(NPCRoutine bearer)
    {
        if (instance == null || bearer == null) return false;
        foreach (Lantern l in instance.pool)
            if (l.Bearer == bearer) return true;
        return false;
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
        if (Time.time >= nextAssign)
        {
            nextAssign = Time.time + ReassignInterval;
            Assign();
        }
        foreach (Lantern l in pool)
        {
            if (l.Bearer == null) continue;
            float n = Mathf.PerlinNoise(l.Seed, Time.time * 6f);
            l.Light.intensity = LightIntensity * (1f - FlickerAmount + 2f * FlickerAmount * n);
        }
    }

    /// <summary>After the animation moved the hands: the lanterns swing below them.</summary>
    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        float omega2 = 9.81f / HangLength;
        foreach (Lantern l in pool)
        {
            if (l.Bearer == null || l.Hang == null) continue;
            Vector3 pos = l.Root.transform.position;
            if (l.Fresh) { l.LastPos = pos; l.LastVel = Vector3.zero; l.Swing = l.SwingVel = Vector2.zero; l.Fresh = false; }
            Vector3 vel = (pos - l.LastPos) / dt;
            Vector3 acc = Vector3.ClampMagnitude((vel - l.LastVel) / dt, MaxHandAccel);
            l.LastPos = pos;
            l.LastVel = vel;

            Vector2 drive = new Vector2(acc.z, -acc.x) / HangLength;
            Vector2 a = -omega2 * l.Swing - SwingDamping * l.SwingVel + drive;
            l.SwingVel += a * dt;
            l.Swing += l.SwingVel * dt;
            l.Swing = Vector2.ClampMagnitude(l.Swing, MaxSwing);
            l.Hang.rotation = Quaternion.Euler(l.Swing.x * Mathf.Rad2Deg, 0f, l.Swing.y * Mathf.Rad2Deg);
        }
    }

    void Assign()
    {
        pool.RemoveAll(l => l.Root == null); // destroyed with a bearer
        Camera cam = Camera.main;
        Vector3 eye = cam != null ? cam.transform.position : Vector3.zero;
        candidates.Clear();
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null || !r.WantsLantern) continue;
            if (cam != null && (r.transform.position - eye).sqrMagnitude > MaxCameraDistance * MaxCameraDistance) continue;
            candidates.Add(r);
        }
        candidates.Sort((a, b) => (a.transform.position - eye).sqrMagnitude.CompareTo((b.transform.position - eye).sqrMagnitude));
        if (candidates.Count > MaxLanterns) candidates.RemoveRange(MaxLanterns, candidates.Count - MaxLanterns);

        // Keep the lanterns of bearers still chosen; free the others.
        foreach (Lantern l in pool)
        {
            if (l.Bearer != null && candidates.Contains(l.Bearer)) { candidates.Remove(l.Bearer); continue; }
            Detach(l);
        }
        foreach (NPCRoutine r in candidates) Attach(FreeLantern(), r);
    }

    Lantern FreeLantern()
    {
        foreach (Lantern l in pool)
            if (l.Bearer == null) return l;
        var lantern = new Lantern { Root = new GameObject("NPCLantern"), Seed = Random.value * 50f };
        lantern.Root.transform.SetParent(transform, false);
        lantern.Hang = new GameObject("Hang").transform;
        lantern.Hang.SetParent(lantern.Root.transform, false);

        // Model of the lantern, hanging with the pendulum; without it, the glowing bulb.
        NPCToolProps props = NPCToolProps.Load();
        GameObject model = props != null ? NPCChoreTools.Model("Model", props.lantern) : null;
        Vector3 flame = model != null ? props.lanternFlame : Vector3.down * HangLength;
        if (model != null)
        {
            model.transform.SetParent(lantern.Hang, false);
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // lit from inside: its shadow would flicker on the bearer
            foreach (Light own in model.GetComponentsInChildren<Light>(true)) own.enabled = false;   // the pool owns the light budget
            model.SetActive(true);
        }

        var lightGo = new GameObject("Light");
        lightGo.transform.SetParent(lantern.Hang, false);
        lightGo.transform.localPosition = flame;
        lantern.Light = lightGo.AddComponent<Light>();
        lantern.Light.type = LightType.Point;
        lantern.Light.color = LanternColor;
        lantern.Light.range = LightRange;
        lantern.Light.intensity = LightIntensity;
        lantern.Light.shadows = LightShadows.None;

        if (model == null)
        {
            var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(bulb.GetComponent<Collider>());
            bulb.name = "Bulb";
            bulb.transform.SetParent(lantern.Hang, false);
            bulb.transform.localPosition = Vector3.down * HangLength;
            bulb.transform.localScale = Vector3.one * 0.09f;
            Renderer bulbRenderer = bulb.GetComponent<Renderer>();
            bulbRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (BulbMaterial() != null) bulbRenderer.sharedMaterial = BulbMaterial();
        }

        lantern.Root.SetActive(false);
        pool.Add(lantern);
        return lantern;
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

    static void Attach(Lantern l, NPCRoutine bearer)
    {
        l.Bearer = bearer;
        Transform hand = bearer.LanternHand;
        l.Root.transform.SetParent(hand != null ? hand : bearer.transform, false);
        l.Root.transform.localPosition = hand != null ? Vector3.zero : FallbackHandOffset;
        l.Root.transform.localRotation = Quaternion.identity;
        l.Fresh = true;
        if (l.Hang != null)
        {
            // Keep the authored size whatever the scale of the hand bone.
            Vector3 sc = l.Root.transform.lossyScale;
            l.Hang.localScale = new Vector3(1f / Mathf.Max(1e-4f, sc.x), 1f / Mathf.Max(1e-4f, sc.y), 1f / Mathf.Max(1e-4f, sc.z));
        }
        l.Root.SetActive(true);
    }

    void Detach(Lantern l)
    {
        l.Bearer = null;
        if (l.Root == null) return;
        l.Root.SetActive(false);
        l.Root.transform.SetParent(transform, false);
    }

    void OnDestroy()
    {
        if (bulbMaterial != null) Destroy(bulbMaterial);
    }
}
