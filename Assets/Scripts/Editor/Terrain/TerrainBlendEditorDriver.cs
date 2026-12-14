using UnityEditor;
using UnityEngine;

/// <summary>
/// Edit-mode driver of <see cref="TerrainBlendSystem"/>: captures the terrain around the
/// Scene view camera so props using Claudius/LitTerrainBlend blend while editing too.
/// Recaptures when the terrain is sculpted / painted, on undo, and frees the textures
/// before a domain reload. Play mode is handled by TerrainBlendCapture.
/// </summary>
[InitializeOnLoad]
public static class TerrainBlendEditorDriver
{
    const string EnabledPref = "Claudius.TerrainBlend.EditModeEnabled";
    const string ToggleMenu = "Tools/Claudius/Terrain/Terrain Blend - Preview In Edit Mode";

    static TerrainBlendEditorDriver()
    {
        EditorApplication.update += Update;
        AssemblyReloadEvents.beforeAssemblyReload += TerrainBlendSystem.Release;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Undo.undoRedoPerformed += TerrainBlendSystem.MarkDirty;
        TerrainCallbacks.heightmapChanged += (terrain, region, synched) => TerrainBlendSystem.MarkDirty();
        TerrainCallbacks.textureChanged += (terrain, name, region, synched) => TerrainBlendSystem.MarkDirty();
    }

    static bool EditModeEnabled => EditorPrefs.GetBool(EnabledPref, true);

    static void OnPlayModeChanged(PlayModeStateChange change)
    {
        // Play mode builds its own capture (TerrainBlendCapture); back in edit mode, redo ours.
        if (change == PlayModeStateChange.ExitingEditMode || change == PlayModeStateChange.EnteredEditMode)
            TerrainBlendSystem.MarkDirty();
    }

    static void Update()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            return;
        if (!EditModeEnabled)
        {
            if (TerrainBlendSystem.HasCapture) TerrainBlendSystem.Disable();
            return;
        }

        SceneView view = SceneView.lastActiveSceneView;
        Camera cam = view != null ? view.camera : null;
        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        bool hadCapture = TerrainBlendSystem.HasCapture;
        TerrainBlendSystem.Tick(cam.transform.position);
        if (!hadCapture && TerrainBlendSystem.HasCapture)
            SceneView.RepaintAll();
    }

    [MenuItem(ToggleMenu)]
    static void Toggle()
    {
        EditorPrefs.SetBool(EnabledPref, !EditModeEnabled);
        TerrainBlendSystem.MarkDirty();
        SceneView.RepaintAll();
    }

    [MenuItem(ToggleMenu, true)]
    static bool ToggleValidate()
    {
        Menu.SetChecked(ToggleMenu, EditModeEnabled);
        return true;
    }

    [MenuItem("Tools/Claudius/Terrain/Terrain Blend - Refresh Capture")]
    static void Refresh()
    {
        TerrainBlendSystem.MarkDirty();
        SceneView.RepaintAll();
    }
}
