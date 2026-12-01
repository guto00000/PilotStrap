using System.Diagnostics;
using System.IO;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Deployment;

public static class RobloxBootstrapperRunner
{
    public static async Task<string> EnsurePreparedAsync(
        IsolatedEnvironment env,
        IEditionPolicy policy,
        LauncherConfig config,
        IProgress<(string Status, double Progress)>? progress = null,
        CancellationToken ct = default)
    {
        policy.SanitizeAndPersist(env, config);

        using var client = new RobloxDeploymentClient();
        string versionHash;
        try
        {
            progress?.Report(("Verificando versão mais recente do Roblox...", 0.02));
            versionHash = await client.GetLatestVersionHashAsync(ct);
        }
        catch when (!string.IsNullOrWhiteSpace(config.InstalledVersionHash)
                    && RobloxDeploymentClient.IsVersionComplete(env, config.InstalledVersionHash))
        {
            versionHash = config.InstalledVersionHash;
        }

        config.InstalledVersionHash = versionHash;
        ClientAppSettingsManager.SaveConfig(env, config);

        var exePath = await client.EnsureVersionInstalledAsync(env, versionHash, progress, ct);

        // Re-sanitiza imediatamente após instalação da versão para garantir que
        // Versions\<hash>\ClientSettings\ClientAppSettings.json receba as travas.
        policy.SanitizeAndPersist(env, config);

        AssetModificationManager.ApplyModifications(env, env.GetVersionDirectory(versionHash), config);

        if (config.SyncGlobalBasicSettingsFps)
        {
            var cappedFps = policy.IsStrictLeagueMode ? Math.Min(config.TargetFps, policy.MaxAllowedFps) : config.TargetFps;
            GlobalBasicSettingsModifier.TrySetFramerateCap(cappedFps);
        }

        if (!File.Exists(exePath))
        {
            throw new FileNotFoundException("Executável RobloxPlayerBeta.exe não encontrado após extração.", exePath);
        }

        return exePath;
    }

    public static async Task<Process?> LaunchAsync(
        IsolatedEnvironment env,
        IEditionPolicy policy,
        LauncherConfig config,
        string? launchUri = null,
        IProgress<(string Status, double Progress)>? progress = null,
        CancellationToken ct = default,
        Func<string, CancellationToken, Task>? preLaunchHook = null)
    {
        // Fluxo obrigatório: nenhuma execução sem a versão completa baixada, verificada (MD5),
        // extraída e sanitizada pela política da edição.
        var exePath = await EnsurePreparedAsync(env, policy, config, progress, ct);

        var versionHash = config.InstalledVersionHash!;
        if (!RobloxDeploymentClient.IsVersionComplete(env, versionHash))
        {
            throw new InvalidOperationException("A versão do Roblox não está completa; o launch foi bloqueado.");
        }

        // Gancho opcional por edição, executado depois do preparo e antes do processo iniciar
        // (ex.: o FreeStyle aplica/remove o ReShade na pasta da versão). A Leagues não usa.
        if (preLaunchHook is not null)
        {
            await preLaunchHook(env.GetVersionDirectory(versionHash), ct);
        }
        var versionJsonPath = env.GetVersionClientAppSettingsPath(versionHash);
        FileStream? readLockStream = null;
        if (File.Exists(versionJsonPath))
        {
            readLockStream = new FileStream(versionJsonPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? env.RootDirectory,
            UseShellExecute = false,
            Arguments = string.IsNullOrWhiteSpace(launchUri) ? "--app" : launchUri
        };

        var process = Process.Start(startInfo);

        if (readLockStream is not null)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(8), CancellationToken.None);
                await readLockStream.DisposeAsync();
            }, CancellationToken.None);
        }

        return process;
    }
}
