using UnityEngine;

/// <summary>
/// Detects when an animated foot touches the ground, from the height of the
/// foot bones above the character's pivot. Lets footstep sounds land exactly
/// on the animation's footfalls without authoring animation events.
///
/// Each foot's lowest / highest height is tracked continuously (slowly
/// relaxing), so it self-calibrates to any rig, scale or gait: a foot is
/// "planted" when it comes back into the lowest part of its range, and
/// "lifted" again once it rises past mid-range (hysteresis).
/// </summary>
public class FootContactDetector
{
    const float ReleaseFraction = 0.5f;
    const float RelaxPerSecond = 0.5f; // fraction of the range per second

    readonly Transform root;
    readonly Transform[] feet;
    readonly float contactFraction;
    readonly float minLift;
    readonly float[] lowest;
    readonly float[] highest;
    readonly bool[] planted;

    /// <param name="contactFraction">Touch-down when the foot is within this fraction of its range above its lowest point.</param>
    /// <param name="minLift">Below this foot travel (m) the character is shuffling: no contact is reported.</param>
    public FootContactDetector(Transform root, Transform[] feet, float contactFraction, float minLift)
    {
        this.root = root;
        this.feet = feet;
        this.contactFraction = contactFraction;
        this.minLift = minLift;
        lowest = new float[feet.Length];
        highest = new float[feet.Length];
        planted = new bool[feet.Length];
        Reset();
    }

    public void Reset()
    {
        for (int i = 0; i < feet.Length; i++)
        {
            float h = HeightOf(i);
            lowest[i] = h;
            highest[i] = h;
            planted[i] = true;
        }
    }

    /// <summary>Call once per frame after the Animator. Returns the foot that just touched down, or null.</summary>
    public Transform Tick(float deltaTime)
    {
        Transform touched = null;
        for (int i = 0; i < feet.Length; i++)
        {
            if (feet[i] == null) continue;
            float h = HeightOf(i);

            float relax = Mathf.Max(highest[i] - lowest[i], minLift) * RelaxPerSecond * deltaTime;
            lowest[i] = Mathf.Min(h, lowest[i] + relax);
            highest[i] = Mathf.Max(h, highest[i] - relax);

            float range = highest[i] - lowest[i];
            if (range < minLift) continue;

            if (!planted[i] && h <= lowest[i] + range * contactFraction)
            {
                planted[i] = true;
                touched = feet[i];
            }
            else if (planted[i] && h >= lowest[i] + range * ReleaseFraction)
            {
                planted[i] = false;
            }
        }
        return touched;
    }

    float HeightOf(int i)
    {
        return feet[i] != null ? feet[i].position.y - root.position.y : 0f;
    }
}
