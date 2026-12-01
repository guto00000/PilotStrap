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

        // Destaque Fluent (WPF-UI) na cor da edição: toggles ligados, foco e seleção.
        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(
            System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E), Wpf.Ui.Appearance.ApplicationTheme.Dark);

        var policy = new LeaguesHardcodedPolicy();
        var env = new IsolatedEnvironment(policy.IsolatedFolderName);
        var config = ClientAppSettingsManager.LoadConfig(env);

        // Sanitização obrigatória na inicialização antes de qualquer ação.
        var report = policy.SanitizeAndPersist(env, config);

        if (LaunchArguments.HasFlag(e.Args, "--audit") || LaunchArguments.HasFlag(e.Args, "--sanitize-only"))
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
            IconPackUri = "pack://application:,,,/Assets/leagues.ico",
            IsolatedFolder = env.RootDirectory,
            LaunchAsync = LaunchAsync,
            OpenSettings = OpenSettings,
            Monitor = _monitor,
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
