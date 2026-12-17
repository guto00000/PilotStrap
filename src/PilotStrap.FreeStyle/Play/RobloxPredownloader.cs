using System.Diagnostics;
using System.IO;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using Windows.Networking.Connectivity;

namespace PilotStrap.FreeStyle.Play;

/// <summary>
/// Baixa a versão nova do Roblox antes de o jogador clicar em Jogar. Só deixa os pacotes prontos na pasta Downloads: a
/// versão instalada não é tocada e quem instala continua sendo o launch. Para na hora se um jogo abrir.
/// </summary>
public sealed class RobloxPredownloader(IsolatedEnvironment env, LauncherConfig config, DateTimeOffset startedUtc,
    Func<RobloxDeploymentClient>? createClient = null, Func<bool>? deviceReady = null)
{
    public const long MinFreeBytes = 3L * 1024 * 1024 * 1024;
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Task _task = Task.CompletedTask;
    private DateTimeOffset _nextUtc = startedUtc.AddSeconds(20); // quem abre já clicando em Jogar não começa um download à toa
    private string? _readyHash;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return !_task.IsCompleted;
            }
        }
    }

    /// <summary>Chamado a cada ciclo do monitor. Confere uma vez por hora e logo depois que o Roblox fecha.</summary>
    public void Tick(bool robloxRunning, bool launching, DateTimeOffset nowUtc)
    {
        lock (_sync)
        {
            if (robloxRunning)
            {
                _nextUtc = DateTimeOffset.MinValue;
            }

            if (!config.PredownloadRoblox || robloxRunning || launching)
            {
                _cts?.Cancel();
                return;
            }

            if (!_task.IsCompleted || nowUtc < _nextUtc)
            {
                return;
            }

            _nextUtc = nowUtc + Interval;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _task = Task.Run(() => RunAsync(ct), CancellationToken.None);
        }
    }

    /// <summary>Para e espera: o launch usa os mesmos arquivos.</summary>
    public Task StopAsync()
    {
        lock (_sync)
        {
            _nextUtc = DateTimeOffset.UtcNow + Interval;
            _cts?.Cancel();
            return _task;
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            // Sem nada instalado, o primeiro download é o que o jogador pede ao clicar.
            if (config.InstalledVersionHash is not { Length: > 0 } installed || !RobloxDeploymentClient.IsVersionComplete(env, installed)
                || !(deviceReady ?? DeviceReady)())
            {
                return;
            }

            using var client = createClient?.Invoke() ?? new RobloxDeploymentClient();
            var latest = await client.GetLatestVersionHashAsync(ct);
            if (latest != _readyHash)
            {
                await client.PredownloadAsync(env, latest, ct);
                _readyHash = latest;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            // Sem rede, sem espaço ou cancelado: o launch baixa do jeito normal.
        }
        catch (Exception ex)
        {
            ErrorReport.Write(env, ex); // quem chama StopAsync está abrindo o jogo: nunca recebe este erro
        }
    }

    private bool DeviceReady() =>
        new DriveInfo(Path.GetPathRoot(env.RootDirectory)!).AvailableFreeSpace >= MinFreeBytes && !IsMetered() && !AnotherInstanceIsOpen();

    /// <summary>Internet com limite de dados (celular, plano limitado): não gasta ~230 MB sem o jogador pedir.</summary>
    private static bool IsMetered()
    {
        try
        {
            return NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost().NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool AnotherInstanceIsOpen()
    {
        using var self = Process.GetCurrentProcess();
        var all = Process.GetProcessesByName(self.ProcessName);
        foreach (var process in all)
        {
            process.Dispose();
        }

        return all.Length > 1;
    }
}
