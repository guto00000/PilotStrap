using System.Diagnostics;
using System.IO;
using System.Text.Json;
using PilotStrap.Core.Configuration;

namespace PilotStrap.FreeStyle.Play;

/// <summary>Programa que o FreeStyle abre junto com o Roblox (ex.: Discord, OBS, um macro de música).</summary>
public sealed class IntegrationApp
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;

    /// <summary>Fecha quando o Roblox fecha (só se foi o PilotStrap que abriu).</summary>
    public bool CloseWithRoblox { get; set; } = true;

    /// <summary>Abre só ao entrar neste jogo (0 = em qualquer um).</summary>
    public long PlaceId { get; set; }
    public string? GameName { get; set; }
}

/// <summary>Lista de integrações em Config\integrations.json (inspirado nas "Integrations" do Bloxstrap/Fishstrap).</summary>
public static class IntegrationStore
{
    public const int MaxApps = 10;
    public const int MaxArguments = 512;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string FilePath(IsolatedEnvironment env) => System.IO.Path.Combine(env.ConfigDirectory, "integrations.json");

    public static List<IntegrationApp> Load(IsolatedEnvironment env)
    {
        try
        {
            var path = FilePath(env);
            if (!File.Exists(path))
            {
                return new List<IntegrationApp>();
            }

            var list = JsonSerializer.Deserialize<List<IntegrationApp>>(File.ReadAllText(path)) ?? new List<IntegrationApp>();
            return list.Where(a => Validate(a.Path, requireExists: false) is null).Take(MaxApps).ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new List<IntegrationApp>();
        }
    }

    public static void Save(IsolatedEnvironment env, IReadOnlyList<IntegrationApp> apps)
    {
        Directory.CreateDirectory(env.ConfigDirectory);
        File.WriteAllText(FilePath(env), JsonSerializer.Serialize(apps.Take(MaxApps), JsonOptions));
    }

    /// <summary>Null se o caminho serve; senão o motivo em português.</summary>
    public static string? Validate(string? path, bool requireExists = true)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path))
        {
            return "Escolha um programa pelo botão (caminho completo).";
        }

        if (!string.Equals(System.IO.Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return "Só dá para abrir programas .exe.";
        }

        var name = System.IO.Path.GetFileName(path);
        if (name.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase) || name.StartsWith("PilotStrap", StringComparison.OrdinalIgnoreCase))
        {
            return "O Roblox e o PilotStrap já são abertos por aqui.";
        }

        if (requireExists && !File.Exists(path))
        {
            return "Esse arquivo não existe mais.";
        }

        return null;
    }

    /// <summary>Nome amigável: a descrição do .exe, senão o nome do arquivo.</summary>
    public static string FriendlyName(string path)
    {
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrWhiteSpace(description) && description.Length <= 60)
            {
                return description;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        return System.IO.Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>Adiciona (sem repetir o mesmo .exe). Devolve null se deu certo, senão o motivo.</summary>
    public static string? TryAdd(List<IntegrationApp> apps, string path, string? name = null)
    {
        if (Validate(path) is { } error)
        {
            return error;
        }

        if (apps.Any(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            return "Esse programa já está na lista.";
        }

        if (apps.Count >= MaxApps)
        {
            return $"No máximo {MaxApps} programas.";
        }

        apps.Add(new IntegrationApp { Path = path, Name = string.IsNullOrWhiteSpace(name) ? FriendlyName(path) : name.Trim() });
        return null;
    }
}

/// <summary>
/// Abre as integrações antes do Roblox e fecha, quando o Roblox fecha, só as que ele mesmo abriu e que estão
/// marcadas para fechar junto. Programa que já estava aberto não é aberto de novo nem fechado.
/// </summary>
public sealed class IntegrationRunner
{
    private readonly IsolatedEnvironment _env;
    private readonly List<Process> _toClose = new();
    private readonly object _lock = new();
    private bool _robloxSeen;

    public IntegrationRunner(IsolatedEnvironment env) => _env = env;

    /// <summary>Há programa para fechar junto com o Roblox (o app precisa seguir aberto para isso).</summary>
    public bool HasPendingClose
    {
        get
        {
            lock (_lock)
            {
                return _toClose.Count > 0;
            }
        }
    }

    /// <summary>Quais abrir: as válidas que não estão rodando agora (<paramref name="isRunning"/> recebe o caminho).</summary>
    /// <param name="placeId">Jogo que vai abrir; null = só o app do Roblox.</param>
    public static IReadOnlyList<IntegrationApp> PlanStart(IEnumerable<IntegrationApp> apps, Func<string, bool> isRunning, long? placeId = null) =>
        apps.Where(a => (a.PlaceId == 0 || a.PlaceId == placeId) && IntegrationStore.Validate(a.Path) is null && !isRunning(a.Path)).ToList();

    /// <summary>True se o mesmo .exe já está aberto (pelo nome do processo e, quando dá para ler, pelo caminho).</summary>
    public static bool IsRunning(string path)
    {
        foreach (var p in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(path)))
        {
            using (p)
            {
                try
                {
                    if (string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    return true; // não deu para ler (outro usuário/elevado): melhor não abrir uma segunda cópia
                }
            }
        }

        return false;
    }

    /// <summary>Chamado antes do launch. Nunca lança: programa que não abre só fica de fora.</summary>
    public int StartAll(long? placeId)
    {
        int started = 0;
        foreach (var app in PlanStart(IntegrationStore.Load(_env), IsRunning, placeId))
        {
            try
            {
                var process = Process.Start(new ProcessStartInfo
                {
                    FileName = app.Path,
                    Arguments = app.Arguments.Length <= IntegrationStore.MaxArguments ? app.Arguments : string.Empty,
                    WorkingDirectory = System.IO.Path.GetDirectoryName(app.Path) ?? string.Empty,
                    UseShellExecute = true
                });
                started++;
                if (process is not null && app.CloseWithRoblox)
                {
                    lock (_lock)
                    {
                        _toClose.Add(process);
                    }
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                // sem permissão, cancelado no UAC, etc.
            }
        }

        lock (_lock)
        {
            _robloxSeen = false;
        }

        return started;
    }

    /// <summary>Estado do Roblox (vem do monitor). Fecha as integrações quando o Roblox fecha depois de ter aberto.</summary>
    public void OnRobloxState(bool running)
    {
        List<Process> close;
        lock (_lock)
        {
            if (running)
            {
                _robloxSeen = true;
                return;
            }

            if (!_robloxSeen || _toClose.Count == 0)
            {
                return;
            }

            close = new List<Process>(_toClose);
            _toClose.Clear();
            _robloxSeen = false;
        }

        _ = Task.Run(async () =>
        {
            foreach (var p in close)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.CloseMainWindow(); // sem janela (só na bandeja) não faz nada: cai no Kill depois da espera
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(5));
            foreach (var p in close)
            {
                using (p)
                {
                    try
                    {
                        if (!p.HasExited)
                        {
                            p.Kill();
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                    }
                }
            }
        });
    }
}
