using System.Diagnostics;
using System.IO;
using System.Text.Json;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;

namespace PilotStrap.FreeStyle.Studio;

/// <summary>Escolhas do Studio (Studio\Config\studio.json, separado do jogo).</summary>
public sealed class StudioSettings
{
    /// <summary>FastFlags do Studio. A allowlist do Roblox não vale no Studio, então qualquer nome bem formado entra.</summary>
    public Dictionary<string, string> Flags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? InstalledVersionHash { get; set; }
}

/// <summary>
/// Roblox Studio pelo FreeStyle, como o Bloxstrap/Voidstrap fazem: baixa o WindowsStudio64 oficial (MD5 conferido) numa
/// pasta própria (%LOCALAPPDATA%\PilotStrapFreeStyle\Studio, com Versions/Downloads separados do jogo, para a limpeza
/// de um não apagar o outro), grava as flags do Studio e abre com o link/arquivo recebido.
/// </summary>
public static class StudioSupport
{
    public const string ProcessName = "RobloxStudioBeta";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static IsolatedEnvironment CreateEnvironment(IsolatedEnvironment main) =>
        new(Path.Combine(main.EditionFolderName, "Studio"), Path.GetDirectoryName(main.RootDirectory));

    public static string SettingsPath(IsolatedEnvironment studioEnv) => Path.Combine(studioEnv.ConfigDirectory, "studio.json");

    public static StudioSettings Load(IsolatedEnvironment studioEnv)
    {
        try
        {
            var path = SettingsPath(studioEnv);
            var loaded = File.Exists(path) ? JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(path)) : null;
            if (loaded is null)
            {
                return new();
            }

            loaded.Flags = new Dictionary<string, string>(loaded.Flags ?? new(), StringComparer.OrdinalIgnoreCase);
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    /// <summary>Salva e já grava as flags no Studio instalado (vale na próxima vez que ele abrir).</summary>
    public static void Save(IsolatedEnvironment studioEnv, StudioSettings settings)
    {
        studioEnv.EnsureDirectories();
        File.WriteAllText(SettingsPath(studioEnv), JsonSerializer.Serialize(settings, JsonOptions));
        ClientAppSettingsManager.WriteFlagsToAllTargets(studioEnv, settings.Flags);
    }

    /// <summary>
    /// Argumentos para o RobloxStudioBeta.exe, como o Bloxstrap: link roblox-studio:/roblox-studio-auth: vai inteiro;
    /// arquivo .rbxl/.rbxlx existente abre com -task EditFile; o resto (nada ou algo estranho) abre o Studio vazio.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(string? arg)
    {
        var value = arg?.Trim() ?? string.Empty;
        if (value.Length == 0 || value.Any(char.IsControl))
        {
            return Array.Empty<string>();
        }

        if (value.StartsWith("roblox-studio:", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("roblox-studio-auth:", StringComparison.OrdinalIgnoreCase))
        {
            return new[] { value };
        }

        var ext = Path.GetExtension(value);
        if ((ext.Equals(".rbxl", StringComparison.OrdinalIgnoreCase) || ext.Equals(".rbxlx", StringComparison.OrdinalIgnoreCase))
            && Path.IsPathFullyQualified(value) && File.Exists(value))
        {
            return new[] { "-task", "EditFile", "-localPlaceFile", value };
        }

        return Array.Empty<string>();
    }

    public static bool IsStudioRunning() => Process.GetProcessesByName(ProcessName).Length > 0;

    /// <summary>
    /// Com o Studio aberto e uma versão já instalada, usa a instalada: atualizar agora apagaria arquivos da versão em
    /// uso. Devolve null quando dá para consultar a versão nova na Roblox.
    /// </summary>
    public static string? PickInstalledVersion(StudioSettings settings, bool installedComplete, bool studioRunning) =>
        studioRunning && installedComplete ? settings.InstalledVersionHash : null;

    public static async Task<Process?> LaunchAsync(
        IsolatedEnvironment studioEnv,
        string? arg,
        IProgress<(string Status, double Progress)>? progress = null,
        CancellationToken ct = default)
    {
        var settings = Load(studioEnv);
        var installed = settings.InstalledVersionHash;
        var installedComplete = installed is not null && RobloxDeploymentClient.IsVersionComplete(studioEnv, installed, RobloxBinary.Studio);

        using var client = new RobloxDeploymentClient(RobloxBinary.Studio);
        var hash = PickInstalledVersion(settings, installedComplete, IsStudioRunning());
        if (hash is null)
        {
            try
            {
                progress?.Report(("Verificando a versão do Roblox Studio...", 0.02));
                hash = await client.GetLatestVersionHashAsync(ct);
            }
            catch when (installedComplete)
            {
                hash = installed!; // sem rede: abre a versão que já está instalada
            }
        }

        var exePath = await client.EnsureVersionInstalledAsync(studioEnv, hash, progress, ct);
        settings.InstalledVersionHash = hash;
        try
        {
            Save(studioEnv, settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Antivírus travando a pasta não deve impedir de abrir o Studio; só as flags ficam sem valer desta vez.
            progress?.Report(($"Abrindo sem aplicar as flags (não deu para gravar: {ex.Message})", 1.0));
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? studioEnv.RootDirectory,
            UseShellExecute = false
        };
        foreach (var a in BuildArguments(arg))
        {
            startInfo.ArgumentList.Add(a);
        }

        progress?.Report(("Abrindo o Roblox Studio...", 1.0));
        return Process.Start(startInfo);
    }
}
