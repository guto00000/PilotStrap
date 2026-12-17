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
using PilotStrap.FreeStyle.Studio;

namespace PilotStrap.FreeStyle;

/// <summary>Item da lista de shaders (chips) na página do ReShade.</summary>
public sealed class ShaderChoice
{
    public required string FileName { get; init; }
    public string DisplayName => Path.GetFileNameWithoutExtension(FileName);
    public bool IsSelected { get; set; }
}

/// <summary>Linha da tabela do editor de flags: tudo que vai para o Roblox, com a origem de cada valor.</summary>
public sealed record CustomFlagRow(string Name, string Value, string Note, string Origin, bool IsMine,
    System.Windows.Media.Brush OriginBackground, System.Windows.Media.Brush OriginForeground)
{
    public Visibility NoteVisibility => Note.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility RemoveVisibility => IsMine ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EditVisibility => Origin == "FPS" ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>Linha de um ajuste de flags (lista ou switch).</summary>
public sealed class FlagTweakRow
{
    public required FlagTweak Tweak { get; init; }
    public required IReadOnlyList<string> Labels { get; init; }
    public required int SelectedIndex { get; init; }
    public bool IsOn => SelectedIndex == 1;
    public string Icon => Tweak.Icon;
    public string Title => Tweak.Title;
    public string Description => Tweak.Description;
    public string ChipText => SelectedIndex >= Tweak.Choices.Count || SelectedIndex < 0 ? "Personalizado" : "Alterado";
    public Visibility ChipVisibility => SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ComboVisibility => Tweak.IsToggle ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ToggleVisibility => Tweak.IsToggle ? Visibility.Visible : Visibility.Collapsed;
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
        GlassBackdrop.Enable(this, windowAlpha: 0x55); // transparente; os cards de vidro seguram o texto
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
            ("home", NavHome), ("flags", NavFlags), ("reshade", NavReShade), ("graphics", NavGraphics), ("studio", NavStudio)
        }, System.IO.Path.Combine(env.ConfigDirectory, "ui-state.json"), ApplyNavigation);
        Search = new SettingsSearch(this, SearchHost, new (string, RadioButton, FrameworkElement)[]
        {
            ("home", NavHome, SectionHome), ("discord", NavHome, SectionDiscord), ("audit", NavHome, SectionAudit),
            ("flags", NavFlags, SectionFlags), ("mods", NavReShade, SectionMods), ("reshade", NavReShade, SectionReShade), ("rtx", NavReShade, SectionRtx),
            ("graphics", NavGraphics, SectionGraphics), ("studio", NavStudio, SectionStudio)
        }, ApplyNavigation);

        DiscordRpcCheck.IsChecked = _config.EnableDiscordRichPresence;
        DiscordShowGameCheck.IsChecked = _config.DiscordShowGame;
        DiscordJoinButtonCheck.IsChecked = _config.DiscordShowJoinButton;
        DiscordJoinButtonCheck.IsEnabled = _config.DiscordShowGame;
        SyncGbsCheck.IsChecked = _config.SyncGlobalBasicSettingsFps;
        CleanLogsCheck.IsChecked = _config.RobloxLogRetentionDays > 0;
        CleanTempCheck.IsChecked = _config.ClearRobloxTempBeforeLaunch;
        PredownloadCheck.IsChecked = _config.PredownloadRoblox;
        ZeroMsCheck.IsChecked = _config.ZeroMsMode;
        ServerNoticeCheck.IsChecked = _config.ShowServerNotice;
        ServerCityCheck.IsChecked = _config.EnableServerRegionTelemetry;
        RefreshModTexts();
        // O switch antigo gravava "False" para desligado; agora desligado = não gravar (o Roblox já é False).
        if (_config.UserCustomFlags.TryGetValue("FFlagDebugSkyGray", out var oldSky) && oldSky.Equals("False", StringComparison.OrdinalIgnoreCase))
        {
            _config.UserCustomFlags.Remove("FFlagDebugSkyGray");
        }

        GraySkyCheck.IsChecked = _config.UserCustomFlags.TryGetValue("FFlagDebugSkyGray", out var val)
                                 && string.Equals(val, "True", StringComparison.OrdinalIgnoreCase);
        DiscordAppIdBox.Text = _config.DiscordApplicationId ?? string.Empty;
        PopulateFpsChoices();
        AddUndoButtons();
        RefreshRtxUi();

        RefreshUiState();
        RefreshCustomFlags();
        RefreshIntegrations();
        RefreshStudioUi();
        RefreshReShadeUi();
        RefreshRecentGames();
        ShowSession(_monitor.Current);

        _monitor.SessionUpdated += OnMonitorSessionUpdated;
        _monitor.HistoryChanged += OnMonitorHistoryChanged;
        _ = _monitor.RefreshHistoryAsync();
    }

    /// <summary>Abre direto numa aba ("home", "flags", "reshade"/"rtx" = Visual e mods, "graphics" = Otimização; "discord"/"audit" ficam na Geral).</summary>
    public void NavigateTo(string? page)
    {
        page ??= _nav.LastPageKey;
        var target = page switch
        {
            "graphics" => NavGraphics,
            "flags" => NavFlags,
            "studio" => NavStudio,
            "reshade" or "rtx" => NavReShade,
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
        var before = allowlist.Current();
        _allowlist = before;
        ShowAllowlistStatus(before);
        var snapshot = await allowlist.RefreshAsync();
        _allowlist = snapshot;
        ShowAllowlistStatus(snapshot);
        RefreshCustomFlags();
        if (snapshot.Source == before.Source && snapshot.FetchedAtUtc == before.FetchedAtUtc)
        {
            return; // mesma lista: nada a regravar
        }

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
        AllowlistChipText.Text = snapshot.Source == AllowlistSource.Live
            ? $"{snapshot.Flags.Count} flags aceitas · lista do Roblox"
            : $"{snapshot.Flags.Count} flags aceitas · lista interna";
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
            await _prep.Predownloader.StopAsync();
            await RobloxBootstrapperRunner.EnsurePreparedAsync(_env, _policy, _config, CreateProgress());
            VersionStatusText.Text = $"Versão pronta e verificada: {_config.InstalledVersionHash}";
            RefreshUiState();
            return true;
        }
        catch (Exception ex)
        {
            ErrorReport.Write(_env, ex);
            await System.Windows.Threading.Dispatcher.Yield(); // deixa passar o progresso pendente, senão ele cobre o erro
            StatusText.Text = LaunchErrors.Describe(ex);
            VersionStatusText.Text = "Instalação pendente — clique em Verificar Pacotes.";
            return false;
        }
        finally
        {
            SetBusyState(false);
        }
    }

    // ===================== Sessão, Discord e "Continuar jogando" =====================

    private void OnClearPlayTime(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Apagar o tempo jogado de todos os jogos? Não dá para desfazer. Os favoritos e os jogos recentes continuam na lista.", "Tempo jogado",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
        {
            TrySave(_monitor.History.ClearPlayTime);
            RefreshRecentGames();
        }
    }

    private void OnMonitorSessionUpdated(ServerSessionInfo? session) => Dispatcher.InvokeAsync(() => ShowSession(session));

    private void OnMonitorHistoryChanged() => Dispatcher.InvokeAsync(() =>
    {
        RefreshRecentGames();
        if (!IntegrationsList.IsKeyboardFocusWithin)
        {
            RefreshIntegrations(); // jogo novo aparece em "em qual jogo abrir"; no meio de uma edição, fica para depois
        }

        if (!GameFlagCombo.IsKeyboardFocusWithin && !GameProfileCombo.IsKeyboardFocusWithin)
        {
            RefreshGameProfiles();
        }
    });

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
            SessionInfoText.Text = $"Jogo: {title} | PlaceId: {session.PlaceId} | JobId: {session.JobId} | IP: {session.ServerIp}{(session.ServerLocation is { } where ? $" ({where})" : "")}";
        }

        UpdateDiscordPreview(session);
    }

    private void UpdateDiscordPreview(ServerSessionInfo? session)
    {
        var customId = !string.IsNullOrWhiteSpace(_config.DiscordApplicationId) && _config.DiscordApplicationId != DiscordRichPresencePipe.DefaultClientId;
        DiscordPreviewApp.Text = customId ? $"App personalizado ({_config.DiscordApplicationId})" : "Pilot strap";
        DiscordPreviewTag.Text = DiscordRichPresencePipe.GetEditionTag(EditionKind.FreeStyle);

        DiscordPreviewJoinButton.Visibility = _config.DiscordShowGame && _config.DiscordShowJoinButton ? Visibility.Visible : Visibility.Collapsed;
        DiscordPreviewPageButton.Visibility = _config.DiscordShowGame ? Visibility.Visible : Visibility.Collapsed;
        if (session is not null)
        {
            DiscordPreviewDetails.Text = !_config.DiscordShowGame ? DiscordRichPresencePipe.HiddenGameDetails
                : string.IsNullOrWhiteSpace(session.GameName) ? $"Roblox (Place {session.PlaceId})" : session.GameName;
            DiscordPreviewState.Text = DiscordRichPresencePipe.FreeStyleState;
            DiscordPreviewImage.ImageSource = _config.DiscordShowGame ? TryLoad(session.GameIconUrl) : null;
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
        var cards = _monitor.History.Items.Select(g => new RecentGameCard(g, PlayRecentGame, RejoinGame, game => PickServer(game.PlaceId), ToggleFavorite, CreateShortcut))
            .OrderByDescending(card => card.Game.IsFavorite).ToList();
        RecentGamesList.ItemsSource = cards;
        RecentGamesEmptyText.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var played = GameHistoryStore.DescribePlayTime(_monitor.History.Played);
        PlayTimeText.Text = played;
        PlayTimeRow.Visibility = played.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        _rejoinTarget = RejoinPlanner.PickLastServer(_monitor.History.Items);
        RejoinCard.Visibility = _rejoinTarget is null ? Visibility.Collapsed : Visibility.Visible;
        if (_rejoinTarget is not null)
        {
            var name = string.IsNullOrWhiteSpace(_rejoinTarget.Name) ? $"Place {_rejoinTarget.PlaceId}" : _rejoinTarget.Name;
            RejoinDescText.Text = $"{name} • {_rejoinTarget.LastJoinedUtc.ToLocalTime():dd/MM HH:mm}";
        }
    }

    private void ToggleFavorite(RecentGame game)
    {
        var favorite = !game.IsFavorite;
        _monitor.History.SetFavorite(game.PlaceId, favorite);
        if (!TrySave(_monitor.History.Save, announce: false))
        {
            _monitor.History.SetFavorite(game.PlaceId, !favorite);
        }

        RefreshRecentGames();
    }

    private async void CreateShortcut(RecentGame game)
    {
        try
        {
            var path = await GameShortcut.CreateAsync(_env, game, Environment.ProcessPath!, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            PilotToast.Show(RootGrid, "Atalho criado na área de trabalho");
            StatusText.Text = $"{Path.GetFileNameWithoutExtension(path)}: atalho criado. Se mudar o PilotStrap de pasta, crie de novo.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = $"Não deu para criar o atalho: {ex.Message}";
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

    private void OnPickServer(object sender, RoutedEventArgs e) => PickServer(null);

    private async void PickServer(string? placeId)
    {
        var picker = new ServerPickerWindow(placeId) { Owner = this };
        picker.ShowDialog();
        if (picker.ChosenUri is { } uri)
        {
            StatusText.Text = "Abrindo o servidor escolhido...";
            await LaunchAsync(uri);
        }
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
        static Visibility Show(RadioButton tab) => tab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        // Geral = Início + Discord + Sobre; Visual e mods = ReShade + RTX; seções uma embaixo da outra.
        SectionHome.Visibility = SectionDiscord.Visibility = SectionAudit.Visibility = Show(NavHome);
        SectionFlags.Visibility = Show(NavFlags);
        SectionMods.Visibility = SectionReShade.Visibility = SectionRtx.Visibility = Show(NavReShade);
        SectionGraphics.Visibility = Show(NavGraphics);
        SectionStudio.Visibility = Show(NavStudio);

        _nav?.Remember(selected);
    }

    // ===================== Desfazer por opção =====================

    private readonly List<(Button Button, FrameworkElement Control, Func<bool> Changed)> _undo = [];

    /// <summary>Seta ao lado de cada opção que está diferente do padrão; clicar volta só aquela.</summary>
    private void AddUndoButtons()
    {
        var d = new LauncherConfig();
        foreach (var (box, normal) in new[]
                 {
                     (DiscordRpcCheck, d.EnableDiscordRichPresence), (DiscordShowGameCheck, d.DiscordShowGame), (DiscordJoinButtonCheck, d.DiscordShowJoinButton),
                     (SyncGbsCheck, d.SyncGlobalBasicSettingsFps), (CleanLogsCheck, d.RobloxLogRetentionDays > 0), (CleanTempCheck, d.ClearRobloxTempBeforeLaunch),
                     (ZeroMsCheck, d.ZeroMsMode), (ServerNoticeCheck, d.ShowServerNotice), (ServerCityCheck, d.EnableServerRegionTelemetry), (PredownloadCheck, d.PredownloadRoblox)
                 })
        {
            Add(box, () => box.IsChecked != normal, () => box.IsChecked = normal);
        }

        var fps = new FreeStyleFpsSettings();
        Add(FpsComboBox, () => _fps.Mode != fps.Mode, () => FpsComboBox.SelectedItem = FpsComboBox.Items.OfType<FpsChoice>().First(c => c.Mode == fps.Mode));

        void Add(FrameworkElement control, Func<bool> changed, Action reset)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = "\uE7A7", FontFamily = (System.Windows.Media.FontFamily)FindResource("PilotIconFont"), FontSize = 14 },
                Style = (Style)FindResource("PilotLinkButtonStyle"),
                ToolTip = "Voltar esta opção ao padrão",
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            System.Windows.Automation.AutomationProperties.SetName(button, "Voltar esta opção ao padrão");
            button.Click += (_, _) => reset();

            var row = (Grid)control.Parent;
            row.Children.Remove(control);
            var pair = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(pair, Grid.GetColumn(control));
            pair.Children.Add(button);
            pair.Children.Add(control);
            row.Children.Add(pair);
            _undo.Add((button, control, changed));
        }
    }

    private void RefreshUndoButtons()
    {
        foreach (var (button, control, changed) in _undo)
        {
            button.Visibility = control.IsEnabled && changed() ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void RefreshUiState()
    {
        RefreshUndoButtons();
        ActivePresetLabel.Text = $"{VisualShortLabel()} • {FpsShortLabel()}";
        if (File.Exists(_env.StagingClientAppSettingsPath))
        {
            JsonPreviewBox.Text = File.ReadAllText(_env.StagingClientAppSettingsPath);
        }

        RefreshPresetAndQuickTiles();
        RefreshCustomFlags(); // a tabela do editor mostra o JSON gravado; o visual pode ter mudado
    }

    /// <summary>Salva e aplica. Com arquivo travado (antivírus, Roblox aberto) mostra o aviso e devolve false, sem fechar o app.</summary>
    private bool SaveAndApply(bool announce = true)
    {
        var old = (_config.EnableDiscordRichPresence, _config.SyncGlobalBasicSettingsFps, _config.DiscordShowGame, _config.DiscordShowJoinButton, _config.RobloxLogRetentionDays, _config.ClearRobloxTempBeforeLaunch, _config.ZeroMsMode, _config.ShowServerNotice, _config.EnableServerRegionTelemetry, _config.PredownloadRoblox);
        byte[]? oldFile = null;
        var hadFile = File.Exists(_env.ConfigFilePath);
        if (TrySave(() => oldFile = File.Exists(_env.ConfigFilePath) ? File.ReadAllBytes(_env.ConfigFilePath) : null, announce: false) && SaveAndApplyCore(announce))
        {
            return true;
        }

        (_config.EnableDiscordRichPresence, _config.SyncGlobalBasicSettingsFps, _config.DiscordShowGame, _config.DiscordShowJoinButton, _config.RobloxLogRetentionDays, _config.ClearRobloxTempBeforeLaunch, _config.ZeroMsMode, _config.ShowServerNotice, _config.EnableServerRegionTelemetry, _config.PredownloadRoblox) = old;
        try
        {
            if (oldFile is not null)
            {
                File.WriteAllBytes(_env.ConfigFilePath, oldFile); // o launcher.json pode ter sido gravado antes da falha
            }
            else if (!hadFile)
            {
                File.Delete(_env.ConfigFilePath);
            }
        }
        catch (Exception ex) when (SaveErrors.IsFileProblem(ex))
        {
        }

        _restoringSwitches = true;
        try
        {
            DiscordRpcCheck.IsChecked = old.Item1;
            SyncGbsCheck.IsChecked = old.Item2;
            DiscordShowGameCheck.IsChecked = old.Item3;
            DiscordJoinButtonCheck.IsChecked = old.Item4;
            DiscordJoinButtonCheck.IsEnabled = old.Item3;
            CleanLogsCheck.IsChecked = old.Item5 > 0;
            CleanTempCheck.IsChecked = old.Item6;
            ZeroMsCheck.IsChecked = old.Item7;
            ServerNoticeCheck.IsChecked = old.Item8;
            ServerCityCheck.IsChecked = old.Item9;
            PredownloadCheck.IsChecked = old.Item10;
        }
        finally
        {
            _restoringSwitches = false;
            RefreshUndoButtons();
        }

        return false;
    }

    private bool _restoringSwitches;

    private bool SaveAndApplyCore(bool announce) => TrySave(() =>
    {
        _config.EnableDiscordRichPresence = DiscordRpcCheck.IsChecked == true;
        _config.DiscordShowGame = DiscordShowGameCheck.IsChecked == true;
        _config.DiscordShowJoinButton = DiscordJoinButtonCheck.IsChecked == true;
        DiscordJoinButtonCheck.IsEnabled = _config.DiscordShowGame;
        _config.SyncGlobalBasicSettingsFps = SyncGbsCheck.IsChecked == true;
        _config.RobloxLogRetentionDays = CleanLogsCheck.IsChecked == true ? 7 : 0;
        _config.ClearRobloxTempBeforeLaunch = CleanTempCheck.IsChecked == true;
        _config.ZeroMsMode = ZeroMsCheck.IsChecked == true;
        _config.ShowServerNotice = ServerNoticeCheck.IsChecked == true;
        _config.EnableServerRegionTelemetry = ServerCityCheck.IsChecked == true;
        _config.PredownloadRoblox = PredownloadCheck.IsChecked == true;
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
            RefreshUndoButtons();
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

        if (_syncingGraySky)
        {
            return;
        }

        // Mesmo caminho do ajuste "Céu cinza neutro" da aba FFlags (desligado = não grava a flag).
        ApplyTweak("Céu cinza neutro", GraySkyCheck.IsChecked == true ? 1 : 0);
    }

    private async void OnConfigSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _restoringSwitches)
        {
            return;
        }

        if (!SaveAndApply())
        {
            return;
        }

        if (ReferenceEquals(sender, DiscordRpcCheck) || ReferenceEquals(sender, DiscordShowGameCheck) || ReferenceEquals(sender, DiscordJoinButtonCheck))
        {
            await _monitor.RefreshNowAsync();
            UpdateDiscordPreview(_monitor.Current);
        }
    }

    // ===================== Suas FastFlags (editor preso à allowlist) =====================

    private bool _syncingGraySky;

    private AllowlistSnapshot? _allowlist;

    /// <summary>Lista em uso (lida do disco uma vez; atualizada quando a busca no Roblox termina).</summary>
    private IReadOnlySet<string> AllowedFlags() => (_allowlist ??= new LiveFlagAllowlist(_env).Current()).Flags;

    private List<CustomFlagRow> _flagRows = new();

    /// <summary>
    /// Redesenha ajustes, tabela e perfis; mantém o atalho "céu cinza" da Otimização igual ao que está salvo.
    /// A tabela lê o JSON gravado (o que o Roblox recebe de verdade) e marca a origem de cada valor.
    /// </summary>
    private void RefreshCustomFlags()
    {
        var allowed = AllowedFlags();
        FlagTweakList.ItemsSource = FlagTweaks.Available(allowed).Select(t =>
        {
            var index = FlagTweaks.CurrentChoice(t, _config.UserCustomFlags);
            var labels = t.Choices.Select(c => c.Label).ToList();
            if (index < 0 && !t.IsToggle)
            {
                labels.Add(FlagTweaks.Custom);
                index = labels.Count - 1;
            }

            return new FlagTweakRow { Tweak = t, Labels = labels, SelectedIndex = index };
        }).ToList();

        var sent = ReadSentFlags();
        System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)FindResource(key);
        var rows = sent.Select(kv =>
        {
            var mine = _config.UserCustomFlags.ContainsKey(kv.Key);
            var fps = kv.Key.Equals(FreeStyleVisualProfiles.FpsFlag, StringComparison.OrdinalIgnoreCase);
            return fps ? new CustomFlagRow(kv.Key, kv.Value, string.Empty, "FPS", false, Res("CardSurfaceBrush"), Res("TextMutedBrush"))
                : mine ? new CustomFlagRow(kv.Key, kv.Value, string.Empty, "Sua", true, Res("AccentSoftBrush"), Res("AmberAccentBrush"))
                : new CustomFlagRow(kv.Key, kv.Value, string.Empty, "Visual", false, Res("CardSurfaceBrush"), Res("TextMutedBrush"));
        }).ToList();
        rows.AddRange(_config.UserCustomFlags
            .Where(kv => CustomFlagEditor.CanonicalName(kv.Key, allowed) is null)
            .Select(kv => new CustomFlagRow(kv.Key, kv.Value, "Fora da lista do Roblox: ele ignora esta flag.", "Ignorada", true, Res("CardSurfaceBrush"), Res("CoralAccentBrush"))));
        _flagRows = rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        ApplyFlagSearch();
        RefreshProfiles();

        _syncingGraySky = true;
        GraySkyCheck.IsChecked = _config.UserCustomFlags.TryGetValue("FFlagDebugSkyGray", out var sky)
                                 && string.Equals(sky, "True", StringComparison.OrdinalIgnoreCase);
        _syncingGraySky = false;
    }

    /// <summary>Flags do ClientAppSettings.json gravado (vazio se ainda não existe ou não dá para ler).</summary>
    private Dictionary<string, string> ReadSentFlags()
    {
        try
        {
            if (!File.Exists(_env.StagingClientAppSettingsPath))
            {
                return new();
            }

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(_env.StagingClientAppSettingsPath));
            return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name,
                p => p.Value.ValueKind == System.Text.Json.JsonValueKind.String ? p.Value.GetString() ?? string.Empty : p.Value.GetRawText(),
                StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new();
        }
    }

    private void ApplyFlagSearch()
    {
        var q = FlagSearchBox.Text.Trim();
        var shown = q.Length == 0 ? _flagRows : _flagRows.Where(r => r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        CustomFlagList.ItemsSource = shown;
        CustomFlagEmptyText.Text = _flagRows.Count == 0 ? "Nada gravado ainda: as flags aparecem aqui depois do primeiro salvar." : "Nenhuma flag com esse nome.";
        CustomFlagEmptyText.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFlagSearchChanged(object sender, TextChangedEventArgs e)
    {
        FlagSearchPlaceholder.Visibility = FlagSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyFlagSearch();
    }

    private void OnToggleJson(object sender, RoutedEventArgs e)
    {
        var show = JsonPreviewPanel.Visibility != Visibility.Visible;
        JsonPreviewPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        JsonToggleButton.Content = show ? "Esconder o JSON" : "Mostrar o JSON";
    }

    // ----- Ajustes de flags (lista/switch em português) -----

    private void OnFlagTweakChanged(object sender, SelectionChangedEventArgs e)
    {
        // Ignora o evento da própria montagem da lista e a opção "Personalizado" (é só um rótulo).
        if (sender is not ComboBox { Tag: FlagTweakRow row } box || box.SelectedIndex < 0
            || box.SelectedIndex == row.SelectedIndex || box.SelectedIndex >= row.Tweak.Choices.Count)
        {
            return;
        }

        ApplyTweak(row, box.SelectedIndex);
    }

    private void OnFlagTweakToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: FlagTweakRow row } check || (check.IsChecked == true) == row.IsOn)
        {
            return;
        }

        ApplyTweak(row, check.IsChecked == true ? 1 : 0);
    }

    /// <summary>Também usado pelo QA: aplica a escolha N do ajuste com esse título.</summary>
    public bool ApplyTweak(string title, int choice)
    {
        var tweak = FlagTweaks.All.FirstOrDefault(t => t.Title == title);
        if (tweak is null || choice < 0 || choice >= tweak.Choices.Count)
        {
            return false;
        }

        ApplyTweak(new FlagTweakRow { Tweak = tweak, Labels = Array.Empty<string>(), SelectedIndex = -1 }, choice);
        return true;
    }

    private void ApplyTweak(FlagTweakRow row, int choice)
    {
        var backup = new Dictionary<string, string>(_config.UserCustomFlags, StringComparer.OrdinalIgnoreCase);
        FlagTweaks.Apply(row.Tweak, choice, _config.UserCustomFlags);
        if (!SaveAndApply())
        {
            _config.UserCustomFlags = backup; // não salvou: a lista volta a mostrar o que está no disco
        }

        // Redesenha depois do evento: trocar a lista dentro do SelectionChanged do próprio ComboBox é frágil.
        Dispatcher.InvokeAsync(RefreshCustomFlags);
    }

    // ----- Perfis de flags -----

    private void RefreshProfiles()
    {
        var selected = ProfileCombo.SelectedItem as string;
        var names = FlagProfiles.List(_env);
        ProfileCombo.ItemsSource = names;
        ProfileCombo.SelectedItem = selected is not null && names.Contains(selected) ? selected : names.FirstOrDefault();
        ProfileCombo.IsEnabled = names.Count > 0;
        RefreshGameProfiles();
    }

    private const string UsualFlags = "(minhas flags de sempre)";
    private bool _refreshingGameProfiles;

    private void RefreshGameProfiles()
    {
        _refreshingGameProfiles = true;
        try
        {
            var selected = (GameFlagCombo.SelectedItem as GameChoice)?.PlaceId;
            var games = KnownGames(_config.GameFlagProfiles.Select(p => new GameChoice(p.PlaceId, p.GameName)));
            GameFlagCombo.ItemsSource = games;
            GameFlagCombo.SelectedItem = games.FirstOrDefault(g => g.PlaceId == selected) ?? games.FirstOrDefault();
            GameProfileCombo.ItemsSource = FlagProfiles.List(_env).Prepend(UsualFlags).ToList();
            GameFlagCombo.IsEnabled = GameProfileCombo.IsEnabled = games.Count > 0;
            ShowGameProfile();

            GameProfileHintText.Text = _config.GameFlagProfiles.Count == 0
                ? "Ao entrar no jogo, o perfil troca as suas flags só naquela vez. Vale por card, atalho ou link do site."
                : "Com perfil: " + string.Join(", ", _config.GameFlagProfiles.Select(p => $"{p.GameName} ({p.Profile})"));
        }
        finally
        {
            _refreshingGameProfiles = false;
        }
    }

    private void ShowGameProfile() =>
        GameProfileCombo.SelectedItem = GameFlagCombo.SelectedItem is GameChoice game
            ? _config.GameFlagProfiles.FirstOrDefault(p => p.PlaceId == game.PlaceId)?.Profile ?? UsualFlags
            : null;

    private void OnGameFlagGameChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshingGameProfiles)
        {
            _refreshingGameProfiles = true;
            ShowGameProfile();
            _refreshingGameProfiles = false;
        }
    }

    private void OnGameProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshingGameProfiles && GameFlagCombo.SelectedItem is GameChoice game && GameProfileCombo.SelectedItem is string profile)
        {
            var others = _config.GameFlagProfiles.Where(p => p.PlaceId != game.PlaceId);
            SaveGameProfiles((profile == UsualFlags ? others : others.Append(new GameFlagProfile(game.PlaceId, game.Name, profile))).ToList());
        }
    }

    private void SaveGameProfiles(List<GameFlagProfile> next)
    {
        var old = _config.GameFlagProfiles;
        _config.GameFlagProfiles = next;
        if (!TrySave(() => ClientAppSettingsManager.SaveConfig(_env, _config)))
        {
            _config.GameFlagProfiles = old;
        }

        RefreshGameProfiles();
    }

    private void SetProfileHint(string text, bool isError)
    {
        ProfileHintText.Text = text;
        ProfileHintText.Foreground = (System.Windows.Media.Brush)FindResource(isError ? "CoralAccentBrush" : "TextMutedBrush");
    }

    private void OnProfileNameChanged(object sender, TextChangedEventArgs e) =>
        ProfileNamePlaceholder.Visibility = ProfileNameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnProfileNameKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            OnSaveProfile(sender, new RoutedEventArgs());
        }
    }

    private void OnSaveProfile(object sender, RoutedEventArgs e)
    {
        if (FlagProfiles.CleanName(ProfileNameBox.Text) is not { } name)
        {
            SetProfileHint("Nome inválido: use letras, números, espaço, - ou _ (até 40).", isError: true);
            return;
        }

        if (FlagProfiles.List(_env).Contains(name, StringComparer.OrdinalIgnoreCase)
            && MessageBox.Show(this, $"Já existe o perfil \"{name}\". Trocar pelo atual?", "Perfis de flags", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            FlagProfiles.Save(_env, name, _config.UserCustomFlags);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetProfileHint("Não deu para salvar o perfil (arquivo bloqueado ou sem permissão).", isError: true);
            return;
        }

        ProfileNameBox.Text = string.Empty;
        RefreshProfiles();
        ProfileCombo.SelectedItem = FlagProfiles.List(_env).FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        SetProfileHint($"Perfil \"{name}\" salvo com {_config.UserCustomFlags.Count} flag(s).", isError: false);
    }

    private void OnLoadProfile(object sender, RoutedEventArgs e)
    {
        if (ProfileCombo.SelectedItem is not string name)
        {
            SetProfileHint("Salve um perfil primeiro.", isError: false);
            return;
        }

        FlagImportResult result;
        try
        {
            result = FlagProfiles.Load(_env, name, AllowedFlags());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetProfileHint($"Não deu para ler o perfil \"{name}\".", isError: true);
            return;
        }

        if (_config.UserCustomFlags.Count > 0
            && MessageBox.Show(this, $"Trocar as suas {_config.UserCustomFlags.Count} flag(s) pelas do perfil \"{name}\"?", "Perfis de flags",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var backup = _config.UserCustomFlags;
        _config.UserCustomFlags = new Dictionary<string, string>(result.Accepted, StringComparer.OrdinalIgnoreCase);
        if (!SaveAndApply())
        {
            _config.UserCustomFlags = backup;
            return;
        }

        var ignored = result.Ignored.Count(i => !i.Name.StartsWith('('));
        SetProfileHint($"Perfil \"{name}\" carregado: {result.Accepted.Count} flag(s){(ignored > 0 ? $", {ignored} ignorada(s) (fora da lista do Roblox)" : string.Empty)}.", isError: false);
        RefreshCustomFlags();
    }

    private void OnDeleteProfile(object sender, RoutedEventArgs e)
    {
        if (ProfileCombo.SelectedItem is not string name
            || MessageBox.Show(this, $"Apagar o perfil \"{name}\"? As suas flags atuais não mudam.", "Perfis de flags", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            FlagProfiles.Delete(_env, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetProfileHint($"Não deu para apagar o perfil \"{name}\".", isError: true);
            return;
        }

        RefreshProfiles();
        if (_config.GameFlagProfiles.Any(p => p.Profile.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            SaveGameProfiles(_config.GameFlagProfiles.Where(p => !p.Profile.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList());
        }

        SetProfileHint($"Perfil \"{name}\" apagado.", isError: false);
    }

    /// <summary>Usado pelo QA: preenche nome/valor e clica em Adicionar.</summary>
    public string? AddCustomFlag(string name, string value)
    {
        CustomFlagNameBox.Text = name;
        CustomFlagValueBox.Text = value;
        OnAddCustomFlag(this, new RoutedEventArgs());
        return CustomFlagHintText.Text;
    }

    private void OnCustomFlagValueChanged(object sender, TextChangedEventArgs e) =>
        CustomFlagValuePlaceholder.Visibility = CustomFlagValueBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnCustomFlagNameChanged(object sender, TextChangedEventArgs e)
    {
        CustomFlagNamePlaceholder.Visibility = CustomFlagNameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var allowed = AllowedFlags();
        var typed = CustomFlagNameBox.Text;
        var canonical = CustomFlagEditor.CanonicalName(typed, allowed);
        var suggestions = canonical is null ? CustomFlagEditor.Suggest(typed, allowed) : Array.Empty<string>();
        CustomFlagSuggestions.ItemsSource = suggestions;
        CustomFlagSuggestions.Visibility = suggestions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SetCustomFlagHint(canonical is not null
            ? $"Tipo: {CustomFlagEditor.KindHint(CustomFlagEditor.KindOf(canonical))}."
            : typed.Trim().Length > 0 && suggestions.Count == 0
                ? "Nenhuma flag da lista do Roblox tem esse nome."
                : "Exemplo: FFlagDebugGraphicsPreferD3D11 = True.", isError: false);
    }

    private void SetCustomFlagHint(string text, bool isError)
    {
        CustomFlagHintText.Text = text;
        CustomFlagHintText.Foreground = (System.Windows.Media.Brush)FindResource(isError ? "CoralAccentBrush" : "TextMutedBrush");
    }

    private void PickCustomFlagSuggestion()
    {
        if (CustomFlagSuggestions.SelectedItem is string name)
        {
            CustomFlagNameBox.Text = name;
            CustomFlagValueBox.Focus();
        }
    }

    private void OnCustomFlagSuggestionClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => PickCustomFlagSuggestion();

    private void OnCustomFlagSuggestionKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            PickCustomFlagSuggestion();
            e.Handled = true;
        }
    }

    private void OnCustomFlagNameKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Down && CustomFlagSuggestions.Items.Count > 0)
        {
            CustomFlagSuggestions.SelectedIndex = 0;
            (CustomFlagSuggestions.ItemContainerGenerator.ContainerFromIndex(0) as UIElement)?.Focus();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            if (CustomFlagSuggestions.Items.Count > 0)
            {
                CustomFlagSuggestions.SelectedIndex = 0;
                PickCustomFlagSuggestion();
            }
            else
            {
                CustomFlagValueBox.Focus();
            }

            e.Handled = true;
        }
    }

    private void OnCustomFlagValueKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            OnAddCustomFlag(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void OnAddCustomFlag(object sender, RoutedEventArgs e)
    {
        var error = CustomFlagEditor.Validate(CustomFlagNameBox.Text, CustomFlagValueBox.Text, AllowedFlags(), out var name, out var value);
        if (error is not null)
        {
            SetCustomFlagHint(error, isError: true);
            return;
        }

        var had = _config.UserCustomFlags.TryGetValue(name, out var previous);
        _config.UserCustomFlags.Remove(name); // troca a grafia antiga pela da lista
        _config.UserCustomFlags[name] = value;
        if (!SaveAndApply())
        {
            _config.UserCustomFlags.Remove(name);
            if (had)
            {
                _config.UserCustomFlags[name] = previous!;
            }

            return;
        }

        CustomFlagNameBox.Text = string.Empty;
        CustomFlagValueBox.Text = string.Empty;
        SetCustomFlagHint(had ? $"{name} atualizada para {value}." : $"{name} = {value} adicionada.", isError: false);
        RefreshCustomFlags();
    }

    // Editar = carregar a flag nos campos; Adicionar com o mesmo nome já atualiza o valor.
    private void OnEditCustomFlag(object sender, RoutedEventArgs e)
    {
        // Vale também para linhas do visual: o valor editado vira uma flag sua e passa a valer mais.
        if ((sender as FrameworkElement)?.Tag is not string name || _flagRows.FirstOrDefault(r => r.Name == name)?.Value is not { } value)
        {
            return;
        }

        CustomFlagNameBox.Text = name;
        CustomFlagSuggestions.Visibility = Visibility.Collapsed;
        CustomFlagValueBox.Text = value;
        CustomFlagValueBox.Focus();
        CustomFlagValueBox.SelectAll();
        SetCustomFlagHint($"Editando {name}: mude o valor e aperte Enter (ou Adicionar).", isError: false);
    }

    private void OnRemoveCustomFlag(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string name || !_config.UserCustomFlags.TryGetValue(name, out var previous))
        {
            return;
        }

        _config.UserCustomFlags.Remove(name);
        if (!SaveAndApply())
        {
            _config.UserCustomFlags[name] = previous;
            return;
        }

        SetCustomFlagHint($"{name} removida.", isError: false);
        RefreshCustomFlags();
    }

    /// <summary>Apaga todas as flags do jogador (o "Céu cinza" é um botão próprio e fica). Pede confirmação.</summary>
    private void OnClearCustomFlags(object sender, RoutedEventArgs e)
    {
        var mine = _config.UserCustomFlags.Keys.Where(k => !k.Equals("FFlagDebugSkyGray", StringComparison.OrdinalIgnoreCase)).ToList();
        if (mine.Count == 0)
        {
            SetCustomFlagHint("Você não tem flags para apagar.", isError: false);
            return;
        }

        if (MessageBox.Show(this, $"Apagar as {mine.Count} flags que você adicionou? Dá para guardar antes com \"Exportar\" ou num perfil.",
                "Voltar ao padrão", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var backup = new Dictionary<string, string>(_config.UserCustomFlags, StringComparer.OrdinalIgnoreCase);
        mine.ForEach(k => _config.UserCustomFlags.Remove(k));
        if (!SaveAndApply())
        {
            _config.UserCustomFlags = backup;
            return;
        }

        SetCustomFlagHint($"{mine.Count} flags apagadas. O Roblox volta ao padrão no próximo Jogar.", isError: false);
        RefreshCustomFlags();
    }

    private void OnImportCustomFlags(object sender, RoutedEventArgs e)
    {
        string text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            SetCustomFlagHint("Não deu para ler a área de transferência. Tente de novo.", isError: true);
            return;
        }

        ImportCustomFlags(text);
    }

    private void OnImportFromLauncher(object sender, RoutedEventArgs e)
    {
        var found = OtherLaunchers.Find(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        if (found.Count == 0)
        {
            SetCustomFlagHint("Não achei flags do Bloxstrap, Corestrap, Fishstrap, Froststrap ou Voidstrap neste PC.", isError: false);
            return;
        }

        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var launcher in found)
        {
            var item = new MenuItem { Header = $"Trazer as flags do {launcher.Name}" };
            item.Click += (_, _) =>
            {
                try
                {
                    ImportCustomFlags(File.ReadAllText(launcher.FlagsPath));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    SetCustomFlagHint($"Não deu para ler as flags do {launcher.Name}: {ex.Message}", isError: true);
                }
            };
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    /// <summary>Importa um JSON de flags (também usado pelo QA). Devolve o texto mostrado ao jogador.</summary>
    public string ImportCustomFlags(string json)
    {
        var result = CustomFlagEditor.Import(json, AllowedFlags());
        if (result.Accepted.Count == 0)
        {
            var reason = result.Ignored.Count == 1 && result.Ignored[0].Name.StartsWith('(')
                ? result.Ignored[0].Reason
                : "nenhuma das flags está na lista do Roblox ou com valor certo";
            SetCustomFlagHint($"Nada importado: {reason}. Copie um JSON {{\"Flag\": valor}} e tente de novo.", isError: true);
            return CustomFlagHintText.Text;
        }

        var backup = new Dictionary<string, string>(_config.UserCustomFlags, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in result.Accepted)
        {
            _config.UserCustomFlags.Remove(kv.Key);
            _config.UserCustomFlags[kv.Key] = kv.Value;
        }

        if (!SaveAndApply())
        {
            _config.UserCustomFlags = backup;
            return CustomFlagHintText.Text;
        }

        var ignoredNote = result.Ignored.Count == 0
            ? string.Empty
            : $" {result.Ignored.Count} ignorada(s) (fora da lista ou valor errado): {string.Join(", ", result.Ignored.Take(3).Select(i => i.Name))}{(result.Ignored.Count > 3 ? "…" : string.Empty)}.";
        SetCustomFlagHint($"{result.Accepted.Count} flag(s) importada(s).{ignoredNote}", isError: false);
        RefreshCustomFlags();
        return CustomFlagHintText.Text;
    }

    private void OnExportCustomFlags(object sender, RoutedEventArgs e)
    {
        if (_config.UserCustomFlags.Count == 0)
        {
            SetCustomFlagHint("Não há flags suas para copiar ainda.", isError: false);
            return;
        }

        Clipboard.SetText(CustomFlagEditor.Export(_config.UserCustomFlags));
        SetCustomFlagHint($"{_config.UserCustomFlags.Count} flag(s) copiadas como JSON.", isError: false);
    }

    // ----- Código de perfil (PS1-...) -----

    private void OnCopyShareCode(object sender, RoutedEventArgs e)
    {
        if (_config.UserCustomFlags.Count == 0)
        {
            SetProfileHint("Você ainda não tem flags suas para compartilhar.", isError: false);
            return;
        }

        Clipboard.SetText(FlagProfiles.ToShareCode(_config.UserCustomFlags));
        SetProfileHint($"Código com {_config.UserCustomFlags.Count} flag(s) copiado. Cole no Discord.", isError: false);
    }

    private void OnPasteShareCode(object sender, RoutedEventArgs e)
    {
        string text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            SetProfileHint("Não deu para ler a área de transferência. Tente de novo.", isError: true);
            return;
        }

        var result = FlagProfiles.FromShareCode(text, AllowedFlags());
        if (result.Accepted.Count == 0)
        {
            SetProfileHint($"Nada importado: {(result.Ignored.FirstOrDefault()?.Reason ?? "código vazio")}.", isError: true);
            return;
        }

        if (_config.UserCustomFlags.Count > 0
            && MessageBox.Show(this, $"Trocar as suas {_config.UserCustomFlags.Count} flag(s) pelas {result.Accepted.Count} do código?", "Código de perfil",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var backup = _config.UserCustomFlags;
        _config.UserCustomFlags = new Dictionary<string, string>(result.Accepted, StringComparer.OrdinalIgnoreCase);
        if (!SaveAndApply())
        {
            _config.UserCustomFlags = backup;
            return;
        }

        var ignored = result.Ignored.Count;
        SetProfileHint($"{result.Accepted.Count} flag(s) do código aplicadas{(ignored > 0 ? $", {ignored} ignorada(s) (fora da lista do Roblox)" : string.Empty)}.", isError: false);
        RefreshCustomFlags();
    }

    // ===================== Roblox Studio =====================

    private IsolatedEnvironment? _studioEnvCache;
    private IsolatedEnvironment StudioEnv => _studioEnvCache ??= StudioSupport.CreateEnvironment(_env);
    private StudioSettings? _studio;
    private StudioSettings Studio => _studio ??= StudioSupport.Load(StudioEnv);

    private void RefreshStudioUi()
    {
        var hash = Studio.InstalledVersionHash;
        var ready = hash is not null && RobloxDeploymentClient.IsVersionComplete(StudioEnv, hash, RobloxBinary.Studio);
        StudioVersionChip.Text = ready ? $"Instalado · {LauncherChecklist.ShortClientVersion(hash)}" : "Ainda não baixado";

        var command = ProtocolHandlerRegistrar.CurrentCommand("roblox-studio");
        var mine = Environment.ProcessPath is { } self
                   && string.Equals(command, ProtocolHandlerRegistrar.StudioCommand(self), StringComparison.OrdinalIgnoreCase);
        StudioProtocolText.Text = mine
            ? "Já está com o PilotStrap: Editar no site, login do Studio e arquivos .rbxl abrem por aqui."
            : command is null
                ? "Nenhum programa abre os links do Studio hoje. Clique para o PilotStrap cuidar disso."
                : $"Hoje quem abre é: {DescribeHandler(command)}. Clique para trocar para o PilotStrap.";
        StudioProtocolButton.IsEnabled = !mine;

        StudioFlagList.ItemsSource = Studio.Flags.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToList();
        StudioFlagEmptyText.Visibility = Studio.Flags.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Nome curto do programa num comando do registro ("C:\x\Voidstrap.exe" -studio "%1" vira Voidstrap).</summary>
    public static string DescribeHandler(string command)
    {
        var trimmed = command.Trim();
        var exe = trimmed.StartsWith('"') ? trimmed[1..].Split('"')[0] : trimmed.Split(' ')[0];
        return System.IO.Path.GetFileNameWithoutExtension(exe) is { Length: > 0 } name ? name : command;
    }

    private async void OnLaunchStudio(object sender, RoutedEventArgs e)
    {
        StudioLaunchButton.IsEnabled = false;
        var progress = new Progress<(string Status, double Progress)>(p => StudioStatusText.Text = $"{p.Status} ({Math.Round(p.Progress * 100)}%)");
        try
        {
            await StudioSupport.LaunchAsync(StudioEnv, null, progress);
            StudioStatusText.Text = "Studio aberto.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Net.Http.HttpRequestException or InvalidDataException or System.ComponentModel.Win32Exception or TaskCanceledException)
        {
            StudioStatusText.Text = $"Não deu para abrir o Studio: {ex.Message}";
        }
        finally
        {
            _studio = null; // relê a versão instalada
            StudioLaunchButton.IsEnabled = true;
            RefreshStudioUi();
        }
    }

    private void OnRegisterStudioProtocol(object sender, RoutedEventArgs e)
    {
        if (Environment.ProcessPath is not { } exe)
        {
            return;
        }

        var current = ProtocolHandlerRegistrar.CurrentCommand("roblox-studio");
        if (current is not null && MessageBox.Show(this,
                $"Hoje o {DescribeHandler(current)} abre os links e arquivos do Studio. Trocar para o PilotStrap?\n\nDá para voltar abrindo o {DescribeHandler(current)} de novo (ele registra de volta).",
                "Roblox Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            ProtocolHandlerRegistrar.RegisterRobloxStudioProtocol(exe, _policy.EditionDisplayName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            StudioProtocolText.Text = $"Não deu para registrar: {ex.Message}";
            return;
        }

        RefreshStudioUi();
    }

    private void SetStudioHint(string text, bool isError)
    {
        StudioFlagHintText.Text = text;
        StudioFlagHintText.Foreground = (System.Windows.Media.Brush)FindResource(isError ? "CoralAccentBrush" : "TextMutedBrush");
    }

    /// <summary>Salva as flags do Studio; se falhar, volta ao que estava (para o próximo salvar não gravar o valor que falhou).</summary>
    private bool SaveStudio(Dictionary<string, string> backup)
    {
        try
        {
            StudioSupport.Save(StudioEnv, Studio);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Studio.Flags = backup;
            SetStudioHint($"Não deu para salvar (Studio aberto travando o arquivo?): {ex.Message}", isError: true);
            return false;
        }
        finally
        {
            RefreshStudioUi();
        }
    }

    private void OnStudioFlagTextChanged(object sender, TextChangedEventArgs e)
    {
        StudioFlagNamePlaceholder.Visibility = StudioFlagNameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        StudioFlagValuePlaceholder.Visibility = StudioFlagValueBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnStudioFlagValueKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            OnAddStudioFlag(sender, new RoutedEventArgs());
        }
    }

    private void OnAddStudioFlag(object sender, RoutedEventArgs e)
    {
        var error = CustomFlagEditor.Validate(StudioFlagNameBox.Text, StudioFlagValueBox.Text, new HashSet<string>(), out var name, out var value, anyValidName: true);
        if (error is not null)
        {
            SetStudioHint(error, isError: true);
            return;
        }

        var backup = new Dictionary<string, string>(Studio.Flags, StringComparer.OrdinalIgnoreCase);
        var had = Studio.Flags.Remove(name);
        Studio.Flags[name] = value;
        if (SaveStudio(backup))
        {
            StudioFlagNameBox.Text = StudioFlagValueBox.Text = string.Empty;
            SetStudioHint(had ? $"{name} atualizada para {value}." : $"{name} = {value} adicionada. Vale na próxima vez que o Studio abrir.", isError: false);
        }
    }

    private void OnEditStudioFlag(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string name && Studio.Flags.TryGetValue(name, out var value))
        {
            StudioFlagNameBox.Text = name;
            StudioFlagValueBox.Text = value;
            StudioFlagValueBox.Focus();
            StudioFlagValueBox.SelectAll();
        }
    }

    private void OnRemoveStudioFlag(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string name)
        {
            return;
        }

        var backup = new Dictionary<string, string>(Studio.Flags, StringComparer.OrdinalIgnoreCase);
        if (Studio.Flags.Remove(name) && SaveStudio(backup))
        {
            SetStudioHint($"{name} removida.", isError: false);
        }
    }

    private void OnClearStudioFlags(object sender, RoutedEventArgs e)
    {
        if (Studio.Flags.Count == 0
            || MessageBox.Show(this, $"Apagar as {Studio.Flags.Count} flags do Studio? Dá para guardar antes com \"Copiar código\".", "Flags do Studio",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var backup = new Dictionary<string, string>(Studio.Flags, StringComparer.OrdinalIgnoreCase);
        Studio.Flags.Clear();
        if (SaveStudio(backup))
        {
            SetStudioHint("Flags do Studio apagadas.", isError: false);
        }
    }

    /// <summary>Cola um JSON {"Flag": valor} ou um código PS1-... nas flags do Studio (também usado pelo QA).</summary>
    public string ImportStudioFlags(string text)
    {
        var none = new HashSet<string>();
        var result = text.TrimStart().StartsWith(FlagProfiles.CodePrefix, StringComparison.OrdinalIgnoreCase)
            ? FlagProfiles.FromShareCode(text, none, anyValidName: true)
            : CustomFlagEditor.Import(text, none, anyValidName: true);
        if (result.Accepted.Count == 0)
        {
            SetStudioHint($"Nada importado: {(result.Ignored.FirstOrDefault()?.Reason ?? "texto vazio")}.", isError: true);
            return StudioFlagHintText.Text;
        }

        var backup = new Dictionary<string, string>(Studio.Flags, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in result.Accepted)
        {
            Studio.Flags.Remove(kv.Key);
            Studio.Flags[kv.Key] = kv.Value;
        }

        if (SaveStudio(backup))
        {
            SetStudioHint($"{result.Accepted.Count} flag(s) no Studio{(result.Ignored.Count > 0 ? $", {result.Ignored.Count} ignorada(s)" : string.Empty)}.", isError: false);
        }

        return StudioFlagHintText.Text;
    }

    private void OnImportStudioFlags(object sender, RoutedEventArgs e)
    {
        try
        {
            ImportStudioFlags(Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            SetStudioHint("Não deu para ler a área de transferência. Tente de novo.", isError: true);
        }
    }

    private void OnCopyStudioCode(object sender, RoutedEventArgs e)
    {
        if (Studio.Flags.Count == 0)
        {
            SetStudioHint("Não há flags do Studio para copiar.", isError: false);
            return;
        }

        Clipboard.SetText(FlagProfiles.ToShareCode(Studio.Flags));
        SetStudioHint($"Código com {Studio.Flags.Count} flag(s) do Studio copiado.", isError: false);
    }

    // ===================== Abrir junto com o Roblox (integrações) =====================

    private List<IntegrationApp> _integrations = new();

    public sealed record GameChoice(long PlaceId, string Name);

    /// <summary>Opções de "em qual jogo abrir" de cada programa (lido pelo XAML).</summary>
    public IReadOnlyList<GameChoice> IntegrationGames { get; private set; } = [];

    private void OnIntegrationGameChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { DataContext: IntegrationApp app, SelectedItem: GameChoice choice } && choice.PlaceId != app.PlaceId)
        {
            (app.PlaceId, app.GameName) = (choice.PlaceId, choice.PlaceId == 0 ? null : choice.Name);
            SaveIntegrations(choice.PlaceId == 0 ? $"{app.Name} abre em qualquer jogo." : $"{app.Name} abre só quando você entrar em {choice.Name} pelo PilotStrap.");
        }
    }

    /// <summary>Jogos do histórico mais os já escolhidos (que podem ter saído dele).</summary>
    private List<GameChoice> KnownGames(IEnumerable<GameChoice> chosen) =>
        _monitor.History.Items.Where(g => long.TryParse(g.PlaceId, out _)).Select(g => new GameChoice(long.Parse(g.PlaceId), g.Name))
            .Concat(chosen).DistinctBy(c => c.PlaceId).ToList();

    private void RefreshIntegrations()
    {
        _integrations = IntegrationStore.Load(_env);
        IntegrationGames = new[] { new GameChoice(0, "Em qualquer jogo") }
            .Concat(KnownGames(_integrations.Where(a => a.PlaceId > 0).Select(a => new GameChoice(a.PlaceId, a.GameName ?? $"Place {a.PlaceId}")))).ToList();
        IntegrationsList.ItemsSource = null;
        IntegrationsList.ItemsSource = _integrations;
        IntegrationsEmptyText.Visibility = _integrations.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool SaveIntegrations(string? hint)
    {
        if (!TrySave(() => IntegrationStore.Save(_env, _integrations)))
        {
            RefreshIntegrations(); // volta ao que está no arquivo
            return false;
        }

        IntegrationsHintText.Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush");
        IntegrationsHintText.Text = hint ?? string.Empty;
        RefreshIntegrations();
        return true;
    }

    /// <summary>Adiciona um programa (botão e QA). Devolve o texto mostrado.</summary>
    public string AddIntegration(string path)
    {
        if (IntegrationStore.TryAdd(_integrations, path) is { } error)
        {
            IntegrationsHintText.Foreground = (System.Windows.Media.Brush)FindResource("CoralAccentBrush");
            IntegrationsHintText.Text = error;
            return error;
        }

        SaveIntegrations($"{_integrations[^1].Name} abre junto na próxima vez que o Roblox abrir.");
        return IntegrationsHintText.Text;
    }

    private void RefreshModTexts()
    {
        FontModText.Text = _config.CustomFontFileName is { } font ? $"{font} (vale a partir do próximo Jogar)." : "Padrão do Roblox. Emojis continuam normais.";
        CursorModText.Text = _config.CustomCursorFileName is { } cursor ? $"{cursor} (vale a partir do próximo Jogar)." : "Padrão do Roblox. Use um .png com fundo transparente (64×64).";
        FontModRemove.Visibility = _config.CustomFontFileName is null ? Visibility.Collapsed : Visibility.Visible;
        CursorModRemove.Visibility = _config.CustomCursorFileName is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Copia o arquivo escolhido para a pasta Modifications e guarda o nome. Null = volta ao padrão.</summary>
    private void SetMod(string? sourcePath, Action<string?> assign)
    {
        TrySave(() =>
        {
            string? name = null;
            if (sourcePath is not null)
            {
                name = System.IO.Path.GetFileName(sourcePath);
                System.IO.File.Copy(sourcePath, System.IO.Path.Combine(_env.ModificationsDirectory, name), overwrite: true);
            }

            assign(name);
            ClientAppSettingsManager.SaveConfig(_env, _config);
            RefreshModTexts();
        });
    }

    private string? PickFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    /// <summary>Qual mod um arquivo arrastado vira: fonte (.ttf/.otf), cursor (.png) ou nenhum.</summary>
    public static string? ModKindFor(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".ttf" or ".otf" => "font",
        ".png" => "cursor",
        _ => null
    };

    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && ModKindFor(files[0]) is not null ? files[0] : null;

    private void OnModsDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedFile(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnModsDrop(object sender, DragEventArgs e)
    {
        if (DroppedFile(e) is not { } path)
        {
            return;
        }

        if (ModKindFor(path) == "font")
        {
            SetMod(path, n => _config.CustomFontFileName = n);
        }
        else
        {
            SetMod(path, n => _config.CustomCursorFileName = n);
        }
    }

    private void OnPickFontMod(object sender, RoutedEventArgs e)
    {
        if (PickFile("Fonte para o Roblox", "Fontes (*.ttf;*.otf)|*.ttf;*.otf") is { } path)
        {
            SetMod(path, n => _config.CustomFontFileName = n);
        }
    }

    private void OnRemoveFontMod(object sender, RoutedEventArgs e) =>
        SetMod(null, n => _config.CustomFontFileName = n);

    private void OnPickCursorMod(object sender, RoutedEventArgs e)
    {
        if (PickFile("Cursor para o Roblox", "Imagem PNG (*.png)|*.png") is { } path)
        {
            SetMod(path, n => _config.CustomCursorFileName = n);
        }
    }

    private void OnRemoveCursorMod(object sender, RoutedEventArgs e) =>
        SetMod(null, n => _config.CustomCursorFileName = n);

    private void OnAddIntegration(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Programa para abrir junto com o Roblox",
            Filter = "Programas (*.exe)|*.exe",
            CheckFileExists = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        if (dialog.ShowDialog(this) == true)
        {
            AddIntegration(dialog.FileName);
        }
    }

    private void OnRemoveIntegration(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is IntegrationApp app && _integrations.Remove(app))
        {
            SaveIntegrations($"{app.Name} removido.");
        }
    }

    private void OnIntegrationCloseToggled(object sender, RoutedEventArgs e) => SaveIntegrations(null);

    private void OnIntegrationArgsLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box && box.DataContext is IntegrationApp app)
        {
            app.Arguments = box.Text;
            var stored = IntegrationStore.Load(_env).FirstOrDefault(a => string.Equals(a.Path, app.Path, StringComparison.OrdinalIgnoreCase));
            if (stored is not null && stored.Arguments == app.Arguments.Trim())
            {
                return; // nada mudou: sem aviso "Salvo"
            }

            app.Arguments = app.Arguments.Trim();
            SaveIntegrations(null);
        }
    }

    private void OnCopyJson(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(JsonPreviewBox.Text);
        StatusText.Text = "ClientAppSettings.json copiado para a área de transferência.";
    }

    private void OnOpenIsolatedFolder(object sender, RoutedEventArgs e) => OpenFolder(_env.RootDirectory);

    // ===================== Backup e diagnóstico =====================

    private const string BackupFilter = "Backup do PilotStrap (*.zip)|*.zip";

    private static bool IsBackupProblem(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException;

    private void OnExportBackup(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = BackupFilter, FileName = $"PilotStrap-backup-{DateTime.Now:yyyy-MM-dd}.zip" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var history = MessageBox.Show(this, "Incluir também os seus jogos, favoritos e tempo jogado?\n\nEscolha Não se for mandar o backup para outra pessoa.",
            "Exportar backup", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (history == MessageBoxResult.Cancel)
        {
            return;
        }

        try
        {
            if (!File.Exists(_env.ConfigFilePath)) // cada opção já é gravada ao mudar; regravar apagaria o que outra janela salvou
            {
                ClientAppSettingsManager.SaveConfig(_env, _config);
            }

            SettingsBackup.Export(_env, dialog.FileName, includeHistory: history == MessageBoxResult.Yes);
            StatusText.Text = $"Backup salvo e conferido: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex) when (IsBackupProblem(ex))
        {
            StatusText.Text = $"Não deu para fazer o backup: {ex.Message}";
        }
    }

    private void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        if (_isBusy || RobloxActivityWatcher.IsPlayerRunning())
        {
            StatusText.Text = "Feche o Roblox e espere terminar o que está em andamento antes de restaurar.";
            return;
        }

        var dialog = new OpenFileDialog { Filter = BackupFilter };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var files = SettingsBackup.Read(dialog.FileName);
            var programs = SettingsBackup.Programs(files);
            var includePrograms = true;
            if (programs.Count > 0)
            {
                var list = string.Join("\n", programs.Select(p => $"• {p.Path} {p.Arguments}".TrimEnd()));
                var answer = MessageBox.Show(this, $"Este backup abre estes programas junto com o Roblox:\n\n{list}\n\nUsar esses programas? Escolha Não se você não conhece algum deles.",
                    "Restaurar backup", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer == MessageBoxResult.Cancel)
                {
                    return;
                }

                includePrograms = answer == MessageBoxResult.Yes;
            }

            var cleanup = SettingsBackup.TurnsOnCleanup(files, _config) ? "\n\nEle liga a limpeza automática: o cache ou os logs antigos do Roblox serão apagados ao jogar." : "";
            if (MessageBox.Show(this, $"Trocar as configurações de agora pelas do backup?{cleanup}\n\nUma cópia das atuais fica guardada, e o PilotStrap reinicia.",
                    "Restaurar backup", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            {
                return;
            }

            _monitor.History.PauseSaving(true);
            SettingsBackup.Restore(_env, files, includePrograms);
        }
        catch (Exception ex) when (IsBackupProblem(ex))
        {
            _monitor.History.PauseSaving(false);
            StatusText.Text = $"Não deu para restaurar: {ex.Message}";
            return;
        }

        // As opções antigas ainda estão na memória deste processo: só reiniciando o backup vale por inteiro.
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--settings") { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, "Backup restaurado. O PilotStrap vai fechar; abra de novo.", "Restaurar backup", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        Application.Current.Shutdown();
    }

    private void OnCopyDiagnostics(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ErrorReport.Build(_env, _config, _reshade.Settings.Enabled, VisualShortLabel()));
            PilotToast.Show(RootGrid, "Diagnóstico copiado");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = "Outro programa está usando a área de transferência. Tente de novo.";
        }
    }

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
            var progress = CreateProgress();
            await _prep.Predownloader.StopAsync();
            launchUri = await _prep.PickServerAsync(launchUri, progress);
            await RobloxBootstrapperRunner.LaunchAsync(
                _env, _policy, _config, launchUri, progress, preLaunchHook: _prep.HookFor(launchUri));
            await _monitor.RefreshNowAsync();
            StatusText.Text = _reshade.Settings.Enabled && _reshade.IsDllReady
                ? "Roblox iniciado em modo FreeStyle com ReShade (tecla Home abre o menu)."
                : "Roblox iniciado em modo FreeStyle.";
        }
        catch (Exception ex)
        {
            ErrorReport.Write(_env, ex);
            await System.Windows.Threading.Dispatcher.Yield(); // deixa passar o progresso pendente, senão ele cobre o erro
            StatusText.Text = LaunchErrors.Describe(ex);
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
