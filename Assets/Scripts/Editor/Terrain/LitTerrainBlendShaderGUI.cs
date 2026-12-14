using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Inspector of Claudius/LitTerrainBlend: a "Terrain Blend" section, then URP's own Lit
/// inspector (internal class, created by reflection) so surface options, maps and keywords
/// behave exactly as on a URP Lit material.
/// </summary>
public class LitTerrainBlendShaderGUI : ShaderGUI
{
    static readonly string[] BlendProperties =
    {
        "_TerrainBlendHeight", "_TerrainBlendNoise", "_TerrainBlendNoiseScale", "_TerrainBlendContrast",
        "_TerrainBlendNormalStrength", "_TerrainBlendTopCoverage", "_TerrainBlendTopThreshold", "_TerrainBlendFloorProtect",
    };

    ShaderGUI m_Lit;
    bool m_LitResolved;
    bool m_Foldout = true;

    ShaderGUI Lit
    {
        get
        {
            if (!m_LitResolved)
            {
                m_LitResolved = true;
                Type type = Type.GetType("UnityEditor.Rendering.Universal.ShaderGUI.LitShader, Unity.RenderPipelines.Universal.Editor");
                if (type != null)
                    m_Lit = Activator.CreateInstance(type, true) as ShaderGUI;
            }
            return m_Lit;
        }
    }

    public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
    {
        m_Foldout = EditorGUILayout.BeginFoldoutHeaderGroup(m_Foldout, "Terrain Blend");
        if (m_Foldout)
        {
            EditorGUILayout.HelpBox("Near the ground the surface fades to the terrain material (TerrainBlendSystem capture). "
                                    + "Top Coverage puts the terrain material on upward faces.", MessageType.None);
            foreach (string name in BlendProperties)
            {
                MaterialProperty property = FindProperty(name, properties, false);
                if (property != null)
                    materialEditor.ShaderProperty(property, property.displayName);
            }
            EditorGUILayout.Space();
        }
        EditorGUILayout.EndFoldoutHeaderGroup();

        if (Lit != null) Lit.OnGUI(materialEditor, properties);
        else base.OnGUI(materialEditor, properties);
    }

    public override void AssignNewShaderToMaterial(Material material, Shader oldShader, Shader newShader)
    {
        if (Lit != null) Lit.AssignNewShaderToMaterial(material, oldShader, newShader);
        else base.AssignNewShaderToMaterial(material, oldShader, newShader);
    }

    public override void ValidateMaterial(Material material)
    {
        if (Lit != null) Lit.ValidateMaterial(material);
        else base.ValidateMaterial(material);
    }

    public override void OnClosed(Material material)
    {
        if (Lit != null) Lit.OnClosed(material);
        else base.OnClosed(material);
    }
}
