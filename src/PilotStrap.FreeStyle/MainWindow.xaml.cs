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
using PilotStrap.FreeStyle.Graphics;
using PilotStrap.FreeStyle.Overlay;
using PilotStrap.FreeStyle.Performance;
using PilotStrap.FreeStyle.Policy;
using PilotStrap.FreeStyle.ReShade;
using PilotStrap.FreeStyle.Updates;
using PilotStrap.FreeStyle.Play;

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
    private readonly FreeStyleFpsSettings _fps;
    private readonly FreeStyleVisualSettings _visual;
    private readonly FreeStyleLaunchPrep _prep;
    private readonly DldsrSession _dldsr;
    private readonly OverlayController _overlay;
    private readonly string? _gpuName;
    private bool _suppressRtxEvents;
    private readonly int _monitorHz;
    private bool _isBusy;
    private bool _suppressReShadeEvents;
    private bool _suppressFpsEvents;
    private readonly SettingsNavigation _nav;

    /// <summary>Busca nas configurações (Ctrl+F).</summary>
    public SettingsSearch Search { get; }

    public MainWindow(
        IsolatedEnvironment env,
        FreeStyleEditionPolicy policy,
        LauncherConfig config,
        ReShadeManager reshade,
        PresenceMonitor monitor,
        FreeStyleLaunchPrep prep,
        DldsrSession dldsr,
        OverlayController overlay)
    {
        InitializeComponent();
        _env = env;
        _policy = policy;
        _config = config;
        _reshade = reshade;
        _monitor = monitor;
        _prep = prep;
        _dldsr = dldsr;
        _overlay = overlay;
        _visual = FreeStyleVisualProfiles.Load(env, config.SelectedPreset);
        _gpuName = NvidiaTools.GetPrimaryGpuName();
        _fps = FpsPlanner.Load(env);
        _monitorHz = FpsPlanner.NormalizeRefreshRate(MonitorInfo.GetPrimaryRefreshRate());

        PilotWindowChrome.Attach(this, RootGrid, MinButton, MaxButton, CloseButton);
        _nav = new SettingsNavigation(this, new[]
        {
            ("home", NavHome), ("graphics", NavGraphics), ("flags", NavFlags), ("reshade", NavReShade),
            ("rtx", NavRtx), ("discord", NavDiscord), ("audit", NavAudit)
        }, System.IO.Path.Combine(env.ConfigDirectory, "ui-state.json"), ApplyNavigation);
        Search = new SettingsSearch(this, SearchHost, new (string, RadioButton, FrameworkElement)[]
        {
            ("home", NavHome, SectionHome), ("graphics", NavGraphics, SectionGraphics), ("flags", NavFlags, SectionFlags),
            ("reshade", NavReShade, SectionReShade), ("rtx", NavRtx, SectionRtx), ("discord", NavDiscord, SectionDiscord),
            ("audit", NavAudit, SectionAudit)
        }, ApplyNavigation);

        DiscordRpcCheck.IsChecked = _config.EnableDiscordRichPresence;
        SyncGbsCheck.IsChecked = _config.SyncGlobalBasicSettingsFps;
        GraySkyCheck.IsChecked = _config.UserCustomFlags.TryGetValue("FFlagDebugSkyGray", out var val)
                                 && string.Equals(val, "True", StringComparison.OrdinalIgnoreCase);
        DiscordAppIdBox.Text = _config.DiscordApplicationId ?? string.Empty;
        PopulateFpsChoices();
        RefreshRtxUi();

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
        page ??= _nav.LastPageKey;
        var target = page switch
        {
            "graphics" => NavGraphics,
            "flags" => NavFlags,
            "reshade" => NavReShade,
            "rtx" => NavRtx,
            "discord" => NavDiscord,
            "audit" => NavAudit,
            _ => NavHome
        };

        target.IsChecked = true;
        ApplyNavigation(target);
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _ = RefreshUpdateAsync(force: false);
        _ = RefreshAllowlistAsync();
        await PrepareClientAsync();
        await _monitor.RefreshNowAsync();
    }

    // ===================== Allowlist de FastFlags do Roblox =====================

    private async Task RefreshAllowlistAsync()
    {
        var allowlist = new LiveFlagAllowlist(_env);
        ShowAllowlistStatus(allowlist.Current());
        var snapshot = await allowlist.RefreshAsync();
        ShowAllowlistStatus(snapshot);
        try
        {
            _policy.SanitizeAndPersist(_env, _config); // aplica a lista nova, se mudou
            RefreshUiState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // arquivo travado agora: a lista nova entra no próximo salvar/launch
        }
    }

    private void ShowAllowlistStatus(AllowlistSnapshot snapshot)
    {
        AllowlistStatusText.Text = snapshot.Source == AllowlistSource.Live && snapshot.FetchedAtUtc is { } at
            ? $"Lista de flags aceitas pelo Roblox: {snapshot.Flags.Count} flags (conferida em {at.ToLocalTime():dd/MM HH:mm})."
            : $"Lista de flags aceitas pelo Roblox: {snapshot.Flags.Count} flags (lista interna; ainda não deu para conferir com o Roblox).";
    }

    // ===================== Atualizações (só aviso; nunca baixa sozinho) =====================

    private FreeStyleUpdate? _update;

    private async Task RefreshUpdateAsync(bool force)
    {
        var current = FreeStyleUpdateChecker.CurrentVersion;
        AppVersionTitle.Text = $"Versão {current}";
        CheckUpdateButton.IsEnabled = false;
        UpdateStatusText.Text = "Procurando atualizações...";
        try
        {
            _update = await new FreeStyleUpdateChecker(_env).CheckAsync(force);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }

        if (_update is null)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = "Você está na versão mais recente do FreeStyle.";
            return;
        }

        UpdateBanner.Visibility = Visibility.Visible;
        UpdateBannerTitle.Text = $"PilotStrap FreeStyle v{_update.Version} disponível";
        UpdateStatusText.Text = $"Versão nova: v{_update.Version}. Abra a página da release para baixar.";
        CheckUpdateButton.Content = "Abrir release";
    }

    private void OnOpenUpdate(object sender, RoutedEventArgs e)
    {
        if (_update is not null)
        {
            Process.Start(new ProcessStartInfo { FileName = _update.ReleaseUrl, UseShellExecute = true });
        }
    }

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        if (_update is not null)
        {
            OnOpenUpdate(sender, e);
            return;
        }

        await RefreshUpdateAsync(force: true);
    }

    // ===================== FPS (um único limite, sem oscilar) =====================

    private void PopulateFpsChoices()
    {
        _suppressFpsEvents = true;
        try
        {
            var choices = FpsPlanner.BuildChoices(_monitorHz);
            FpsComboBox.ItemsSource = choices;
            FpsComboBox.SelectedItem = choices.FirstOrDefault(c => c.Mode == _fps.Mode && (c.Mode != FpsMode.Fixed || c.Fps == _fps.FixedFps))
                                       ?? choices[0];
        }
        finally
        {
            _suppressFpsEvents = false;
        }
    }

    private string FpsShortLabel() => _fps.Mode switch
    {
        FpsMode.Unlimited => "Sem limite",
        FpsMode.Fixed => $"{_fps.FixedFps} FPS",
        _ => $"Automático ({_monitorHz} FPS)"
    };

    private string VisualShortLabel() => FreeStyleVisualProfiles.DisplayName(_visual.Preset);

    /// <summary>Destaca o card do visual em uso e atualiza os ajustes rápidos do Início.</summary>
    private void RefreshPresetAndQuickTiles()
    {
        var accent = (System.Windows.Media.Brush)FindResource("MangoGoldBrush");
        var normal = (System.Windows.Media.Brush)FindResource("BorderSubtleBrush");
        foreach (var (preset, card, button) in new[]
                 {
                     (FreeStyleVisualPreset.Performance, PresetPerformanceCard, PresetPerformanceButton),
                     (FreeStyleVisualPreset.Balanced, PresetCinema1Card, PresetCinema1Button),
                     (FreeStyleVisualPreset.Cinema, PresetCinema2Card, PresetCinema2Button),
                     (FreeStyleVisualPreset.CinemaPlus, PresetCinemaPlusCard, PresetCinemaPlusButton)
                 })
        {
            var active = _visual.Preset == preset;
            card.BorderBrush = active ? accent : normal;
            card.BorderThickness = new Thickness(active ? 2 : 1);
            button.Content = active ? "✓ Em uso" : "Usar este";
            button.IsEnabled = !active;
        }

        QuickFpsText.Text = FpsShortLabel();
        QuickVisualText.Text = VisualShortLabel();
        QuickReShadeText.Text = !_reshade.IsDllReady
            ? "Não instalado"
            : _reshade.Settings.Enabled
                ? $"Ligado • {Path.GetFileNameWithoutExtension(_reshade.Settings.PresetFileName).Replace("PilotStrap - ", string.Empty)}"
                : "Desligado";
        FpsExplainText.Text = FpsPlanner.Describe(_fps, _monitorHz);
    }

    private void OnQuickFps(object sender, RoutedEventArgs e) => NavigateTo("graphics");
    private void OnQuickVisual(object sender, RoutedEventArgs e) => NavigateTo("graphics");
    private void OnQuickReShade(object sender, RoutedEventArgs e) => NavigateTo("reshade");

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
            StatusText.Text = SaveErrors.IsFileProblem(ex) ? SaveErrors.Describe(ex) : $"Falha ao preparar pacotes: {ex.Message}";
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
        var cards = _monitor.History.Items.Select(g => new RecentGameCard(g, PlayRecentGame, RejoinGame)).ToList();
        RecentGamesList.ItemsSource = cards;
        RecentGamesEmptyText.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        _rejoinTarget = RejoinPlanner.PickLastServer(_monitor.History.Items);
        RejoinCard.Visibility = _rejoinTarget is null ? Visibility.Collapsed : Visibility.Visible;
        if (_rejoinTarget is not null)
        {
            var name = string.IsNullOrWhiteSpace(_rejoinTarget.Name) ? $"Place {_rejoinTarget.PlaceId}" : _rejoinTarget.Name;
            RejoinDescText.Text = $"{name} • {_rejoinTarget.LastJoinedUtc.ToLocalTime():dd/MM HH:mm}";
        }
    }

    private RecentGame? _rejoinTarget;

    private void OnRejoinLastServer(object sender, RoutedEventArgs e)
    {
        if (_rejoinTarget is not null)
        {
            RejoinGame(_rejoinTarget);
        }
    }

    private async void RejoinGame(RecentGame game)
    {
        var uri = RejoinPlanner.BuildRejoinUri(game.PlaceId, game.LastJobId);
        if (uri is null)
        {
            return;
        }

        StatusText.Text = $"Voltando ao servidor de {game.Name}...";
        await LaunchAsync(uri);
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
        if (!TrySave(() => ClientAppSettingsManager.SaveConfig(_env, _config)))
        {
            return;
        }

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
        SectionRtx.Visibility = NavRtx.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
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

    private void RefreshUiState()
    {
        ActivePresetLabel.Text = $"{VisualShortLabel()} • {FpsShortLabel()}";
        if (File.Exists(_env.StagingClientAppSettingsPath))
        {
            JsonPreviewBox.Text = File.ReadAllText(_env.StagingClientAppSettingsPath);
        }

        RefreshPresetAndQuickTiles();
    }

    /// <summary>Salva e aplica. Com arquivo travado (antivírus, Roblox aberto) mostra o aviso e devolve false, sem fechar o app.</summary>
    private bool SaveAndApply(bool announce = true) => TrySave(() =>
    {
        _config.EnableDiscordRichPresence = DiscordRpcCheck.IsChecked == true;
        _config.SyncGlobalBasicSettingsFps = SyncGbsCheck.IsChecked == true;
        ClientAppSettingsManager.SaveConfig(_env, _config);
        _policy.SanitizeAndPersist(_env, _config);
        RefreshUiState();
    }, announce);

    /// <param name="announce">Mostra o aviso "Salvo" (falso em gravações que o jogador não pediu: desfazer, launch).</param>
    private bool TrySave(Action save, bool announce = true)
    {
        try
        {
            save();
            if (announce)
            {
                PilotToast.Show(RootGrid, SavedToastText);
            }

            return true;
        }
        catch (Exception ex) when (SaveErrors.IsFileProblem(ex))
        {
            StatusText.Text = SaveErrors.Describe(ex);
            PilotToast.Show(RootGrid, "Não deu para salvar — veja o aviso na barra de baixo", isError: true);
            return false;
        }
    }

    public const string SavedToastText = "Salvo — vale na próxima vez que o Roblox abrir";

    private void SelectVisual(FreeStyleVisualPreset preset)
    {
        var (oldPreset, oldCorePreset) = (_visual.Preset, _config.SelectedPreset);
        _visual.Preset = preset;
        _config.SelectedPreset = FreeStyleVisualProfiles.ToCorePreset(preset);
        if (!TrySave(() => FreeStyleVisualProfiles.Save(_env, _visual)) || !SaveAndApply())
        {
            // não salvou: volta ao que está no disco, senão o próximo save gravaria um visual que o jogador não viu aplicado
            (_visual.Preset, _config.SelectedPreset) = (oldPreset, oldCorePreset);
            TrySave(() => FreeStyleVisualProfiles.Save(_env, _visual), announce: false);
            return;
        }

        RefreshRtxUi();

        var extra = preset != FreeStyleVisualPreset.CinemaPlus
            ? string.Empty
            : !NvidiaTools.IsNvidia(_gpuName)
                ? " Sem placa NVIDIA: o DLDSR fica de fora."
                : _visual.UseDldsr && DldsrModeCombo.Items.Count > 0
                    ? " O DLDSR liga quando o Roblox abrir."
                    : " Ligue o DLDSR na página RTX da NVIDIA para a imagem ficar mais nítida.";
        StatusText.Text = $"Visual {FreeStyleVisualProfiles.DisplayName(preset)} aplicado. Vale na próxima vez que o Roblox abrir.{extra}";
    }

    private void OnSelectPerformance(object sender, RoutedEventArgs e) => SelectVisual(FreeStyleVisualPreset.Performance);
    private void OnSelectCinema1(object sender, RoutedEventArgs e) => SelectVisual(FreeStyleVisualPreset.Balanced);
    private void OnSelectCinema2(object sender, RoutedEventArgs e) => SelectVisual(FreeStyleVisualPreset.Cinema);
    private void OnSelectCinemaPlus(object sender, RoutedEventArgs e) => SelectVisual(FreeStyleVisualPreset.CinemaPlus);

    // ===================== RTX da NVIDIA (DLDSR + filtros do driver; nada é injetado) =====================

    private sealed record DldsrChoice(string Label, DisplayModeInfo Mode)
    {
        public override string ToString() => Label;
    }

    private void RefreshRtxUi()
    {
        _suppressRtxEvents = true;
        try
        {
            var nvidia = NvidiaTools.IsNvidia(_gpuName);
            GpuNameText.Text = string.IsNullOrWhiteSpace(_gpuName) ? "Placa de vídeo não identificada" : _gpuName;
            GpuStatusText.Text = NvidiaTools.IsRtx(_gpuName)
                ? "Placa RTX: DLDSR, RTX Dynamic Vibrance e RTX HDR disponíveis pelo driver da NVIDIA."
                : nvidia
                    ? "Placa NVIDIA sem RTX: o DLDSR precisa de uma RTX; o DSR comum ainda funciona."
                    : "Esta página é para placas NVIDIA. Os visuais do PilotStrap continuam funcionando normalmente.";

            var native = DisplayModes.GetCurrent();
            var superModes = native is null || !nvidia
                ? Array.Empty<DisplayModeInfo>()
                : DisplayModes.FindSuperResolutionModes(DisplayModes.GetAll(), native);

            // Se o DLDSR estiver ativo agora, a resolução "atual" já é a maior: mostra o estado em vez de recalcular.
            var choices = superModes.Select(m => new DldsrChoice(m.Describe(native!), m)).ToList();
            DldsrModeCombo.ItemsSource = choices;
            var picked = native is null ? null : FreeStyleLaunchPrep.ResolveDldsrMode(_visual, superModes, native);
            DldsrModeCombo.SelectedItem = choices.FirstOrDefault(c => c.Mode == picked);
            DldsrModeCombo.IsEnabled = choices.Count > 0;
            DldsrToggle.IsChecked = _visual.UseDldsr;

            DldsrStatusText.Text = _dldsr.IsActive
                ? "Ativo agora: o Windows está na resolução DLDSR e volta sozinho quando o Roblox fechar."
                : !nvidia
                    ? "Precisa de uma placa NVIDIA."
                    : choices.Count == 0
                        ? "Nenhuma resolução DLDSR ligada no driver ainda. Siga o passo \"Ligar o DLDSR no driver\" abaixo."
                        : $"Disponível: {string.Join(", ", choices.Select(c => c.Label))}. Recomendado: 2,25x.";

            var usingPlus = _visual.Preset == FreeStyleVisualPreset.CinemaPlus;
            UseCinemaPlusLabel.Text = usingPlus ? "✓ Cinema ++ em uso" : "Usar Cinema ++";
            UseCinemaPlusButton.IsEnabled = !usingPlus;
        }
        finally
        {
            _suppressRtxEvents = false;
        }
    }

    private void OnDldsrModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressRtxEvents || !IsLoaded || DldsrModeCombo.SelectedItem is not DldsrChoice choice)
        {
            return;
        }

        var (oldW, oldH) = (_visual.DldsrWidth, _visual.DldsrHeight);
        _visual.DldsrWidth = choice.Mode.Width;
        _visual.DldsrHeight = choice.Mode.Height;
        if (!TrySave(() => FreeStyleVisualProfiles.Save(_env, _visual)))
        {
            (_visual.DldsrWidth, _visual.DldsrHeight) = (oldW, oldH);
            var message = StatusText.Text;
            RefreshRtxUi();
            StatusText.Text = message;
            return;
        }

        StatusText.Text = $"DLDSR do Cinema ++: {choice.Label}.";
    }

    private void OnDldsrToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressRtxEvents || !IsLoaded)
        {
            return;
        }

        _visual.UseDldsr = DldsrToggle.IsChecked == true;
        if (!TrySave(() => FreeStyleVisualProfiles.Save(_env, _visual)))
        {
            _visual.UseDldsr = !_visual.UseDldsr;
            var message = StatusText.Text;
            RefreshRtxUi(); // o toggle volta para o que está salvo
            StatusText.Text = message;
            return;
        }

        if (!_visual.UseDldsr)
        {
            _dldsr.End();
        }

        RefreshRtxUi();
        StatusText.Text = _visual.UseDldsr ? "DLDSR ligado para o Cinema ++." : "DLDSR desligado; a resolução do Windows não será trocada.";
    }

    private void OnRefreshDldsr(object sender, RoutedEventArgs e)
    {
        RefreshRtxUi();
        StatusText.Text = "Resoluções do driver verificadas de novo.";
    }

    private void OnOpenNvidiaControlPanel(object sender, RoutedEventArgs e)
    {
        try
        {
            NvidiaTools.OpenNvidiaControlPanel();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            StatusText.Text = "Não encontrei o Painel de Controle NVIDIA. Instale pela Microsoft Store ou pelo driver da NVIDIA.";
        }
    }

    private void OnOpenNvidiaApp(object sender, RoutedEventArgs e)
    {
        try
        {
            NvidiaTools.OpenNvidiaApp();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            StatusText.Text = "Não consegui abrir o NVIDIA App.";
        }
    }

    private void OnFpsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFpsEvents || !IsLoaded || FpsComboBox.SelectedItem is not FpsChoice choice)
        {
            return;
        }

        var (oldMode, oldFixed, oldTarget) = (_fps.Mode, _fps.FixedFps, _config.TargetFps);
        _fps.Mode = choice.Mode;
        if (choice.Mode == FpsMode.Fixed)
        {
            _fps.FixedFps = choice.Fps;
        }

        _config.TargetFps = FpsPlanner.ResolveTarget(_fps, _monitorHz);
        if (!TrySave(() => FpsPlanner.Save(_env, _fps)) || !SaveAndApply())
        {
            (_fps.Mode, _fps.FixedFps, _config.TargetFps) = (oldMode, oldFixed, oldTarget);
            TrySave(() => FpsPlanner.Save(_env, _fps), announce: false);
            PopulateFpsChoices(); // a lista volta para o limite salvo
            return;
        }

        StatusText.Text = $"FPS: {FpsShortLabel()}. Vale na próxima vez que o Roblox abrir.";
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
            SaveAndApply(announce: false);
            await RobloxBootstrapperRunner.LaunchAsync(
                _env, _policy, _config, launchUri, CreateProgress(), preLaunchHook: _prep.PrepareAsync);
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
                ReShadeStatusText.Text = "Não baixado. Baixa o ReShade oficial (reshade.me) e os efeitos SweetFX e prod80.";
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

        RefreshPresetAndQuickTiles();
    }

    /// <summary>
    /// Aplica a mudança do ReShade na hora: limpa o dxgi.dll antigo da pasta do Roblox (se existir) e liga, desliga
    /// ou reinicia o overlay (que lê o preset ao abrir) quando o Roblox já está aberto.
    /// </summary>
    private void SyncReShadeWithCurrentVersion()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_config.InstalledVersionHash))
            {
                _reshade.PreLaunchAsync(_env.GetVersionDirectory(_config.InstalledVersionHash)).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "Não consegui limpar a pasta da versão agora; tento de novo no próximo launch.";
        }

        if (!_reshade.Settings.Enabled || !_reshade.IsOverlayReady)
        {
            _overlay.Stop();
        }
        else if (_monitor.IsRobloxRunning)
        {
            _ = _overlay.RestartAsync();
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
            ? _monitor.IsRobloxRunning
                ? "ReShade ligado: o overlay já está abrindo sobre o Roblox (Home abre o menu)."
                : "ReShade ligado: o overlay abre junto com o Roblox (Home abre o menu)."
            : "ReShade desligado: o overlay foi fechado.";
        RefreshPresetAndQuickTiles();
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
            RefreshPresetAndQuickTiles();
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
            _overlay.Stop();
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
