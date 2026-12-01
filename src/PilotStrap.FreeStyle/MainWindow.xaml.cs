using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.FreeStyle.Policy;

namespace PilotStrap.FreeStyle;

public partial class MainWindow : Window
{
    private readonly IsolatedEnvironment _env;
    private readonly FreeStyleEditionPolicy _policy;
    private readonly LauncherConfig _config;
    private DiscordRichPresencePipe? _discordRpc;
    private DispatcherTimer? _activityTimer;
    private bool _isBusy;

    public MainWindow(
        IsolatedEnvironment env,
        FreeStyleEditionPolicy policy,
        LauncherConfig config)
    {
        InitializeComponent();
        _env = env;
        _policy = policy;
        _config = config;

        DiscordRpcCheck.IsChecked = _config.EnableDiscordRichPresence;
        SyncGbsCheck.IsChecked = _config.SyncGlobalBasicSettingsFps;
        GraySkyCheck.IsChecked = _config.UserCustomFlags.TryGetValue("FFlagDebugSkyGray", out var val)
                                 && string.Equals(val, "True", StringComparison.OrdinalIgnoreCase);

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
                _discordRpc.UpdateGameSessionPresence(EditionKind.FreeStyle, session);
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
        ActivePresetLabel.Text = $"Ativo: {PresetProfiles.GetPresetDisplayName(_config.SelectedPreset)} • {_config.TargetFps} FPS";
        if (File.Exists(_env.StagingClientAppSettingsPath))
        {
            JsonPreviewBox.Text = File.ReadAllText(_env.StagingClientAppSettingsPath);
        }
    }

    private void SaveAndApply()
    {
        _config.EnableDiscordRichPresence = DiscordRpcCheck.IsChecked == true;
        _config.SyncGlobalBasicSettingsFps = SyncGbsCheck.IsChecked == true;
        ClientAppSettingsManager.SaveConfig(_env, _config);
        _policy.SanitizeAndPersist(_env, _config);
        RefreshUiState();
    }

    private void OnSelectPerformance(object sender, RoutedEventArgs e)
    {
        _config.SelectedPreset = GraphicsPreset.Performance;
        SaveAndApply();
        StatusText.Text = "Modo Performance aplicado (FreeStyle).";
    }

    private void OnSelectCinema1(object sender, RoutedEventArgs e)
    {
        _config.SelectedPreset = GraphicsPreset.Cinema1;
        SaveAndApply();
        StatusText.Text = "Modo Cinema 1 aplicado (FreeStyle).";
    }

    private void OnSelectCinema2(object sender, RoutedEventArgs e)
    {
        _config.SelectedPreset = GraphicsPreset.Cinema2;
        SaveAndApply();
        StatusText.Text = "Modo Cinema 2 aplicado (FreeStyle).";
    }

    private void OnFpsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || FpsComboBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        if (int.TryParse(item.Content?.ToString(), out int fps))
        {
            _config.TargetFps = fps;
            SaveAndApply();
            StatusText.Text = $"Limite de FPS ajustado para {fps} FPS.";
        }
    }

    private void OnExtraVisualChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        _config.UserCustomFlags["FFlagDebugSkyGray"] = GraySkyCheck.IsChecked == true ? "True" : "False";
        SaveAndApply();
    }

    private void OnConfigSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        SaveAndApply();
    }

    private void OnCopyJson(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(JsonPreviewBox.Text);
        StatusText.Text = "ClientAppSettings.json copiado para a área de transferência.";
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
            StatusText.Text = "Protocolos roblox-player: e roblox: registrados para PilotStrap FreeStyle.";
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
            SaveAndApply();
            var progress = new Progress<(string Status, double Progress)>(p =>
            {
                StatusText.Text = p.Status;
                LaunchProgress.Value = p.Progress;
                PercentText.Text = $"{Math.Round(p.Progress * 100)}%";
            });

            await RobloxBootstrapperRunner.LaunchAsync(_env, _policy, _config, progress: progress);
            await RefreshLiveSessionAsync();
            StatusText.Text = "Roblox iniciado em modo FreeStyle.";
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
