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
    }

    /// <summary>Resolução DLDSR escolhida para o Cinema ++ (ou a melhor disponível), se o driver oferecer.</summary>
    public static DisplayModeInfo? ResolveDldsrMode(FreeStyleVisualSettings visual, IReadOnlyList<DisplayModeInfo> all, DisplayModeInfo native)
    {
        var superModes = DisplayModes.FindSuperResolutionModes(all, native);
        return superModes.FirstOrDefault(m => m.Width == visual.DldsrWidth && m.Height == visual.DldsrHeight)
               ?? DisplayModes.PickDefault(superModes, native);
    }

    public async Task PrepareAsync(string versionDirectory, CancellationToken ct)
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
        _integrations?.StartAll();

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
    }
}
