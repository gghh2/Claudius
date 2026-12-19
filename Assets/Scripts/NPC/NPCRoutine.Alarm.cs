using UnityEngine;

/// <summary>
/// Woken in the night by an attack on its hamlet (<see cref="HamletAlarm"/>, F7 « un raid doit réveiller les PNJ »):
///   - asleep indoors (<see cref="State.Sheltered"/>): it wakes up; when it has to come out (a fit hunter or guard
///     against a raptor or a bear) it shows at its door, facing out, else it stays in, awake, behind its door;
///   - asleep outside (lying by the fire, homeless): it stands up.
/// Once up it stands watch where it is, facing the danger, until the alarm is over, then its night goes on as
/// usual (<see cref="StartNight"/>: back to its door and in, or back to its spot by the fire).
/// Fleeing (<see cref="NPCThreatResponse"/>) and fighting (<see cref="NPCDefender"/>) take the body over meanwhile,
/// as they do by day. Not saved: a load or a time skip simply ends the alarm (game-minute guard).
/// </summary>
public partial class NPCRoutine
{
    /// <summary>An alarm never keeps a villager up longer than this, in game minutes (time skips included).</summary>
    const float AlarmMaxGameMinutes = 30f;

    float alarmUntil = -1f;          // up outside for the alarm until then (real time), -1: no alarm
    float indoorsAwakeUntil = -1f;   // awake behind its door until then (real time)
    float alarmStartMinute;
    Vector3 alarmFocus;

    /// <summary>
    /// Asleep for the night: indoors, or resting outside after the vigil (lying by the fire). Not the vigil,
    /// not a daytime nap, not out hunting, not already woken.
    /// </summary>
    public bool IsAsleep
    {
        get
        {
            if (!started || !isActiveAndEnabled) return false;
            if ((IsAlarmed || Time.time < indoorsAwakeUntil) && !AlarmTooOld()) return false;
            if (Current == State.Sheltered) return sheltered && nightFlag;
            return Current == State.Rest && nightFlag && !inVigil && !movement.IsInDialogue;
        }
    }

    /// <summary>Up outside because of an alarm (watching, fleeing or fighting). A time skip that put it back
    /// indoors ends it (the flag is cleared when it next runs its day).</summary>
    public bool IsAlarmed => alarmUntil >= 0f && Time.time < alarmUntil && Current != State.Sheltered && Current != State.Away;

    /// <summary>
    /// Wakes up for an alarm until <paramref name="until"/> (real time), facing <paramref name="threat"/>.
    /// <paramref name="comeOut"/>: indoors, it comes out at its door (else it stays in, awake). False if it was not asleep.
    /// </summary>
    public bool WakeForAlarm(Vector3 threat, bool comeOut, float until)
    {
        if (!IsAsleep) return false;
        alarmFocus = threat;
        alarmStartMinute = GameClock.Instance != null ? GameClock.Instance.TotalMinutes : 0f;
        if (Current == State.Sheltered)
        {
            if (!comeOut)
            {
                alarmUntil = -1f;
                indoorsAwakeUntil = until;
                if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log($"[NPC] {name} : réveillé par l'alerte, reste à l'intérieur");
                return true;
            }
            RestoreFromShelter();
            if (myHome != null)
            {
                Vector3 facing = myHome.DoorFacing * Vector3.forward;
                facing.y = 0f;
                if (facing.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(facing);
            }
        }
        alarmUntil = until;
        Enter(State.Idle);   // standing, seat and night pose cleared; the night itself (nightFlag, home) is kept
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC)) Debug.Log($"[NPC] {name} : réveillé par l'alerte, debout");
        return true;
    }

    /// <summary>New end of the alarm for a villager already woken (danger seen again, or gone: a shorter time).</summary>
    public void SetAlarmEnd(float until, Vector3 focus)
    {
        if (indoorsAwakeUntil >= 0f) indoorsAwakeUntil = until;
        if (alarmUntil < 0f) return;
        alarmUntil = until;
        alarmFocus = focus;
    }

    /// <summary>
    /// Every frame, before the night logic (NPCRoutine.Update): up for an alarm, it stands where it is and faces the
    /// danger. True while it handled the frame. Over (or a time skip went by): false, the night resumes.
    /// </summary>
    bool UpdateAlarm()
    {
        if (alarmUntil < 0f) return false;
        if (Time.time >= alarmUntil || AlarmTooOld() || !IsNight() || Current == State.Sheltered || Current == State.Away)
        {
            alarmUntil = -1f;
            return false;
        }
        if (Current != State.Idle) Enter(State.Idle);
        if (movement.HasDestination) movement.ClearDestination();
        FaceTowards(alarmFocus);
        return true;
    }

    bool AlarmTooOld()
    {
        return GameClock.Instance != null && GameClock.Instance.TotalMinutes - alarmStartMinute > AlarmMaxGameMinutes;
    }
}
