using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.FreeStyle.Overlay;

namespace PilotStrap.FreeStyle.Play;

/// <summary>
/// Aviso no canto de baixo da janela do Roblox com o jogo e o lugar do servidor em que o jogador está entrando.
/// É uma janela do PilotStrap por cima: não mexe no Roblox, não pega clique nem foco e some sozinha.
/// </summary>
public static class ServerNotice
{
    private static readonly TimeSpan VisibleTime = TimeSpan.FromSeconds(7);

    /// <summary>Entrada mais velha que isto já aconteceu antes de o PilotStrap abrir: não é "entrando".</summary>
    private static readonly TimeSpan FreshJoin = TimeSpan.FromSeconds(30);

    private const double ScreenMargin = 24;

    /// <summary>Entrou agora e esta entrada ainda não foi avisada? Voltar ao mesmo servidor é outra entrada.</summary>
    public static bool IsNewJoin(ServerSessionInfo? session, ServerSessionInfo? lastShown, DateTimeOffset nowUtc) =>
        session is not null && !IsSameJoin(session, lastShown) && nowUtc - session.DetectedAtUtc < FreshJoin;

    private static bool IsSameJoin(ServerSessionInfo a, ServerSessionInfo? b) => a.JobId == b?.JobId && a.DetectedAtUtc == b.DetectedAtUtc;

    /// <summary>Olha o log do Roblox a cada segundo (o monitor do app, a cada 5 s, avisaria tarde demais).</summary>
    public static async Task WatchAsync(LauncherConfig config, Dispatcher ui, CancellationToken ct)
    {
        ServerSessionInfo? lastShown = null;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (!config.ShowServerNotice)
                {
                    continue;
                }

                try
                {
                    var session = RobloxActivityWatcher.TryReadLatestSession();
                    if (!IsNewJoin(session, lastShown, DateTimeOffset.UtcNow))
                    {
                        continue;
                    }

                    var game = RobloxActivityWatcher.ResolveGameMetadataAsync(session!.PlaceId, ct);
                    var place = config.EnableServerRegionTelemetry
                        ? RobloxActivityWatcher.ResolveServerLocationAsync(session.ServerIp, ct)
                        : Task.FromResult<string?>(null);
                    await Task.WhenAll(game, place);
                    if (RobloxActivityWatcher.TryReadLatestSession() is not { } now || !IsSameJoin(now, session))
                    {
                        continue; // saiu ou foi teleportado enquanto buscava o nome
                    }

                    // Janela minimizada ou ainda abrindo: tenta de novo enquanto a entrada for recente.
                    var where = !config.EnableServerRegionTelemetry ? null : place.Result ?? "lugar desconhecido";
                    var shown = await ui.InvokeAsync(() => Show(game.Result?.Name ?? $"Place {session.PlaceId}", where));
                    lastShown = shown is null ? lastShown : session;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    // log trocado ou bloqueado, ou resposta estranha da API: tenta no próximo segundo
                }
            }
        }
        catch (OperationCanceledException)
        {
            // app fechando
        }
    }

    /// <summary>Null se a janela do Roblox não estiver na tela.</summary>
    public static Window? Show(string game, string? place)
    {
        var roblox = OverlayTargeting.PickRobloxWindow(OverlayNative.RobloxWindowCandidates());
        if (roblox == 0 || OverlayNative.IsIconic(roblox))
        {
            return null;
        }

        var window = Build(game, place);
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        OverlayNative.SetWindowLongPtr(hwnd, OverlayNative.GWL_EXSTYLE, OverlayNative.GetWindowLongPtr(hwnd, OverlayNative.GWL_EXSTYLE)
            | OverlayNative.WS_EX_TRANSPARENT | OverlayNative.WS_EX_NOACTIVATE | OverlayNative.WS_EX_TOOLWINDOW);
        window.Show();

        OverlayNative.GetWindowRect(hwnd, out var own);
        var area = OverlayNative.ClientRectOnScreen(roblox);
        var margin = (int)(ScreenMargin * VisualTreeHelper.GetDpi(window).DpiScaleX);
        OverlayNative.SetWindowPos(hwnd, OverlayNative.HWND_TOPMOST, area.Left + margin, area.Bottom - margin - (own.Bottom - own.Top), 0, 0,
            OverlayNative.SWP_NOSIZE | OverlayNative.SWP_NOACTIVATE);

        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = VisibleTime };
        fade.Completed += (_, _) => window.Close();
        window.BeginAnimation(UIElement.OpacityProperty, fade);
        return window;
    }

    private static Window Build(string game, string? place)
    {
        static Brush Theme(string key, Brush fallback) => Application.Current?.TryFindResource(key) as Brush ?? fallback;
        static TextBlock Line(string text, double size, FontWeight weight, Brush color) => new()
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            Foreground = color,
            MaxWidth = 420,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var lines = new StackPanel();
        lines.Children.Add(Line($"Entrando em {game}", 14, FontWeights.SemiBold, Theme("TextPrimaryBrush", Brushes.White)));
        if (place is not null)
        {
            lines.Children.Add(Line($"Servidor: {place}", 13, FontWeights.Normal, Theme("AmberAccentBrush", Brushes.Orange)));
        }

        return new Window
        {
            Title = "PilotStrap: servidor",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            ShowActivated = false,
            ShowInTaskbar = false,
            Topmost = true,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            Content = new Border
            {
                Child = lines,
                Padding = new Thickness(16, 11, 18, 12),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = Theme("BorderSubtleBrush", Brushes.Gray),
                Background = Theme("ObsidianBgBrush", new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x2A)))
            }
        };
    }
}
