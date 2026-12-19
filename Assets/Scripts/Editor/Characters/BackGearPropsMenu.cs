using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds Resources/Player/BackGearProps.asset: how the gear sits on the back (re-runnable). Only
/// missing slots are added (with the code defaults), so tuned slots are kept.
/// </summary>
public static class BackGearPropsMenu
{
    const string AssetFolder = "Assets/Resources/Player";
    const string AssetPath = AssetFolder + "/BackGearProps.asset";
    /// <summary>The pickaxe carried on the back (RPG MEDIEVAL PROPS, URP Lit with its PBR maps).</summary>
    const string PickaxePrefab = "Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/Pickaxe.prefab";

    [MenuItem("Tools/Claudius/Characters/Back Gear - Build")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets/Resources", "Player");
        var props = AssetDatabase.LoadAssetAtPath<BackGearProps>(AssetPath);
        if (props == null)
        {
            props = ScriptableObject.CreateInstance<BackGearProps>();
            AssetDatabase.CreateAsset(props, AssetPath);
        }
        if (string.IsNullOrEmpty(props.playerBasketItemId)) props.playerBasketItemId = EquipmentCatalog.BackBasket;
        if (props.pickaxe == null) props.pickaxe = new NPCToolProps.Entry { gripEuler = new Vector3(90f, 0f, 0f) };
        if (props.pickaxe.prefab == null) props.pickaxe.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PickaxePrefab);
        int added = Fill(props.player, BackGearProps.Defaults(false)) + Fill(props.npc, BackGearProps.Defaults(true));
        EditorUtility.SetDirty(props);
        AssetDatabase.SaveAssetIfDirty(props);
        Debug.Log($"[BackGear] {AssetPath} : {props.player.Count} emplacements joueur, {props.npc.Count} PNJ ({added} ajouté(s)), {props.maxShown} au plus sur le dos.");
    }

    /// <summary>
    /// Puts every slot back to the code defaults (priority order, poses and basket poses), keeping the
    /// slots' own models and the basket entry. For when the defaults changed (2026-12-16: spears higher,
    /// nothing through the basket).
    /// </summary>
    [MenuItem("Tools/Claudius/Characters/Back Gear - Reset Slots To Defaults")]
    public static void ResetSlots()
    {
        Build();
        var props = AssetDatabase.LoadAssetAtPath<BackGearProps>(AssetPath);
        props.player = Reset(props.player, BackGearProps.Defaults(false));
        props.npc = Reset(props.npc, BackGearProps.Defaults(true));
        EditorUtility.SetDirty(props);
        AssetDatabase.SaveAssetIfDirty(props);
        Debug.Log($"[BackGear] {AssetPath} : emplacements remis aux valeurs du code ({props.player.Count} joueur, {props.npc.Count} PNJ).");
    }

    static List<BackGearProps.Slot> Reset(List<BackGearProps.Slot> old, List<BackGearProps.Slot> defaults)
    {
        var list = new List<BackGearProps.Slot>();
        foreach (BackGearProps.Slot d in defaults)
        {
            BackGearProps.Slot s = d.Copy();
            BackGearProps.Slot was = old != null ? old.Find(o => o != null && o.item == d.item) : null;
            if (was != null) { s.prefab = was.prefab; s.enabled = was.enabled; }
            list.Add(s);
        }
        return list;
    }

    static int Fill(List<BackGearProps.Slot> list, List<BackGearProps.Slot> defaults)
    {
        int added = 0;
        foreach (BackGearProps.Slot d in defaults)
        {
            if (list.Exists(s => s != null && s.item == d.item)) continue;
            list.Add(d.Copy());
            added++;
        }
        return added;
    }
}
