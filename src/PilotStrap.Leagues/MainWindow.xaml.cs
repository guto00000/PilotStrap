using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.Core.UI;
using PilotStrap.Leagues.Security;

namespace PilotStrap.Leagues;

public partial class MainWindow : Window
{
    private readonly IsolatedEnvironment _env;
    private readonly LeaguesHardcodedPolicy _policy;
    private readonly LauncherConfig _config;
    private readonly PresenceMonitor _monitor;
    private SanitizationReport _lastReport;
    private bool _isBusy;

    private readonly SettingsNavigation _nav;

    /// <summary>Busca nas configurações (Ctrl+F).</summary>
    public SettingsSearch Search { get; }

    public MainWindow(
        IsolatedEnvironment env,
        LeaguesHardcodedPolicy policy,
        LauncherConfig config,
        SanitizationReport initialReport,
        PresenceMonitor monitor)
    {
        InitializeComponent();
        _env = env;
        _policy = policy;
        _config = config;
        _lastReport = initialReport;
        _monitor = monitor;

        PilotWindowChrome.Attach(this, RootGrid, MinButton, MaxButton, CloseButton);
        _nav = new SettingsNavigation(this, new[]
        {
            ("home", NavHome), ("graphics", NavGraphics), ("flags", NavFlags), ("discord", NavDiscord), ("audit", NavAudit)
        }, System.IO.Path.Combine(env.ConfigDirectory, "ui-state.json"), ApplyNavigation);
        Search = new SettingsSearch(this, SearchHost, new (string, RadioButton, FrameworkElement)[]
        {
            ("home", NavHome, SectionHome), ("graphics", NavGraphics, SectionGraphics), ("flags", NavFlags, SectionFlags),
            ("discord", NavDiscord, SectionDiscord), ("audit", NavAudit, SectionAudit)
        }, ApplyNavigation);

        DiscordRpcCheck.IsChecked = _config.EnableDiscordRichPresence;
        SyncGbsCheck.IsChecked = _config.SyncGlobalBasicSettingsFps;
        DisableDpiCheck.IsChecked = _config.UserCustomFlags.TryGetValue("DFFlagDisableDPIScale", out var dpi)
                                    && string.Equals(dpi, "True", StringComparison.OrdinalIgnoreCase);
        DiscordAppIdBox.Text = _config.DiscordApplicationId ?? string.Empty;
        SelectFpsItem(Math.Min(_config.TargetFps, LeaguesHardcodedPolicy.MaxFpsCap));

        RefreshUiState();
        RefreshRecentGames();
        ShowSession(_monitor.Current);

        _monitor.SessionUpdated += OnMonitorSessionUpdated;
        _monitor.HistoryChanged += OnMonitorHistoryChanged;
    }

    /// <summary>Abre direto numa página ("home", "graphics", "flags", "discord", "audit").</summary>
    public void NavigateTo(string? page)
    {
        page ??= _nav.LastPageKey;
        var target = page switch
        {
            "graphics" => NavGraphics,
            "flags" => NavFlags,
            "discord" => NavDiscord,
            "audit" => NavAudit,
            _ => NavHome
        };

        target.IsChecked = true;
        ApplyNavigation(target);
    }

    private void SelectFpsItem(int fps)
    {
        foreach (var item in FpsComboBox.Items.OfType<ComboBoxItem>())
        {
            if (int.TryParse(item.Content?.ToString(), out int value) && value == fps)
            {
                FpsComboBox.SelectedItem = item;
                return;
            }
        }
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        await PrepareClientAsync();
        await _monitor.RefreshNowAsync();
    }

    private void SetBusyState(bool busy)
    {
        _isBusy = busy;
        LaunchButton.IsEnabled = !busy;
        PrepareButton.IsEnabled = !busy;
    }

    private Progress<(string Status, double Progress)> CreateProgress() => new(p =>
    {
        StatusText.Text = p.Status;
        LaunchProgress.Value = p.Progress;
        PercentText.Text = $"{Math.Round(p.Progress * 100)}%";
        TaskbarProgress.Report(this, p.Progress);
    });

