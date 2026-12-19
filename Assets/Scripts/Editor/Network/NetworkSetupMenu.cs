using System.Collections.Generic;
using System.IO;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds the network assets (lot mp_session), idempotent, relaunchable; no scene is modified or saved:
/// - Resources/Network/NetworkAvatar.prefab: NetworkObject + NetworkTransform (owner authority, position +
///   heading) + <see cref="NetworkAvatar"/> + <see cref="NetPlayerDowned"/>, with « Visual » = copy of the player's model from Game.unity
///   (opened additively and closed without saving if it is not loaded), stripped of every script / collider;
/// - Resources/Network/NetSessionState.prefab: NetworkObject + <see cref="NetRoster"/> + <see cref="NetQuestJournal"/>;
/// - Resources/Network/ClaudiusNetworkPrefabs.asset: the network prefab list;
/// - Resources/Network/ClaudiusNetworkManager.prefab: NetworkManager + UnityTransport (approval on, scene
///   management on, no player prefab), instantiated by <see cref="NetSession"/> at the first network use only.
/// Relaunch it when the player's model or animator controller changes.
/// </summary>
public static class NetworkSetupMenu
{
    const string Folder = "Assets/Resources/Network";
    const string AvatarPath = Folder + "/NetworkAvatar.prefab";
    const string RosterPath = Folder + "/NetSessionState.prefab";
    const string ListPath = Folder + "/ClaudiusNetworkPrefabs.asset";
    const string ManagerPath = Folder + "/ClaudiusNetworkManager.prefab";
    const string GameScenePath = "Assets/Scenes/Game.unity";

    [MenuItem("Tools/Claudius/Network/Construire le réseau (NetworkManager, avatar, prefabs)")]
    public static void BuildAll()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[NET] Sortir du Play d'abord."); return; }
        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Resources", "Network");

