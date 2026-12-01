using System.IO;

namespace PilotStrap.Core.Deployment;

public static class PackageDirectoryMap
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RobloxApp.zip"] = "",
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

    public static string? ResolveRelativeDirectory(string packageFileName)
    {
        if (Map.TryGetValue(packageFileName, out var relative))
        {
            return relative;
        }

        return null;
    }
}
