using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;

namespace PilotStrap.Core.UI;

/// <summary>Configuração da janela inicial para cada edição.</summary>
public sealed class LauncherOptions
{
    public required string WindowTitle { get; init; }
    public required string EditionLabel { get; init; }

    /// <summary>Sigla curta na faixa lateral (LG, FS).</summary>
    public string EditionCode { get; init; } = "PS";

    /// <summary>Linhas do checklist pré-voo (rótulo, valor). Lido ao abrir a janela; deve ser barato.</summary>
    public Func<IReadOnlyList<(string Label, string Value)>>? Checklist { get; init; }

    /// <summary>Opcional: último servidor para voltar direto (nome do jogo, deep link). Null = sem atalho.</summary>
    public Func<(string GameName, string Uri)?>? LastServer { get; init; }

    /// <summary>Opcional: painel extra embaixo do Jogar (ex.: player do Spotify no FreeStyle). Null = nada.</summary>
    public Func<FrameworkElement?>? Companion { get; init; }

    public string? WatermarkText { get; init; }
    public string? IconPackUri { get; init; }
    public required string IsolatedFolder { get; init; }
    public string RepositoryUrl { get; init; } = "https://github.com/guto00000/PilotStrap";

    /// <summary>Prepara e abre o Roblox (uri = deep link opcional). Deve usar os ganchos da edição.</summary>
    public required Func<string?, IProgress<(string Status, double Progress)>, Task> LaunchAsync { get; init; }

    /// <summary>Opcional: texto do erro de launch para o jogador (a edição também pode registrar o erro aqui).</summary>
    public Func<Exception, string>? DescribeError { get; init; }

    /// <summary>Abre a janela de configurações (opcionalmente numa página).</summary>
    public required Action<string?> OpenSettings { get; init; }

    public required PresenceMonitor Monitor { get; init; }

    /// <summary>Launch automático ao abrir (ex.: link "Jogar" do site / protocolo roblox-player:).</summary>
    public bool AutoLaunch { get; init; }

    /// <summary>
    /// Algum recurso ligado precisa do app aberto com o Roblox rodando (Discord, DLDSR...)? Se não, a janela fecha
    /// logo depois de abrir o Roblox e o app sai: zero processo do PilotStrap durante o jogo.
    /// </summary>
    public Func<bool> NeedsBackgroundAfterLaunch { get; init; } = () => false;

    /// <summary>Com o app em segundo plano, fechar a janela não encerra (o processo segue até o Roblox fechar).</summary>
    public bool KeepsRunningInBackground { get; init; }

    /// <summary>Opcional: procura versão nova do app. Devolve (texto do aviso, link da release) ou null.</summary>
    public Func<Task<(string Text, string Url)?>>? CheckForUpdateAsync { get; init; }
    public string? AutoLaunchUri { get; init; }

    /// <summary>Texto do botão principal (padrão "Jogar"); o Studio usa o mesmo launcher.</summary>
    public string PrimaryTitle { get; init; } = "Jogar";
    public string PrimarySubtitle { get; init; } = "Confere a versão, aplica as flags e abre o Roblox.";
}

public partial class LauncherWindow : Window
{
    private readonly LauncherOptions _options;
    private bool _busy;
    private bool _launched;
    private bool _sawRobloxAfterLaunch;
    private DateTimeOffset _launchedAtUtc;

