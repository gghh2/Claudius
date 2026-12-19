using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Scene view overlay (shown by default, can be hidden or moved like any overlay: right click on the Scene view
    /// toolbar, Overlays): one button that opens the prop placement editor (<see cref="PropEditWindow"/>), the same as
    /// Tools/Claudius/Éditeur de props (Ctrl+Shift+E) and Window/Claudius/Éditeur de props. Opens only, edits nothing.
    /// </summary>
    [Overlay(typeof(SceneView), Id, "Éditeur de props", true)]
    public class PropEditOverlay : IMGUIOverlay
    {
        const string Id = "claudius-prop-editor";

        public override void OnGUI()
        {
            string label = PropEditWindow.SessionOpen ? "Éditeur de props (zone ouverte)" : "Éditeur de props...";
            if (GUILayout.Button(new GUIContent(label, "Ouvrir l'éditeur du placement des props (Ctrl+Maj+E)")))
                PropEditWindow.OpenWindow();
        }
    }
}