        GameObject avatar = BuildAvatarPrefab();
        if (avatar == null) return;
        GameObject roster = BuildRosterPrefab();
        NetworkPrefabsList list = BuildPrefabList(avatar, roster);
        BuildManagerPrefab(list);
        AssetDatabase.SaveAssets();
        Debug.Log($"[NET] Réseau construit : {AvatarPath}, {RosterPath}, {ListPath}, {ManagerPath}.");
    }

    // ---------- Avatar ----------

    static GameObject BuildAvatarPrefab()
    {
        Scene opened = default;
        bool openedHere = false;
        GameObject visual = null;
        try
        {
            PlayerControllerCC player = FindScenePlayer();
            if (player == null)
            {
                opened = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);
                openedHere = true;
                player = FindScenePlayer();
            }
            if (player == null) { Debug.LogError("[NET] Joueur (PlayerControllerCC) introuvable dans Game.unity."); return null; }

            Transform model = player.transform.Find("Model");
            if (model == null)
            {
                Animator a = player.animator != null ? player.animator : player.GetComponentInChildren<Animator>(true);
                model = a != null ? a.transform : null;
            }
            if (model == null) { Debug.LogError("[NET] Modèle du joueur introuvable (enfant « Model » ou Animator)."); return null; }

            visual = Object.Instantiate(model.gameObject);
            visual.name = "Visual";
            StripToVisual(visual);
            foreach (Transform t in visual.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;
            Animator animator = visual.GetComponentInChildren<Animator>(true);
            if (animator == null) { Debug.LogError("[NET] Pas d'Animator dans le modèle copié."); Object.DestroyImmediate(visual); return null; }
            if (animator.runtimeAnimatorController == null && player.animator != null)
                animator.runtimeAnimatorController = player.animator.runtimeAnimatorController;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            var root = new GameObject("NetworkAvatar");
            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
            nt.SyncPositionX = nt.SyncPositionY = nt.SyncPositionZ = true;
            nt.SyncRotAngleX = false; nt.SyncRotAngleY = true; nt.SyncRotAngleZ = false;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.InLocalSpace = false;
            nt.Interpolate = true;
            var av = root.AddComponent<NetworkAvatar>();
            root.AddComponent<NetPlayerDowned>();   // « à terre » shown to the others, « relever » requests (lot mp_mort)

            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;

            var so = new SerializedObject(av);
            so.FindProperty("visual").objectReferenceValue = visual;
            so.FindProperty("visualAnimator").objectReferenceValue = animator;
            so.ApplyModifiedPropertiesWithoutUndo();

            string controllerName = animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : "aucun";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, AvatarPath);
            Object.DestroyImmediate(root);
            visual = null;
            Resave(prefab);
            Debug.Log($"[NET] Avatar réseau : modèle « {model.name} », contrôleur {controllerName}.");
            return AssetDatabase.LoadAssetAtPath<GameObject>(AvatarPath);
        }
        finally
        {
            if (visual != null) Object.DestroyImmediate(visual);
            if (openedHere && opened.IsValid()) EditorSceneManager.CloseScene(opened, true);
        }
    }

    static PlayerControllerCC FindScenePlayer()
    {
        foreach (PlayerControllerCC p in Object.FindObjectsByType<PlayerControllerCC>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (p.gameObject.scene.IsValid() && p.gameObject.scene.path == GameScenePath) return p;
        return null;
    }

    /// <summary>Keeps only what draws the body: transforms, Animator, renderers, mesh filters, LOD groups.</summary>
    static void StripToVisual(GameObject go)
    {
        for (int pass = 0; pass < 4; pass++)
        {
            bool removed = false;
            var comps = new List<Component>(go.GetComponentsInChildren<Component>(true));
            // Scripts first (they may require the other components).
            comps.Sort((a, b) => (b is MonoBehaviour ? 1 : 0).CompareTo(a is MonoBehaviour ? 1 : 0));
            foreach (Component c in comps)
            {
                if (c == null || Keep(c)) continue;
                try { Object.DestroyImmediate(c); removed = true; }
                catch { /* required by another component: next pass */ }
            }
            if (!removed) break;
        }
    }

    static bool Keep(Component c) =>
        c is Transform || c is Animator || c is SkinnedMeshRenderer || c is MeshRenderer || c is MeshFilter || c is LODGroup;

    // ---------- Roster ----------

    static GameObject BuildRosterPrefab()
    {
        var root = new GameObject("NetSessionState");
        root.AddComponent<NetworkObject>();
        root.AddComponent<NetRoster>();
        root.AddComponent<NetQuestJournal>();   // group quest journal (lot mp_quetes)
        root.AddComponent<NetDialogue>();       // AI dialogue through the host, one player per NPC (lot mp_dialogue)
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, RosterPath);
        Object.DestroyImmediate(root);
        Resave(prefab);
        return AssetDatabase.LoadAssetAtPath<GameObject>(RosterPath);
    }

    /// <summary>Saves again once the asset has its GUID, so NetworkObject computes its GlobalObjectIdHash from it.</summary>
    static void Resave(GameObject prefab)
    {
        if (prefab == null) return;
        EditorUtility.SetDirty(prefab);
        PrefabUtility.SavePrefabAsset(prefab);
    }

    // ---------- Prefab list and NetworkManager ----------

    static NetworkPrefabsList BuildPrefabList(params GameObject[] prefabs)
    {
        var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(ListPath);
        if (list == null)
        {
            list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            AssetDatabase.CreateAsset(list, ListPath);
        }
        foreach (GameObject p in prefabs)
            if (p != null && !list.Contains(p)) list.Add(new NetworkPrefab { Prefab = p });
        EditorUtility.SetDirty(list);
        return list;
    }

    static void BuildManagerPrefab(NetworkPrefabsList list)
    {
        var root = new GameObject("ClaudiusNetworkManager");
        var transport = root.AddComponent<UnityTransport>();
        transport.ConnectTimeoutMS = 1000;
        transport.MaxConnectAttempts = 10; // a wrong LAN address fails in ~10 s, not 60
        transport.SetConnectionData(true, "127.0.0.1", NetSession.DefaultLanPort, "0.0.0.0");
        var nm = root.AddComponent<NetworkManager>();
        if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();
        NetworkConfig cfg = nm.NetworkConfig;
        cfg.NetworkTransport = transport;
        cfg.ConnectionApproval = true;
        cfg.EnableSceneManagement = true;
        cfg.PlayerPrefab = null;
        cfg.TickRate = 30;
        cfg.ClientConnectionBufferTimeout = 10;
        cfg.Prefabs.NetworkPrefabsLists = new List<NetworkPrefabsList> { list };
        nm.RunInBackground = true;
        PrefabUtility.SaveAsPrefabAsset(root, ManagerPath);
        Object.DestroyImmediate(root);
    }

    // ---------- Test helpers ----------

    [MenuItem("Tools/Claudius/Network/Ouvrir Multiplayer Play Mode (joueur virtuel)")]
    static void OpenPlayMode()
    {
        if (!EditorApplication.ExecuteMenuItem("Window/Multiplayer/Multiplayer Play Mode"))
            Debug.LogWarning("[NET] Menu Window/Multiplayer/Multiplayer Play Mode introuvable : l'ouvrir à la main (paquet com.unity.multiplayer.playmode).");
    }
}
