using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// « Tester » buttons of Options › Intelligence artificielle (lot cle_hote). Cheap calls only:
/// - OpenAI: GET /v1/models (lists the models, costs nothing, no token used);
/// - Ollama: GET /api/tags (installed models), then checks the chosen model is among them.
/// Each answer is a plain French sentence for the player; the key is never logged.
/// </summary>
public static class AIConnectionTest
{
    const string OpenAIModelsUrl = "https://api.openai.com/v1/models";
    const int OpenAITimeoutSeconds = 12;
    const int OllamaTimeoutSeconds = 5;

    public enum Outcome { Ok, Invalid, NoNetwork, Other }

    /// <summary>Checks <paramref name="key"/> against OpenAI. <paramref name="done"/>(outcome, message).</summary>
    public static IEnumerator TestOpenAI(string key, Action<Outcome, string> done)
    {
        key = ApiKeyStore.Clean(key);
        if (key.Length == 0)
        {
            done?.Invoke(Outcome.Invalid, "Aucune clé à tester : collez une clé puis « Enregistrer ».");
            yield break;
        }

        using (UnityWebRequest http = UnityWebRequest.Get(OpenAIModelsUrl))
        {
            http.timeout = OpenAITimeoutSeconds;
            http.SetRequestHeader("Authorization", "Bearer " + key);
            yield return http.SendWebRequest();

            long code = http.responseCode;
            if (http.result == UnityWebRequest.Result.Success)
                done?.Invoke(Outcome.Ok, "Clé valide : l'IA en ligne est prête.");
            else if (http.result == UnityWebRequest.Result.ConnectionError || code == 0)
                done?.Invoke(Outcome.NoNetwork, "Pas de réseau : impossible de joindre OpenAI (connexion internet, pare-feu).");
            else if (code == 401)
                done?.Invoke(Outcome.Invalid, "Clé invalide : OpenAI la refuse (vérifiez-la, ou créez-en une nouvelle).");
            else if (code == 403)
                done?.Invoke(Outcome.Invalid, "Clé reconnue mais sans accès (droits du projet OpenAI ou pays non pris en charge).");
            else if (code == 429)
                done?.Invoke(Outcome.Other, "Clé reconnue mais limitée : trop de requêtes ou crédit épuisé (facturation OpenAI).");
            else if (code >= 500)
                done?.Invoke(Outcome.NoNetwork, $"OpenAI ne répond pas correctement pour l'instant (erreur {code}). Réessayez plus tard.");
            else
                done?.Invoke(Outcome.Other, $"Réponse inattendue d'OpenAI (code {code}).");
        }
    }

    [Serializable] class OllamaTags { public OllamaTag[] models; }
    [Serializable] class OllamaTag { public string name; public string model; }

    /// <summary>Checks that Ollama answers at <paramref name="baseUrl"/> and has <paramref name="model"/>.</summary>
    public static IEnumerator TestOllama(string baseUrl, string model, Action<Outcome, string> done)
    {
        baseUrl = AIService.NormalizeOllamaUrl(baseUrl);
        model = string.IsNullOrWhiteSpace(model) ? OllamaProvider.DefaultOllamaModel : model.Trim();

        using (UnityWebRequest http = UnityWebRequest.Get(baseUrl + "/api/tags"))
        {
            http.timeout = OllamaTimeoutSeconds;
            yield return http.SendWebRequest();

            if (http.result != UnityWebRequest.Result.Success)
            {
                if (http.result == UnityWebRequest.Result.ConnectionError || http.responseCode == 0)
                    done?.Invoke(Outcome.NoNetwork, $"Ollama ne répond pas à {baseUrl} : installez-le depuis ollama.com, puis lancez-le.");
                else
                    done?.Invoke(Outcome.Other, $"{baseUrl} répond, mais pas comme Ollama (code {http.responseCode}). Vérifiez l'adresse.");
                yield break;
            }

            var installed = new List<string>();
            try
            {
                OllamaTags tags = JsonUtility.FromJson<OllamaTags>(http.downloadHandler.text);
                if (tags != null && tags.models != null)
                    foreach (OllamaTag t in tags.models)
                        if (t != null && !string.IsNullOrEmpty(t.name)) installed.Add(t.name);
            }
            catch (Exception)
            {
                done?.Invoke(Outcome.Other, $"{baseUrl} répond, mais pas comme Ollama. Vérifiez l'adresse.");
                yield break;
            }

            if (HasModel(installed, model))
                done?.Invoke(Outcome.Ok, $"Ollama répond, le modèle {model} est installé.");
            else
                done?.Invoke(Outcome.Invalid, $"Modèle absent : dans un terminal, tapez « ollama pull {model} »."
                    + (installed.Count > 0 ? $" (installés : {string.Join(", ", installed.GetRange(0, Mathf.Min(3, installed.Count)))})" : ""));
        }
    }

    /// <summary>
    /// Models installed in the Ollama at <paramref name="baseUrl"/> (GET /api/tags), sorted; null when Ollama does
    /// not answer. Embedding-only models are left out (they cannot chat).
    /// </summary>
    public static IEnumerator ListOllamaModels(string baseUrl, Action<List<string>> done)
    {
        baseUrl = AIService.NormalizeOllamaUrl(baseUrl);
        using (UnityWebRequest http = UnityWebRequest.Get(baseUrl + "/api/tags"))
        {
            http.timeout = OllamaTimeoutSeconds;
            yield return http.SendWebRequest();
            if (http.result != UnityWebRequest.Result.Success) { done?.Invoke(null); yield break; }
            var names = new List<string>();
            try
            {
                OllamaTags tags = JsonUtility.FromJson<OllamaTags>(http.downloadHandler.text);
                if (tags != null && tags.models != null)
                    foreach (OllamaTag t in tags.models)
                        if (t != null && !string.IsNullOrEmpty(t.name) && t.name.IndexOf("embed", StringComparison.OrdinalIgnoreCase) < 0)
                            names.Add(t.name);
            }
            catch (Exception) { done?.Invoke(null); yield break; }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            done?.Invoke(names);
        }
    }

    /// <summary>« qwen2.5:7b » matches itself; « llama3 » also matches « llama3:latest ».</summary>
    static bool HasModel(List<string> installed, string model)
    {
        foreach (string name in installed)
        {
            if (string.Equals(name, model, StringComparison.OrdinalIgnoreCase)) return true;
            if (model.IndexOf(':') < 0 && string.Equals(name, model + ":latest", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
