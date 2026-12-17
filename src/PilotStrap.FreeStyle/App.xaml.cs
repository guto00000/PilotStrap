using System.Windows;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.Core.UI;
using PilotStrap.FreeStyle.Graphics;
using PilotStrap.FreeStyle.Overlay;
using PilotStrap.FreeStyle.Performance;
using PilotStrap.FreeStyle.Play;
using PilotStrap.FreeStyle.Policy;
using PilotStrap.FreeStyle.ReShade;
using PilotStrap.FreeStyle.Studio;
using PilotStrap.FreeStyle.Updates;

namespace PilotStrap.FreeStyle;

public partial class App : Application
{
    public const string WatermarkText = "FREESTYLE EDITION — NOT FOR ANY SERIUS GAME TYPE";

    private PresenceMonitor? _monitor;
    private ReShadeManager? _reshade;
    private DldsrSession? _dldsr;
    private MainWindow? _settingsWindow;
    private TrayIcon? _tray;
    private int _launchesInFlight;
    private Task? _allowlistRefresh;
    private DateTimeOffset _allowlistRefreshStartedUtc;
    private DateTimeOffset _lastLaunchUtc = DateTimeOffset.MinValue;
    private Func<bool> _needsBackground = () => false;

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

        // Fechar a janela não encerra o app enquanto o Roblox estiver aberto: o Rich Presence do Discord e a
        // volta da resolução (DLDSR) continuam em segundo plano e o processo sai sozinho quando o Roblox fecha.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var policy = new FreeStyleEditionPolicy();
        var env = new IsolatedEnvironment(policy.IsolatedFolderName);

