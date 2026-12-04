using System.IO;

namespace PilotStrap.Core.Deployment;

public static class PackageDirectoryMap
{
    /// <summary>Pacotes iguais no Player e no Studio.</summary>
    private static readonly Dictionary<string, string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WebView2.zip"] = "",
        ["WebView2RuntimeInstaller.zip"] = "WebView2RuntimeInstaller",
        ["shaders.zip"] = "shaders",
        ["ssl.zip"] = "ssl",
        ["content-avatar.zip"] = Path.Combine("content", "avatar"),
        ["content-configs.zip"] = Path.Combine("content", "configs"),
        ["content-fonts.zip"] = Path.Combine("content", "fonts"),
        ["content-sky.zip"] = Path.Combine("content", "sky"),
        ["content-sounds.zip"] = Path.Combine("content", "sounds"),
        ["content-textures2.zip"] = Path.Combine("content", "textures"),
        ["content-models.zip"] = Path.Combine("content", "models"),
        ["content-textures3.zip"] = Path.Combine("PlatformContent", "pc", "textures"),
        ["content-terrain.zip"] = Path.Combine("PlatformContent", "pc", "terrain"),
        ["content-platform-fonts.zip"] = Path.Combine("PlatformContent", "pc", "fonts"),
        ["content-platform-dictionaries.zip"] = Path.Combine("PlatformContent", "pc", "shared_compression_dictionaries"),
        ["extracontent-places.zip"] = Path.Combine("ExtraContent", "places"),
        ["extracontent-luapackages.zip"] = Path.Combine("ExtraContent", "LuaPackages"),
        ["extracontent-translations.zip"] = Path.Combine("ExtraContent", "translations"),
        ["extracontent-models.zip"] = Path.Combine("ExtraContent", "models"),
        ["extracontent-textures.zip"] = Path.Combine("ExtraContent", "textures")
    };

    public static readonly IReadOnlyDictionary<string, string> Player = With(new() { ["RobloxApp.zip"] = "" });

    /// <summary>
    /// Studio (WindowsStudio64). Conferido em 2026-12-04 contra o manifesto version-7f4fdf0456f844a4 e uma instalação
    /// do Studio que funciona (Voidstrap); as pastas próprias do Studio vêm do Bloxstrap/Corestrap (MIT).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Studio = With(new()
    {
        ["RobloxStudio.zip"] = "",
        ["Libraries.zip"] = "",
        ["LibrariesQt5.zip"] = "",
        ["redist.zip"] = "",
        ["content-studio_svg_textures.zip"] = Path.Combine("content", "studio_svg_textures"),
        ["content-qt_translations.zip"] = Path.Combine("content", "qt_translations"),
        ["content-api-docs.zip"] = Path.Combine("content", "api_docs"),
        ["extracontent-scripts.zip"] = Path.Combine("ExtraContent", "scripts"),
        ["studiocontent-models.zip"] = Path.Combine("StudioContent", "models"),
        ["studiocontent-textures.zip"] = Path.Combine("StudioContent", "textures"),
        ["BuiltInPlugins.zip"] = "BuiltInPlugins",
        ["BuiltInStandalonePlugins.zip"] = "BuiltInStandalonePlugins",
        ["ApplicationConfig.zip"] = "ApplicationConfig",
        ["Plugins.zip"] = "Plugins",
        ["Qml.zip"] = "Qml",
        ["StudioFonts.zip"] = "StudioFonts",
        ["RibbonConfig.zip"] = "RibbonConfig"
    });

    private static Dictionary<string, string> With(Dictionary<string, string> extra)
    {
        var map = new Dictionary<string, string>(Common, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in extra)
        {
            map[kv.Key] = kv.Value;
        }

        return map;
    }

    /// <summary>Pasta relativa do pacote do Player (null = pacote que o PilotStrap não instala).</summary>
    public static string? ResolveRelativeDirectory(string packageFileName) => ResolveRelativeDirectory(packageFileName, Player);

    public static string? ResolveRelativeDirectory(string packageFileName, IReadOnlyDictionary<string, string> map) =>
        map.TryGetValue(packageFileName, out var relative) ? relative : null;
}
