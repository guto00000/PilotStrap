using System.Windows;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.Core.UI;
using PilotStrap.FreeStyle.Graphics;
using PilotStrap.FreeStyle.Overlay;
using PilotStrap.FreeStyle.Performance;
using PilotStrap.FreeStyle.Policy;
using PilotStrap.FreeStyle.ReShade;

namespace PilotStrap.FreeStyle;

public partial class App : Application
{
    public const string WatermarkText = "FREESTYLE EDITION — NOT FOR ANY SERIUS GAME TYPE";

    private PresenceMonitor? _monitor;
    private ReShadeManager? _reshade;
    private DldsrSession? _dldsr;
    private MainWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Processo do overlay do ReShade (separado da interface; o ReShade só é carregado nele).
        if (LaunchArguments.HasFlag(e.Args, OverlayController.OverlayFlag))
        {
            var overlayEnv = new IsolatedEnvironment(new FreeStyleEditionPolicy().IsolatedFolderName);
            Shutdown(OverlayController.RunOverlayProcess(e.Args, overlayEnv));
            return;
        }

        // Destaque Fluent (WPF-UI) na cor da edição: toggles ligados, foco e seleção.
        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(
            System.Windows.Media.Color.FromRgb(0xB8, 0x66, 0xF7), Wpf.Ui.Appearance.ApplicationTheme.Dark);

        var policy = new FreeStyleEditionPolicy();
        var env = new IsolatedEnvironment(policy.IsolatedFolderName);
        var config = ClientAppSettingsManager.LoadConfig(env);

        // Limite de FPS único (Automático = taxa do monitor, padrão). O mesmo valor vai para o FastFlag e para o
        // limite do menu do Roblox na hora do launch, para o FPS não ficar oscilando.
        var fpsTarget = FpsPlanner.ResolveTarget(FpsPlanner.Load(env), MonitorInfo.GetPrimaryRefreshRate());
        if (config.TargetFps != fpsTarget)
        {
            config.TargetFps = fpsTarget;
            ClientAppSettingsManager.SaveConfig(env, config);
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
        var reshade = _reshade;
        var monitor = _monitor;

        // Cinema ++: a resolução DLDSR é temporária e volta quando o Roblox fecha (ou na próxima abertura, se cair).
        _dldsr = new DldsrSession(System.IO.Path.Combine(env.ConfigDirectory, "dldsr-active.json"));
        var dldsr = _dldsr;
        dldsr.RecoverIfNeeded(RobloxActivityWatcher.IsPlayerRunning());
        monitor.SessionUpdated += _ => dldsr.OnRobloxState(monitor.IsRobloxRunning);
        monitor.Start();

        var overlay = new OverlayController(reshade);
        var prep = new FreeStyleLaunchPrep(env, config, reshade, dldsr, overlay);

        Task LaunchAsync(string? uri, IProgress<(string Status, double Progress)> progress) =>
            RobloxBootstrapperRunner.LaunchAsync(env, policy, config, uri, progress, preLaunchHook: prep.PrepareAsync);

        void OpenSettings(string? page)
        {
            if (_settingsWindow is null)
            {
                _settingsWindow = new MainWindow(env, policy, config, reshade, monitor, prep, dldsr, overlay);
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
        _dldsr?.End();
        _monitor?.Dispose();
        _reshade?.Dispose();
        base.OnExit(e);
    }
}
