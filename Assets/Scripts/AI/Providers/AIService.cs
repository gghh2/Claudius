using UnityEngine;

/// <summary>
/// Point d'accès central au moteur d'IA actif.
///
/// Tout le code de jeu passe par <see cref="Provider"/> au lieu d'appeler un
/// backend en dur. Le provider est résolu à partir du backend choisi (clé
/// PlayerPrefs <see cref="BackendPrefKey"/>) : basculer Cloud / Local ne touche
/// aucun code appelant.
/// </summary>
public static class AIService
{
    /// <summary>Clé PlayerPrefs qui mémorise le backend IA choisi.</summary>
    public const string BackendPrefKey = "ai_backend";

    public const string BackendCloud = "cloud";
    public const string BackendOllama = "ollama";

    private static IAIProvider provider;

    /// <summary>
    /// Le provider actif. Résolu à la demande depuis le backend mémorisé.
    /// Peut aussi être forcé directement (tests : <c>AIService.Provider = new MockAIProvider()</c>).
    /// </summary>
    public static IAIProvider Provider
    {
        get
        {
            if (NetAIRelay.Active) return NetAIRelay.Provider;   // network client: only the host calls the AI (lot mp_dialogue)
            if (provider == null)
                provider = Resolve();
            return provider;
        }
        set { provider = value; }
    }

    /// <summary>
    /// Oublie le provider courant : il sera re-résolu au prochain accès.
    /// À appeler après un changement de backend.
    /// </summary>
    public static void Refresh()
    {
        provider = null;
    }

    /// <summary>
    /// Ressource (Resources/) où le build embarque le backend choisi dans l'éditeur.
    /// Écrite au moment du build par <c>AIBackendBuildSync</c> : sous Windows les
    /// PlayerPrefs de l'éditeur et du jeu buildé sont séparés, sans ça le build
    /// retombait toujours sur le Cloud.
    /// </summary>
    public const string BakedBackendResource = "AI/ai_backend_default";

    const string CommandLineFlag = "-aiBackend";

    /// <summary>
    /// Backend à utiliser, par priorité : argument de ligne de commande
    /// (<c>-aiBackend ollama</c>) &gt; PlayerPrefs (menu éditeur / futur menu
    /// Options) &gt; valeur embarquée au build &gt; Cloud.
    /// </summary>
    public static string GetConfiguredBackend(out string source)
    {
        string[] args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == CommandLineFlag)
            {
                source = "ligne de commande";
                return args[i + 1].Trim().ToLowerInvariant();
            }
        }

        if (PlayerPrefs.HasKey(BackendPrefKey))
        {
            source = "PlayerPrefs";
            return PlayerPrefs.GetString(BackendPrefKey);
        }

        TextAsset baked = Resources.Load<TextAsset>(BakedBackendResource);
        if (baked != null && !string.IsNullOrWhiteSpace(baked.text))
        {
            source = "valeur du build";
            return baked.text.Trim().ToLowerInvariant();
        }

        source = "défaut";
        return BackendCloud;
    }

    static IAIProvider Resolve()
    {
        string backend = GetConfiguredBackend(out string source);
        Debug.Log($"[IA] Backend : {backend} (source : {source})");
        switch (backend)
        {
            case BackendOllama:
                return new OllamaProvider(OllamaModel, OllamaBaseUrl + OllamaChatPath);
            default:
                // Key typed by the player (Options), else the developer's in the editor only (lot cle_hote).
                return new OpenAIProvider(ApiKeyStore.Get(ApiKeyStore.Service.OpenAI));
        }
    }

    // ---------- Choice from Options › Intelligence artificielle (lot cle_hote) ----------

    public const string OllamaModelPrefKey = "ai_ollama_model";
    public const string OllamaUrlPrefKey = "ai_ollama_url";
    public const string DefaultOllamaUrl = "http://127.0.0.1:11434";
    const string OllamaChatPath = "/v1/chat/completions";

    /// <summary>The engine runs on this machine (Ollama): no OpenAI key needed.</summary>
    public static bool IsLocalBackend => GetConfiguredBackend(out _) == BackendOllama;

    /// <summary>The engine is forced by <c>-aiBackend</c>: the Options choice is ignored.</summary>
    public static bool BackendForcedByCommandLine
    {
        get { GetConfiguredBackend(out string source); return source == "ligne de commande"; }
    }

    /// <summary>Solo / host without any usable AI: online engine and no OpenAI key.</summary>
    public static bool MissingOpenAIKey => !IsLocalBackend && !ApiKeyStore.Has(ApiKeyStore.Service.OpenAI);

    /// <summary>Same PlayerPrefs key as the editor menu; applied at the next AI call (no restart).</summary>
    public static void SetBackend(string backend)
    {
        PlayerPrefs.SetString(BackendPrefKey, backend == BackendOllama ? BackendOllama : BackendCloud);
        PlayerPrefs.Save();
        Refresh();
    }

    public static string OllamaModel
    {
        get
        {
            string m = PlayerPrefs.GetString(OllamaModelPrefKey, "").Trim();
            return m.Length > 0 ? m : OllamaProvider.DefaultOllamaModel;
        }
    }

    public static string OllamaBaseUrl => NormalizeOllamaUrl(PlayerPrefs.GetString(OllamaUrlPrefKey, ""));

    /// <summary>Saves the local engine's model and address (empty = default); applied at the next AI call.</summary>
    public static void SetOllama(string model, string url)
    {
        model = (model ?? "").Trim();
        url = NormalizeOllamaUrl(url);
        if (model.Length == 0 || model == OllamaProvider.DefaultOllamaModel) PlayerPrefs.DeleteKey(OllamaModelPrefKey);
        else PlayerPrefs.SetString(OllamaModelPrefKey, model);
        if (url == DefaultOllamaUrl) PlayerPrefs.DeleteKey(OllamaUrlPrefKey);
        else PlayerPrefs.SetString(OllamaUrlPrefKey, url);
        PlayerPrefs.Save();
        Refresh();
    }

    /// <summary>« localhost:11434/ » → « http://127.0.0.1:11434 »; empty → the default address.
    /// Ollama listens on IPv4 only: « localhost » tries IPv6 first and loses time on every call.</summary>
    public static string NormalizeOllamaUrl(string url)
    {
        url = (url ?? "").Trim();
        if (url.Length == 0) return DefaultOllamaUrl;
        if (!url.StartsWith("http://", System.StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", System.StringComparison.OrdinalIgnoreCase))
            url = "http://" + url;
        url = System.Text.RegularExpressions.Regex.Replace(url, @"^(https?://)localhost(?=[:/]|$)", "${1}127.0.0.1",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        url = url.TrimEnd('/');
        if (url.EndsWith(OllamaChatPath, System.StringComparison.OrdinalIgnoreCase))
            url = url.Substring(0, url.Length - OllamaChatPath.Length);
        return url;
    }
}
