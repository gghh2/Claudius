using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Turns the seat markers of the open scene (empty objects named Seat_Stump_NN / Seat_Ground_NN,
/// +Z towards the fire) into <see cref="FireSeat"/>s: adds the component where missing and
/// re-types / re-probes every marker. Idempotent: running it again only refreshes.
/// The scene is left unsaved (the user saves).
/// </summary>
public static class FireSeatMenu
{
    [MenuItem("Tools/Claudius/World/Hameaux/Sièges de veillée - marquer autour des feux", priority = 214)]
    public static void TagFireSeats()
    {
        int added = 0, refreshed = 0, stumps = 0;
        Physics.SyncTransforms(); // the surface probe raycasts the scene colliders
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!FireSeat.TryKindFromName(t.name, out FireSeat.Kind kind)) continue;
            FireSeat seat = t.GetComponent<FireSeat>();
            if (seat == null) { seat = Undo.AddComponent<FireSeat>(t.gameObject); added++; }
            else { Undo.RecordObject(seat, "Tag Fire Seats"); refreshed++; }
            seat.Configure();
            EditorUtility.SetDirty(seat);
            if (kind == FireSeat.Kind.Stump) stumps++;
        }
        if (added > 0) EditorSceneManager.MarkAllScenesDirty();
        Debug.Log($"[NPC] Sieges de veillee : {added} ajoutes, {refreshed} rafraichis ({stumps} souches, {added + refreshed - stumps} au sol).");
    }
}
