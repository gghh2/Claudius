using UnityEditor;
using UnityEngine;

/// <summary>
/// Adds the Xbox pad axes that <see cref="GameInput"/> reads (right stick, triggers, d-pad, left stick
/// read alone) to ProjectSettings/InputManager.asset, through the editor's own copy (Unity does not reload
/// that file when it changes on disk while the editor runs). Idempotent: an axis whose name already exists
/// is left as it is; existing axes are never touched.
/// Windows / XInput mapping (legacy Input Manager): X/Y = left stick, 4th/5th = right stick,
/// 6th/7th = d-pad, 9th/10th = left / right trigger (0..1, separate; the 3rd axis mixes both).
/// </summary>
public static class GamepadAxesMenu
{
    struct AxisDef
    {
        public string name;
        public int axis;        // 0-based: 0 = X axis, 3 = 4th axis...
        public bool invert;
        public float dead;
        public AxisDef(string name, int axis, bool invert, float dead) { this.name = name; this.axis = axis; this.invert = invert; this.dead = dead; }
    }

    // Dead zones stay small here: GameInput applies the player's own (options) on the sticks.
    static readonly AxisDef[] Axes =
    {
        new AxisDef(GameInput.MoveXAxis, 0, false, 0.05f),
        new AxisDef(GameInput.MoveYAxis, 1, true, 0.05f),         // up = +1
        new AxisDef(GameInput.LookXAxis, 3, false, 0.05f),        // 4th axis
        new AxisDef(GameInput.LookYAxis, 4, true, 0.05f),         // 5th axis, up = +1
        new AxisDef(GameInput.DPadXAxis, 5, false, 0.1f),         // 6th axis
        new AxisDef(GameInput.DPadYAxis, 6, false, 0.1f),         // 7th axis, up = +1 on Windows
        new AxisDef(GameInput.LeftTriggerAxis, 8, false, 0.05f),  // 9th axis
        new AxisDef(GameInput.RightTriggerAxis, 9, false, 0.05f), // 10th axis
    };

    [MenuItem("Tools/Claudius/Input/Manette - installer les axes")]
    static void Install()
    {
        Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset");
        if (assets == null || assets.Length == 0)
        {
            Debug.LogError("[INPUT] ProjectSettings/InputManager.asset introuvable.");
            return;
        }
        var so = new SerializedObject(assets[0]);
        SerializedProperty list = so.FindProperty("m_Axes");
        if (list == null || !list.isArray)
        {
            Debug.LogError("[INPUT] m_Axes introuvable dans InputManager.asset.");
            return;
        }

        int added = 0;
        foreach (AxisDef def in Axes)
        {
            if (Exists(list, def.name)) continue;
            int index = list.arraySize;
            list.InsertArrayElementAtIndex(index);
            SerializedProperty a = list.GetArrayElementAtIndex(index);
            a.FindPropertyRelative("m_Name").stringValue = def.name;
            a.FindPropertyRelative("descriptiveName").stringValue = "Manette Xbox (GameInput)";
            a.FindPropertyRelative("descriptiveNegativeName").stringValue = "";
            a.FindPropertyRelative("negativeButton").stringValue = "";
            a.FindPropertyRelative("positiveButton").stringValue = "";
            a.FindPropertyRelative("altNegativeButton").stringValue = "";
            a.FindPropertyRelative("altPositiveButton").stringValue = "";
            a.FindPropertyRelative("gravity").floatValue = 0f;
            a.FindPropertyRelative("dead").floatValue = def.dead;
            a.FindPropertyRelative("sensitivity").floatValue = 1f;
            a.FindPropertyRelative("snap").boolValue = false;
            a.FindPropertyRelative("invert").boolValue = def.invert;
            a.FindPropertyRelative("type").intValue = 2;          // joystick axis
            a.FindPropertyRelative("axis").intValue = def.axis;
            a.FindPropertyRelative("joyNum").intValue = 0;        // any pad
            added++;
        }

        if (added > 0)
        {
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }
        Debug.Log(added > 0
            ? $"[INPUT] Manette : {added} axe(s) ajouté(s) à l'Input Manager (les axes existants n'ont pas été touchés)."
            : "[INPUT] Manette : les axes étaient déjà installés, rien à faire.");
    }

    static bool Exists(SerializedProperty list, string name)
    {
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).FindPropertyRelative("m_Name").stringValue == name) return true;
        return false;
    }
}
