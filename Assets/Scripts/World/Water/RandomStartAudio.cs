using UnityEngine;

/// <summary>
/// Starts a looping AudioSource at a random point of its clip, so several identical
/// loops (waterfalls, rapids) never play in phase. Put it next to an AudioSource
/// whose playOnAwake is off.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class RandomStartAudio : MonoBehaviour
{
    void OnEnable()
    {
        AudioSource source = GetComponent<AudioSource>();
        if (source.clip == null) return;
        source.loop = true;
        source.time = Random.Range(0f, source.clip.length * 0.95f);
        source.Play();
    }
}
