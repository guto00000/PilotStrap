using System.Windows;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.Core.UI;
using PilotStrap.Leagues.Security;

namespace PilotStrap.Leagues;

public partial class App : Application
{
    private PresenceMonitor? _monitor;
    private MainWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var policy = new LeaguesHardcodedPolicy();
        var env = new IsolatedEnvironment(policy.IsolatedFolderName);
        var config = ClientAppSettingsManager.LoadConfig(env);

        var cliOnly = LaunchArguments.HasFlag(e.Args, "--audit") || LaunchArguments.HasFlag(e.Args, "--sanitize-only");

        // Sanitização obrigatória na inicialização antes de qualquer ação. Se não der para gravar (arquivo travado,
        // sem permissão ou antivírus bloqueando), avisa e sai sem abrir nada — em vez de fechar sem explicação.
        SanitizationReport report;
        try
        {
            report = policy.SanitizeAndPersist(env, config);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            if (!cliOnly)
            {
                MessageBox.Show(
                    "O PilotStrap Leagues não conseguiu gravar as configurações da liga em " + env.RootDirectory + ".\n\n" +
                    "Feche o Roblox e tente de novo. Se usar antivírus (ex.: Kaspersky), libere o PilotStrap-Leagues.exe.\n\n" +
                    "Nada foi aberto: sem as travas gravadas o Roblox não é iniciado.",
                    "PilotStrap Leagues", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            Shutdown(1);
            return;
        }

        if (cliOnly)
        {
            Shutdown(0);
            return;
        }

        // Um único monitor (Discord: strap + jogo, e o "Continuar jogando") para todas as janelas.
        _monitor = new PresenceMonitor(EditionKind.Leagues, config, new GameHistoryStore(env));
        _monitor.Start();

        Task LaunchAsync(string? uri, IProgress<(string Status, double Progress)> progress) =>
            RobloxBootstrapperRunner.LaunchAsync(
                env, policy, config, uri, progress,
                preLaunchHook: (versionDir, _) => LeaguesClientIntegrityGuard.EnsureLaunchAllowedAsync(env, versionDir));

        void OpenSettings(string? page)
        {
            if (_settingsWindow is null)
            {
                _settingsWindow = new MainWindow(env, policy, config, report, _monitor);
                _settingsWindow.Closed += (_, _) => _settingsWindow = null;
                _settingsWindow.Show();
            }

            _settingsWindow.Activate();
            _settingsWindow.NavigateTo(page);
        }

        if (LaunchArguments.HasFlag(e.Args, "--settings"))
        {
            OpenSettings(null);
            return;
        }

        var robloxUri = LaunchArguments.FindRobloxUri(e.Args);
        var launcher = new LauncherWindow(new LauncherOptions
        {
            WindowTitle = "PilotStrap — LEAGUES EDITION",
            EditionLabel = "LEAGUES • PC CHECK",
            EditionCode = "LG",
            Checklist = () =>
            [
                ("Cliente", LauncherChecklist.ShortClientVersion(config.InstalledVersionHash)),
                ("FastFlags", $"{LauncherChecklist.CountFlags(env.StagingClientAppSettingsPath)} · auditadas"),
                ("Integridade", "confere ao jogar"),
                ("FPS", $"{report.EffectiveTargetFps} (liga)"),
                ("Depois de abrir", LauncherChecklist.AfterLaunch(config.EnableDiscordRichPresence, "Discord")),
            ],
            IconPackUri = "pack://application:,,,/Assets/leagues.ico",
            IsolatedFolder = env.RootDirectory,
            LaunchAsync = LaunchAsync,
            OpenSettings = OpenSettings,
            Monitor = _monitor,
            NeedsBackgroundAfterLaunch = () => config.EnableDiscordRichPresence,
            AutoLaunch = robloxUri is not null || LaunchArguments.HasFlag(e.Args, "--play"),
            AutoLaunchUri = robloxUri
        });
        launcher.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _monitor?.Dispose();
        base.OnExit(e);
    }
}
