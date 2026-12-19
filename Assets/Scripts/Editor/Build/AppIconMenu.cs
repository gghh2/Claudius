using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

/// <summary>
/// Game icon (exe, taskbar, window): whatever square image is at Assets/Textures/UI/AppIcon/claudius_icon.png
/// (the user's icon made from the official logo; a generated fallback, a gold « C » on mossy stone, is kept outside
/// the project in the lot's new_optionnel/). The menu checks the image (square, at least 256 px), sets its import
/// (uncompressed, readable, no mipmap) and the Player Settings: default icon (NamedBuildTarget.Unknown) and every
/// Standalone size (Unity reduces the image). Idempotent, can be re-run.
/// Also: the import settings of the title artwork and of the logo (main menu and loading screen).
/// </summary>
public static class AppIconMenu
{
    const string MainIcon = "Assets/Textures/UI/AppIcon/claudius_icon.png";
    const string TitleArtwork = "Assets/Resources/UI/Backgrounds/title_bg.png";
    const string Logo = "Assets/Resources/UI/Logo/claudius_logo.png";
    const int MinIconSize = 256;

    [MenuItem("Tools/Claudius/Build/Appliquer l'icône du jeu")]
    public static void Apply()
    {
        if (!File.Exists(MainIcon))
        {
            EditorUtility.DisplayDialog("Icône du jeu", "Fichier introuvable : " + MainIcon
                + "\n\nDéposez-y une image carrée d'au moins " + MinIconSize + " px (idéalement 1024), puis relancez le menu.", "OK");
            return;
        }

        // Real size of the source file (the imported texture may be reduced by its max size).
        var importer = AssetImporter.GetAtPath(MainIcon) as TextureImporter;
        if (importer == null)
        {
            EditorUtility.DisplayDialog("Icône du jeu", "Unity ne voit pas " + MainIcon + " comme une texture : Ctrl+R puis relancez.", "OK");
            return;
        }
        importer.GetSourceTextureWidthAndHeight(out int width, out int height);
        if (width != height || width < MinIconSize)
        {
            EditorUtility.DisplayDialog("Icône du jeu",
                "L'image doit être carrée et faire au moins " + MinIconSize + " px de côté.\n\n"
                + MainIcon + " fait " + width + " × " + height + " px : icône non appliquée.", "OK");
            Debug.LogWarning("[Build] Game icon refused: " + MainIcon + " is " + width + "x" + height + " (square, >= " + MinIconSize + " px expected).");
            return;
        }

        ConfigureIconImport(importer, width);
        var main = AssetDatabase.LoadAssetAtPath<Texture2D>(MainIcon);
        if (main == null)
        {
            Debug.LogError("[Build] Icon texture could not be loaded: " + MainIcon);
            return;
        }

        // Default icon (used by every platform without its own icons), then every Standalone size.
        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { main }, IconKind.Any);
        int[] sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any);
        var icons = new Texture2D[sizes.Length];
        for (int i = 0; i < sizes.Length; i++) icons[i] = main;
        PlayerSettings.SetIcons(NamedBuildTarget.Standalone, icons, IconKind.Any);
        AssetDatabase.SaveAssets();

        Debug.Log("[Build] Game icon applied (" + width + " px): default + Standalone sizes " + string.Join(", ", sizes)
                  + ". Rebuild the game to see it on the exe, the window and the taskbar.");
        EditorUtility.DisplayDialog("Icône du jeu", "Icône appliquée (" + width + " px). Refaites le build pour la voir sur l'exe et la barre des tâches.", "OK");
    }

    static void ConfigureIconImport(TextureImporter importer, int sourceSize)
    {
        bool changed = false;
        void Set<T>(T current, T wanted, System.Action<T> apply)
        {
            if (EqualityComparer<T>.Default.Equals(current, wanted)) return;
            apply(wanted);
            changed = true;
        }
        Set(importer.textureType, TextureImporterType.Default, v => importer.textureType = v);
        Set(importer.npotScale, TextureImporterNPOTScale.None, v => importer.npotScale = v);
        Set(importer.mipmapEnabled, false, v => importer.mipmapEnabled = v);
        Set(importer.isReadable, true, v => importer.isReadable = v);
        Set(importer.alphaSource, TextureImporterAlphaSource.FromInput, v => importer.alphaSource = v);
        Set(importer.alphaIsTransparency, true, v => importer.alphaIsTransparency = v);
        Set(importer.sRGBTexture, true, v => importer.sRGBTexture = v);
        Set(importer.textureCompression, TextureImporterCompression.Uncompressed, v => importer.textureCompression = v);
        Set(importer.maxTextureSize, Mathf.Clamp(Mathf.NextPowerOfTwo(sourceSize), 256, 2048), v => importer.maxTextureSize = v);
        Set(importer.filterMode, FilterMode.Bilinear, v => importer.filterMode = v);
        Set(importer.wrapMode, TextureWrapMode.Clamp, v => importer.wrapMode = v);
        if (changed) importer.SaveAndReimport();
    }

    [MenuItem("Tools/Claudius/Build/Régler l'import du fond titre (menu et chargement)")]
    public static void ConfigureTitleArtwork()
    {
        var importer = AssetImporter.GetAtPath(TitleArtwork) as TextureImporter;
        if (importer == null)
        {
            EditorUtility.DisplayDialog("Fond titre", "Fichier introuvable : " + TitleArtwork, "OK");
            return;
        }
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.mipmapEnabled = false;
        importer.isReadable = false;
        importer.sRGBTexture = true;
        importer.alphaIsTransparency = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 2048;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.filterMode = FilterMode.Bilinear;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.SaveAndReimport();
        Debug.Log("[Build] Title artwork import set: Sprite, no mipmap, compressed HQ, max 2048 (" + TitleArtwork + ").");
    }

    [MenuItem("Tools/Claudius/Build/Régler l'import du logo (menu et chargement)")]
    public static void ConfigureLogo()
    {
        var importer = AssetImporter.GetAtPath(Logo) as TextureImporter;
        if (importer == null)
        {
            EditorUtility.DisplayDialog("Logo", "Fichier introuvable : " + Logo, "OK");
            return;
        }
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.isReadable = false;
        importer.sRGBTexture = true;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 2048;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.filterMode = FilterMode.Bilinear;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.SaveAndReimport();
        Debug.Log("[Build] Logo import set: Sprite, alpha is transparency, no mipmap, compressed HQ, max 2048 (" + Logo + ").");
    }
}
