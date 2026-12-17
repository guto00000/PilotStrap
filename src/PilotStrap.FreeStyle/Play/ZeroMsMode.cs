using System.ComponentModel;
using System.Diagnostics;
using PilotStrap.Core.Models;

namespace PilotStrap.FreeStyle.Play;

/// <summary>Aviso do Modo 0ms.</summary>
public sealed record ZeroMsAlert(string Title, string Text);

/// <summary>CPU acumulada de um processo num instante.</summary>
public sealed record CpuSample(int Pid, string Name, TimeSpan TotalCpu);

/// <summary>
/// Modo 0ms: aponta o que de fato aumenta o atraso e o jogador consegue resolver (servidor em outro país e programa
/// ocupando a CPU). Só lê e avisa; quem escolhe o servidor ao abrir é o <see cref="NearbyServerPicker"/>.
/// </summary>
public sealed class ZeroMsMode
{
    /// <summary>Fração da CPU inteira a partir da qual um programa conta como pesado.</summary>
    public const double HeavyCpuShare = 0.25;

    /// <summary>Leituras seguidas acima do limite antes de avisar (o monitor lê a cada 5 s): ignora picos curtos.</summary>
    public const int HeavySamplesToAlert = 3;

    // shortcut: só países com servidor do Roblox e longe dos vizinhos; na Europa o país ao lado também é perto.
    // Trocar por distância real se alguém de outro país pedir.
    private static readonly HashSet<string> CountriesWithNearbyServers = new(StringComparer.OrdinalIgnoreCase) { "BR", "US", "AU", "JP", "SG", "IN" };

    private readonly string _homeCountry;
    private readonly int _cores;
    private readonly Dictionary<int, int> _heavyStreak = new();
    private readonly HashSet<(int Pid, string Name)> _alertedPrograms = new();
    private Dictionary<int, CpuSample> _last = new();
    private TimeSpan _lastAt;
    private string? _serverAlertedJobId;

    public ZeroMsMode(string homeCountry, int cores)
    {
        _homeCountry = homeCountry;
        _cores = cores;
    }

    /// <summary>Servidor fora do país do jogador? <paramref name="location"/> no formato "Cidade, Estado, PAÍS".</summary>
    public static bool IsFar(string? location, string homeCountry)
    {
        var country = location?.Split(',')[^1].Trim();
        return country is { Length: 2 } && CountriesWithNearbyServers.Contains(homeCountry)
               && !country.Equals(homeCountry, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Uma leitura do monitor. Cada servidor e cada programa avisam uma vez; <paramref name="now"/> é um relógio
    /// que só anda para a frente. Fora de partida zera as medições.
    /// </summary>
    public IReadOnlyList<ZeroMsAlert> Check(ServerSessionInfo? session, IReadOnlyList<CpuSample> samples, TimeSpan now)
    {
        if (session is null)
        {
            _last.Clear();
            _heavyStreak.Clear();
            _alertedPrograms.Clear();
            _serverAlertedJobId = null;
            return [];
        }

        var alerts = new List<ZeroMsAlert>();
        if (session.JobId != _serverAlertedJobId && IsFar(session.ServerLocation, _homeCountry))
        {
            _serverAlertedJobId = session.JobId;
            alerts.Add(new ZeroMsAlert("Servidor longe", $"Você caiu em {session.ServerLocation}. Clique para tentar outro servidor."));
        }

        var elapsed = (now - _lastAt).TotalSeconds;
        foreach (var sample in samples)
        {
            // Mesmo PID com outro nome = o Windows reaproveitou o número; não dá para comparar.
            var share = elapsed > 0 && _last.TryGetValue(sample.Pid, out var before) && before.Name == sample.Name
                ? (sample.TotalCpu - before.TotalCpu).TotalSeconds / elapsed / _cores
                : 0;
            var streak = share >= HeavyCpuShare ? _heavyStreak.GetValueOrDefault(sample.Pid) + 1 : 0;
            _heavyStreak[sample.Pid] = streak;
            if (streak >= HeavySamplesToAlert && _alertedPrograms.Add((sample.Pid, sample.Name)))
            {
                alerts.Add(new ZeroMsAlert("Programa pesando no jogo", $"{sample.Name} está usando {share:P0} da CPU e pode causar travadas e atraso. Feche se não precisar dele."));
            }
        }

        _last = samples.ToDictionary(s => s.Pid);
        _lastAt = now;
        foreach (var gone in _heavyStreak.Keys.Where(pid => !_last.ContainsKey(pid)).ToList())
        {
            _heavyStreak.Remove(gone);
        }

        return alerts;
    }

    /// <summary>CPU dos programas abertos, menos o Roblox e o próprio PilotStrap. Processo protegido fica de fora.</summary>
    public static IReadOnlyList<CpuSample> ReadCpu()
    {
        using var self = Process.GetCurrentProcess();
        var result = new List<CpuSample>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id != 0 && process.ProcessName != self.ProcessName
                        && !process.ProcessName.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(new CpuSample(process.Id, process.ProcessName, process.TotalProcessorTime));
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // protegido pelo Windows ou fechou agora
                }
            }
        }

        return result;
    }
}
