using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Spawns the travelling merchants (<see cref="TravellingMerchant"/>) of a new
/// game, and saves / restores their travel state.
///
/// Self-bootstrapped in the Game scene, nothing to place. No-op without a
/// <see cref="WorldPathNetwork"/> (or with fewer than 2 linked villages).
/// Waits for <see cref="WorldNPCPopulator"/> to finish, then — unless
/// merchants already exist (save loaded) — draws a circuit of villages per
/// merchant, asks the AI for their identity (one call for all, fallback
/// names if it fails), spawns them from NPC_Template and asks
/// <see cref="ShopCatalogGenerator"/> for their catalogues.
/// Settings: <see cref="TravellingMerchantConfig"/>.
/// </summary>
public class TravellingMerchantManager : MonoBehaviour
{
    static TravellingMerchantManager Instance;

    const string PrefabResourceName = "NPC_Template";
    const string ParentContainerName = "NPC";
    const float StartDelay = 2f;

    static readonly string[] FallbackNames =
    {
        "Odrin Valcaste", "Mère Ysolde", "Tibalt Quatre-Chemins",
        "Kessa Brumepas", "Varno Sel-de-Lune", "Hulda la Colporteuse"
    };

    static bool DebugOn => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (Instance != null) return;
        if (scene.name != SceneNames.Game) return;
        new GameObject("TravellingMerchantManager").AddComponent<TravellingMerchantManager>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void Start()
    {
        StartCoroutine(SpawnWhenReady());
    }

    IEnumerator SpawnWhenReady()
    {
        if (NetNpcSync.ClientReceivesPopulation) yield break;   // network client: the host's merchants arrive with its NPCs (lot mp_pnj)
        yield return new WaitForSecondsRealtime(StartDelay);
        if (TravellingMerchantConfig.MerchantCount <= 0) yield break;

        WorldRouteGraph graph = WorldRouteGraph.Current;
        if (graph == null)
        {
            if (DebugOn) Debug.Log("[Merchant] Pas de WorldPathNetwork en scene : aucun marchand itinerant.");
            yield break;
        }

        // Les habitants d'abord (le populator saute si des PNJ existent deja).
        while (!WorldNPCPopulator.HasFinished) yield return new WaitForSecondsRealtime(1f);

        if (FindObjectsByType<TravellingMerchant>(FindObjectsSortMode.None).Length > 0)
        {
            if (DebugOn) Debug.Log("[Merchant] Marchands deja presents (sauvegarde) : pas de nouveau spawn.");
            yield break;
        }

        List<List<string>> routes = BuildRoutes(graph, TravellingMerchantConfig.MerchantCount);
        if (routes.Count == 0)
        {
            Debug.Log("[Merchant] Moins de 2 villages relies par les sentiers : aucun marchand itinerant.");
            yield break;
        }

        GameObject prefab = Resources.Load<GameObject>(PrefabResourceName);
        if (prefab == null)
        {
            Debug.LogError($"[Merchant] Prefab introuvable : Assets/Resources/{PrefabResourceName}.prefab");
            yield break;
        }

        var identities = new List<string[]>();
        yield return StartCoroutine(GenerateIdentities(routes, identities));
        FillWithFallbacks(identities, routes.Count);

        Transform parent = GameObject.Find(ParentContainerName)?.transform;
        int spawned = 0;
        for (int i = 0; i < routes.Count; i++)
            if (Spawn(prefab, parent, identities[i][0], identities[i][1], routes[i], graph)) spawned++;

        Debug.Log($"[Merchant] {spawned} marchand(s) itinerant(s) sur les sentiers.");
        if (spawned > 0 && ShopCatalogGenerator.Instance != null)
            ShopCatalogGenerator.Instance.TriggerNow();
    }

    // ───────────────────────── Routes ─────────────────────────

    /// <summary>One circuit per merchant: a start village, then the nearest (by path) unvisited villages.</summary>
    static List<List<string>> BuildRoutes(WorldRouteGraph graph, int count)
    {
        var routes = new List<List<string>>();
        List<string> villages = graph.Villages
            .Where(v => graph.Villages.Any(o => o != v && !float.IsPositiveInfinity(graph.Distance(v, o))))
            .OrderBy(v => Random.value)
            .ToList();
        if (villages.Count < 2) return routes;

        int wanted = Mathf.Min(count, villages.Count);
        int length = Mathf.Max(2, TravellingMerchantConfig.RouteVillageCount);
        for (int m = 0; m < wanted; m++)
        {
            var route = new List<string> { villages[m] };
            while (route.Count < length)
            {
                string last = route[route.Count - 1];
                List<string> candidates = villages
                    .Where(v => !route.Contains(v))
                    .Select(v => new { v, d = graph.Distance(last, v) })
                    .Where(x => !float.IsPositiveInfinity(x.d))
                    .OrderBy(x => x.d)
                    .Take(2)
                    .Select(x => x.v)
                    .ToList();
                if (candidates.Count == 0) break;
                route.Add(candidates[Random.Range(0, candidates.Count)]);
            }
            if (route.Count >= 2) routes.Add(route);
        }
        return routes;
    }

    // ───────────────────────── Identity ─────────────────────────

