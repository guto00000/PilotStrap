using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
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
        RefreshUiState();
        SyncDiscordPresence();
    }

    private void SyncDiscordPresence()
    {
        if (_config.EnableDiscordRichPresence)
        {
            _discordRpc ??= new DiscordRichPresencePipe();
            if (_discordRpc.TryConnect())
            {
                _discordRpc.UpdateEditionPresence(EditionKind.Leagues);
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _discordRpc?.Dispose();
        base.OnClosed(e);
    }

    private void RefreshUiState()
    {
        ActivePresetLabel.Text = $"Ativo: {PresetProfiles.GetPresetDisplayName(_config.SelectedPreset)}";
        AuditSummaryBox.Text = JsonSerializer.Serialize(_lastReport, new JsonSerializerOptions { WriteIndented = true });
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
            StatusText.Text = "Protocolo roblox-player: registrado para PilotStrap Leagues.";
        }
    }

    private void OnReadSession(object sender, RoutedEventArgs e)
    {
        var session = RobloxActivityWatcher.TryReadLatestSession();
        SessionInfoText.Text = session is null
            ? "Nenhuma sessão recente detectada em %localappdata%\\Roblox\\logs."
            : $"PlaceId: {session.PlaceId} | JobId: {session.JobId} | IP/UDMUX: {session.ServerIp}";
    }

    private async void OnLaunchRoblox(object sender, RoutedEventArgs e)
    {
        LaunchButton.IsEnabled = false;
        try
        {
            _config.EnableDiscordRichPresence = DiscordRpcCheck.IsChecked == true;
            _config.SyncGlobalBasicSettingsFps = SyncGbsCheck.IsChecked == true;
            ClientAppSettingsManager.SaveConfig(_env, _config);

            var progress = new Progress<(string Status, double Progress)>(p =>
            {
                StatusText.Text = p.Status;
                LaunchProgress.Value = p.Progress;
            });

            SyncDiscordPresence();

            await RobloxBootstrapperRunner.LaunchAsync(_env, _policy, _config, progress: progress);
            StatusText.Text = "Roblox iniciado com ClientAppSettings.json auditado.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao iniciar: {ex.Message}";
        }
        finally
        {
            LaunchButton.IsEnabled = true;
        }
    }
}
