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
        int added = Fill(props.player, BackGearProps.Defaults(false)) + Fill(props.npc, BackGearProps.Defaults(true));
        EditorUtility.SetDirty(props);
        AssetDatabase.SaveAssetIfDirty(props);
        Debug.Log($"[BackGear] {AssetPath} : {props.player.Count} emplacements joueur, {props.npc.Count} PNJ ({added} ajouté(s)), {props.maxShown} au plus sur le dos.");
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
