using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PilotStrap.Core.UI;

/// <summary>
/// Aviso curto e discreto ("Salvo ✓") que aparece embaixo, no meio da janela, e some sozinho — como os snackbars do
/// Bloxstrap/Fishstrap. Um por janela: chamadas seguidas só trocam o texto e reiniciam o tempo (várias gravações de
/// uma mesma ação não empilham avisos). Não rouba foco nem clique.
/// </summary>
public static class PilotToast
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(1.8);

    private static readonly ConditionalWeakTable<Grid, ToastState> States = new();

    /// <param name="host">Grid raiz da janela (o aviso cobre todas as linhas/colunas e fica por cima).</param>
    /// <param name="bottomOffset">Distância da borda de baixo (para ficar logo acima da barra de launch).</param>
    /// <param name="leftOffset">Largura da barra lateral: o aviso fica centralizado na área do conteúdo.</param>
    public static void Show(Grid host, string message, bool isError = false, double bottomOffset = 92, double leftOffset = 240)
    {
        var state = States.GetValue(host, h => new ToastState(h));
        state.Show(message, isError, bottomOffset, leftOffset);
    }

    /// <summary>Último texto mostrado (para testes e para o QA visual).</summary>
    public static string? LastMessage(Grid host) => States.TryGetValue(host, out var s) ? s.Text.Text : null;

    private sealed class ToastState
    {
        private readonly Grid _host;
        private readonly Border _border;
        private readonly DispatcherTimer _timer;
        private readonly TextBlock _icon;

        public ToastState(Grid host)
        {
            _host = host;
            _icon = new TextBlock
            {
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Text = new TextBlock
            {
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 520
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_icon);
            row.Children.Add(Text);

            _border = new Border
            {
                Child = row,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 9, 18, 9),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
                Opacity = 0,
                Visibility = Visibility.Collapsed,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45, Color = Colors.Black }
            };
            Panel.SetZIndex(_border, 1000);
            Grid.SetRowSpan(_border, Math.Max(1, host.RowDefinitions.Count));
            Grid.SetColumnSpan(_border, Math.Max(1, host.ColumnDefinitions.Count));
            host.Children.Add(_border);

            _timer = new DispatcherTimer { Interval = Duration };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                Fade(0, () => _border.Visibility = Visibility.Collapsed);
            };
        }

        public TextBlock Text { get; }

        public void Show(string message, bool isError, double bottomOffset, double leftOffset)
        {
            Text.Text = message;
            _icon.Text = isError ? "" : ""; // erro / check
            var accent = Brush(isError ? "CoralAccentBrush" : "AmberAccentBrush", Brushes.White);
            _icon.Foreground = accent;
            Text.Foreground = Brush("TextPrimaryBrush", Brushes.White);
            _border.Background = Brush("ObsidianBgBrush", new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x2A))); // opaco: legível sobre qualquer card
            _border.BorderBrush = accent;
            _border.Margin = new Thickness(leftOffset, 0, 0, bottomOffset);
            _border.Visibility = Visibility.Visible;

            _timer.Stop();
            Fade(1, null);
            _timer.Interval = isError ? Duration + Duration : Duration;
            _timer.Start();
        }

        private Brush Brush(string key, Brush fallback) => _host.TryFindResource(key) as Brush ?? fallback;

        private void Fade(double to, Action? done)
        {
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(160));
            if (done is not null)
            {
                anim.Completed += (_, _) => done();
            }

            _border.BeginAnimation(UIElement.OpacityProperty, anim);
        }
    }
}
