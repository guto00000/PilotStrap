using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        SyncDiscordPresence();
    }

    private void SyncDiscordPresence()
    {
        if (_config.EnableDiscordRichPresence)
        {
            _discordRpc ??= new DiscordRichPresencePipe();
            if (_discordRpc.TryConnect())
            {
                _discordRpc.UpdateEditionPresence(EditionKind.FreeStyle);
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
            StatusText.Text = "Protocolo roblox-player: registrado para PilotStrap FreeStyle.";
        }
    }

    private async void OnLaunchRoblox(object sender, RoutedEventArgs e)
    {
        LaunchButton.IsEnabled = false;
        try
        {
            SaveAndApply();
            var progress = new Progress<(string Status, double Progress)>(p =>
            {
                StatusText.Text = p.Status;
                LaunchProgress.Value = p.Progress;
            });

            SyncDiscordPresence();

            await RobloxBootstrapperRunner.LaunchAsync(_env, _policy, _config, progress: progress);
            StatusText.Text = "Roblox iniciado em modo FreeStyle.";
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
