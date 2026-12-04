namespace PilotStrap.Core.Deployment;

/// <summary>Qual programa do Roblox instalar: o jogo (Player) ou o Roblox Studio.</summary>
public sealed record RobloxBinary(string BinaryType, string ExecutableName, IReadOnlyDictionary<string, string> PackageMap)
{
    public static readonly RobloxBinary Player = new("WindowsPlayer", "RobloxPlayerBeta.exe", PackageDirectoryMap.Player);
    public static readonly RobloxBinary Studio = new("WindowsStudio64", "RobloxStudioBeta.exe", PackageDirectoryMap.Studio);

    /// <summary>Endpoint com CDN primeiro, depois o normal.</summary>
    public IReadOnlyList<string> VersionEndpoints { get; } = new[]
    {
        $"https://clientsettingscdn.roblox.com/v2/client-version/{BinaryType}",
        $"https://clientsettings.roblox.com/v2/client-version/{BinaryType}"
    };
}