        // Rede de segurança: arquivo travado/sem permissão em qualquer handler da interface vira aviso, não fecha o app.
        // Qualquer outro erro continua derrubando (para não esconder bug).
        DispatcherUnhandledException += (_, args) =>
        {
            if (SaveErrors.IsFileProblem(args.Exception))
            {
                args.Handled = true;
                ErrorReport.Write(env, args.Exception);
                MessageBox.Show(SaveErrors.DescribeLong(args.Exception), "PilotStrap FreeStyle", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception error)
            {
                ErrorReport.Write(env, error);
                MessageBox.Show($"O PilotStrap teve um erro e vai fechar: {error.Message}\n\nAbra de novo e use Geral > Diagnóstico para copiar os detalhes.",
                    "PilotStrap FreeStyle", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        var config = ClientAppSettingsManager.LoadConfig(env);

        // Roblox Studio (link roblox-studio:, login roblox-studio-auth: ou arquivo .rbxl): caminho próprio, não mexe no jogo.
        if (LaunchArguments.HasFlag(e.Args, ProtocolHandlerRegistrar.StudioFlag))
        {
            StartStudio(env, config, LaunchArguments.ValueAfter(e.Args, ProtocolHandlerRegistrar.StudioFlag));
            return;
        }

        // Limite de FPS único (Automático = taxa do monitor, padrão). O mesmo valor vai para o FastFlag e para o
        // limite do menu do Roblox na hora do launch, para o FPS não ficar oscilando.
        var fpsTarget = FpsPlanner.ResolveTarget(FpsPlanner.Load(env), MonitorInfo.GetPrimaryRefreshRate());
        bool sanitized = true;
        try
        {
            if (config.TargetFps != fpsTarget)
            {
                config.TargetFps = fpsTarget;
                ClientAppSettingsManager.SaveConfig(env, config);
            }

            policy.SanitizeAndPersist(env, config);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // Arquivo travado (antivírus, Roblox aberto) ou sem permissão: o app abre mesmo assim. O launch grava
            // de novo e, se ainda falhar, mostra o erro na janela em vez de o programa fechar sem aviso.
            sanitized = false;
            config.TargetFps = fpsTarget;
        }

        if (LaunchArguments.HasFlag(e.Args, "--sanitize-only"))
        {
            Shutdown(sanitized ? 0 : 1);
            return;
        }

        // Um único ReShade e um único monitor (Discord: strap + jogo, e o "Continuar jogando") para todas as janelas.
        _reshade = new ReShadeManager(env);
        _monitor = new PresenceMonitor(EditionKind.FreeStyle, config, new GameHistoryStore(env) { TracksWeek = true });
        var reshade = _reshade;
        var monitor = _monitor;

        // Cinema ++: a resolução DLDSR é temporária e volta quando o Roblox fecha (ou na próxima abertura, se cair).
        _dldsr = new DldsrSession(System.IO.Path.Combine(env.ConfigDirectory, "dldsr-active.json"));
        var dldsr = _dldsr;
        dldsr.RecoverIfNeeded(RobloxActivityWatcher.IsPlayerRunning());
        monitor.SessionUpdated += _ => dldsr.OnRobloxState(monitor.IsRobloxRunning);

        var overlay = new OverlayController(reshade);
        var integrations = new IntegrationRunner(env);
        monitor.SessionUpdated += _ => integrations.OnRobloxState(monitor.IsRobloxRunning);
        var prep = new FreeStyleLaunchPrep(env, config, reshade, dldsr, overlay, integrations);

        // Antes do ExitIfIdle: quando o Roblox fecha, o app espera o download da versão nova terminar.
        _predownloader = prep.Predownloader;
        monitor.SessionUpdated += _ => prep.Predownloader.Tick(monitor.IsRobloxRunning, Volatile.Read(ref _launchesInFlight) > 0, DateTimeOffset.UtcNow);
        monitor.SessionUpdated += _ => Dispatcher.InvokeAsync(ExitIfIdle);

        // Só fica aberto com o Roblox rodando se algo precisar (o overlay do ReShade é outro processo e se vira sozinho).
        _needsBackground = () => config.EnableDiscordRichPresence || config.ZeroMsMode || config.ShowServerNotice || dldsr.IsActive || integrations.HasPendingClose;
        monitor.Start();

        Task LaunchAsync(string? uri, IProgress<(string Status, double Progress)> progress) => LaunchAvoidingAsync(uri, progress, avoidJobId: null);

        async Task LaunchAvoidingAsync(string? uri, IProgress<(string Status, double Progress)> progress, string? avoidJobId)
        {
            Interlocked.Increment(ref _launchesInFlight);
            try
            {
                // Lista de FastFlags aceitas pelo Roblox (no máximo 1 busca por dia; sem rede usa a salva). O launch
                // espera no máximo 1,5 s: com rede ruim a busca termina em segundo plano e vale no próximo launch.
                await Task.WhenAny(RefreshAllowlistOnce(env), Task.Delay(TimeSpan.FromSeconds(1.5)));
                await prep.Predownloader.StopAsync();
                uri = await prep.PickServerAsync(uri, progress, avoidJobId);
                await RobloxBootstrapperRunner.LaunchAsync(env, policy, config, uri, progress, preLaunchHook: prep.HookFor(uri));
            }
            finally
            {
                _lastLaunchUtc = DateTimeOffset.UtcNow;
                Interlocked.Decrement(ref _launchesInFlight);
            }
        }

        string DescribeAndLog(Exception error)
        {
            ErrorReport.Write(env, error);
            return LaunchErrors.Describe(error);
        }

        void OpenSettings(string? page)
        {
            if (_settingsWindow is null)
            {
                _settingsWindow = new MainWindow(env, policy, config, reshade, monitor, prep, dldsr, overlay);
                _settingsWindow.Closed += (_, _) =>
                {
                    _settingsWindow = null;
                    Dispatcher.InvokeAsync(ExitIfIdle);
                };
                _settingsWindow.Show();
            }

            _settingsWindow.Activate();
            _settingsWindow.NavigateTo(page);
        }

        // Ícone na bandeja enquanto o Roblox está aberto: mostra que o FreeStyle segue em segundo plano e dá atalhos
        // (link do servidor, abrir o app, logs, sair).
        async void RejoinFromTray()
        {
            var target = RejoinPlanner.PickLastServer(monitor.History.Items);
            if (RejoinPlanner.BuildRejoinUri(target?.PlaceId, target?.LastJobId) is not { } uri)
            {
                OpenSettings(null); // sem servidor salvo: mostra o "Continuar jogando"
                return;
            }

            try
            {
                await LaunchAsync(uri, new Progress<(string Status, double Progress)>(_ => { }));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Não deu para reentrar: {DescribeAndLog(ex)}", "PilotStrap FreeStyle", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        var homeCountry = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;

        // Procura outro servidor no país; se não achar, quem escolhe é o Roblox (se cair longe de novo, avisa de novo).
        async void TryOtherServer()
        {
            if (monitor.Current is not { } current
                || MessageBox.Show("Sair desta partida e tentar outro servidor?", "PilotStrap FreeStyle",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                await LaunchAvoidingAsync(RecentGameCard.BuildLaunchUri(current.PlaceId), new Progress<(string Status, double Progress)>(_ => { }), current.JobId);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Não deu para trocar de servidor: {DescribeAndLog(ex)}", "PilotStrap FreeStyle", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        _tray = new TrayIcon(() => OpenSettings(null), Shutdown, RejoinFromTray, TryOtherServer, notificationClick: () =>
        {
            // O Windows não diz qual aviso foi clicado: só oferece trocar se o servidor de agora for longe.
            if (ZeroMsMode.IsFar(monitor.Current?.ServerLocation, homeCountry))
            {
                TryOtherServer();
            }
        });
        var tray = _tray;
        void UpdateTray() => tray.Update(TrayPlanner.Plan(monitor.IsRobloxRunning, monitor.Current));
        monitor.SessionUpdated += _ => Dispatcher.InvokeAsync(UpdateTray);
        UpdateTray();

        // Modo 0ms: depois do UpdateTray acima, porque a notificação precisa do ícone já na bandeja.
        var zeroMs = new ZeroMsMode(homeCountry, Environment.ProcessorCount);
        monitor.SessionUpdated += session =>
        {
            var watched = config.ZeroMsMode ? session : null;
            var alerts = zeroMs.Check(watched, watched is null ? [] : ZeroMsMode.ReadCpu(), TimeSpan.FromMilliseconds(Environment.TickCount64));
            foreach (var alert in alerts)
            {
                Dispatcher.InvokeAsync(() => tray.Notify(alert.Title, alert.Text));
            }
        };
        _ = Task.Run(() => ServerNotice.WatchAsync(config, Dispatcher, _noticeCts.Token));
        AddSpotifyToTray(tray.Menu);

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
            EditionCode = "FS",
            Checklist = () =>
            [
                ("Cliente", LauncherChecklist.ShortClientVersion(config.InstalledVersionHash)),
                ("FastFlags", $"{LauncherChecklist.CountFlags(env.StagingClientAppSettingsPath)} ativas"),
                ("ReShade", !reshade.Settings.Enabled ? "desligado" : reshade.IsDllReady ? "pronto" : "baixa ao jogar"),
                ("FPS", config.TargetFps.ToString()),
                ("Depois de abrir", LauncherChecklist.AfterLaunch(_needsBackground(), config.EnableDiscordRichPresence ? "Discord" : "segundo plano")),
            ],
            LastServer = () =>
                RejoinPlanner.PickLastServer(monitor.History.Items) is { } last
                && RejoinPlanner.BuildRejoinUri(last.PlaceId, last.LastJobId) is { } rejoinUri
                    ? (string.IsNullOrWhiteSpace(last.Name) ? $"Place {last.PlaceId}" : last.Name, rejoinUri)
                    : null,
            Companion = () => new SpotifyMiniPlayer(),
            WatermarkText = WatermarkText,
            IconPackUri = "pack://application:,,,/Assets/freestyle.ico",
            IsolatedFolder = env.RootDirectory,
            LaunchAsync = LaunchAsync,
            DescribeError = DescribeAndLog,
            OpenSettings = OpenSettings,
            Monitor = monitor,
            AutoLaunch = robloxUri is not null || LaunchArguments.HasFlag(e.Args, "--play"),
            KeepsRunningInBackground = true,
            NeedsBackgroundAfterLaunch = _needsBackground,
            CheckForUpdateAsync = async () =>
                await new FreeStyleUpdateChecker(env).CheckAsync() is { } update
                    ? ($"Atualizar para v{update.Version}", update.ReleaseUrl)
                    : null,
            AutoLaunchUri = robloxUri
        });
        launcher.Closed += (_, _) => Dispatcher.InvokeAsync(ExitIfIdle);
        launcher.Show();
    }

    /// <summary>Janela de launch do Studio: confere/baixa a versão, grava as flags do Studio e abre; fecha sozinha.</summary>
    private void StartStudio(IsolatedEnvironment env, LauncherConfig config, string? studioArg)
    {
        var studioEnv = StudioSupport.CreateEnvironment(env);
        var opening = StudioSupport.BuildArguments(studioArg) switch
        {
            [] => "Studio vazio",
            [var link] when link.StartsWith("roblox-studio-auth:", StringComparison.OrdinalIgnoreCase) => "login do Studio",
            [_] => "link do site",
            _ => System.IO.Path.GetFileName(studioArg) ?? "arquivo"
        };
        var launcher = new LauncherWindow(new LauncherOptions
        {
            WindowTitle = "PilotStrap — Roblox Studio",
            EditionLabel = "FREESTYLE • STUDIO",
            EditionCode = "ST",
            Checklist = () =>
            [
                ("Studio", LauncherChecklist.ShortClientVersion(StudioSupport.Load(studioEnv).InstalledVersionHash)),
                ("FastFlags", $"{StudioSupport.Load(studioEnv).Flags.Count} do Studio"),
                ("Abrindo", opening),
            ],
            WatermarkText = WatermarkText,
            IconPackUri = "pack://application:,,,/Assets/freestyle.ico",
            IsolatedFolder = studioEnv.RootDirectory,
            LaunchAsync = async (_, progress) => await StudioSupport.LaunchAsync(studioEnv, studioArg, progress),
            DescribeError = error =>
            {
                ErrorReport.Write(env, error);
                return LaunchErrors.Describe(error);
            },
            OpenSettings = _ =>
            {
                if (Environment.ProcessPath is { } self)
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(self, "--settings") { UseShellExecute = false });
                }
            },
            Monitor = new PresenceMonitor(EditionKind.FreeStyle, config, new GameHistoryStore(env) { TracksWeek = true }), // não iniciado: o Studio não usa
            AutoLaunch = true,
            PrimaryTitle = "Abrir o Studio",
            PrimarySubtitle = "Confere a versão, aplica as flags do Studio e abre."
        });
        launcher.Closed += (_, _) => Shutdown();
        launcher.Show();
    }

    /// <summary>Uma busca da allowlist por vez e no máximo uma por hora neste processo (rede ruim não repete a cada launch).</summary>
    private Task RefreshAllowlistOnce(IsolatedEnvironment env)
    {
        if (_allowlistRefresh is null
            || (_allowlistRefresh.IsCompleted && DateTimeOffset.UtcNow - _allowlistRefreshStartedUtc > TimeSpan.FromHours(1)))
        {
            _allowlistRefreshStartedUtc = DateTimeOffset.UtcNow;
            _allowlistRefresh = new LiveFlagAllowlist(env).RefreshAsync();
        }

        return _allowlistRefresh;
    }

    /// <summary>
    /// Encerra quando não há janela aberta e nada precisa do app (Discord, DLDSR, programas para fechar junto).
    /// Se algo precisa: sai quando o Roblox fecha; logo depois de um launch espera até 2 min o Roblox aparecer.
    /// </summary>
    /// <summary>
    /// Música no menu da bandeja (é o que fica à mão durante o jogo): a faixa atual, tocar/pausar e próxima.
    /// Lido ao abrir o menu; some se o Spotify não estiver aberto.
    /// </summary>
    private static void AddSpotifyToTray(System.Windows.Controls.ContextMenu menu)
    {
        var spotify = new SpotifyNowPlaying();
        var track = new System.Windows.Controls.MenuItem { IsEnabled = false };
        var playPause = new System.Windows.Controls.MenuItem();
        var next = new System.Windows.Controls.MenuItem { Header = "Próxima música" };
        var separator = new System.Windows.Controls.Separator();
        System.Windows.Controls.Control[] items = [track, playPause, next, separator];
        playPause.Click += async (_, _) => await spotify.PlayPauseAsync();
        next.Click += async (_, _) => await spotify.NextAsync();
        for (var i = 0; i < items.Length; i++)
            menu.Items.Insert(2 + i, items[i]); // depois do cabeçalho "Jogando: ..." e do separador

        menu.Opened += async (_, _) =>
        {
            var now = await spotify.ReadAsync();
            foreach (var item in items)
                item.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
            if (now is null)
                return;
            track.Header = now.Artist.Length > 0 ? $"Spotify: {now.Title} — {now.Artist}" : $"Spotify: {now.Title}";
            playPause.Header = now.IsPlaying ? "Pausar a música" : "Tocar a música";
        };
    }

    private RobloxPredownloader? _predownloader;

    private void ExitIfIdle()
    {
        if (_monitor is null || _predownloader is { IsRunning: true } || Windows.Cast<Window>().Any(w => w.IsVisible) || Volatile.Read(ref _launchesInFlight) > 0)
        {
            return;
        }

        if (!_needsBackground())
        {
            Shutdown();
            return;
        }

        if (_monitor.IsRobloxRunning)
        {
            _lastLaunchUtc = DateTimeOffset.MinValue; // o Roblox já abriu: quando ele fechar, sai na hora
            return;
        }

        if (DateTimeOffset.UtcNow - _lastLaunchUtc < TimeSpan.FromMinutes(2))
        {
            return;
        }

        Shutdown();
    }

    private readonly CancellationTokenSource _noticeCts = new();

    protected override void OnExit(ExitEventArgs e)
    {
        _noticeCts.Cancel();
        _tray?.Dispose();
        _dldsr?.End();
        _monitor?.Dispose();
        _reshade?.Dispose();
        base.OnExit(e);
    }
}
