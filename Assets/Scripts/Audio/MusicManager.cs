using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

[System.Serializable]
public class MusicTrack
{
    public string trackName = "New Track";
    public AudioClip audioClip;
    [Range(0f, 1f)]
    public float volume = 0.7f;
    public bool loop = true;
    public MusicZoneType[] playInZones;
}

[System.Serializable]
public enum MusicZoneType
{
    Menu,
    Laboratory,
    Hangar,
    Market,
    Ruins,
    SecurityArea,
    Storage,
    Residential,
    Engineering,
    Bridge,
    MedicalBay,
    Combat,
    Boss,
    Victory,
    GameOver
}

public class MusicManager : MonoBehaviour
{
    public static MusicManager Instance { get; private set; }

    /// <summary>
    /// Music volume chosen in the options (0-1), live: the manager's value when it exists,
    /// otherwise the saved setting. Read it every frame for music played outside the manager
    /// (e.g. SpawnThemePlayer) so the options slider acts on it immediately.
    /// </summary>
    public static float CurrentVolume => Instance != null ? Instance.masterVolume : GameSettings.MusicVolume;
    
    [Header("===== MUSIC CONFIGURATION =====")]
    
    [Header("Music Tracks")]
    [Tooltip("List of all music tracks in the game")]
    public List<MusicTrack> musicTracks = new List<MusicTrack>();
    
    [Header("Settings")]
    [Tooltip("Master music volume")]
    [Range(0f, 1f)]
    public float masterVolume = 0.7f;
    
    [Tooltip("Fade duration when changing tracks")]
    public float fadeDuration = 2f;
    
    [Tooltip("Default track to play on start")]
    public string defaultTrackName = "Main Theme";
    
    [Header("Random Play Settings")]
    [Tooltip("Enable random track selection")]
    public bool enableRandomPlay = false;
    
    [Tooltip("Avoid repeating the same track")]
    public bool avoidRepeats = true;
    
    [Tooltip("Play random track when current track ends (non-looping tracks only)")]
    public bool autoPlayNextRandom = true;
    
    [Header("Current State")]
    [SerializeField] private MusicTrack currentTrack;
    [SerializeField] private MusicZoneType currentZone = MusicZoneType.Menu;
    
