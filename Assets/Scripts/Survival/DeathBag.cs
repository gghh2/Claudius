using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class DeathBagItem
{
    public string itemName;
    public int quantity;
}

/// <summary>
/// The bag left where the player died (SPEC_survie §3.4): the food and drink carried
/// (<see cref="ConsumableCatalog.GoesInDeathBag"/>; P3 adds meat and ammunition). Weapons,
/// equipment and credits are kept. One bag at a time: a new death replaces the old bag.
/// Walking onto it (1.8 m) gives everything back. Saved with the vitals.
///
/// Visual: the prefab Resources/Survival/DeathBag if it exists, else a placeholder sack.
/// </summary>
public class DeathBag : MonoBehaviour
{
    public const string PrefabPath = "Survival/DeathBag";
    const float PickupRadius = 1.8f;

    public static DeathBag Current { get; private set; }

    readonly List<DeathBagItem> items = new List<DeathBagItem>();
    Transform player;

    public IReadOnlyList<DeathBagItem> Items { get { return items; } }

    /// <summary>Moves the edible items of the inventory into a new bag at <paramref name="position"/>.</summary>
    public static DeathBag DropFromInventory(Vector3 position)
    {
        var taken = new List<DeathBagItem>();
        PlayerInventory inv = PlayerRegistry.LocalInventory;
        if (inv != null)
        {
            foreach (InventoryItem it in inv.GetAllItems())
            {
                if (!string.IsNullOrEmpty(it.questId) || !ConsumableCatalog.GoesInDeathBag(it.itemName)) continue;
                int qty = it.quantity; // RemoveItem decrements this very object
                if (qty > 0 && inv.RemoveItem(it.itemName, qty, "")) taken.Add(new DeathBagItem { itemName = it.itemName, quantity = qty });
            }
        }
        if (taken.Count == 0) { Clear(); return null; }
        return Spawn(position, taken);
    }

    static DeathBag Spawn(Vector3 position, List<DeathBagItem> content)
    {
        Clear();
        Vector3 feet;
        GroundSnap.FindSpot(position, 0.3f, 0.4f, null, 1.5f, null, out feet);

        GameObject go;
        GameObject prefab = Resources.Load<GameObject>(PrefabPath);
        if (prefab != null) go = Instantiate(prefab, feet, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
        else go = BuildPlaceholder(feet);
        go.name = "DeathBag";
        DeathBag bag = go.GetComponent<DeathBag>();
        if (bag == null) bag = go.AddComponent<DeathBag>();
        bag.items.AddRange(content);
        Current = bag;
        return bag;
    }

    public static void Clear()
    {
        if (Current != null) Destroy(Current.gameObject);
        Current = null;
    }

    /// <summary>Horizontal distance from <paramref name="from"/> to the bag (-1 if none).</summary>
    public static float DistanceFrom(Vector3 from)
    {
        if (Current == null) return -1f;
        Vector3 d = Current.transform.position - from;
        d.y = 0f;
        return d.magnitude;
    }

    void OnDestroy()
    {
        if (Current == this) Current = null;
    }

    void Update()
    {
        if (player == null)
        {
            PlayerControllerCC pc = PlayerRegistry.Local;
            if (pc == null) return;
            player = pc.transform;
        }
        PlayerVitals v = PlayerRegistry.LocalVitals;
        if (v != null && v.IsDead) return;
        Vector3 d = player.position - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude > PickupRadius * PickupRadius) return;
        PickUp();
    }

    void PickUp()
    {
        PlayerInventory inv = PlayerRegistry.LocalInventory;
        if (inv == null) return;
        int n = 0;
        foreach (DeathBagItem it in items)
        {
            if (string.IsNullOrEmpty(it.itemName) || it.quantity <= 0 || ItemIdMigration.IsRetired(it.itemName)) continue;   // cartridges: gone
            inv.AddItem(it.itemName, it.quantity, "");
            n += it.quantity;
        }
        items.Clear();
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess("Sac récupéré : " + n + " objet" + (n > 1 ? "s" : "") + ".");
        Destroy(gameObject);
    }

    // ===== Save =====

    public static void WriteSave(PlayerVitalsSaveData d)
    {
        d.hasDeathBag = Current != null && Current.items.Count > 0;
        d.deathBagItems = new List<DeathBagItem>();
        if (!d.hasDeathBag) return;
        d.deathBagPosition = Current.transform.position;
        foreach (DeathBagItem it in Current.items)
            d.deathBagItems.Add(new DeathBagItem { itemName = it.itemName, quantity = it.quantity });
    }

    public static void ReadSave(PlayerVitalsSaveData d)
    {
        Clear();
        if (d == null || !d.hasDeathBag || d.deathBagItems == null || d.deathBagItems.Count == 0) return;
        if (!SceneNames.IsGameActive) return;
        Spawn(d.deathBagPosition, new List<DeathBagItem>(d.deathBagItems));
    }

    // ===== Placeholder =====

    /// <summary>
    /// The bag's look without its behaviour, at <paramref name="feet"/>: the prefab (its DeathBag component removed) or the
    /// placeholder sack. Used for a dead pack beast's load (<see cref="GroundItem.DropBag"/>, saved with the world).
    /// </summary>
    public static GameObject BuildSackVisual(Vector3 feet)
    {
        GameObject prefab = Resources.Load<GameObject>(PrefabPath);
        if (prefab == null) return BuildPlaceholder(feet);
        GameObject go = Instantiate(prefab, feet, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
        DeathBag own = go.GetComponent<DeathBag>();
        if (own != null) DestroyImmediate(own);
        return go;
    }


    static GameObject BuildPlaceholder(Vector3 feet)
    {
        var root = new GameObject("DeathBag");
        root.transform.position = feet;
        root.transform.rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

        GameObject sack = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sack.name = "Sack";
        Destroy(sack.GetComponent<Collider>());
        sack.transform.SetParent(root.transform, false);
        sack.transform.localPosition = new Vector3(0f, 0.2f, 0f);
        sack.transform.localScale = new Vector3(0.55f, 0.4f, 0.45f);
        Paint(sack, new Color(0.36f, 0.27f, 0.17f));

        GameObject neck = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        neck.name = "Neck";
        Destroy(neck.GetComponent<Collider>());
        neck.transform.SetParent(root.transform, false);
        neck.transform.localPosition = new Vector3(0f, 0.42f, 0f);
        neck.transform.localScale = new Vector3(0.14f, 0.06f, 0.14f);
        Paint(neck, new Color(0.28f, 0.2f, 0.12f));
        return root;
    }

    static void Paint(GameObject go, Color color)
    {
        Renderer r = go.GetComponent<Renderer>();
        if (r == null) return;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) return;
        var m = new Material(lit);
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", 0.15f);
        r.sharedMaterial = m;
    }
}
