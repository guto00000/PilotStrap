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
    public string? WatermarkText { get; init; }
    public string? IconPackUri { get; init; }
    public required string IsolatedFolder { get; init; }
    public string RepositoryUrl { get; init; } = "https://github.com/guto00000/PilotStrap";

    /// <summary>Prepara e abre o Roblox (uri = deep link opcional). Deve usar os ganchos da edição.</summary>
    public required Func<string?, IProgress<(string Status, double Progress)>, Task> LaunchAsync { get; init; }

    /// <summary>Abre a janela de configurações (opcionalmente numa página).</summary>
    public required Action<string?> OpenSettings { get; init; }

    public required PresenceMonitor Monitor { get; init; }

    /// <summary>Launch automático ao abrir (ex.: link "Jogar" do site / protocolo roblox-player:).</summary>
    public bool AutoLaunch { get; init; }

    /// <summary>A edição continua rodando em segundo plano com o Roblox aberto (o Discord segue com a janela fechada).</summary>
    public bool KeepsRunningInBackground { get; init; }

    /// <summary>Opcional: procura versão nova do app. Devolve (texto do aviso, link da release) ou null.</summary>
    public Func<Task<(string Text, string Url)?>>? CheckForUpdateAsync { get; init; }
    public string? AutoLaunchUri { get; init; }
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
        _options = options;

        Title = options.WindowTitle;
        EditionText.Text = options.EditionLabel;
        var version = Assembly.GetEntryAssembly()?.GetName().Version;
        VersionText.Text = version is null ? "PilotStrap" : $"Versão {version.Major}.{version.Minor}.{version.Build}";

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

        if (!string.IsNullOrWhiteSpace(options.WatermarkText))
        {
            WatermarkText.Text = options.WatermarkText;
            WatermarkBar.Visibility = Visibility.Visible;
        }

        PilotWindowChrome.Attach(this, RootGrid, MinButton, null, CloseButton);

        LaunchTile.Click += async (_, _) => await LaunchAsync(null);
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
        LaunchTile.IsEnabled = false;
        StatusPanel.Visibility = Visibility.Visible;
        var progress = new Progress<(string Status, double Progress)>(p =>
        {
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
            StatusText.Text = _options.KeepsRunningInBackground
                ? "Roblox aberto. Pode fechar esta janela: o Discord continua mostrando o jogo."
                : "Roblox aberto. O Discord mostra o PilotStrap e o jogo enquanto esta janela estiver aberta.";
            LaunchTitle.Text = "Roblox em execução";
            LaunchSubtitle.Text = "Aguardando entrar em uma partida...";
            WindowState = WindowState.Minimized;
        }
        catch (Exception ex)
        {
            TaskbarProgress.Error(this);
            StatusText.Text = $"Falha ao iniciar: {ex.Message}";
            LaunchTile.IsEnabled = true;
        }
        finally
        {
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
                    LaunchTitle.Text = "Iniciar o Roblox";
                    LaunchSubtitle.Text = "Verifica a versão, aplica suas configurações e abre o jogo.";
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
