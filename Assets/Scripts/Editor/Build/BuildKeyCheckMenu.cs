using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DynamicAssets.Generation.Config;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Lot cle_hote: the distributed build must contain no API key.
///
/// « Vérifier l'absence de clé dans le build »: scans a player build (default: &lt;projet&gt;/Build) for
/// - « sk- » followed by 20+ key characters (OpenAI),
/// - « msy- » followed by 10+ key characters, not « msy-REMPLACEZ » (Meshy),
/// in UTF-8 and UTF-16 (the .NET constants and string literals of the DLLs are UTF-16), in the managed DLLs,
/// the serialized data (*.assets, levelN, globalgamemanagers, *.resource) and the IL2CPP files if any.
/// Also says whether the APIConfig type is still compiled in. Never prints a value: only file and count.
///
/// « Retirer les clés des assets »: empties the apiKey field of every CSMConfig asset (serialized → shipped in
/// the build), after moving its value to this machine's EditorPrefs (Claudius.DevKey.Meshy) so that generation
/// keeps working in the editor. Idempotent. The value is never logged.
/// </summary>
public static class BuildKeyCheckMenu
{
    const string CheckPath = "Tools/Claudius/Build/Vérifier l'absence de clé dans le build";
    const string StripPath = "Tools/Claudius/Build/Retirer les clés des assets (vers EditorPrefs)";
    const int MinOpenAITail = 20;
    const int MinMeshyTail = 10;
    const int ChunkSize = 8 * 1024 * 1024;
    const int Overlap = 512;

    // ---------- Build scan ----------

