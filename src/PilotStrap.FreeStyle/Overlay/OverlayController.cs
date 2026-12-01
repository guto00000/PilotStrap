using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.FreeStyle.ReShade;

namespace PilotStrap.FreeStyle.Overlay;

/// <summary>
/// Liga/desliga o overlay do ReShade a partir da interface. O overlay é o próprio PilotStrap-FreeStyle.exe rodando
/// com --reshade-overlay, num processo separado (assim o ReShade nunca entra no processo da interface).
/// </summary>
public sealed class OverlayController
{
    public const string OverlayFlag = "--reshade-overlay";

    private readonly ReShadeManager _reshade;

    public OverlayController(ReShadeManager reshade) => _reshade = reshade;

    public bool IsRunning => OverlayHost.IsRunning();

    /// <summary>Inicia o overlay se o ReShade estiver ligado e pronto. Ele espera a janela do Roblox aparecer.</summary>
    public bool StartIfEnabled()
    {
        if (!_reshade.Settings.Enabled || !_reshade.IsOverlayReady || IsRunning)
        {
            return IsRunning;
        }

        _reshade.WriteOverlayIni();
        var (file, args) = SelfCommand(OverlayFlag);
        Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        return true;
    }

    public void Stop() => OverlayHost.RequestStop();

    /// <summary>Reinicia para aplicar outro preset (o ReShade lê o preset ao abrir).</summary>
    public async Task RestartAsync()
    {
        if (!IsRunning)
        {
            StartIfEnabled();
            return;
        }

        Stop();
        for (int i = 0; i < 30 && IsRunning; i++)
        {
            await Task.Delay(100);
        }

        StartIfEnabled();
    }

    /// <summary>Comando para chamar o próprio executável (single-file) ou a dll via dotnet (desenvolvimento).</summary>
    public static (string File, string Arguments) SelfCommand(string arguments)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Caminho do executável desconhecido.");
        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var dll = Assembly.GetEntryAssembly()?.Location;
            return (exe, $"\"{dll}\" {arguments}");
        }

        return (exe, arguments);
    }

    /// <summary>
    /// Ponto de entrada do processo do overlay (chamado pelo App quando recebe --reshade-overlay).
    /// Opções de teste: --no-reshade (só repassa a imagem), --target-hwnd 0x..., --max-seconds N.
    /// </summary>
    public static int RunOverlayProcess(string[] args, IsolatedEnvironment env)
    {
        var noReShade = LaunchArguments.HasFlag(args, "--no-reshade");
        using var reshade = new ReShadeManager(env);
        if (!noReShade && !reshade.IsOverlayReady)
        {
            return OverlayHost.ExitReShadeLoadFailed;
        }

        if (!noReShade)
        {
            reshade.WriteOverlayIni();
        }

        return OverlayHost.Run(new OverlayOptions
        {
            ReShadeDllPath = noReShade ? null : reshade.DllCachePath,
            ReShadeBasePath = reshade.RootDirectory,
            TargetWindow = ParseHandle(ArgumentValue(args, "--target-hwnd")),
            MaxRunTime = int.TryParse(ArgumentValue(args, "--max-seconds"), out var seconds) ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero,
            LogPath = Path.Combine(env.LogsDirectory, "overlay.log")
        });
    }

    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static nint ParseHandle(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? (nint)long.Parse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : (nint)long.Parse(text, CultureInfo.InvariantCulture);
    }
}
