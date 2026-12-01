using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PilotStrap.FreeStyle.Graphics;

/// <summary>Um modo de vídeo do monitor principal.</summary>
public sealed record DisplayModeInfo(int Width, int Height, int RefreshHz)
{
    /// <summary>Fator de pixels em relação a outra resolução (ex.: 2,25x).</summary>
    public double FactorOver(DisplayModeInfo native) => (double)Width * Height / ((double)native.Width * native.Height);

    public string Describe(DisplayModeInfo native) =>
        string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"{Width} × {Height} ({FactorOver(native):0.##}x)");

    public override string ToString() => $"{Width} × {Height} @ {RefreshHz} Hz";
}

/// <summary>Chamadas Win32 de vídeo usadas pelo FreeStyle (só leitura, exceto a troca temporária de resolução).</summary>
internal static class NativeDisplay
{
    public const int EnumCurrentSettings = -1;
    private const int DmPelsWidth = 0x80000;
    private const int DmPelsHeight = 0x100000;
    private const int DmDisplayFrequency = 0x400000;
    private const int DispChangeSuccessful = 0;
    private const int DisplayDevicePrimaryDevice = 0x4;

    public static bool TryGetMode(int index, out DisplayModeInfo mode)
    {
        var dm = NewDevMode();
        if (EnumDisplaySettings(null, index, ref dm) && dm.dmPelsWidth > 0)
        {
            mode = new DisplayModeInfo(dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency);
            return true;
        }

        mode = new DisplayModeInfo(0, 0, 0);
        return false;
    }

    /// <summary>Troca a resolução SÓ desta sessão (flag 0 = dinâmica, não grava no registro).</summary>
    public static bool TryApplyTemporary(DisplayModeInfo mode)
    {
        var dm = NewDevMode();
        dm.dmPelsWidth = mode.Width;
        dm.dmPelsHeight = mode.Height;
        dm.dmDisplayFrequency = mode.RefreshHz;
        dm.dmFields = DmPelsWidth | DmPelsHeight | DmDisplayFrequency;
        return ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, 0, IntPtr.Zero) == DispChangeSuccessful;
    }

    /// <summary>Volta para a resolução salva no Windows (a do usuário).</summary>
    public static void RestoreRegistryMode() => ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);

    public static string? GetPrimaryAdapterName()
    {
        for (uint i = 0; i < 16; i++)
        {
            var dd = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, i, ref dd, 0))
            {
                break;
            }

            if ((dd.StateFlags & DisplayDevicePrimaryDevice) != 0)
            {
                return dd.DeviceString;
            }
        }

        return null;
    }

    private static DevMode NewDevMode() => new() { dmSize = (short)Marshal.SizeOf<DevMode>() };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DevMode devMode, IntPtr hwnd, int flags, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, IntPtr devMode, IntPtr hwnd, int flags, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint devNum, ref DisplayDevice displayDevice, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }
}

/// <summary>Modos de vídeo e resoluções DSR/DLDSR que o driver oferece.</summary>
public static class DisplayModes
{
    public static DisplayModeInfo? GetCurrent() =>
        NativeDisplay.TryGetMode(NativeDisplay.EnumCurrentSettings, out var mode) ? mode : null;

    public static IReadOnlyList<DisplayModeInfo> GetAll()
    {
        var list = new List<DisplayModeInfo>();
        for (int i = 0; i < 4096 && NativeDisplay.TryGetMode(i, out var mode); i++)
        {
            list.Add(mode);
        }

        return list;
    }

    /// <summary>
    /// Resoluções maiores que a nativa, na mesma proporção e na mesma taxa de atualização: é assim que as
    /// resoluções DSR/DLDSR ligadas no Painel de Controle da NVIDIA aparecem para o Windows (ex.: em 1920×1080,
    /// DLDSR 1,78x = 2560×1440 e 2,25x = 2880×1620).
    /// </summary>
    public static IReadOnlyList<DisplayModeInfo> FindSuperResolutionModes(IEnumerable<DisplayModeInfo> all, DisplayModeInfo native)
    {
        var aspect = (double)native.Width / native.Height;
        return all
            .Where(m => m.Width > native.Width && m.Height > native.Height)
            .Where(m => Math.Abs((double)m.Width / m.Height - aspect) < 0.01)
            .Where(m => m.RefreshHz == native.RefreshHz)
            .Distinct()
            .OrderBy(m => m.Width * m.Height)
            .ToList();
    }

