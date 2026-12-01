using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.Core.UI;
using PilotStrap.FreeStyle.Policy;
using PilotStrap.FreeStyle.ReShade;

namespace PilotStrap.FreeStyle;

/// <summary>Item da lista de shaders (chips) na página do ReShade.</summary>
public sealed class ShaderChoice
{
    public required string FileName { get; init; }
    public string DisplayName => Path.GetFileNameWithoutExtension(FileName);
    public bool IsSelected { get; set; }
}

public partial class MainWindow : Window
{
    private readonly IsolatedEnvironment _env;
    private readonly FreeStyleEditionPolicy _policy;
    private readonly LauncherConfig _config;
    private readonly ReShadeManager _reshade;
    private readonly PresenceMonitor _monitor;
    private bool _isBusy;
    private bool _suppressReShadeEvents;

    public MainWindow(
        IsolatedEnvironment env,
        FreeStyleEditionPolicy policy,
        LauncherConfig config,
        ReShadeManager reshade,
        PresenceMonitor monitor)
    {
        InitializeComponent();
        _env = env;
        _policy = policy;
        _config = config;
        _reshade = reshade;
        _monitor = monitor;

        PilotWindowChrome.Attach(this, RootGrid, MinButton, MaxButton, CloseButton);

        DiscordRpcCheck.IsChecked = _config.EnableDiscordRichPresence;
        SyncGbsCheck.IsChecked = _config.SyncGlobalBasicSettingsFps;
        GraySkyCheck.IsChecked = _config.UserCustomFlags.TryGetValue("FFlagDebugSkyGray", out var val)
                                 && string.Equals(val, "True", StringComparison.OrdinalIgnoreCase);
        DiscordAppIdBox.Text = _config.DiscordApplicationId ?? string.Empty;
        SelectFpsItem(_config.TargetFps);

        RefreshUiState();
        RefreshReShadeUi();
        RefreshRecentGames();
        ShowSession(_monitor.Current);

        _monitor.SessionUpdated += OnMonitorSessionUpdated;
        _monitor.HistoryChanged += OnMonitorHistoryChanged;
    }

