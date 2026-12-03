using System.IO;
using System.Text.Json;

namespace PilotStrap.Core.UI;

/// <summary>Valores baratos (sem rede) para o checklist pré-voo da janela inicial.</summary>
public static class LauncherChecklist
{
    /// <summary>"version-1a2b3c4d5e6f7a8b" → "1a2b3c4d"; sem versão → aviso de que baixa no primeiro Jogar.</summary>
    public static string ShortClientVersion(string? versionHash)
    {
        if (string.IsNullOrWhiteSpace(versionHash))
        {
            return "baixa ao jogar";
        }

        var hash = versionHash.StartsWith("version-", StringComparison.OrdinalIgnoreCase) ? versionHash["version-".Length..] : versionHash;
        return hash.Length > 8 ? hash[..8] : hash;
    }

    /// <summary>Quantas FastFlags o ClientAppSettings.json tem (0 se não existir ou estiver inválido).</summary>
    public static int CountFlags(string clientAppSettingsPath)
    {
        try
        {
            using var stream = File.OpenRead(clientAppSettingsPath);
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.EnumerateObject().Count() : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return 0;
        }
    }

    public static string AfterLaunch(bool staysOpen, string reason) => staysOpen ? $"fica aberto ({reason})" : "fecha sozinho";
}