    private async Task<bool> PrepareClientAsync()
    {
        if (_isBusy)
        {
            return false;
        }

        SetBusyState(true);
        try
        {
            await RobloxBootstrapperRunner.EnsurePreparedAsync(_env, _policy, _config, CreateProgress());
            VersionStatusText.Text = $"Versão pronta e verificada: {_config.InstalledVersionHash}";
            RefreshUiState();
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao preparar pacotes: {ex.Message}";
            VersionStatusText.Text = "Instalação pendente — clique em Verificar Pacotes.";
            return false;
        }
        finally
        {
            SetBusyState(false);
        }
    }

    // ===================== Sessão, Discord e "Continuar jogando" =====================

    private void OnMonitorSessionUpdated(ServerSessionInfo? session) => Dispatcher.InvokeAsync(() => ShowSession(session));

    private void OnMonitorHistoryChanged() => Dispatcher.InvokeAsync(RefreshRecentGames);

    private void ShowSession(ServerSessionInfo? session)
    {
        if (session is null)
        {
            SessionInfoText.Text = _monitor.IsRobloxRunning
                ? "Roblox aberto, no menu (nenhuma partida)."
                : "Nenhuma partida ativa do Roblox no momento.";
        }
        else
        {
            var title = string.IsNullOrWhiteSpace(session.GameName) ? $"Place {session.PlaceId}" : session.GameName;
            SessionInfoText.Text = $"Jogo: {title} | PlaceId: {session.PlaceId} | JobId: {session.JobId} | IP: {session.ServerIp}";
        }

        UpdateDiscordPreview(session);
    }

    private void UpdateDiscordPreview(ServerSessionInfo? session)
    {
        var customId = !string.IsNullOrWhiteSpace(_config.DiscordApplicationId) && _config.DiscordApplicationId != DiscordRichPresencePipe.DefaultClientId;
        DiscordPreviewApp.Text = customId ? $"App personalizado ({_config.DiscordApplicationId})" : "Pilot strap";
        DiscordPreviewTag.Text = DiscordRichPresencePipe.GetEditionTag(EditionKind.Leagues);

        if (session is not null)
        {
            var game = string.IsNullOrWhiteSpace(session.GameName) ? $"Roblox (Place {session.PlaceId})" : session.GameName;
            DiscordPreviewDetails.Text = game;
            DiscordPreviewState.Text = DiscordRichPresencePipe.LeaguesState;
            DiscordPreviewImage.ImageSource = TryLoad(session.GameIconUrl);
        }
        else
        {
            var (details, state, _) = DiscordRichPresencePipe.GetPresenceForEdition(EditionKind.Leagues);
            DiscordPreviewDetails.Text = details;
            DiscordPreviewState.Text = state;
            DiscordPreviewImage.ImageSource = null;
        }

        if (!_config.EnableDiscordRichPresence)
        {
            DiscordStatusDot.Fill = (System.Windows.Media.Brush)FindResource("TextSubtleBrush");
            DiscordStatusText.Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush");
            DiscordStatusText.Text = "Rich Presence desligado.";
        }
        else if (!_monitor.IsDiscordConnected)
        {
            DiscordStatusDot.Fill = (System.Windows.Media.Brush)FindResource("TextSubtleBrush");
            DiscordStatusText.Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush");
            DiscordStatusText.Text = "Discord não encontrado (abra o app do Discord no PC).";
        }
        else
        {
            DiscordStatusDot.Fill = (System.Windows.Media.Brush)FindResource("MangoGoldBrush");
            DiscordStatusText.Foreground = (System.Windows.Media.Brush)FindResource("AmberAccentBrush");
            DiscordStatusText.Text = session is null
                ? (_monitor.IsRobloxRunning ? "Conectado • no menu do Roblox" : "Conectado • aparece quando o Roblox abrir")
                : $"Conectado • {DiscordPreviewDetails.Text} via PilotStrap LEAGUE";
        }
    }

    private static BitmapImage? TryLoad(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        return new BitmapImage(uri);
    }