    [MenuItem(CheckPath)]
    static void CheckBuild()
    {
        string root = Path.Combine(Directory.GetCurrentDirectory(), "Build");
        if (!Directory.Exists(root))
        {
            root = EditorUtility.OpenFolderPanel("Dossier du build à vérifier", Directory.GetCurrentDirectory(), "");
            if (string.IsNullOrEmpty(root)) return;
        }

        List<string> files = CollectFiles(root);
        if (files.Count == 0)
        {
            EditorUtility.DisplayDialog("Vérification des clés", $"Aucun fichier de build trouvé dans :\n{root}", "OK");
            return;
        }

        var report = new StringBuilder();
        int dirty = 0, openAI = 0, meshy = 0;
        bool apiConfigType = false;
        try
        {
            for (int i = 0; i < files.Count; i++)
            {
                string f = files[i];
                string rel = f.Substring(root.Length).TrimStart('\\', '/');
                if (EditorUtility.DisplayCancelableProgressBar("Vérification des clés", rel, (float)i / files.Count)) return;
                ScanFile(f, out int o, out int m, out bool typeFound);
                if (typeFound && Path.GetFileName(f).Equals("Assembly-CSharp.dll", StringComparison.OrdinalIgnoreCase))
                    apiConfigType = true;
                if (o + m == 0) continue;
                dirty++;
                openAI += o;
                meshy += m;
                report.AppendLine($"  {rel} : {o} motif(s) « sk-… », {m} motif(s) « msy-… »");
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        string backend = BakedBackend();
        string head = $"Build vérifié : {root}\n{files.Count} fichier(s) examiné(s).\n" +
                      $"Moteur IA embarqué par défaut : {backend}.\n" +
                      $"Type APIConfig dans Assembly-CSharp.dll : {(apiConfigType ? "PRÉSENT (APIConfig.cs n'est pas sous #if UNITY_EDITOR)" : "absent")}.\n";
        if (dirty == 0 && !apiConfigType)
        {
            Debug.Log("[Build] " + head + "Aucune clé trouvée. ✅");
            EditorUtility.DisplayDialog("Vérification des clés", head + "\nAucune clé trouvée.", "OK");
        }
        else
        {
            string msg = head + (dirty > 0
                ? $"\n{openAI + meshy} motif(s) de clé dans {dirty} fichier(s) (valeurs non affichées) :\n{report}"
                : "\nAucun motif de clé, mais le type APIConfig est compilé.\n");
            Debug.LogError("[Build] " + msg + "Ne PAS distribuer ce build. Voir POSE cle_hote : APIConfig sous #if UNITY_EDITOR, " +
                           "Tools/Claudius/Build/Retirer les clés des assets, puis rebuild.");
            EditorUtility.DisplayDialog("Vérification des clés : CLÉ TROUVÉE", msg + "\nNe pas distribuer ce build (détail dans la console).", "OK");
        }
    }

    static List<string> CollectFiles(string root)
    {
        var list = new List<string>();
        foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(f);
            string dir = Path.GetDirectoryName(f) ?? "";
            if (dir.IndexOf("DoNotShip", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // never distributed
            bool managed = dir.EndsWith("Managed", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            bool data = name.EndsWith(".assets", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("globalgamemanagers", StringComparison.OrdinalIgnoreCase)
                        || (name.StartsWith("level", StringComparison.OrdinalIgnoreCase) && Path.GetExtension(name).Length == 0);
            bool il2cpp = name.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase)
                          || name.Equals("global-metadata.dat", StringComparison.OrdinalIgnoreCase);
            if (managed || data || il2cpp) list.Add(f);
        }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    static readonly byte[] TypeNameUtf8 = Encoding.ASCII.GetBytes("APIConfig\0");

    /// <summary>Counts the key patterns of one file, streamed by chunks (sharedassets can be large).</summary>
    static void ScanFile(string path, out int openAI, out int meshy, out bool apiConfigType)
    {
        openAI = 0; meshy = 0; apiConfigType = false;
        var buffer = new byte[ChunkSize + Overlap];
        int carried = 0;
        long consumedBefore = 0;   // absolute offset of buffer[0]
        long countedUpTo = 0;      // matches starting before this absolute offset were already counted
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
        {
            while (true)
            {
                int read = fs.Read(buffer, carried, ChunkSize);
                int len = carried + read;
                bool last = read == 0 || fs.Position >= fs.Length;
                // Matches must start in [scanFrom, scanTo): the overlap lets a match cross the chunk end.
                int scanTo = last ? len : Math.Max(0, len - Overlap);
                int scanFrom = (int)Math.Max(0, countedUpTo - consumedBefore);
                for (int i = scanFrom; i < scanTo; i++)
                {
                    byte b = buffer[i];
                    if (b == (byte)'s')
                    {
                        if (Match(buffer, i, len, "sk-", MinOpenAITail, false, null)) openAI++;
                        else if (Match(buffer, i, len, "sk-", MinOpenAITail, true, null)) openAI++;
                    }
                    else if (b == (byte)'m')
                    {
                        if (Match(buffer, i, len, "msy-", MinMeshyTail, false, "REMPLACEZ")) meshy++;
                        else if (Match(buffer, i, len, "msy-", MinMeshyTail, true, "REMPLACEZ")) meshy++;
                    }
                    else if (b == (byte)'A' && !apiConfigType && StartsWith(buffer, i, len, TypeNameUtf8))
                    {
                        apiConfigType = i == 0 || buffer[i - 1] == 0;   // a whole name of the #Strings heap
                    }
                }
                countedUpTo = consumedBefore + scanTo;
                if (last) break;
                // Keep the tail for the next chunk.
                carried = len - scanTo;
                Buffer.BlockCopy(buffer, scanTo, buffer, 0, carried);
                consumedBefore += scanTo;
            }
        }
    }

    static bool StartsWith(byte[] buf, int at, int len, byte[] needle)
    {
        if (at + needle.Length > len) return false;
        for (int k = 0; k < needle.Length; k++) if (buf[at + k] != needle[k]) return false;
        return true;
    }

    /// <summary>
    /// <paramref name="prefix"/> then at least <paramref name="minTail"/> key characters ([A-Za-z0-9_-]), in UTF-8
    /// or UTF-16LE (<paramref name="wide"/>), not preceded by a letter or digit (« task-… » is not a key), and not
    /// starting with <paramref name="placeholder"/>.
    /// </summary>
    static bool Match(byte[] buf, int at, int len, string prefix, int minTail, bool wide, string placeholder)
    {
        int step = wide ? 2 : 1;
        if (at >= step)
        {
            byte prev = buf[at - step];
            bool prevIsChar = !wide || buf[at - 1] == 0;
            if (prevIsChar && IsAlnum(prev) && (!wide || at >= 2)) return false;
        }
        int p = at;
        foreach (char c in prefix)
        {
            if (p + step > len || buf[p] != (byte)c || (wide && buf[p + 1] != 0)) return false;
            p += step;
        }
        if (placeholder != null)
        {
            int q = p;
            bool isPlaceholder = true;
            foreach (char c in placeholder)
            {
                if (q + step > len || buf[q] != (byte)c || (wide && buf[q + 1] != 0)) { isPlaceholder = false; break; }
                q += step;
            }
            if (isPlaceholder) return false;
        }
        int tail = 0;
        while (p + step <= len && IsKeyChar(buf[p]) && (!wide || buf[p + 1] == 0))
        {
            tail++;
            p += step;
            if (tail >= minTail) return true;
        }
        return false;
    }

    static bool IsAlnum(byte b) => (b >= '0' && b <= '9') || (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z');
    static bool IsKeyChar(byte b) => IsAlnum(b) || b == '-' || b == '_';

    static string BakedBackend()
    {
        string path = Path.Combine(Directory.GetCurrentDirectory(), "Assets/Resources/" + AIService.BakedBackendResource + ".txt");
        if (!File.Exists(path)) return "En ligne (OpenAI) — aucune valeur embarquée";
        string v = File.ReadAllText(path).Trim();
        return v == AIService.BackendOllama ? "Local (Ollama) — Tools/Claudius/IA/Backend : Cloud pour un build distribué en ligne"
                                            : "En ligne (OpenAI)";
    }

    // ---------- Serialized keys ----------

    [MenuItem(StripPath)]
    static void StripAssetKeys()
    {
        int emptied = 0, moved = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(CSMConfig)))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var config = AssetDatabase.LoadAssetAtPath<CSMConfig>(path);
            if (config == null || string.IsNullOrEmpty(config.apiKey)) continue;

            string pref = ApiKeyStore.DevKeyEditorPrefPrefix + ApiKeyStore.Service.Meshy;
            if (string.IsNullOrEmpty(EditorPrefs.GetString(pref, "")))
            {
                EditorPrefs.SetString(pref, config.apiKey.Trim());
                moved++;
            }
            Undo.RecordObject(config, "Retirer la clé de l'asset");
            config.apiKey = "";
            EditorUtility.SetDirty(config);
            emptied++;
            Debug.Log($"[Build] Clé retirée de {path} (valeur non affichée).");
        }
        if (emptied > 0) AssetDatabase.SaveAssets();
        string msg = emptied == 0
            ? "Aucune clé sérialisée dans les assets CSMConfig."
            : $"{emptied} asset(s) vidé(s). {(moved > 0 ? "La clé est conservée dans les EditorPrefs de cette machine (éditeur seulement)." : "Une clé était déjà dans les EditorPrefs : conservée.")}";
        Debug.Log("[Build] " + msg);
        EditorUtility.DisplayDialog("Clés des assets", msg, "OK");
    }
}
