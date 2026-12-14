using UnityEngine;

/// <summary>
/// Play-mode driver of <see cref="TerrainBlendSystem"/>: follows the main camera and
/// recaptures the terrain around it every few metres. Created automatically (hidden,
/// persistent) after the first scene load: nothing to place in the scenes. In edit mode
/// the editor drives the system instead (TerrainBlendEditorDriver).
/// </summary>
[DefaultExecutionOrder(1000)]
public class TerrainBlendCapture : MonoBehaviour
{
    static TerrainBlendCapture s_Instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (s_Instance != null) return;
        var go = new GameObject("[TerrainBlendCapture]") { hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave };
        DontDestroyOnLoad(go);
        s_Instance = go.AddComponent<TerrainBlendCapture>();
    }

    void OnEnable() => TerrainBlendSystem.MarkDirty();

    void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        TerrainBlendSystem.Tick(cam.transform.position);
    }

    void OnDestroy()
    {
        if (s_Instance == this) s_Instance = null;
        TerrainBlendSystem.Release();
    }
}