    /// <summary>Abre direto numa página ("home", "graphics", "flags", "reshade", "discord", "audit").</summary>
    public void NavigateTo(string? page)
    {
        var target = page switch
        {
            "graphics" => NavGraphics,
            "flags" => NavFlags,
            "reshade" => NavReShade,
            "discord" => NavDiscord,
            "audit" => NavAudit,
            _ => NavHome
        };

        target.IsChecked = true;
        ApplyNavigation(target);
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        await PrepareClientAsync();
        await _monitor.RefreshNowAsync();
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

    private void SetBusyState(bool busy)
    {
        _isBusy = busy;
        LaunchButton.IsEnabled = !busy;
        PrepareButton.IsEnabled = !busy;
        ReShadeDownloadButton.IsEnabled = !busy;
    }

    private Progress<(string Status, double Progress)> CreateProgress() => new(p =>
    {
        StatusText.Text = p.Status;
        LaunchProgress.Value = p.Progress;
        PercentText.Text = $"{Math.Round(p.Progress * 100)}%";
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
        DiscordPreviewTag.Text = DiscordRichPresencePipe.GetEditionTag(EditionKind.FreeStyle);

        if (session is not null)
        {
            DiscordPreviewDetails.Text = string.IsNullOrWhiteSpace(session.GameName) ? $"Roblox (Place {session.PlaceId})" : session.GameName;
            DiscordPreviewState.Text = DiscordRichPresencePipe.FreeStyleState;
            DiscordPreviewImage.ImageSource = TryLoad(session.GameIconUrl);
        }
        else
        {
            var (details, state, _) = DiscordRichPresencePipe.GetPresenceForEdition(EditionKind.FreeStyle);
            DiscordPreviewDetails.Text = details;
            DiscordPreviewState.Text = state;
            DiscordPreviewImage.ImageSource = null;
        }

        if (!_config.EnableDiscordRichPresence)
        {
            DiscordStatusDot.Fill = (System.Windows.Media.Brush)FindResource("TextSubtleBrush");
            DiscordStatusText.Text = "Rich Presence desligado.";
        }
        else if (!_monitor.IsDiscordConnected)
        {
            DiscordStatusDot.Fill = (System.Windows.Media.Brush)FindResource("TextSubtleBrush");
            DiscordStatusText.Text = "Discord não encontrado (abra o app do Discord no PC).";
        }
        else
        {
            DiscordStatusDot.Fill = (System.Windows.Media.Brush)FindResource("MangoGoldBrush");
            DiscordStatusText.Text = session is null
                ? (_monitor.IsRobloxRunning ? "Conectado • no menu do Roblox" : "Conectado • aparece quando o Roblox abrir")
                : $"Conectado • {DiscordPreviewDetails.Text} via PilotStrap FREESTYLE";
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
        SectionReShade.Visibility = NavReShade.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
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

    private async void OnConfigSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        SaveAndApply();
        if (ReferenceEquals(sender, DiscordRpcCheck))
        {
            await _monitor.RefreshNowAsync();
            UpdateDiscordPreview(_monitor.Current);
        }
    }

    private void OnCopyJson(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(JsonPreviewBox.Text);
        StatusText.Text = "ClientAppSettings.json copiado para a área de transferência.";
    }

    private void OnOpenIsolatedFolder(object sender, RoutedEventArgs e) => OpenFolder(_env.RootDirectory);

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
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
            SaveAndApply();
            await RobloxBootstrapperRunner.LaunchAsync(
                _env, _policy, _config, launchUri, CreateProgress(), preLaunchHook: _reshade.PreLaunchAsync);
            await _monitor.RefreshNowAsync();
            StatusText.Text = _reshade.Settings.Enabled && _reshade.IsDllReady
                ? "Roblox iniciado em modo FreeStyle com ReShade (tecla Home abre o menu)."
                : "Roblox iniciado em modo FreeStyle.";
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

    // ===================== ReShade (exclusivo FreeStyle) =====================

    private void RefreshReShadeUi()
    {
        _suppressReShadeEvents = true;
        try
        {
            var status = _reshade.GetStatus();
            if (status.DllReady)
            {
                var hash = status.DllSha256 is { Length: >= 12 } h ? h[..12] : "?";
                ReShadeStatusText.Text = $"Versão {status.Version ?? "?"} pronta • {status.ShaderCount} shaders • SHA-256 {hash}…";
                ReShadeDownloadLabel.Text = "Atualizar ReShade";
            }
            else
            {
                ReShadeStatusText.Text = "Não baixado. O download vem direto de reshade.me (instalador oficial).";
                ReShadeDownloadLabel.Text = "Baixar ReShade";
            }

            ReShadeEnabledCheck.IsChecked = _reshade.Settings.Enabled && status.DllReady;

            var presets = _reshade.ListPresetFiles();
            ReShadePresetCombo.ItemsSource = presets;
            ReShadePresetCombo.SelectedItem = presets.FirstOrDefault(p =>
                string.Equals(p, _reshade.Settings.PresetFileName, StringComparison.OrdinalIgnoreCase));

            var shaders = _reshade.ListShaderFiles()
                .Select(fx => new ShaderChoice { FileName = fx })
                .ToList();
            ReShadeShaderList.ItemsSource = shaders;
            ReShadeShadersEmptyText.Visibility = shaders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ReShadeCreatePresetButton.IsEnabled = shaders.Count > 0;
        }
        finally
        {
            _suppressReShadeEvents = false;
        }
    }

    /// <summary>Aplica (ou remove) o ReShade já na versão instalada, sem esperar o próximo launch.</summary>
    private void SyncReShadeWithCurrentVersion()
    {
        if (string.IsNullOrWhiteSpace(_config.InstalledVersionHash))
        {
            return;
        }

        try
        {
            _reshade.PreLaunchAsync(_env.GetVersionDirectory(_config.InstalledVersionHash)).GetAwaiter().GetResult();
        }
        catch (IOException)
        {
            StatusText.Text = "Feche o Roblox para aplicar a mudança do ReShade (ela entra no próximo launch).";
        }
        catch (UnauthorizedAccessException)
        {
            StatusText.Text = "Sem permissão para alterar a pasta da versão; a mudança entra no próximo launch.";
        }
    }

    private async void OnReShadeDownload(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        SetBusyState(true);
        try
        {
            await _reshade.DownloadAsync(CreateProgress());
            SyncReShadeWithCurrentVersion();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao baixar o ReShade: {ex.Message}";
        }
        finally
        {
            SetBusyState(false);
            RefreshReShadeUi();
        }
    }

    private void OnReShadeEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressReShadeEvents || !IsLoaded)
        {
            return;
        }

        var wantEnabled = ReShadeEnabledCheck.IsChecked == true;
        if (wantEnabled && !_reshade.IsDllReady)
        {
            StatusText.Text = "Baixe o ReShade antes de ativar.";
            RefreshReShadeUi();
            return;
        }

        _reshade.SetEnabled(wantEnabled);
        SyncReShadeWithCurrentVersion();
        StatusText.Text = wantEnabled
            ? "ReShade ativado no FreeStyle (tecla Home abre o menu no jogo)."
            : "ReShade desativado e removido da pasta da versão.";
    }

    private void OnReShadePresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressReShadeEvents || !IsLoaded || ReShadePresetCombo.SelectedItem is not string preset)
        {
            return;
        }

        try
        {
            _reshade.SelectPreset(preset);
            SyncReShadeWithCurrentVersion();
            StatusText.Text = $"Preset do ReShade: {Path.GetFileNameWithoutExtension(preset)}.";
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException)
        {
            StatusText.Text = $"Não foi possível usar o preset: {ex.Message}";
            RefreshReShadeUi();
        }
    }

    private void OnImportReShadePreset(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importar preset do ReShade",
            Filter = "Preset do ReShade (*.ini)|*.ini",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var name = _reshade.ImportPreset(dialog.FileName);
            SyncReShadeWithCurrentVersion();
            StatusText.Text = $"Preset importado e selecionado: {Path.GetFileNameWithoutExtension(name)}.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = ex.Message;
        }

        RefreshReShadeUi();
    }

    private void OnCreateReShadePreset(object sender, RoutedEventArgs e)
    {
        var selected = (ReShadeShaderList.ItemsSource as IEnumerable<ShaderChoice> ?? Enumerable.Empty<ShaderChoice>())
            .Where(s => s.IsSelected)
            .Select(s => s.FileName)
            .ToList();

        try
        {
            _reshade.CreateCustomPreset(selected);
            SyncReShadeWithCurrentVersion();
            StatusText.Text = $"Preset personalizado criado com {selected.Count} shader(s) e selecionado.";
        }
        catch (InvalidOperationException ex)
        {
            StatusText.Text = ex.Message;
        }

        RefreshReShadeUi();
    }

    private void OnOpenReShadeFolder(object sender, RoutedEventArgs e) => OpenFolder(_reshade.RootDirectory);

    private void OnUninstallReShade(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            this,
            "Remover o ReShade de todas as versões do FreeStyle e apagar a DLL e os shaders baixados?\n\nSeus presets continuam na pasta Presets.",
            "Remover ReShade",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _reshade.Uninstall();
            StatusText.Text = "ReShade removido do PilotStrap FreeStyle.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Feche o Roblox e tente de novo: {ex.Message}";
        }

        RefreshReShadeUi();
    }
}