    private void RefreshRecentGames()
    {
        var cards = _monitor.History.Items.Select(g => new RecentGameCard(g, PlayRecentGame)).ToList();
        RecentGamesList.ItemsSource = cards;
        RecentGamesEmptyText.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void PlayRecentGame(RecentGame game)
    {
        StatusText.Text = $"Abrindo {game.Name}...";
        await LaunchAsync(RecentGameCard.BuildLaunchUri(game.PlaceId));
    }

    private async void OnRefreshRecentGames(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "Atualizando \"Continuar jogando\" a partir dos logs do Roblox...";
        await Task.Run(() => _monitor.History.ImportFromRobloxLogsAsync());
        RefreshRecentGames();
        StatusText.Text = $"{_monitor.History.Items.Count} jogo(s) em \"Continuar jogando\".";
    }

    private void OnSaveDiscordAppId(object sender, RoutedEventArgs e)
    {
        var id = DiscordAppIdBox.Text.Trim();
        if (id.Length > 0 && (!ulong.TryParse(id, out _) || id.Length < 17))
        {
            StatusText.Text = "O Application ID do Discord é um número de 17 a 20 dígitos.";
            return;
        }

        _config.DiscordApplicationId = id.Length == 0 ? null : id;
        ClientAppSettingsManager.SaveConfig(_env, _config);
        PilotToast.Show(RootGrid, "Salvo — vale na próxima vez que o Roblox abrir", bottomOffset: 78);
        _monitor.ApplyDiscordApplicationId();
        UpdateDiscordPreview(_monitor.Current);
        StatusText.Text = id.Length == 0 ? "Usando o app oficial Pilot strap no Discord." : "Application ID do Discord salvo; reconectando o Rich Presence.";
    }

    private void OnOpenDiscordDevelopers(object sender, RoutedEventArgs e) =>
        RecentGameCard.OpenUrl("https://discord.com/developers/applications");

    protected override void OnClosed(EventArgs e)
    {
        _monitor.SessionUpdated -= OnMonitorSessionUpdated;
        _monitor.HistoryChanged -= OnMonitorHistoryChanged;
        base.OnClosed(e);
    }

    // ===================== Navegação =====================

    private void OnNavChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && sender is RadioButton rb)
        {
            ApplyNavigation(rb);
        }
    }

    private void ApplyNavigation(RadioButton selected)
    {
        SectionHome.Visibility = NavHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionGraphics.Visibility = NavGraphics.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionFlags.Visibility = NavFlags.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionDiscord.Visibility = NavDiscord.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionAudit.Visibility = NavAudit.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (selected.Content is string title)
        {
            PageTitleText.Text = title;
        }

        if (selected.Tag is string glyph)
        {
            PageIconText.Text = glyph;
        }

        _nav?.Remember(selected);
    }

    // ===================== Configurações =====================

    private void RefreshUiState()
    {
        ActivePresetLabel.Text = $"Ativo: {PresetProfiles.GetPresetDisplayName(_config.SelectedPreset)}";
        AuditSummaryBox.Text = JsonSerializer.Serialize(_lastReport, new JsonSerializerOptions { WriteIndented = true });
        if (File.Exists(_env.StagingClientAppSettingsPath))
        {
            JsonPreviewBox.Text = File.ReadAllText(_env.StagingClientAppSettingsPath);
        }
    }

    private void ApplyPreset(GraphicsPreset preset)
    {
        _config.SelectedPreset = preset;
        _config.EnableDiscordRichPresence = DiscordRpcCheck.IsChecked == true;
        _config.SyncGlobalBasicSettingsFps = SyncGbsCheck.IsChecked == true;
        ClientAppSettingsManager.SaveConfig(_env, _config);
        _lastReport = _policy.SanitizeAndPersist(_env, _config);
        RefreshUiState();
        PilotToast.Show(RootGrid, "Salvo — vale na próxima vez que o Roblox abrir", bottomOffset: 78);
        StatusText.Text = $"{PresetProfiles.GetPresetDisplayName(preset)} aplicado (travas da liga conferidas).";
    }

    private void OnSelectPerformance(object sender, RoutedEventArgs e) => ApplyPreset(GraphicsPreset.Performance);
    private void OnSelectCinema1(object sender, RoutedEventArgs e) => ApplyPreset(GraphicsPreset.Cinema1);
    private void OnSelectCinema2(object sender, RoutedEventArgs e) => ApplyPreset(GraphicsPreset.Cinema2);

    private void OnFpsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || FpsComboBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        if (int.TryParse(item.Content?.ToString(), out int fps))
        {
            _config.TargetFps = Math.Min(fps, LeaguesHardcodedPolicy.MaxFpsCap);
            ClientAppSettingsManager.SaveConfig(_env, _config);
            _lastReport = _policy.SanitizeAndPersist(_env, _config);
            RefreshUiState();
            PilotToast.Show(RootGrid, "Salvo — vale na próxima vez que o Roblox abrir", bottomOffset: 78);
        }
    }

    private async void OnConfigSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        _config.EnableDiscordRichPresence = DiscordRpcCheck.IsChecked == true;
        _config.SyncGlobalBasicSettingsFps = SyncGbsCheck.IsChecked == true;
        ClientAppSettingsManager.SaveConfig(_env, _config);
        PilotToast.Show(RootGrid, "Salvo — vale na próxima vez que o Roblox abrir", bottomOffset: 78);
        if (ReferenceEquals(sender, DiscordRpcCheck))
        {
            await _monitor.RefreshNowAsync();
            UpdateDiscordPreview(_monitor.Current);
        }
    }

    private void OnDpiSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        _config.UserCustomFlags["DFFlagDisableDPIScale"] = DisableDpiCheck.IsChecked == true ? "True" : "False";
        ClientAppSettingsManager.SaveConfig(_env, _config);
        _lastReport = _policy.SanitizeAndPersist(_env, _config, _config.UserCustomFlags);
        RefreshUiState();
        PilotToast.Show(RootGrid, "Salvo — vale na próxima vez que o Roblox abrir", bottomOffset: 78);
    }

    private void OnCopyJson(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(JsonPreviewBox.Text);
        StatusText.Text = "ClientAppSettings.json copiado para a área de transferência.";
    }

    private void OnRunSanitizeNow(object sender, RoutedEventArgs e)
    {
        _lastReport = _policy.SanitizeAndPersist(_env, _config);
        RefreshUiState();
        StatusText.Text = "Travas da liga aplicadas de novo.";
    }

    private void OnOpenIsolatedFolder(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = _env.RootDirectory,
            UseShellExecute = true
        });
    }

    private void OnRegisterProtocol(object sender, RoutedEventArgs e)
    {
        var exe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exe))
        {
            ProtocolHandlerRegistrar.RegisterRobloxPlayerProtocol(exe, _policy.EditionDisplayName);
            StatusText.Text = "Protocolos roblox-player: e roblox: registrados para PilotStrap Leagues.";
        }
    }

    private async void OnReadSession(object sender, RoutedEventArgs e) => await _monitor.RefreshNowAsync();
    private async void OnPrepareOnly(object sender, RoutedEventArgs e) => await PrepareClientAsync();
    private async void OnLaunchRoblox(object sender, RoutedEventArgs e) => await LaunchAsync(null);

    private async Task LaunchAsync(string? launchUri)
    {
        if (_isBusy)
        {
            return;
        }

        SetBusyState(true);
        try
        {
            _config.EnableDiscordRichPresence = DiscordRpcCheck.IsChecked == true;
            _config.SyncGlobalBasicSettingsFps = SyncGbsCheck.IsChecked == true;
            ClientAppSettingsManager.SaveConfig(_env, _config);

            await RobloxBootstrapperRunner.LaunchAsync(
                _env, _policy, _config, launchUri, CreateProgress(),
                preLaunchHook: (versionDir, _) => LeaguesClientIntegrityGuard.EnsureLaunchAllowedAsync(_env, versionDir));
            await _monitor.RefreshNowAsync();
            StatusText.Text = "Roblox iniciado com ClientAppSettings.json auditado.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao iniciar: {ex.Message}";
        }
        finally
        {
            SetBusyState(false);
        }
    }
}
