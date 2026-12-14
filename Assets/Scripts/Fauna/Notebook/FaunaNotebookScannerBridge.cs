using UnityEngine;

/// <summary>
/// Optional link between the fauna scanner and the notebook: a successful
/// scan completes the observation at once, with an exact measurement. The
/// notebook works without it (plain observation).
/// </summary>
public static class FaunaNotebookScannerBridge
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        FaunaScanner.OnCreatureScanned -= OnScanned;
        FaunaScanner.OnCreatureScanned += OnScanned;
    }

    static void OnScanned(FaunaScanResult scan)
    {
        if (FaunaNotebook.Instance == null || scan.creature == null) return;
        FaunaObservationTracker tracker = FaunaNotebook.Instance.GetComponent<FaunaObservationTracker>();
        if (tracker == null) return;
        // Behaviours come from the creature itself (FaunaBehaviourReader): scan.isHunting
        // may mean hunting the player, which is not a field note.
        tracker.CompleteNow(scan.creature, true, scan.awareOfPlayer, null);
    }
}
