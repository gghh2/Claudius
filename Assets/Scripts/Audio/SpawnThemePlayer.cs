using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Plays a one-shot "spawn theme" when the Game scene loads (player spawn),
/// pausing the regular music while it plays, then handing back to MusicManager.
///
/// The clip is loaded from Resources/Music/Local/SpawnTheme (any audio format).
/// That folder is gitignored: it is meant for locally-owned / non-distributable
/// tracks. If no clip is present, this component does nothing.
/// </summary>
public class SpawnThemePlayer : MonoBehaviour
{
    private const string ClipResourcePath = "Music/Local/SpawnTheme";

    [Tooltip("Volume of the theme, multiplied by MusicManager.masterVolume when available.")]
    [Range(0f, 1f)] public float volume = 0.8f;

    [Tooltip("Fade-in / fade-out duration in seconds.")]
    public float fadeDuration = 2f;

    [Tooltip("Stop the theme after this many seconds (0 = play the whole clip).")]
    public float maxDuration = 0f;

    private AudioSource source;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        // The first scene is already loaded when this runs.
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != SceneNames.Game) return;

        AudioClip clip = Resources.Load<AudioClip>(ClipResourcePath);
        if (clip == null) return;

        var go = new GameObject("SpawnThemePlayer");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<SpawnThemePlayer>().Play(clip);
    }

    private void Play(AudioClip clip)
    {
        source = gameObject.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = false;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
        StartCoroutine(PlayRoutine(clip));
    }

    private IEnumerator PlayRoutine(AudioClip clip)
    {
        MusicManager music = MusicManager.Instance;
        float master = music != null ? music.masterVolume : 1f;
        float target = volume * master;

        // Suspend (not just stop): MusicManager.Start or the random auto-play
        // would otherwise start a track on top of the theme.
        if (music != null) music.Suspend();

        source.Play();
        yield return Fade(0f, target);

        float playTime = maxDuration > 0f ? Mathf.Min(maxDuration, clip.length) : clip.length;
        float holdTime = Mathf.Max(0f, playTime - 2f * fadeDuration);
        yield return new WaitForSeconds(holdTime);

        yield return Fade(target, 0f);
        source.Stop();

        if (music != null) music.Resume();

        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        // Leaving the scene mid-theme must not leave the music suspended.
        if (MusicManager.Instance != null) MusicManager.Instance.Resume();
    }

    private IEnumerator Fade(float from, float to)
    {
        float t = 0f;
        while (t < fadeDuration)
        {
            t += Time.unscaledDeltaTime;
            source.volume = Mathf.Lerp(from, to, t / fadeDuration);
            yield return null;
        }
        source.volume = to;
    }
}
