using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;
using PilotStrap.FreeStyle.Overlay;
using PilotStrap.FreeStyle.ReShade;

namespace PilotStrap.FreeStyle.Graphics;

/// <summary>
/// Tudo que o FreeStyle prepara logo antes de abrir o Roblox (gancho de pré-launch). Nada é injetado no jogo:
/// só arquivos de configuração do próprio Roblox, no Cinema ++ a resolução do Windows (DLDSR, temporária) e,
/// com o ReShade ligado, o overlay (outro processo que captura a janela do jogo).
/// </summary>
public sealed class FreeStyleLaunchPrep
{
    private readonly IsolatedEnvironment _env;
    private readonly LauncherConfig _config;
    private readonly ReShadeManager _reshade;
    private readonly DldsrSession _dldsr;
    private readonly OverlayController? _overlay;
    private readonly PilotStrap.FreeStyle.Play.IntegrationRunner? _integrations;

    public FreeStyleLaunchPrep(IsolatedEnvironment env, LauncherConfig config, ReShadeManager reshade, DldsrSession dldsr, OverlayController? overlay = null,
        PilotStrap.FreeStyle.Play.IntegrationRunner? integrations = null)
    {
        _integrations = integrations;
        _overlay = overlay;
        _env = env;
        _config = config;
        _reshade = reshade;
        _dldsr = dldsr;
        Predownloader = new(env, config, DateTimeOffset.UtcNow);
    }

    public PilotStrap.FreeStyle.Play.RobloxPredownloader Predownloader { get; }

    /// <summary>
    /// Troca as flags de sempre pelas do perfil deste jogo, só no arquivo que o Roblox vai ler agora (o próximo launch
    /// grava as de sempre de novo). Perfil apagado ou quebrado: fica com as de sempre. Devolve o perfil usado.
    /// </summary>
    public static string? ApplyGameProfile(IsolatedEnvironment env, LauncherConfig config, long? placeId, string versionDirectory)
    {
        if (config.GameFlagProfiles.FirstOrDefault(p => p.PlaceId == placeId) is not { } entry || FlagProfiles.CleanName(entry.Profile) is not { } name)
        {
            return null;
        }

        FlagImportResult profile;
        try
        {
            profile = FlagProfiles.Load(env, name, new LiveFlagAllowlist(env).Current().Flags);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            ErrorReport.Write(env, ex);
            return null;
        }

        if (profile.Ignored.Any(i => i.Name.StartsWith('(')))
        {
            return null; // não é um JSON de flags
        }

        var flags = PilotStrap.FreeStyle.Policy.FreeStyleEditionPolicy.BuildFlags(env, config, profile.Accepted, new List<string>(), out _);
        var path = System.IO.Path.Combine(versionDirectory, "ClientSettings", "ClientAppSettings.json");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, ClientAppSettingsManager.SerializeFlags(flags));
        return name;
    }

    /// <summary>Resolução DLDSR escolhida para o Cinema ++ (ou a melhor disponível), se o driver oferecer.</summary>
    public static DisplayModeInfo? ResolveDldsrMode(FreeStyleVisualSettings visual, IReadOnlyList<DisplayModeInfo> all, DisplayModeInfo native)
    {
        var superModes = DisplayModes.FindSuperResolutionModes(all, native);
        return superModes.FirstOrDefault(m => m.Width == visual.DldsrWidth && m.Height == visual.DldsrHeight)
               ?? DisplayModes.PickDefault(superModes, native);
    }

    /// <summary>Com o Modo 0ms, troca o pedido de "qualquer servidor" por um servidor no país do jogador.</summary>
    public async Task<string?> PickServerAsync(string? uri, IProgress<(string Status, double Progress)> progress, string? avoidJobId = null)
    {
        if (!_config.ZeroMsMode || PilotStrap.FreeStyle.Play.NearbyServerPicker.PublicPlaceId(uri) is null)
        {
            return uri;
        }

        progress.Report(("Procurando servidor perto de você...", 0));
        return await PilotStrap.FreeStyle.Play.NearbyServerPicker.PickAsync(uri, System.Globalization.RegionInfo.CurrentRegion.EnglishName, avoidJobId);
    }

    /// <summary>Gancho de pré-launch para este link (o jogo decide quais programas abrem junto).</summary>
    public Func<string, CancellationToken, Task> HookFor(string? uri)
    {
        var placeId = PilotStrap.FreeStyle.Play.NearbyServerPicker.AnyPlaceId(uri);
        return (versionDirectory, ct) => PrepareAsync(placeId, versionDirectory, ct);
    }

    private async Task PrepareAsync(long? placeId, string versionDirectory, CancellationToken ct)
    {
        await _reshade.PreLaunchAsync(versionDirectory, ct);

        if (_config.RobloxLogRetentionDays > 0)
        {
            PilotStrap.Core.Telemetry.RobloxLogCleaner.DeleteOlderThan(PilotStrap.Core.Telemetry.RobloxLogCleaner.DefaultLogsDirectory,
                TimeSpan.FromDays(_config.RobloxLogRetentionDays), DateTime.UtcNow);
        }

        if (_config.ClearRobloxTempBeforeLaunch)
        {
            PilotStrap.Core.Telemetry.RobloxLogCleaner.ClearDirectory(PilotStrap.Core.Telemetry.RobloxLogCleaner.DefaultTempDirectory);
        }

        // Programas que o jogador pediu para abrir junto (página Discord & Integrações).
        _integrations?.StartAll(placeId);

        // ReShade por overlay (processo separado): ele espera a janela do Roblox abrir e fecha junto com o jogo.
        _overlay?.StartIfEnabled();

        var visual = FreeStyleVisualProfiles.Load(_env, _config.SelectedPreset);
        if (FreeStyleVisualProfiles.MenuQualityLevel(visual.Preset) is int quality)
        {
            FreeStyleVisualProfiles.TrySetMenuQuality(quality);
        }

        if (visual.Preset == FreeStyleVisualPreset.CinemaPlus && visual.UseDldsr && !_dldsr.IsActive
            && DisplayModes.GetCurrent() is { } native
            && ResolveDldsrMode(visual, DisplayModes.GetAll(), native) is { } target)
        {
            _dldsr.Begin(target);
        }

        ApplyGameProfile(_env, _config, placeId, versionDirectory); // por último: o Roblox abre logo em seguida e lê este arquivo
    }
}
