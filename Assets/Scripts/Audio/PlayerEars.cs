using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Place l'AudioListener sur la tete du joueur au lieu de la camera : on
/// entend le monde depuis le personnage (une creature a 10 m du perso sonne a
/// 10 m, quel que soit le recul de la camera).
///
/// L'orientation reste celle de la camera, pour que la stereo gauche/droite
/// corresponde a l'ecran. Sans joueur, l'ecoute reste sur la camera.
///
/// S'installe tout seul dans toute scene qui contient le joueur et une camera
/// principale avec AudioListener : rien a placer dans la scene.
/// </summary>
[DefaultExecutionOrder(10001)] // apres les cameras (CameraFollow, CameraShake)
public class PlayerEars : MonoBehaviour
{
    [Tooltip("Hauteur des oreilles au-dessus du pivot du joueur (m).")]
    [SerializeField] float earHeight = 1.6f;

    Camera viewCamera;
    Transform player;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        if (FindFirstObjectByType<PlayerEars>() != null) return;

        Camera main = Camera.main;
        var player = FindFirstObjectByType<PlayerControllerCC>();
        if (main == null || player == null) return;

        AudioListener cameraListener = main.GetComponent<AudioListener>();
        if (cameraListener == null) return;

        // Un seul AudioListener actif a la fois : on coupe celui de la camera.
        // Objet de scene (pas DontDestroyOnLoad) : il disparait avec la scene.
        var go = new GameObject("PlayerEars");
        SceneManager.MoveGameObjectToScene(go, main.gameObject.scene);
        var ears = go.AddComponent<PlayerEars>();
        ears.viewCamera = main;
        ears.player = player.transform;
        cameraListener.enabled = false;
        go.AddComponent<AudioListener>();
        ears.LateUpdate();
    }

    void LateUpdate()
    {
        if (viewCamera == null) return;

        bool followCamera = player == null;
        Vector3 position = followCamera
            ? viewCamera.transform.position
            : player.position + Vector3.up * earHeight;

        transform.SetPositionAndRotation(position, viewCamera.transform.rotation);
    }
}
