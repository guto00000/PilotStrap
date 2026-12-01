using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.Leagues.Security;

namespace PilotStrap.Leagues;

public partial class MainWindow : Window
{
    private readonly IsolatedEnvironment _env;
    private readonly LeaguesHardcodedPolicy _policy;
    private readonly LauncherConfig _config;
    private SanitizationReport _lastReport;
    private DiscordRichPresencePipe? _discordRpc;
    private DispatcherTimer? _activityTimer;
    private bool _isBusy;

    public MainWindow(
        IsolatedEnvironment env,
        LeaguesHardcodedPolicy policy,
        LauncherConfig config,
        SanitizationReport initialReport)
    {
        InitializeComponent();
        _env = env;
        _policy = policy;
        _config = config;
        _lastReport = initialReport;

        DiscordRpcCheck.IsChecked = _config.EnableDiscordRichPresence;
        SyncGbsCheck.IsChecked = _config.SyncGlobalBasicSettingsFps;
        DisableDpiCheck.IsChecked = _config.UserCustomFlags.TryGetValue("DFFlagDisableDPIScale", out var dpi)
                                    && string.Equals(dpi, "True", StringComparison.OrdinalIgnoreCase);

        RefreshUiState();
        SyncDiscordPresence(null);
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _activityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _activityTimer.Tick += async (_, _) => await RefreshLiveSessionAsync();
        _activityTimer.Start();

        await PrepareClientAsync();
        await RefreshLiveSessionAsync();
    }

    private void SetBusyState(bool busy)
    {
        _isBusy = busy;
        LaunchButton.IsEnabled = !busy;
        PrepareButton.IsEnabled = !busy;
    }

    private async Task<bool> PrepareClientAsync()
    {
        if (_isBusy)
        {
            return false;
        }

        SetBusyState(true);
        try
        {
            var progress = new Progress<(string Status, double Progress)>(p =>
            {
                StatusText.Text = p.Status;
                LaunchProgress.Value = p.Progress;
                PercentText.Text = $"{Math.Round(p.Progress * 100)}%";
            });

            await RobloxBootstrapperRunner.EnsurePreparedAsync(_env, _policy, _config, progress);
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

    private async Task RefreshLiveSessionAsync()
    {
        var session = await RobloxActivityWatcher.TryResolveLatestSessionAsync();
        if (session is null)
        {
            SessionInfoText.Text = "Nenhuma sessão ativa detectada em %localappdata%\\Roblox\\logs.";
        }
        else
        {
            var title = string.IsNullOrWhiteSpace(session.GameName) ? $"Place {session.PlaceId}" : session.GameName;
            SessionInfoText.Text = $"Jogo: {title} | PlaceId: {session.PlaceId} | JobId: {session.JobId} | IP: {session.ServerIp}";
        }

        SyncDiscordPresence(session);
    }

    private void SyncDiscordPresence(ServerSessionInfo? session)
    {
        if (_config.EnableDiscordRichPresence)
        {
            _discordRpc ??= new DiscordRichPresencePipe();
            if (_discordRpc.TryConnect())
            {
                _discordRpc.UpdateGameSessionPresence(EditionKind.Leagues, session);
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _activityTimer?.Stop();
        _discordRpc?.Dispose();
        base.OnClosed(e);
    }

    private void OnNavChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        SectionHome.Visibility = NavHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionGraphics.Visibility = NavGraphics.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionFlags.Visibility = NavFlags.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionDiscord.Visibility = NavDiscord.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionAudit.Visibility = NavAudit.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (sender is RadioButton rb && rb.Content is string title)
        {
            PageTitleText.Text = title;
        }
    }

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
        StatusText.Text = $"{PresetProfiles.GetPresetDisplayName(preset)} aplicado e sanitizado.";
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
        }
    }

    private void OnConfigSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        _config.EnableDiscordRichPresence = DiscordRpcCheck.IsChecked == true;
        _config.SyncGlobalBasicSettingsFps = SyncGbsCheck.IsChecked == true;
        ClientAppSettingsManager.SaveConfig(_env, _config);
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
        StatusText.Text = "Sanitização hard-coded concluída.";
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

    private async void OnReadSession(object sender, RoutedEventArgs e) => await RefreshLiveSessionAsync();
    private async void OnPrepareOnly(object sender, RoutedEventArgs e) => await PrepareClientAsync();

    private async void OnLaunchRoblox(object sender, RoutedEventArgs e)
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

            var progress = new Progress<(string Status, double Progress)>(p =>
            {
                StatusText.Text = p.Status;
                LaunchProgress.Value = p.Progress;
                PercentText.Text = $"{Math.Round(p.Progress * 100)}%";
            });

            await RobloxBootstrapperRunner.LaunchAsync(_env, _policy, _config, progress: progress);
            await RefreshLiveSessionAsync();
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
