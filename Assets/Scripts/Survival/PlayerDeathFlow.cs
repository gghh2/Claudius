using System.Collections;
using System.IO;
using UnityEngine;

/// <summary>
/// Death of the player (SPEC_survie §3.4):
///   1. controls off, the edible items fall into a <see cref="DeathBag"/> on the spot;
///   2. fade to black, <see cref="DeathPanel"/>: « Vous êtes mort — déshydratation »,
///      [Réapparaître] [Charger la dernière partie];
///   3. Réapparaître: at the last rest point (<see cref="PlayerVitals.RestPoint"/>, else the
///      spawn point), +6 h (instant time skip, no lapse), health 50, needs 40, 3 s of grace;
///      Charger: the most recent save.
/// The death animation (UAL Death01) is left to the animator pass (POSE.txt).
/// In a session of several players (lot mp_mort), 0 HP is « down » instead (<see cref="PlayerDowned"/>).
/// </summary>
public class PlayerDeathFlow : MonoBehaviour
{
    public const float RespawnSkipHours = 6f;
    const float FadeOutSeconds = 1.2f;
    const float FadeInSeconds = 1f;
    const float GraceSeconds = 3f;

    static PlayerDeathFlow running;

    PlayerVitals vitals;
    DamageCause cause;
    int choice; // 0 waiting, 1 respawn, 2 load

    public static bool IsRunning { get { return running != null || PlayerDowned.LocalIsDown; } }

    public static void Begin(PlayerVitals vitals, DamageCause cause)
    {
        if (running != null || vitals == null) return;
        if (PlayerDowned.ShouldGoDown(vitals)) { PlayerDowned.Begin(vitals, cause); return; }   // multiplayer: down, a teammate may lift
        var go = new GameObject("PlayerDeathFlow");
        running = go.AddComponent<PlayerDeathFlow>();
        running.vitals = vitals;
        running.cause = cause;
        running.StartCoroutine(running.Run());
    }

    /// <summary>A save was loaded during the flow: stop it, give the controls back.</summary>
    public static void Abort()
    {
        PlayerDowned.AbortLocal();
        if (running == null) return;
        PlayerDeathFlow r = running;
        running = null;
        DeathPanel.Hide();
        PlayerControllerCC pc = PlayerRegistry.Local;
        if (pc != null) pc.EnableControls(true);
        if (ScreenFader.Instance != null) ScreenFader.Instance.FadeIn(FadeInSeconds);
        Destroy(r.gameObject);
    }

    void OnDestroy()
    {
        if (running == this) running = null;
    }

    IEnumerator Run()
    {
        PlayerControllerCC pc = vitals.GetComponent<PlayerControllerCC>();
        if (pc != null) pc.EnableControls(false);

        DeathBag bag = DeathBag.DropFromInventory(vitals.transform.position);
        yield return new WaitForSecondsRealtime(0.8f); // a beat before the screen goes dark
        if (ScreenFader.Instance != null) yield return ScreenFader.Instance.FadeOut(FadeOutSeconds);

        choice = 0;
        DeathPanel.Show(CauseLabel(cause), bag != null, LatestSave() != null,
                        () => choice = 1, () => choice = 2);
        while (choice == 0) yield return null;
        DeathPanel.Hide();

        if (choice == 2)
        {
            string save = LatestSave();
            running = null; // the load resets the vitals (LoadSaveData -> Abort is a no-op now)
            if (save != null && SaveGameManager.Instance != null) SaveGameManager.Instance.LoadGame(save);
            if (pc != null) pc.EnableControls(true);
            if (ScreenFader.Instance != null) ScreenFader.Instance.FadeIn(FadeInSeconds);
            Destroy(gameObject);
            yield break;
        }

        // Respawn at the rest point, 6 hours later.
        if (pc != null)
        {
            if (vitals.HasRestPoint)
                PlayerRespawn.TeleportTo(pc.gameObject, vitals.RestPoint, Quaternion.Euler(0f, vitals.RestYaw, 0f));
            else
                PlayerRespawn.TeleportToSpawn(pc.gameObject);
        }
        if (TimeSkipDirector.Instance != null) TimeSkipDirector.Instance.SkipInstant(RespawnSkipHours);
        vitals.Revive();
        PlayerRespawn.Protect(vitals, GraceSeconds);
        yield return new WaitForSecondsRealtime(0.3f);

        if (ScreenFader.Instance != null) yield return ScreenFader.Instance.FadeIn(FadeInSeconds);
        if (pc != null) pc.EnableControls(true);

        if (NotificationManager.Instance != null)
        {
            string where = vitals.HasRestPoint ? "à votre dernier lieu de repos" : "au point de départ";
            NotificationManager.Instance.ShowInfo("Vous reprenez vos esprits " + where + ", six heures plus tard.");
            if (bag != null && pc != null)
                NotificationManager.Instance.ShowWarning("Vos provisions sont restées dans un sac, à " +
                    Mathf.RoundToInt(DeathBag.DistanceFrom(pc.transform.position)) + " m d'ici.");
        }
        Destroy(gameObject);
    }

    public static string CauseLabel(DamageCause c)
    {
        switch (c)
        {
            case DamageCause.Hunger: return "Mort de faim";
            case DamageCause.Thirst: return "Déshydratation";
            case DamageCause.Exhaustion: return "Épuisement";
            case DamageCause.CreatureBite: return "Tué par une bête sauvage";
            case DamageCause.Fall: return "Chute mortelle";
            case DamageCause.Drowning: return "Noyade";
            default: return "Blessures";
        }
    }

    /// <summary>Most recent save slot name, or null.</summary>
    static string LatestSave()
    {
        SaveGameManager sm = SaveGameManager.Instance;
        if (sm == null) return null;
        string[] saves = sm.GetAllSaves();
        if (saves == null || saves.Length == 0) return null;
        string best = null;
        System.DateTime bestTime = System.DateTime.MinValue;
        foreach (string s in saves)
        {
            string name = Path.GetFileNameWithoutExtension(s);
            System.DateTime t = sm.GetSaveDateTime(name);
            if (best == null || t > bestTime) { best = name; bestTime = t; }
        }
        return best;
    }
}
