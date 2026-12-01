using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using PilotStrap.Core.Configuration;

namespace PilotStrap.FreeStyle.Performance;

/// <summary>Como o FreeStyle escolhe o limite de FPS.</summary>
public enum FpsMode
{
    /// <summary>Igual à taxa de atualização do monitor (o mais liso). Padrão.</summary>
    Auto,

    /// <summary>Um valor fixo escolhido pelo jogador.</summary>
    Fixed,

    /// <summary>Sem limite (o FPS varia conforme a cena).</summary>
    Unlimited
}

/// <summary>Preferência de FPS do FreeStyle (arquivo próprio: Config\fps.json da pasta isolada).</summary>
public sealed class FreeStyleFpsSettings
{
    public FpsMode Mode { get; set; } = FpsMode.Auto;
    public int FixedFps { get; set; } = 240;
}

/// <summary>Uma opção da lista de FPS na interface.</summary>
public sealed record FpsChoice(string Label, FpsMode Mode, int Fps)
{
    public override string ToString() => Label;
}

/// <summary>
/// Decide UM único limite de FPS e aplica o mesmo valor nos dois lugares que o Roblox respeita:
/// o FastFlag <c>DFIntTaskSchedulerTargetFps</c> e o limite do menu (<c>FramerateCap</c> no
/// GlobalBasicSettings_13.xml). Com valores diferentes nos dois (ex.: flag 999 e menu 240), o motor
/// renderiza em rajadas e o contador fica pulando entre 240 e 999 — era isso que deixava o FPS instável.
/// </summary>
public static class FpsPlanner
{
    /// <summary>Valor que o menu do Roblox entende como "sem limite".</summary>
    public const int UnlimitedCap = 9999;

    public const int FallbackRefreshRate = 240;
    public const int MinFps = 30;
    public const int MaxFixedFps = 1000;

    public static readonly IReadOnlyList<int> FixedOptions = new[] { 60, 120, 144, 165, 240, 300, 360, 480, 540 };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Limite final a aplicar (flag e menu recebem o mesmo número).</summary>
    public static int ResolveTarget(FreeStyleFpsSettings settings, int monitorRefreshRate) => settings.Mode switch
    {
        FpsMode.Unlimited => UnlimitedCap,
        FpsMode.Fixed => Math.Clamp(settings.FixedFps, MinFps, MaxFixedFps),
        _ => NormalizeRefreshRate(monitorRefreshRate)
    };

    /// <summary>59 Hz / 143 Hz (taxas fracionárias como 59,94) viram 60 / 144; valores absurdos caem no padrão.</summary>
    public static int NormalizeRefreshRate(int hz)
    {
        if (hz < MinFps || hz > MaxFixedFps)
        {
            return FallbackRefreshRate;
        }

        // O Windows reporta taxas fracionárias arredondadas para baixo (59,94 -> 59; 143,9 -> 143).
        return CommonRefreshRates.Contains(hz + 1) ? hz + 1 : hz;
    }

    private static readonly HashSet<int> CommonRefreshRates = new()
    {
        30, 48, 50, 60, 75, 90, 100, 120, 144, 165, 170, 175, 180, 200, 240, 280, 300, 360, 390, 480, 500, 540
    };

    public static IReadOnlyList<FpsChoice> BuildChoices(int monitorRefreshRate)
    {
        var hz = NormalizeRefreshRate(monitorRefreshRate);
        var list = new List<FpsChoice>
        {
            new($"Automático ({hz} FPS) — recomendado", FpsMode.Auto, hz)
        };

        list.AddRange(FixedOptions.Select(f => new FpsChoice($"{f} FPS", FpsMode.Fixed, f)));
        list.Add(new FpsChoice("Sem limite (pode oscilar)", FpsMode.Unlimited, UnlimitedCap));
        return list;
    }

    /// <summary>Frase curta explicando o que vai acontecer no jogo.</summary>
    public static string Describe(FreeStyleFpsSettings settings, int monitorRefreshRate)
    {
        var hz = NormalizeRefreshRate(monitorRefreshRate);
        return settings.Mode switch
        {
            FpsMode.Unlimited => "O Roblox roda o mais rápido que der. O FPS sobe e desce conforme a cena; para jogar liso, prefira o Automático.",
            FpsMode.Fixed when settings.FixedFps > hz =>
                $"Travado em {settings.FixedFps} FPS. Seu monitor mostra {hz} Hz, então o excesso não aparece na tela, mas reduz o input lag.",
            FpsMode.Fixed => $"Travado em {settings.FixedFps} FPS, estável.",
            _ => $"Travado em {hz} FPS, a taxa do seu monitor: o jeito mais liso de jogar."
        };
    }

    public static string SettingsPath(IsolatedEnvironment env) => Path.Combine(env.ConfigDirectory, "fps.json");

    public static FreeStyleFpsSettings Load(IsolatedEnvironment env)
    {
        try
        {
            var path = SettingsPath(env);
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<FreeStyleFpsSettings>(File.ReadAllText(path)) ?? new FreeStyleFpsSettings();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
        }

        return new FreeStyleFpsSettings();
    }

    public static void Save(IsolatedEnvironment env, FreeStyleFpsSettings settings)
    {
        env.EnsureDirectories();
        File.WriteAllText(SettingsPath(env), JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>
    /// Gancho de pré-launch: garante que o limite do menu do Roblox está igual ao do PilotStrap (o Roblox às
    /// vezes volta esse valor para 240 sozinho). Só mexe no arquivo se a sincronização estiver ligada.
    /// </summary>
    public static bool EnsureMenuCap(int target, bool syncEnabled, string? globalBasicSettingsPath = null) =>
        syncEnabled && GlobalBasicSettingsModifier.TrySetFramerateCap(target, globalBasicSettingsPath);
}

/// <summary>Taxa de atualização do monitor principal (Win32 EnumDisplaySettings).</summary>
public static class MonitorInfo
{
    private const int EnumCurrentSettings = -1;

    public static int GetPrimaryRefreshRate()
    {
        try
        {
            var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
            return EnumDisplaySettings(null, EnumCurrentSettings, ref mode) && mode.dmDisplayFrequency > 1
                ? mode.dmDisplayFrequency
                : 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return 0;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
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
