using Microsoft.Win32;

namespace PilotStrap.Core.Deployment;

public static class ProtocolHandlerRegistrar
{
    /// <summary>Argumento que marca uma abertura do Studio (link roblox-studio:, login ou arquivo .rbxl).</summary>
    public const string StudioFlag = "--studio";

    public static void RegisterRobloxPlayerProtocol(string executablePath, string displayName)
    {
        RegisterScheme("roblox-player", executablePath, displayName, $"\"{executablePath}\" \"%1\"");
        RegisterScheme("roblox", executablePath, displayName, $"\"{executablePath}\" \"%1\"");
    }

    /// <summary>
    /// Links do Studio (roblox-studio:, roblox-studio-auth: do login) e arquivos .rbxl/.rbxlx passam a abrir pelo
    /// <paramref name="executablePath"/> com <see cref="StudioFlag"/>, como o Bloxstrap/Voidstrap fazem.
    /// </summary>
    public static void RegisterRobloxStudioProtocol(string executablePath, string displayName)
    {
        var command = StudioCommand(executablePath);
        RegisterScheme("roblox-studio", executablePath, displayName, command);
        RegisterScheme("roblox-studio-auth", executablePath, displayName, command);

        using (var place = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Roblox.Place"))
        {
            place.SetValue(string.Empty, "Roblox Place");
            using var icon = place.CreateSubKey("DefaultIcon");
            icon.SetValue(string.Empty, $"\"{executablePath}\",0");
            using var open = place.CreateSubKey(@"shell\Open");
            open.SetValue(string.Empty, "Abrir no Roblox Studio");
            using var cmd = place.CreateSubKey(@"shell\Open\command");
            cmd.SetValue(string.Empty, command);
        }

        foreach (var ext in new[] { ".rbxl", ".rbxlx" })
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}");
            key.SetValue(string.Empty, "Roblox.Place");
        }
    }

    public static string StudioCommand(string executablePath) => $"\"{executablePath}\" {StudioFlag} \"%1\"";

    /// <summary>Comando que abre o esquema hoje (null = ninguém registrado para este usuário).</summary>
    public static string? CurrentCommand(string scheme)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{scheme}\shell\open\command");
        return key?.GetValue(string.Empty) as string;
    }

    private static void RegisterScheme(string scheme, string executablePath, string displayName, string command)
    {
        using var root = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{scheme}");
        root.SetValue(string.Empty, $"URL: {displayName} Protocol");
        root.SetValue("URL Protocol", string.Empty);

        using var iconKey = root.CreateSubKey("DefaultIcon");
        iconKey.SetValue(string.Empty, $"\"{executablePath}\",0");

        using var commandKey = root.CreateSubKey(@"shell\open\command");
        commandKey.SetValue(string.Empty, command);
    }
}