    public LauncherWindow(LauncherOptions options)
    {
        InitializeComponent();
        GlassBackdrop.Enable(this, windowAlpha: 0x38); // launcher: transparente, o que está atrás aparece borrado
        _options = options;

        Title = options.WindowTitle;
        EditionText.Text = options.EditionLabel;
        EditionCodeText.Text = options.EditionCode;
        var version = Assembly.GetEntryAssembly()?.GetName().Version;
        VersionText.Text = version is null ? "" : $"v{version.Major}.{version.Minor}.{version.Build}";
        ChecklistList.ItemsSource = (options.Checklist?.Invoke() ?? []).Select(r => new { r.Label, r.Value }).ToList();
        LaunchTitle.Text = options.PrimaryTitle;
        LaunchSubtitle.Text = options.PrimarySubtitle;

        if (!string.IsNullOrWhiteSpace(options.IconPackUri))
        {
            try
            {
                Icon = BitmapFrame.Create(new Uri(options.IconPackUri, UriKind.Absolute));
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
            {
            }
        }

        if (options.Companion?.Invoke() is { } companion)
            CompanionHost.Content = companion;

        if (!string.IsNullOrWhiteSpace(options.WatermarkText))
        {
            WatermarkText.Text = options.WatermarkText;
            WatermarkBar.Visibility = Visibility.Visible;
        }

        PilotWindowChrome.Attach(this, RootGrid, MinButton, null, CloseButton);

        LaunchTile.Click += async (_, _) => await LaunchAsync(null);
        if (options.LastServer?.Invoke() is { } last)
        {
            RejoinText.Text = $"Voltar ao último servidor · {last.GameName}";
            RejoinTile.ToolTip = $"Entra de novo no mesmo servidor de {last.GameName}";
            RejoinTile.Visibility = Visibility.Visible;
            RejoinTile.Click += async (_, _) => await LaunchAsync(last.Uri);
        }
        SettingsTile.Click += (_, _) => OpenSettingsAndClose(null);
        LibraryTile.Click += (_, _) => OpenSettingsAndClose("home");
        GitHubTile.Click += (_, _) => RecentGameCard.OpenUrl(options.RepositoryUrl + "/releases");
        AboutLink.Click += (_, _) => RecentGameCard.OpenUrl(options.RepositoryUrl + "#readme");
        FolderLink.Click += (_, _) =>
        {
            Directory.CreateDirectory(options.IsolatedFolder);
            Process.Start(new ProcessStartInfo { FileName = options.IsolatedFolder, UseShellExecute = true });
        };

        options.Monitor.SessionUpdated += OnSessionUpdated;
        Closed += (_, _) => options.Monitor.SessionUpdated -= OnSessionUpdated;
        Loaded += async (_, _) =>
        {
            _ = ShowUpdateNoticeAsync();
            if (options.AutoLaunch)
            {
                await LaunchAsync(options.AutoLaunchUri);
            }
        };
    }

    private async Task ShowUpdateNoticeAsync()
    {
        if (_options.CheckForUpdateAsync is null)
        {
            return;
        }

        try
        {
            if (await _options.CheckForUpdateAsync() is { } notice)
            {
                UpdateLinkText.Text = notice.Text;
                UpdateLink.ToolTip = notice.Url;
                UpdateLink.Click += (_, _) => RecentGameCard.OpenUrl(notice.Url);
                UpdateLink.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or TaskCanceledException or InvalidOperationException)
        {
        }
    }

    private void OpenSettingsAndClose(string? page)
    {
        _options.OpenSettings(page);
        Close();
    }

    private async Task LaunchAsync(string? uri)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        LaunchTile.IsEnabled = RejoinTile.IsEnabled = false;
        StatusPanel.Visibility = Visibility.Visible;
        var steps = new LaunchSteps();
        var clock = Stopwatch.StartNew();
        StepsText.Text = string.Empty;
        var ticker = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        ticker.Tick += (_, _) => StepsText.Text = steps.Describe(clock.Elapsed);
        ticker.Start();
        var progress = new Progress<(string Status, double Progress)>(p =>
        {
            steps.Report(p.Status, clock.Elapsed);
            StatusText.Text = p.Status;
            LaunchProgress.Value = p.Progress;
            PercentText.Text = $"{Math.Round(p.Progress * 100)}%";
            TaskbarProgress.Report(this, p.Progress);
        });

        try
        {
            await _options.LaunchAsync(uri, progress);
            _launched = true;
            _launchedAtUtc = DateTimeOffset.UtcNow;
            TaskbarProgress.Clear(this);
            if (!_options.NeedsBackgroundAfterLaunch())
            {
                Close();
                return;
            }

            StatusText.Text = _options.KeepsRunningInBackground
                ? "Roblox aberto. Pode fechar esta janela: o Discord continua mostrando o jogo."
                : "Roblox aberto. O Discord mostra o PilotStrap e o jogo enquanto esta janela estiver aberta.";
            LaunchTitle.Text = "Roblox em execução";
            LaunchSubtitle.Text = "Aguardando entrar em uma partida...";
            WindowState = WindowState.Minimized;
        }
        catch (Exception ex)
        {
            await System.Windows.Threading.Dispatcher.Yield(); // deixa passar o progresso pendente, senão ele cobre o erro
            TaskbarProgress.Error(this);
            StatusText.Text = _options.DescribeError?.Invoke(ex) ?? $"Falha ao iniciar: {ex.Message}";
            StepsText.Text = steps.Describe(clock.Elapsed, failed: true);
            LaunchTile.IsEnabled = RejoinTile.IsEnabled = true;
        }
        finally
        {
            ticker.Stop();
            _busy = false;
        }
    }

    private void OnSessionUpdated(ServerSessionInfo? session)
    {
        Dispatcher.InvokeAsync(() =>
        {
            var running = _options.Monitor.IsRobloxRunning;
            if (session is not null)
            {
                LaunchTitle.Text = "Em partida";
                LaunchSubtitle.Text = string.IsNullOrWhiteSpace(session.GameName) ? $"Place {session.PlaceId}" : session.GameName;
            }
            else if (running)
            {
                LaunchTitle.Text = "Roblox em execução";
                LaunchSubtitle.Text = "No menu do Roblox.";
            }

            if (!_launched)
            {
                if (!running && session is null)
                {
                    LaunchTitle.Text = _options.PrimaryTitle;
                    LaunchSubtitle.Text = _options.PrimarySubtitle;
                }

                return;
            }

            if (running)
            {
                _sawRobloxAfterLaunch = true;
            }
            else if (_sawRobloxAfterLaunch || DateTimeOffset.UtcNow - _launchedAtUtc > TimeSpan.FromMinutes(2))
            {
                // O Roblox fechou: encerra junto (como os outros bootstrappers), limpando o Discord.
                Close();
            }
        });
    }
}