    // Private variables
    private AudioSource primarySource;
    private AudioSource secondarySource;
    private Coroutine fadeCoroutine;
    private AudioSource activeSource;
    private AudioSource inactiveSource;
    private bool isFading = false;
    private bool isSuspended = false;
    private List<MusicTrack> recentlyPlayedTracks = new List<MusicTrack>();
    private int maxRecentTracks = 3; // Number of tracks to remember for avoid repeats
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
            // Saved setting from the first frame, with the options screen's default when none was
            // saved yet (the serialized scene value would otherwise win until the slider is moved).
            masterVolume = GameSettings.MusicVolume;
            SetupAudioSources();
        }
        else
        {
            Destroy(gameObject);
        }
    }
    
    void SetupAudioSources()
    {
        // Create primary audio source
        primarySource = gameObject.AddComponent<AudioSource>();
        primarySource.playOnAwake = false;
        primarySource.loop = true;
        primarySource.volume = 0f;
        
        // Create secondary audio source for crossfading
        secondarySource = gameObject.AddComponent<AudioSource>();
        secondarySource.playOnAwake = false;
        secondarySource.loop = true;
        secondarySource.volume = 0f;
        
        activeSource = primarySource;
        inactiveSource = secondarySource;
    }
    
    void Start()
    {
        if (!isSuspended) StartDefaultMusic();
    }

    /// <summary>
    /// Silences the music and blocks every track change (including the random
    /// auto-play) until Resume() is called. Used by one-shot themes that must
    /// not be layered with the regular music.
    /// </summary>
    public void Suspend()
    {
        isSuspended = true;
        StopMusic(true);
    }

    /// <summary>Lifts Suspend() and restarts the regular music.</summary>
    public void Resume()
    {
        if (!isSuspended) return;
        isSuspended = false;
        StartDefaultMusic();
    }

    void StartDefaultMusic()
    {
        // Play default track or random if enabled
        if (enableRandomPlay)
        {
            PlayRandomTrack();
        }
        else if (!string.IsNullOrEmpty(defaultTrackName))
        {
            PlayTrackByName(defaultTrackName);
        }
        else if (musicTracks.Count > 0)
        {
            PlayTrack(musicTracks[0]);
        }
    }
    
    void Update()
    {
        // Check if we need to play next random track
        if (autoPlayNextRandom && enableRandomPlay && activeSource != null && currentTrack != null)
        {
            // If track is not looping and has finished playing
            if (!currentTrack.loop && !activeSource.isPlaying && !isFading)
            {
                PlayRandomTrack();
            }
        }
    }
    
    public void PlayTrackByName(string trackName)
    {
        MusicTrack track = musicTracks.FirstOrDefault(t => t.trackName == trackName);
        if (track != null)
        {
            PlayTrack(track);
        }
    }
    
    public void PlayTrack(MusicTrack track)
    {
        if (isSuspended || track == null || track.audioClip == null)
            return;
        
        if (currentTrack == track && activeSource.isPlaying)
            return;
        
        if (fadeCoroutine != null)
        {
            StopCoroutine(fadeCoroutine);
        }
        
        fadeCoroutine = StartCoroutine(CrossfadeToTrack(track));
    }
    
    IEnumerator CrossfadeToTrack(MusicTrack newTrack)
    {
        isFading = true;
        
        // Setup the inactive source with new track
        inactiveSource.clip = newTrack.audioClip;
        inactiveSource.volume = 0f;
        inactiveSource.loop = newTrack.loop;
        inactiveSource.Play();
        
        // Crossfade. Unscaled time: the pause menu (timeScale 0) must not freeze a fade, and the
        // target is re-read every frame so the options slider also acts during a fade.
        float elapsed = 0f;
        float startVolumeActive = activeSource.volume;
        
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / fadeDuration;
            
            // Fade out active source
            activeSource.volume = Mathf.Lerp(startVolumeActive, 0f, t);
            
            // Fade in inactive source
            inactiveSource.volume = Mathf.Lerp(0f, newTrack.volume * masterVolume, t);
            
            yield return null;
        }
        inactiveSource.volume = newTrack.volume * masterVolume;
        
        // Stop the old source
        activeSource.Stop();
        activeSource.volume = 0f;
        
        // Swap sources
        AudioSource temp = activeSource;
        activeSource = inactiveSource;
        inactiveSource = temp;
        
        currentTrack = newTrack;
        isFading = false;
    }
    
    public void StopMusic(bool fade = true)
    {
        if (fadeCoroutine != null)
        {
            StopCoroutine(fadeCoroutine);
        }
        
        if (fade)
        {
            // Tracked so a later PlayTrack() cancels it instead of letting it
            // stop the freshly started track at the end of the fade.
            fadeCoroutine = StartCoroutine(FadeOut());
        }
        else
        {
            activeSource.Stop();
            activeSource.volume = 0f;
            currentTrack = null;
        }
    }
    
    IEnumerator FadeOut()
    {
        float elapsed = 0f;
        float startVolume = activeSource.volume;
        
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / fadeDuration;
            activeSource.volume = Mathf.Lerp(startVolume, 0f, t);
            yield return null;
        }
        
        activeSource.Stop();
        activeSource.volume = 0f;
        currentTrack = null;
    }
    
    public void SetMasterVolume(float volume)
    {
        masterVolume = Mathf.Clamp01(volume);
        
        if (currentTrack != null && !isFading)
        {
            activeSource.volume = currentTrack.volume * masterVolume;
        }
        
        // Save to PlayerPrefs
        PlayerPrefs.SetFloat(GameSettings.MusicVolumeKey, masterVolume);
        PlayerPrefs.Save();
    }
    
    public void PlayRandomTrack()
    {
        if (musicTracks == null || musicTracks.Count == 0)
            return;
        
        List<MusicTrack> availableTracks = new List<MusicTrack>(musicTracks);
        
        // Remove recently played tracks if avoiding repeats
        if (avoidRepeats && availableTracks.Count > maxRecentTracks)
        {
            foreach (var recentTrack in recentlyPlayedTracks)
            {
                availableTracks.Remove(recentTrack);
            }
        }
        
        // Remove current track from available tracks
        if (currentTrack != null)
        {
            availableTracks.Remove(currentTrack);
        }
        
        // If no tracks available (all recently played), reset
        if (availableTracks.Count == 0)
        {
            availableTracks = new List<MusicTrack>(musicTracks);
            if (currentTrack != null)
                availableTracks.Remove(currentTrack);
        }
        
        // Select random track
        if (availableTracks.Count > 0)
        {
            MusicTrack randomTrack = availableTracks[Random.Range(0, availableTracks.Count)];
            PlayTrack(randomTrack);
            
            // Update recently played list
            if (avoidRepeats)
            {
                recentlyPlayedTracks.Add(randomTrack);
                if (recentlyPlayedTracks.Count > maxRecentTracks)
                {
                    recentlyPlayedTracks.RemoveAt(0);
                }
            }
        }
    }
    
    void OnEnable()
    {
        // Saved volume (re-read when the manager is re-enabled). Same key and default as the options.
        masterVolume = GameSettings.MusicVolume;
    }
}
