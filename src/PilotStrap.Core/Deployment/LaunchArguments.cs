namespace PilotStrap.Core.Deployment;

/// <summary>Leitura dos argumentos com que o Windows/site abrem o bootstrapper.</summary>
public static class LaunchArguments
{
    /// <summary>
    /// Link do site ("roblox-player:1+launchmode:play+...") ou deep link ("roblox://experiences/start?placeId=...").
    /// Os dois esquemas são registrados por <see cref="ProtocolHandlerRegistrar"/>.
    /// </summary>
    public static string? FindRobloxUri(IEnumerable<string> args) =>
        args.FirstOrDefault(a =>
            a.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase)
            || a.StartsWith("roblox:", StringComparison.OrdinalIgnoreCase));

    public static bool HasFlag(IEnumerable<string> args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
}
