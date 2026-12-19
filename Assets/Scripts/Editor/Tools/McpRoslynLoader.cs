using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor only. Makes the Roslyn compiler shipped with the editor's Mono (MonoBleedingEdge/lib/mono/4.5) loadable by
/// name, so the MCP bridge's execute_code compiles in memory (its "roslyn" backend) instead of the CodeDom backend,
/// whose command line (one reference per loaded assembly) became too long for Windows once the network packages
/// were installed (18 Dec 2026). Nothing here goes into a build.
/// </summary>
[InitializeOnLoad]
static class McpRoslynLoader
{
    static readonly string[] Assemblies =
    {
        "System.Runtime.CompilerServices.Unsafe", "System.Memory", "System.Numerics.Vectors",
        "System.Threading.Tasks.Extensions", "System.Collections.Immutable", "System.Reflection.Metadata",
        "Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp",
    };

    static string folder;

    static McpRoslynLoader()
    {
        folder = Path.Combine(EditorApplication.applicationContentsPath, "MonoBleedingEdge", "lib", "mono", "4.5");
        if (!File.Exists(Path.Combine(folder, "Microsoft.CodeAnalysis.CSharp.dll"))) return;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try
        {
            // Loaded up front: the bridge looks its types up by assembly-qualified name.
            Assembly.Load("Microsoft.CodeAnalysis");
            Assembly.Load("Microsoft.CodeAnalysis.CSharp");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[MCP] Roslyn de l'éditeur non chargé : {e.Message}");
        }
    }

    static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        string name = new AssemblyName(args.Name).Name;
        foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            if (!a.IsDynamic && a.GetName().Name == name && name.StartsWith("Microsoft.CodeAnalysis")) return a;
        if (Array.IndexOf(Assemblies, name) < 0) return null;
        string path = Path.Combine(folder, name + ".dll");
        return File.Exists(path) ? Assembly.LoadFrom(path) : null;
    }
}
