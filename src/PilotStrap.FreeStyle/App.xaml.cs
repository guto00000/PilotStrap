using System.Windows;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.Core.UI;
using PilotStrap.FreeStyle.Policy;
using PilotStrap.FreeStyle.ReShade;

namespace PilotStrap.FreeStyle;

public partial class App : Application
{
    public const string WatermarkText = "FREESTYLE EDITION — NOT FOR ANY SERIUS GAME TYPE";

    private PresenceMonitor? _monitor;
    private ReShadeManager? _reshade;
    private MainWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Destaque Fluent (WPF-UI) na cor da edição: toggles ligados, foco e seleção.
        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(
            System.Windows.Media.Color.FromRgb(0xB8, 0x66, 0xF7), Wpf.Ui.Appearance.ApplicationTheme.Dark);

        var policy = new FreeStyleEditionPolicy();
        var env = new IsolatedEnvironment(policy.IsolatedFolderName);
        var config = ClientAppSettingsManager.LoadConfig(env);

        // Só aplica o padrão 360 quando não há valor válido salvo (respeita 144/240 escolhidos pelo usuário).
        if (config.TargetFps <= 0)
        {
            config.TargetFps = 360;
        }

        policy.SanitizeAndPersist(env, config);

        if (LaunchArguments.HasFlag(e.Args, "--sanitize-only"))
        {
            Shutdown(0);
            return;
        }

        // Um único ReShade e um único monitor (Discord: strap + jogo, e o "Continuar jogando") para todas as janelas.
        _reshade = new ReShadeManager(env);
        _monitor = new PresenceMonitor(EditionKind.FreeStyle, config, new GameHistoryStore(env));
        _monitor.Start();
        var reshade = _reshade;
        var monitor = _monitor;

        Task LaunchAsync(string? uri, IProgress<(string Status, double Progress)> progress) =>
            RobloxBootstrapperRunner.LaunchAsync(env, policy, config, uri, progress, preLaunchHook: reshade.PreLaunchAsync);

        void OpenSettings(string? page)
        {
            if (_settingsWindow is null)
            {
                _settingsWindow = new MainWindow(env, policy, config, reshade, monitor);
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
            WindowTitle = "PilotStrap — FREESTYLE EDITION",
            EditionLabel = "FREESTYLE • 300+ FPS",
            WatermarkText = WatermarkText,
            IconPackUri = "pack://application:,,,/Assets/freestyle.ico",
            IsolatedFolder = env.RootDirectory,
            LaunchAsync = LaunchAsync,
            OpenSettings = OpenSettings,
            Monitor = monitor,
            AutoLaunch = robloxUri is not null || LaunchArguments.HasFlag(e.Args, "--play"),
            AutoLaunchUri = robloxUri
        });
        launcher.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _monitor?.Dispose();
        _reshade?.Dispose();
        base.OnExit(e);
    }
}
