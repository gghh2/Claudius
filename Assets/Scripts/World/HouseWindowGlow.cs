using UnityEngine;

/// <summary>
/// Warm interior glow of a settler house at night (C02): the house material carries a baked window /
/// doorway emission mask; this drives its _EmissionColor per renderer (MaterialPropertyBlock, no extra
/// lights) from WorldDaylight.Night, only while one of the NPCHome residents is near the door.
/// Cheap: re-evaluated every few seconds, staggered, and skipped when the camera is far.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NPCHome))]
public class HouseWindowGlow : MonoBehaviour
{
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [SerializeField] Color glow = new Color(1f, 0.62f, 0.3f);
    [SerializeField, Min(0f)] float intensity = 2.5f;
    [Tooltip("A resident closer than this to the door (m) counts as 'at home'.")]
    [SerializeField, Min(1f)] float homeRadius = 10f;
    [SerializeField, Min(10f)] float maxCameraDistance = 180f;
    [SerializeField, Min(0.2f)] float interval = 2f;

    NPCHome home;
    Renderer[] renderers;
    MaterialPropertyBlock block;
    float next;
    float applied = -1f;

    void Awake()
    {
        home = GetComponent<NPCHome>();
        renderers = GetComponentsInChildren<Renderer>(true);
        block = new MaterialPropertyBlock();
        next = Time.time + Random.value * interval;
        Apply(0f);
    }

    void Update()
    {
        if (Time.time < next) return;
        next = Time.time + interval;

        float target = 0f;
        Camera cam = Camera.main;
        bool near = cam == null || (cam.transform.position - transform.position).sqrMagnitude < maxCameraDistance * maxCameraDistance;
        if (near)
        {
            float night = Mathf.Clamp01(WorldDaylight.Night * 1.5f - 0.25f);
            if (night > 0f && ResidentHome()) target = night;
        }
        if (!Mathf.Approximately(target, applied)) Apply(target);
    }

    bool ResidentHome()
    {
        Vector3 door = home.Door;
        float r2 = homeRadius * homeRadius;
        foreach (GameObject npc in home.Occupants)
            if (npc != null && npc.activeInHierarchy && (npc.transform.position - door).sqrMagnitude < r2) return true;
        return false;
    }

    void Apply(float level)
    {
        applied = level;
        Color c = glow * (intensity * level);
        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            r.GetPropertyBlock(block);
            block.SetColor(EmissionColorId, c);
            r.SetPropertyBlock(block);
        }
    }
}
