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
                return new OllamaProvider();
            default:
                return new OpenAIProvider(APIConfig.OPENAI_API_KEY);
        }
    }
}
