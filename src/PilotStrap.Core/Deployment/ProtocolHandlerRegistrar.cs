using Microsoft.Win32;

namespace PilotStrap.Core.Deployment;

public static class ProtocolHandlerRegistrar
{
    public static void RegisterRobloxPlayerProtocol(string executablePath, string displayName)
    {
        RegisterScheme("roblox-player", executablePath, displayName);
        RegisterScheme("roblox", executablePath, displayName);
    }

    private static void RegisterScheme(string scheme, string executablePath, string displayName)
    {
        using var root = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{scheme}");
        root.SetValue(string.Empty, $"URL: {displayName} Protocol");
        root.SetValue("URL Protocol", string.Empty);

        using var iconKey = root.CreateSubKey("DefaultIcon");
        iconKey.SetValue(string.Empty, $"\"{executablePath}\",0");

        using var commandKey = root.CreateSubKey(@"shell\open\command");
        commandKey.SetValue(string.Empty, $"\"{executablePath}\" \"%1\"");
    }
}
