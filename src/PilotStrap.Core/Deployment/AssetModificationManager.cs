using System.IO;
using System.Text.RegularExpressions;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Deployment;

/// <summary>
/// Mods de conteúdo aplicados na pasta da versão antes de cada launch: fonte e cursor próprios.
/// Todo arquivo do Roblox trocado ganha um backup "*.pilotstrap-orig" ao lado; desligar o mod devolve o original.
/// </summary>
public static partial class AssetModificationManager
{
    public const string BackupSuffix = ".pilotstrap-orig";
    private const string FontBaseName = "PilotStrapFont";
    private static readonly string[] CursorFiles = { "ArrowCursor.png", "ArrowFarCursor.png" };

    [GeneratedRegex(@"rbxasset://fonts/[^""]+")]
    private static partial Regex FontAssetRegex();

    public static void ApplyModifications(IsolatedEnvironment env, string versionDir, LauncherConfig config)
    {
        ApplyFont(versionDir, ModFile(env, config.CustomFontFileName));
        ApplyCursor(versionDir, ModFile(env, config.CustomCursorFileName));
    }

    private static string? ModFile(IsolatedEnvironment env, string? fileName) =>
        string.IsNullOrWhiteSpace(fileName) ? null : Path.Combine(env.ModificationsDirectory, Path.GetFileName(fileName)) is var p && File.Exists(p) ? p : null;

    /// <summary>
    /// Aponta todas as famílias de fonte do Roblox (content/fonts/families/*.json) para a fonte escolhida.
    /// Emoji fica como está (sem ele os emojis viram quadrados). <paramref name="fontFile"/> null = restaura.
    /// </summary>
    public static void ApplyFont(string versionDir, string? fontFile)
    {
        var fontsDir = Path.Combine(versionDir, "content", "fonts");
        var familiesDir = Path.Combine(fontsDir, "families");
        if (!Directory.Exists(familiesDir))
        {
            return;
        }

        foreach (var old in Directory.EnumerateFiles(fontsDir, FontBaseName + ".*"))
        {
            File.Delete(old);
        }

        foreach (var json in Directory.EnumerateFiles(familiesDir, "*.json"))
        {
            if (Path.GetFileName(json).Contains("Emoji", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var backup = json + BackupSuffix;
            if (fontFile is null)
            {
                if (File.Exists(backup))
                {
                    File.Move(backup, json, overwrite: true);
                }

                continue;
            }

            if (!File.Exists(backup))
            {
                File.Copy(json, backup);
            }

            var target = $"rbxasset://fonts/{FontBaseName}{Path.GetExtension(fontFile).ToLowerInvariant()}";
            File.WriteAllText(json, FontAssetRegex().Replace(File.ReadAllText(backup), target));
        }

        if (fontFile is not null)
        {
            File.Copy(fontFile, Path.Combine(fontsDir, FontBaseName + Path.GetExtension(fontFile).ToLowerInvariant()), overwrite: true);
        }
    }

    /// <summary>Troca o cursor do mouse (normal e de longe) pelo .png escolhido. <paramref name="cursorFile"/> null = restaura.</summary>
    public static void ApplyCursor(string versionDir, string? cursorFile)
    {
        var cursorDir = Path.Combine(versionDir, "content", "textures", "Cursors", "KeyboardMouse");
        if (!Directory.Exists(cursorDir))
        {
            return;
        }

        foreach (var name in CursorFiles)
        {
            var original = Path.Combine(cursorDir, name);
            var backup = original + BackupSuffix;
            if (cursorFile is null)
            {
                if (File.Exists(backup))
                {
                    File.Move(backup, original, overwrite: true);
                }

                continue;
            }

            if (File.Exists(original) && !File.Exists(backup))
            {
                File.Copy(original, backup);
            }

            File.Copy(cursorFile, original, overwrite: true);
        }
    }
}