    IEnumerator GenerateIdentities(List<List<string>> routes, List<string[]> result)
    {
        var provider = AIService.Provider;
        if (provider == null || !provider.IsConfigured) yield break;

        int n = routes.Count;
        var circuits = new System.Text.StringBuilder();
        for (int i = 0; i < n; i++)
            circuits.AppendLine($"- Marchand {i + 1} : circuit {string.Join(" → ", routes[i].Select(TravellingMerchant.VillageLabel).ToArray())}");

        var messages = new List<OpenAIMessage>
        {
            new OpenAIMessage("system",
                "Tu crees des marchands itinerants pour un jeu d'aventure (" + WorldLore.ShortSetting + ") : ils " +
                "vont a pied ou en charrette de village en village, avec leurs marchandises. " +
                "Format STRICT : une ligne par marchand, deux champs separes par ' | '\n" +
                "  Champ 1 : nom complet (INVENTE)\n" +
                "  Champ 2 : description courte (10-25 mots) : ce qu'il colporte, sa personnalite, un detail unique\n\n" +
                $"REGLES : EXACTEMENT {n} ligne(s), dans l'ordre des marchands. N'ecris pas la ligne de format. " +
                NPCNames.ColonistNameGuidance(Mathf.Max(2, n)) + " Tous differents, sans personnage celebre. " +
                "Marchandises rustiques pour l'instant : aucune technologie avancee. " +
                "Description en francais sans guillemets. Aucun preambule, aucune numerotation."),
            new OpenAIMessage("user", $"Marchands a creer :\n{circuits}\nCommence directement :")
        };
        var request = new AIRequest(messages, temperature: 0.9f, maxTokens: 80 + 80 * n);

        yield return StartCoroutine(provider.Complete(request, response =>
        {
            if (!response.success)
            {
                Debug.LogWarning($"[Merchant] Echec de la generation d'identite : {response.error}");
                return;
            }
            foreach (string[] parts in AILineParser.ParseFields((response.text ?? "").Trim(), minFields: 2))
            {
                string name = parts[0].Trim().Trim('"');
                string desc = parts[1].Trim().Trim('"');
                string lower = name.ToLowerInvariant();
                if (string.IsNullOrEmpty(name) || lower.StartsWith("nom ") || lower.Contains("nom_complet")
                    || lower.StartsWith("champ") || lower.StartsWith("marchand ")) continue;
                if (!IsNameFree(name, result)) continue;
                result.Add(new[] { name, desc });
                if (result.Count >= n) break;
            }
        }));
    }

    static void FillWithFallbacks(List<string[]> identities, int count)
    {
        foreach (string name in FallbackNames.OrderBy(x => Random.value))
        {
            if (identities.Count >= count) return;
            if (!IsNameFree(name, identities)) continue;
            identities.Add(new[] { name, "Colporteur endurci qui sillonne les sentiers entre les villages, toujours chargé de marchandises et de nouvelles." });
        }
    }

    static bool IsNameFree(string name, List<string[]> taken)
    {
        if (taken.Any(t => t[0] == name)) return false;
        return QuestManagerHelper.FindExistingNPCByName(name) == null;
    }

    // ───────────────────────── Spawn ─────────────────────────

    static bool Spawn(GameObject prefab, Transform parent, string npcName, string description,
                      List<string> route, WorldRouteGraph graph)
    {
        QuestZone start = graph.GetVillageZone(route[0]);
        if (start == null) return false;

        // Save/load match NPCs by name: never reuse a name already in the world.
        npcName = NPCNames.Clean(npcName);
        if (string.IsNullOrEmpty(npcName)) return false;
        npcName = NPCNames.MakeUnique(npcName, NPCNames.CollectTaken(), NPCNames.CollectTakenFirstNames(), description);

        GameObject go = Instantiate(prefab, start.GetRandomSpawnPoint(), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        if (parent != null) go.transform.SetParent(parent, true);
        go.name = npcName;

        NPC npc = go.GetComponent<NPC>();
        if (npc == null) { Destroy(go); return false; }
        npc.npcName = npcName;
        npc.npcRole = TravellingMerchantConfig.DefaultRole;
        npc.npcDescription = description;
        npc.npcColor = Color.HSVToRGB(Random.Range(0.05f, 0.12f), Random.Range(0.6f, 0.85f), Random.Range(0.8f, 1f)); // tons ocre

        var merchant = go.AddComponent<TravellingMerchant>();
        merchant.Initialize(route, 0, Random.Range(0f, TravellingMerchantConfig.FirstRestHoursMax) * 60f);

        if (DebugOn) Debug.Log($"[Merchant] {npcName} : circuit {string.Join(" -> ", route.ToArray())}");
        return true;
    }

    // ───────────────────────── Save / load ─────────────────────────

    public static TravellingMerchantSaveData CaptureSaveData()
    {
        var data = new TravellingMerchantSaveData();
        foreach (TravellingMerchant m in FindObjectsByType<TravellingMerchant>(FindObjectsSortMode.None))
            data.merchants.Add(m.CaptureState());
        return data;
    }

    /// <summary>
    /// After the NPCs are restored (by name): turns the saved merchants back
    /// into travelling merchants and restores their trip.
    /// </summary>
    public static void ApplySaveData(TravellingMerchantSaveData data)
    {
        if (data == null || data.merchants == null) return;
        NPC[] all = FindObjectsByType<NPC>(FindObjectsSortMode.None);
        foreach (TravellingMerchantState state in data.merchants)
        {
            if (state == null || string.IsNullOrEmpty(state.npcName)) continue;
            NPC npc = System.Array.Find(all, n => n.npcName == state.npcName);
            if (npc == null)
            {
                Debug.LogWarning($"[Merchant] Marchand sauvegarde '{state.npcName}' introuvable apres chargement.");
                continue;
            }
            TravellingMerchant merchant = npc.GetComponent<TravellingMerchant>();
            if (merchant == null) merchant = npc.gameObject.AddComponent<TravellingMerchant>();
            merchant.ApplyState(state);
        }
    }
}