    /// <summary>O fator DLDSR mais nítido que ainda é razoável (2,25x se existir, senão o maior disponível).</summary>
    public static DisplayModeInfo? PickDefault(IReadOnlyList<DisplayModeInfo> superModes, DisplayModeInfo native) =>
        superModes.FirstOrDefault(m => Math.Abs(m.FactorOver(native) - 2.25) < 0.05)
        ?? superModes.LastOrDefault(m => m.FactorOver(native) <= 4.01);
}

/// <summary>Placa de vídeo e atalhos para as ferramentas da NVIDIA.</summary>
public static class NvidiaTools
{
    public static string? GetPrimaryGpuName()
    {
        try
        {
            return NativeDisplay.GetPrimaryAdapterName();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public static bool IsNvidia(string? gpuName) => gpuName?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsRtx(string? gpuName) => IsNvidia(gpuName) && gpuName!.Contains("RTX", StringComparison.OrdinalIgnoreCase);

    public static string? FindNvidiaApp()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "NVIDIA Corporation", "NVIDIA App", "CEF", "NVIDIA App.exe");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Abre o NVIDIA App (se instalado) ou a página oficial de download.</summary>
    public static void OpenNvidiaApp()
    {
        var app = FindNvidiaApp();
        Process.Start(new ProcessStartInfo
        {
            FileName = app ?? "https://www.nvidia.com/pt-br/software/nvidia-app/",
            UseShellExecute = true
        });
    }

    /// <summary>Abre o Painel de Controle da NVIDIA (versão da Microsoft Store dos drivers atuais).</summary>
    public static void OpenNvidiaControlPanel()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = @"shell:AppsFolder\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel",
            UseShellExecute = true
        });
    }
}

/// <summary>
/// Troca temporária de resolução para DLDSR enquanto o Roblox (Cinema ++) estiver aberto. A troca não é gravada no
/// Windows; um marcador em disco garante que a resolução volta mesmo se o PilotStrap fechar no meio.
/// </summary>
public sealed class DldsrSession
{
    private readonly string _markerPath;
    private readonly Func<DisplayModeInfo, bool> _apply;
    private readonly Action _restore;
    private readonly object _sync = new();
    private bool _sawRoblox;
    private DateTimeOffset _startedUtc;

    public DldsrSession(string markerPath, Func<DisplayModeInfo, bool>? apply = null, Action? restore = null)
    {
        _markerPath = markerPath;
        _apply = apply ?? NativeDisplay.TryApplyTemporary;
        _restore = restore ?? NativeDisplay.RestoreRegistryMode;
    }

    public bool IsActive => File.Exists(_markerPath);

    /// <summary>Tempo máximo esperando o Roblox abrir antes de desistir e voltar a resolução.</summary>
    public TimeSpan StartupGrace { get; init; } = TimeSpan.FromMinutes(3);

    public bool Begin(DisplayModeInfo mode)
    {
        lock (_sync)
        {
            if (!_apply(mode))
            {
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_markerPath)!);
            File.WriteAllText(_markerPath, JsonSerializer.Serialize(new { mode.Width, mode.Height, mode.RefreshHz, StartedUtc = DateTimeOffset.UtcNow }));
            _sawRoblox = false;
            _startedUtc = DateTimeOffset.UtcNow;
            return true;
        }
    }

    /// <summary>Chamado a cada checagem do monitor: volta a resolução quando o Roblox fecha.</summary>
    public void OnRobloxState(bool robloxRunning, DateTimeOffset? nowUtc = null)
    {
        lock (_sync)
        {
            if (!IsActive)
            {
                return;
            }

            if (robloxRunning)
            {
                _sawRoblox = true;
                return;
            }

            var now = nowUtc ?? DateTimeOffset.UtcNow;
            if (_sawRoblox || now - _startedUtc > StartupGrace)
            {
                EndLocked();
            }
        }
    }

    /// <summary>Na abertura do app: se sobrou um marcador (queda) e o Roblox não está aberto, restaura.</summary>
    public bool RecoverIfNeeded(bool robloxRunning)
    {
        lock (_sync)
        {
            if (!IsActive || robloxRunning)
            {
                return false;
            }

            EndLocked();
            return true;
        }
    }

    public void End()
    {
        lock (_sync)
        {
            if (IsActive)
            {
                EndLocked();
            }
        }
    }

    private void EndLocked()
    {
        _restore();
        File.Delete(_markerPath);
        _sawRoblox = false;
    }
}
