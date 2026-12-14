using UnityEngine;

/// <summary>
/// Turns the costly parts of a water effect (particles of a waterfall or of a
/// rapids patch) off when the camera is far, and back on when it comes near.
/// The waterfall sheet itself is a plain mesh and stays visible from afar.
/// Checks a few times per second, spread over frames by a random phase.
/// </summary>
[DisallowMultipleComponent]
public class WaterFxCuller : MonoBehaviour
{
    [Tooltip("Objects (particle systems...) only active within cullDistance of the camera.")]
    public GameObject[] nearOnly = new GameObject[0];

    [Tooltip("Beyond this distance (m) the near-only objects are disabled.")]
    public float cullDistance = 150f;

    [Tooltip("Seconds between two distance checks.")]
    public float checkInterval = 0.5f;

    float nextCheck;
    int state = -1; // -1 unknown, 0 far, 1 near

    void OnEnable()
    {
        nextCheck = Time.time + Random.value * checkInterval;
        state = -1;
    }

    void Update()
    {
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + checkInterval;

        Camera cam = Camera.main;
        if (cam == null) return;
        bool near = (cam.transform.position - transform.position).sqrMagnitude < cullDistance * cullDistance;
        int wanted = near ? 1 : 0;
        if (wanted == state) return;
        state = wanted;
        foreach (GameObject go in nearOnly)
            if (go != null && go.activeSelf != near) go.SetActive(near);
    }
}
