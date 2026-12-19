using System;
using UnityEngine;

/// <summary>
/// The API keys of this machine (lot cle_hote): the game is distributed without any key, the player types
/// their own in Options › Intelligence artificielle.
///
/// Storage: PlayerPrefs (Windows: registry HKCU\Software\&lt;company&gt;\&lt;product&gt;), never a game save. Chosen
/// over a file in persistentDataPath because that folder also holds the saves, which players copy, zip and
/// send to each other: a key file there would travel with them. PlayerPrefs are per machine and per user,
/// survive a game update, and « Effacer » removes the key for good. Not encrypted (no portable secret
/// store in Unity): same level as any desktop app's settings.
///
/// Reading: the key typed by the player if there is one. Otherwise, in the editor only, the developer's
/// keys (APIConfig.cs, gitignored, plus the keys moved out of serialized assets by
/// Tools/Claudius/Build/Retirer les clés des assets). APIConfig is referenced only under UNITY_EDITOR and
/// the file itself is wrapped in #if UNITY_EDITOR: a player build contains no key at all.
/// Menu Tools/Claudius/IA/Simuler un joueur sans clé: ignore the developer keys in Play (tests).
/// </summary>
public static class ApiKeyStore
{
    public enum Service { OpenAI, Meshy }

    const string PrefPrefix = "claudius_api_key_";

    /// <summary>EditorPrefs (editor only): ignore the developer keys, to test the game as a player.</summary>
    public const string IgnoreDevKeysEditorPref = "Claudius.IgnoreDevKeys";

    /// <summary>EditorPrefs prefix (editor only) of the keys moved out of serialized assets.</summary>
    public const string DevKeyEditorPrefPrefix = "Claudius.DevKey.";

    /// <summary>A key was saved or cleared (Options, status lines).</summary>
    public static event Action Changed;

    static string PrefKey(Service s) => PrefPrefix + s.ToString().ToLowerInvariant();

    /// <summary>The key to use for <paramref name="service"/>, or "" (no key: the feature stays off).</summary>
    public static string Get(Service service) => Get(service, null, out _);

    /// <summary>
    /// The key to use and where it comes from (« Options », « APIConfig.cs (éditeur) »...).
    /// <paramref name="editorOnlyFallback"/>: a value serialized in an asset, used in the editor only.
    /// </summary>
    public static string Get(Service service, string editorOnlyFallback, out string source)
    {
        string saved = GetSaved(service);
        if (saved.Length > 0) { source = "Options"; return saved; }

#if UNITY_EDITOR
        if (!UnityEditor.EditorPrefs.GetBool(IgnoreDevKeysEditorPref, false))
        {
            string dev = Clean(UnityEditor.EditorPrefs.GetString(DevKeyEditorPrefPrefix + service, ""));
            if (IsUsable(dev)) { source = "clé de développement (éditeur)"; return dev; }
            dev = Clean(DevConfigKey(service));
            if (IsUsable(dev)) { source = "APIConfig.cs (éditeur)"; return dev; }
            dev = Clean(editorOnlyFallback);
            if (IsUsable(dev)) { source = "asset (éditeur)"; return dev; }
        }
#endif
        source = "aucune";
        return "";
    }

#if UNITY_EDITOR
    static string DevConfigKey(Service service)
    {
        switch (service)
        {
            case Service.OpenAI: return APIConfig.OPENAI_API_KEY;
            case Service.Meshy: return APIConfig.MESHY_API_KEY;
            default: return "";
        }
    }
#endif

    public static bool Has(Service service) => Get(service).Length > 0;

    public static bool Has(Service service, out string source) => Get(service, null, out source).Length > 0;

    /// <summary>The key typed by the player on this machine ("" if none).</summary>
    public static string GetSaved(Service service)
    {
        string v = Clean(PlayerPrefs.GetString(PrefKey(service), ""));
        return IsUsable(v) ? v : "";
    }

    public static bool HasSaved(Service service) => GetSaved(service).Length > 0;

    /// <summary>Saves the key (trimmed); an empty value clears it. False if the value is not usable.</summary>
    public static bool Save(Service service, string key)
    {
        key = Clean(key);
        if (key.Length == 0) { Clear(service); return true; }
        if (!IsUsable(key)) return false;
        PlayerPrefs.SetString(PrefKey(service), key);
        PlayerPrefs.Save();
        OnChanged(service);
        return true;
    }

    public static void Clear(Service service)
    {
        if (!PlayerPrefs.HasKey(PrefKey(service))) return;
        PlayerPrefs.DeleteKey(PrefKey(service));
        PlayerPrefs.Save();
        OnChanged(service);
    }

    static void OnChanged(Service service)
    {
        if (service == Service.OpenAI) AIService.Refresh();   // the next call uses the new key
        Changed?.Invoke();
    }

    /// <summary>« ••••abcd »: the last 4 characters only, never more.</summary>
    public static string Masked(string key)
    {
        key = Clean(key);
        if (key.Length == 0) return "";
        return key.Length <= 8 ? "••••" : "••••" + key.Substring(key.Length - 4);
    }

    /// <summary>Plausible OpenAI key (« sk-… », long enough): a typo check, not a validation.</summary>
    public static bool LooksLikeOpenAIKey(string key)
    {
        key = Clean(key);
        return key.StartsWith("sk-", StringComparison.Ordinal) && key.Length >= 20;
    }

    /// <summary>Spaces, line breaks and quotes pasted around a key are dropped.</summary>
    public static string Clean(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        var sb = new System.Text.StringBuilder(key.Length);
        foreach (char c in key)
            if (!char.IsWhiteSpace(c) && c != '"' && c != '\'' && c != '«' && c != '»') sb.Append(c);
        return sb.ToString();
    }

    /// <summary>Not empty and not a template placeholder (« sk-REMPLACEZ_MOI »...).</summary>
    static bool IsUsable(string key)
    {
        if (string.IsNullOrEmpty(key) || key.Length < 8) return false;
        string upper = key.ToUpperInvariant();
        return !upper.Contains("REMPLACEZ") && !upper.Contains("VOTRE_CLE") && !upper.Contains("YOUR_KEY");
    }
}
